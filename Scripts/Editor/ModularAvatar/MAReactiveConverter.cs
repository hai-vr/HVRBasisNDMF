#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.MeshRegions;
using HVR.Basis.Comms;
using HVR.Basis.NDMF.ModularAvatar.MAPort;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.vertex_filters;
using nadena.dev.ndmf;
using nadena.dev.ndmf.preview;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Converts the Modular Avatar reactive components of an avatar (Object Toggle, Shape Changer, Material Setter, Material Swap,
    /// Mesh Cutter, and Blendshape Sync as it applies to Shape Changers) and its menu items, into:
    /// - build-time changes, for what never changes at runtime (including the removal of mesh parts that are always cut),
    /// - Vixxy controls, for what can change at runtime (no animators, no frame delay),
    /// - Basis Mesh Regions, for mesh parts that can be hidden at runtime.
    /// It runs right before Modular Avatar's own reactive pass (see BasisMAReactivePlugin) and removes the reactive components it handled, so that
    /// this pass (which, outside of VRChat, only applies the initial state) does not apply them a second time. Reactive Move is left to Modular Avatar.
    ///
    /// Semantics follow Modular Avatar 1.19.0 (ReactiveObjectAnalyzer, ParameterAssignerPass): a component is active when its GameObject
    /// and every parent up to the avatar root are active and the closest parent Menu Item is selected; Inverted negates that; on each
    /// property the last active component in hierarchy order wins, and the last always-active one masks every earlier one.
    internal sealed class MAReactiveConverter
    {
        internal sealed class Reporter
        {
            public readonly List<MAReactiveMessage> Messages = new();
            public void Info(string key, string text, Object? reference = null) => Add(MAReactiveSeverity.Information, key, text, reference);
            public void Warn(string key, string text, Object? reference = null) => Add(MAReactiveSeverity.Warning, key, text, reference);
            public void Error(string key, string text, Object? reference = null) => Add(MAReactiveSeverity.Error, key, text, reference);

            private void Add(MAReactiveSeverity severity, string key, string text, Object? reference)
            {
                Messages.Add(new MAReactiveMessage { Severity = severity, Key = key, Text = text, Reference = reference });
                var log = $"[Basis MA reactive] {text}";
                if (severity == MAReactiveSeverity.Error) BasisDebug.LogError(log, BasisDebug.LogTag.Avatar);
                else if (severity == MAReactiveSeverity.Warning) BasisDebug.LogWarning(log, BasisDebug.LogTag.Avatar);
            }
        }

        internal sealed class RegionDef
        {
            public string Name = "";
            public IMeshSelector Selector = null!;
            public bool BaseVisible;
        }

        private readonly GameObject _root;
        private readonly Action<Object>? _saveAsset;
        public readonly Reporter Report = new();

        // Results, kept for the tests.
        internal readonly List<PropKey> KeyOrder = new();
        internal readonly Dictionary<PropKey, List<Rule>> RulesOf = new();
        internal readonly Dictionary<PropKey, KeyPlan> Plans = new();
        internal readonly List<HVRVixxyControl> GeneratedControls = new();
        internal readonly Dictionary<ReactiveComponent, HVRVixxyControl> ControlOf = new();
        internal readonly Dictionary<SkinnedMeshRenderer, List<RegionDef>> RegionsOf = new();
        internal readonly HashSet<GameObject> DynamicObjects = new();
        internal readonly Dictionary<PropKey, MAMoveConstraints> Moves = new();
        internal Dictionary<string, MenuParam> Parameters = new();
        internal int MenuEntries;
        /// The meshes that got regions, with their data: later build steps must not change these meshes (see MARegionCheck).
        internal readonly List<MARegionCheck> RegionChecks = new();

        private Dictionary<ModularAvatarMenuItem, MenuParam> _paramOfItem = new();
        private readonly Dictionary<(Component, GameObject?), CondSet> _condCache = new();
        private readonly Dictionary<GameObject, bool> _resolvedActive = new();
        private readonly Dictionary<(SkinnedMeshRenderer, string), HashSet<(SkinnedMeshRenderer, string)>> _blendshapeSyncMappings = new();
        private GameObject? _container;

        /// Name of the GameObject that holds everything the conversion generates.
        internal const string ContainerName = "MA Reactive Components (generated)";

        /// The first child of the avatar root: Vixxy gives priorities depth-first (Hierarchy window order), so every control in it comes
        /// before any control authored on the avatar.
        private Transform Container()
        {
            if (_container == null)
            {
                _container = new GameObject(ContainerName);
                _container.transform.SetParent(_root.transform, false);
                _container.transform.SetSiblingIndex(0);
            }
            return _container.transform;
        }

        public MAReactiveConverter(GameObject avatarRoot, Action<Object>? saveAsset = null)
        {
            _root = avatarRoot;
            _saveAsset = saveAsset;
        }

        public void Convert()
        {
            // In play mode (NDMF in Test in Editor), a component added to an active object runs Awake and OnEnable at once, before its fields
            // are set (e.g. a component condition would keep no priority and stay at its fallback). The avatar stays inactive meanwhile.
            var deactivated = Application.isPlaying && _root.activeSelf;
            if (deactivated) _root.SetActive(false);
            try { ConvertInactive(); }
            finally { if (deactivated) _root.SetActive(true); }
        }

        private void ConvertInactive()
        {
            var components = _root.GetComponentsInChildren<ReactiveComponent>(true);

            var scopes = new MAParameterScopes(_root);
            Parameters = MAMenuConverter.AssignParameters(_root, scopes, out _paramOfItem);
            var hasMenuItems = _root.GetComponentInChildren<ModularAvatarMenuItem>(true) != null;
            if (components.Length == 0 && !hasMenuItems) return;

            LocateBlendshapeSyncs();
            var allRenderers = _root.GetComponentsInChildren<Renderer>(true);
            for (var order = 0; order < components.Length; order++)
            {
                var component = components[order];
                switch (component)
                {
                    case ModularAvatarShapeChanger changer: LocateShapeChanger(changer, order); break;
                    case ModularAvatarObjectToggle toggle: LocateObjectToggle(toggle, order); break;
                    case ModularAvatarMaterialSetter setter: LocateMaterialSetter(setter, order); break;
                    case ModularAvatarMaterialSwap swap: LocateMaterialSwap(swap, order, allRenderers); break;
                    case ModularAvatarMeshCutter cutter: LocateMeshCutter(cutter, order); break;
                    case ModularAvatarReactiveMove move: LocateReactiveMove(move, order); break;
                }
            }

            ResolveObjectStates();
            foreach (var key in KeyOrder) Plans[key] = Fold(key, RulesOf[key]);
            WarnAboutCycles();

            // Menu first: the generated controls listen to the menu parameters.
            MenuEntries = MAMenuConverter.EmitMenu(_root, Parameters, scopes, Report);

            BuildMeshes();
            BuildMoves();
            EmitControls();
            ApplyStatic();

            foreach (var component in components) Object.DestroyImmediate(component);

            if (GeneratedControls.Count > 0 || MenuEntries > 0)
            {
                global::HVR.Basis.Comms.Editor.HVRAvatarCommsEditor.EnsureAvatarHasPrefab(_root.transform);
            }
        }

        // ---------- locating the rules (Modular Avatar ReactiveObjectAnalyzer.LocateReactions) ----------

        private void LocateBlendshapeSyncs()
        {
            foreach (var bss in _root.GetComponentsInChildren<ModularAvatarBlendshapeSync>(true))
            {
                if (!bss.TryGetComponent<SkinnedMeshRenderer>(out var localMesh) || localMesh.sharedMesh == null) continue;
                foreach (var entry in bss.Bindings)
                {
                    if (entry.ReferenceMesh == null) continue;
                    var src = entry.ReferenceMesh.Get(bss);
                    if (src == null) continue;
                    if (!src.TryGetComponent<SkinnedMeshRenderer>(out var srcMesh) || srcMesh.sharedMesh == null) continue;
                    var localBlendshape = string.IsNullOrWhiteSpace(entry.LocalBlendshape) ? entry.Blendshape : entry.LocalBlendshape;
                    var srcBinding = (srcMesh, entry.Blendshape);
                    if (!_blendshapeSyncMappings.TryGetValue(srcBinding, out var dstSet))
                    {
                        dstSet = new HashSet<(SkinnedMeshRenderer, string)>();
                        _blendshapeSyncMappings[srcBinding] = dstSet;
                    }
                    dstSet.Add((localMesh, localBlendshape));
                }
            }

            // Recursive syncs: the full set of affected blend shapes.
            foreach (var (src, dsts) in _blendshapeSyncMappings.ToList())
            {
                var visited = new HashSet<(SkinnedMeshRenderer, string)>();
                foreach (var item in Visit(src, visited).ToList()) dsts.Add(item);
            }

            IEnumerable<(SkinnedMeshRenderer, string)> Visit((SkinnedMeshRenderer, string) key, HashSet<(SkinnedMeshRenderer, string)> visited)
            {
                if (!visited.Add(key)) yield break;
                if (_blendshapeSyncMappings.TryGetValue(key, out var children))
                {
                    foreach (var child in children.ToList())
                    foreach (var item in Visit(child, visited))
                        yield return item;
                }
                yield return key;
            }
        }

        private CondSet ConditionsOf(Component controlling, GameObject? affected)
        {
            if (_condCache.TryGetValue((controlling, affected), out var cached)) return cached;
            var set = new CondSet();
            var didMami = false;
            var cursor = controlling.transform;
            while (cursor != null && cursor != _root.transform)
            {
                // Only the menu item closest to the component counts, so that sub-menus do not.
                if (!didMami && cursor.TryGetComponent<ModularAvatarMenuItem>(out var mami))
                {
                    didMami = true;
                    set.Menu = MAMenuConverter.ConditionOf(mami, _paramOfItem);
                }

                // The parents of the affected object do not take part: the rule is irrelevant when the affected object itself is disabled.
                if (affected == null || (affected.transform != cursor && !affected.transform.IsChildOf(cursor)))
                {
                    set.Objects.Add(cursor.gameObject);
                }

                cursor = cursor.parent;
            }

            _condCache[(controlling, affected)] = set;
            return set;
        }

        private void AddRule(PropKey key, Act act, ReactiveComponent component, int order, GameObject? affected = null)
        {
            if (!RulesOf.TryGetValue(key, out var rules))
            {
                rules = new List<Rule>();
                RulesOf[key] = rules;
                KeyOrder.Add(key);
            }

            var rule = new Rule { Order = order, Component = component, Key = key, Act = act, Inverted = component.Inverted, Conds = ConditionsOf(component, affected) };
            // The same component listing the same thing twice: the later entry wins.
            if (rules.Count > 0 && rules[^1].Component == component) rules[^1] = rule;
            else rules.Add(rule);
        }

        private void LocateShapeChanger(ModularAvatarShapeChanger changer, int order)
        {
            if (changer.Shapes == null) return;
            foreach (var shape in changer.Shapes)
            {
                var target = shape.Object?.Get(changer);
                if (target == null || !target.TryGetComponent<SkinnedMeshRenderer>(out var renderer)) continue;
                var mesh = renderer.sharedMesh;
                if (mesh == null) continue;
                if (mesh.GetBlendShapeIndex(shape.ShapeName) < 0) continue;

                var key = new PropKey(PropKind.BlendShape, renderer, shape.ShapeName);
                var deleteKey = new PropKey(PropKind.ShapeDelete, renderer, shape.ShapeName);
                var value = shape.ChangeType == ShapeChangeType.Delete ? 100 : shape.Value;

                if (shape.ChangeType != ShapeChangeType.Delete)
                {
                    AddRule(key, Act.SetValue(value), changer, order);
                    AddRule(deleteKey, Act.HideSection(null), changer, order);

                    // Set values go through Blendshape Syncs (deletes do not).
                    if (_blendshapeSyncMappings.TryGetValue((renderer, shape.ShapeName), out var bindings))
                    {
                        foreach (var (bindingRenderer, bindingShape) in bindings)
                        {
                            if (bindingRenderer == null || bindingRenderer.sharedMesh == null) continue;
                            if (bindingRenderer.sharedMesh.GetBlendShapeIndex(bindingShape) < 0) continue;
                            AddRule(new PropKey(PropKind.BlendShape, bindingRenderer, bindingShape), Act.SetValue(value), changer, order);
                        }
                    }
                }
                else
                {
                    AddRule(deleteKey, Act.HideSection(new VertexFilterByShape(shape.ShapeName, changer.Threshold)), changer, order);
                }
            }
        }

        private void LocateObjectToggle(ModularAvatarObjectToggle toggle, int order)
        {
            if (toggle.Objects == null) return;
            foreach (var obj in toggle.Objects)
            {
                var target = obj.Object?.Get(toggle);
                if (target == null) continue;
                AddRule(new PropKey(PropKind.ObjectActive, target), Act.SetActive(obj.Active), toggle, order);
            }
        }

        private void LocateReactiveMove(ModularAvatarReactiveMove move, int order)
        {
            var target = move.ToMove?.Get(move);
            if (target == null) return;
            if (target == _root)
            {
                Report.Warn("reactive-move-root", $"The Reactive Move on \"{move.gameObject.name}\" moves the root of the avatar, which is not possible on Basis.", move);
                return;
            }

            var whereTo = move.WhereTo?.Get(move);
            // As in Modular Avatar: an object that goes to itself stays where it is in the world.
            var fix = move.FixToWorld || target == whereTo;
            var act = Act.MoveTo(new MoveAct { WhereTo = fix || whereTo == null ? null : whereTo.transform, FixToWorld = fix, TransitionTime = move.TransitionTime });
            if (move.SetsPosition) AddRule(new PropKey(PropKind.Move, target.transform, index: (int)MoveChannel.Position), act, move, order, target);
            if (move.SetsRotation) AddRule(new PropKey(PropKind.Move, target.transform, index: (int)MoveChannel.Rotation), act, move, order, target);
            if (move.SetsScale) AddRule(new PropKey(PropKind.Move, target.transform, index: (int)MoveChannel.Scale), act, move, order, target);
        }

        private void LocateMaterialSetter(ModularAvatarMaterialSetter setter, int order)
        {
            if (setter.Objects == null) return;
            foreach (var obj in setter.Objects)
            {
                var target = obj.Object?.Get(setter);
                if (target == null || !target.TryGetComponent<Renderer>(out var renderer) || obj.MaterialIndex < 0 || renderer.sharedMaterials.Length <= obj.MaterialIndex) continue;
                AddRule(new PropKey(PropKind.MaterialSlot, renderer, "", obj.MaterialIndex), Act.SetMaterial(obj.Material), setter, order);
            }
        }

        private void LocateMaterialSwap(ModularAvatarMaterialSwap swap, int order, Renderer[] renderers)
        {
            if (swap.Swaps == null) return;
            var swapRoot = swap.Root?.Get(swap);
            foreach (var obj in swap.Swaps)
            {
                var objFrom = obj.From ? OriginalOf(obj.From) : null;
                foreach (var renderer in renderers)
                {
                    if (renderer == null) continue;
                    if (swapRoot != null && !renderer.transform.IsChildOf(swapRoot.transform)) continue;
                    var mats = renderer.sharedMaterials;
                    for (var i = 0; i < mats.Length; i++)
                    {
                        var original = mats[i] != null ? OriginalOf(mats[i]) : null;
                        if (original == objFrom)
                        {
                            AddRule(new PropKey(PropKind.MaterialSlot, renderer, "", i), Act.SetMaterial(obj.To), swap, order);
                        }
                    }
                }
            }
        }

        /// The original of an object that an earlier build step may have replaced by a copy (NDMF ObjectRegistry), as Modular Avatar compares them.
        private static Object? OriginalOf(Object o)
        {
            try
            {
                return ObjectRegistry.GetReference(o)?.Object ?? o;
            }
            catch (Exception)
            {
                return o; // outside of a build there is no registry
            }
        }

        private void LocateMeshCutter(ModularAvatarMeshCutter cutter, int order)
        {
            if (cutter.Object == null) return;
            var target = cutter.Object.Get(cutter);
            if (target == null || !target.TryGetComponent<SkinnedMeshRenderer>(out var renderer) || renderer.sharedMesh == null) return;

            var filterList = new List<IMeshSelector>();
            foreach (var component in cutter.GetComponents<Component>()) // the vertex filters, in component order (IMeshSelectorBehavior is internal to Modular Avatar)
            {
                if (VertexFilterRegistry.TryGetVertexFilter(component, ComputeContext.NullContext, out var filter) && filter != null)
                {
                    filterList.Add(filter);
                }
            }

            if (filterList.Count == 0) return;
            IMeshSelector selector = filterList.Count == 1
                ? filterList[0]
                : cutter.MultiMode == MeshCutterMultiMode.VertexUnion ? new ORFilter(filterList) : new ANDFilter(filterList);

            AddRule(new PropKey(PropKind.MeshCut, renderer, "", 0, selector), Act.HideSection(selector), cutter, order, renderer.gameObject);
        }

        // ---------- folding ----------

        /// Which toggled objects keep one state for the whole session: those whose rules all fold to constants once the objects they depend on are
        /// known. What is left can change at runtime (DynamicObjects). Objects toggled by Vixxy controls already on the avatar always can.
        private void ResolveObjectStates()
        {
            var vixxyToggled = new HashSet<GameObject>();
            foreach (var control in _root.GetComponentsInChildren<HVRVixxyControl>(true))
            {
                if (control.activations == null) continue;
                foreach (var activation in control.activations)
                {
                    if (activation?.component is Transform t && t != null) vixxyToggled.Add(t.gameObject);
                }
            }

            DynamicObjects.Clear();
            foreach (var go in vixxyToggled) DynamicObjects.Add(go);
            var objectKeys = KeyOrder.Where(k => k.Kind == PropKind.ObjectActive).ToList();
            foreach (var key in objectKeys) DynamicObjects.Add((GameObject)key.Target);

            var changed = true;
            while (changed)
            {
                changed = false;
                foreach (var key in objectKeys)
                {
                    var go = (GameObject)key.Target;
                    if (!DynamicObjects.Contains(go) || vixxyToggled.Contains(go)) continue;
                    var plan = Fold(key, RulesOf[key]);
                    if (plan.Dynamic.Count > 0) continue;
                    _resolvedActive[go] = plan.Base != null ? plan.Base.Active : go.activeSelf;
                    DynamicObjects.Remove(go);
                    changed = true;
                }
            }
        }

        private bool StateOf(GameObject go) => _resolvedActive.TryGetValue(go, out var state) ? state : go.activeSelf;

        internal Folded FoldRule(Rule rule)
        {
            var anyDynamic = false;
            var anyConstantFalse = false;
            var menu = rule.Conds.Menu;
            if (menu != null)
            {
                if (menu.Param.IsDrivenByMenu) anyDynamic = true;
                else if (!menu.InRange(menu.Param.DefaultValue)) anyConstantFalse = true;
            }

            foreach (var go in rule.Conds.Objects)
            {
                if (DynamicObjects.Contains(go)) anyDynamic = true;
                else if (!StateOf(go)) anyConstantFalse = true;
            }

            if (anyConstantFalse) return rule.Inverted ? Folded.Always : Folded.Never;
            if (!anyDynamic) return rule.Inverted ? Folded.Never : Folded.Always;
            return Folded.Dynamic;
        }

        private KeyPlan Fold(PropKey key, List<Rule> rules)
        {
            var kept = new List<(Rule rule, Folded folded)>();
            foreach (var rule in rules)
            {
                var folded = FoldRule(rule);
                if (folded != Folded.Never) kept.Add((rule, folded));
            }

            var plan = new KeyPlan { Key = key };
            var lastAlways = kept.FindLastIndex(k => k.folded == Folded.Always);
            if (lastAlways >= 0) plan.Base = kept[lastAlways].rule.Act;
            for (var i = lastAlways + 1; i < kept.Count; i++) plan.Dynamic.Add(kept[i].rule);
            return plan;
        }

        internal DynamicCond DynamicCondOf(Rule rule) => new()
        {
            DependsOnObjects = rule.Conds.Objects.Any(go => DynamicObjects.Contains(go)),
            Menu = rule.Conds.Menu is { Param: { IsDrivenByMenu: true } } menu ? menu : null,
            Inverted = rule.Inverted,
        };

        /// A loop (A toggles B, B toggles A) would settle wherever the evaluation passes stop.
        private void WarnAboutCycles()
        {
            var deps = new Dictionary<GameObject, HashSet<GameObject>>();
            foreach (var plan in Plans.Values)
            {
                if (plan.Key.Kind != PropKind.ObjectActive || plan.Dynamic.Count == 0) continue;
                var go = (GameObject)plan.Key.Target;
                var set = new HashSet<GameObject>();
                foreach (var rule in plan.Dynamic)
                foreach (var dep in rule.Conds.Objects)
                    if (DynamicObjects.Contains(dep)) set.Add(dep);
                deps[go] = set;
            }

            var state = new Dictionary<GameObject, int>(); // 1 = visiting, 2 = done
            var reported = false;
            foreach (var go in deps.Keys) Visit(go);

            void Visit(GameObject go)
            {
                if (reported) return;
                if (state.TryGetValue(go, out var s)) { if (s == 1) { reported = true; Report.Warn("cycle", $"\"{go.name}\" is toggled by a reactive component that depends on its own state (directly or through other objects): the result can settle on either state.", go); } return; }
                state[go] = 1;
                if (deps.TryGetValue(go, out var next)) foreach (var n in next) Visit(n);
                state[go] = 2;
            }
        }

        // ---------- moves ----------

        /// The state when the avatar loads, before anything changes in the menu.
        private bool IsInitiallyActive(Rule rule, int depth = 0)
        {
            var active = (rule.Conds.Menu == null || rule.Conds.Menu.InRange(rule.Conds.Menu.Param.DefaultValue)) && rule.Conds.Objects.All(IsObjectActive);
            return active ^ rule.Inverted;

            bool IsObjectActive(GameObject go)
            {
                if (!DynamicObjects.Contains(go) || depth > 20) return StateOf(go);
                if (!Plans.TryGetValue(new PropKey(PropKind.ObjectActive, go), out var plan)) return go.activeSelf;
                var last = plan.Dynamic.FindLast(r => IsInitiallyActive(r, depth + 1));
                return last?.Act.Active ?? plan.Base?.Active ?? go.activeSelf;
            }
        }

        private void BuildMoves()
        {
            foreach (var key in KeyOrder)
            {
                if (key.Kind != PropKind.Move) continue;
                var plan = Plans[key];
                var acts = plan.Dynamic.Select(r => r.Act.Move!).ToList();
                if (plan.Base != null) acts.Add(plan.Base.Move!);
                if (acts.Count == 0) continue;

                var type = MAMoveConstraints.TypeOf((MoveChannel)key.Index);
                if (((Transform)key.Target).TryGetComponent(type, out _))
                {
                    Report.Warn("reactive-move-constraint", $"\"{key.Target.name}\" already has a {type.Name}: a Reactive Move can't change its {((MoveChannel)key.Index).ToString().ToLowerInvariant()} as well.", key.Target);
                    continue;
                }

                // It becomes a scale constraint later in the build.
                if ((MoveChannel)key.Index == MoveChannel.Scale && ((Transform)key.Target).TryGetComponent<ModularAvatarWorldScaleObject>(out _))
                {
                    Report.Warn("reactive-move-world-scale", $"\"{key.Target.name}\" has a World Scale Object: a Reactive Move can't change its scale as well.", key.Target);
                    continue;
                }

                GameObject? prefab = null;
                if (acts.Any(a => a.FixToWorld))
                {
                    prefab = MAWorldFixedConverter.FixedPrefab();
                    if (prefab == null)
                    {
                        Report.Error("reactive-move-world", "Reactive Move: the prefab of Modular Avatar for the world origin was not found.", key.Target);
                        continue;
                    }

                    if (plan.Base is { Move: { FixToWorld: true } } || plan.Dynamic.Any(r => r.Act.Move!.FixToWorld && IsInitiallyActive(r)))
                    {
                        Report.Warn("reactive-move-world-start", $"\"{key.Target.name}\" is already fixed to the world when the avatar loads: it will be placed relative to the origin of the world, not to the avatar.", key.Target);
                    }
                }

                var move = new MAMoveConstraints((Transform)key.Target, (MoveChannel)key.Index, acts, () => MAWorldFixedConverter.WorldRoot(_root.transform, prefab!));
                if (plan.Base != null) move.SetBase(plan.Base.Move!);
                Moves[key] = move;
            }
        }

        // ---------- meshes ----------

        private void BuildMeshes()
        {
            var staticSelectors = new Dictionary<SkinnedMeshRenderer, List<IMeshSelector>>();
            var rendererOrder = new List<SkinnedMeshRenderer>();
            var regionKeys = new Dictionary<PropKey, List<RegionDef>>();

            foreach (var key in KeyOrder)
            {
                if (key.Kind != PropKind.ShapeDelete && key.Kind != PropKind.MeshCut) continue;
                var plan = Plans[key];
                var renderer = (SkinnedMeshRenderer)key.Target;
                if (!rendererOrder.Contains(renderer)) rendererOrder.Add(renderer);

                if (plan.Dynamic.Count == 0)
                {
                    if (plan.Base?.Hide != null)
                    {
                        if (!staticSelectors.TryGetValue(renderer, out var list)) staticSelectors[renderer] = list = new List<IMeshSelector>();
                        list.Add(plan.Base.Hide);
                    }
                    continue;
                }

                // One region per distinct set of triangles this property can hide.
                var selectors = new List<IMeshSelector>();
                foreach (var act in new[] { plan.Base }.Concat(plan.Dynamic.Select(r => r.Act)))
                {
                    if (act?.Hide != null && !selectors.Any(s => s.Equals(act.Hide))) selectors.Add(act.Hide);
                }
                if (selectors.Count == 0) continue; // only "retain" rules: nothing is ever hidden

                if (!RegionsOf.TryGetValue(renderer, out var regions)) RegionsOf[renderer] = regions = new List<RegionDef>();
                var defs = new List<RegionDef>();
                foreach (var selector in selectors)
                {
                    var def = new RegionDef
                    {
                        Name = UniqueRegionName(regions, RegionNameOf(key, plan, selector, selectors.Count)),
                        Selector = selector,
                        BaseVisible = !(plan.Base?.Hide != null && plan.Base.Hide.Equals(selector)),
                    };
                    regions.Add(def);
                    defs.Add(def);
                }
                regionKeys[key] = defs;
            }
            _regionsOfKey = regionKeys;

            foreach (var renderer in rendererOrder)
            {
                if (staticSelectors.TryGetValue(renderer, out var selectors) && renderer.sharedMesh != null)
                {
                    var original = renderer.sharedMesh;
                    var cut = RemoveVerticesFromMesh.RemoveVertices(renderer, original, selectors);
                    cut.name = original.name;
                    renderer.sharedMesh = cut;
                    _saveAsset?.Invoke(cut);
                }

                if (RegionsOf.TryGetValue(renderer, out var regions)) BakeRegions(renderer, regions);
            }
        }

        private Dictionary<PropKey, List<RegionDef>> _regionsOfKey = new();

        private static string RegionNameOf(PropKey key, KeyPlan plan, IMeshSelector selector, int selectorCount)
        {
            if (key.Kind == PropKind.ShapeDelete)
            {
                var name = $"Delete {key.Name}";
                if (selectorCount > 1 && selector is VertexFilterByShape byShape) name += $" ({byShape.Threshold})";
                return name;
            }

            var cutter = plan.Dynamic.Select(r => r.Component).FirstOrDefault();
            return $"Cut {(cutter != null ? cutter.gameObject.name : "mesh")}";
        }

        private static string UniqueRegionName(List<RegionDef> existing, string name)
        {
            var candidate = name;
            for (var i = 2; existing.Any(r => r.Name == candidate); i++) candidate = $"{name} {i}";
            return candidate;
        }

        private void BakeRegions(SkinnedMeshRenderer renderer, List<RegionDef> regions)
        {
            var mesh = renderer.sharedMesh;
            if (mesh == null) return;

            if (renderer.TryGetComponent<BasisMeshRegionSelector>(out _))
            {
                Report.Error("regions-exist", $"\"{renderer.name}\" already has a Basis Mesh Region Selector component; the mesh regions of its Modular Avatar components were not created.", renderer);
                regions.Clear();
                return;
            }

            // The region set of each triangle, as BasisMeshRegionData.MaskWords 32-bit words.
            var words = BasisMeshRegionData.WordsFor(regions.Count);
            var masks = new SortedDictionary<int, uint[]>();
            var lodCount = Mathf.Max(1, mesh.lodCount);
            for (var lod = 0; lod < lodCount; lod++)
            {
                using var job = new MeshSelectorJob(renderer, mesh, lod);
                for (var sm = 0; sm < mesh.subMeshCount; sm++)
                {
                    if (mesh.GetSubMesh(sm).topology != MeshTopology.Triangles)
                    {
                        if (lod == 0) Report.Error("not-triangles", $"Submesh {sm} of \"{renderer.name}\" is not made of triangles; mesh regions only support triangles.", renderer);
                        continue;
                    }

                    var (start, count) = mesh.GetSubmeshIndexRange(sm, lod);
                    var primitiveCount = count / 3;
                    for (var r = 0; r < regions.Count; r++)
                    {
                        var selected = new NativeArray<bool>(primitiveCount, Allocator.TempJob);
                        try
                        {
                            regions[r].Selector.MarkFilteredPrimitives(job, sm, new NativeSlice<bool>(selected)).Complete();
                            for (var p = 0; p < primitiveCount; p++)
                            {
                                if (!selected[p]) continue;
                                var number = start / 3 + p;
                                if (!masks.TryGetValue(number, out var mask)) masks[number] = mask = new uint[words];
                                mask[r >> 5] |= 1u << (r & 31);
                            }
                        }
                        finally
                        {
                            selected.Dispose();
                        }
                    }
                }
            }

            var triangles = new List<BasisMeshRegionData.Triangle>(masks.Count);
            var extraMasks = new List<uint>(masks.Count * (words - 1));
            foreach (var mask in masks.Values)
            {
                for (var w = 1; w < words; w++) extraMasks.Add(mask[w]);
            }
            using (var dataArray = Mesh.AcquireReadOnlyMeshData(mesh))
            {
                var data = dataArray[0];
                if (data.indexFormat == IndexFormat.UInt16)
                {
                    var indices = data.GetIndexData<ushort>();
                    foreach (var (number, mask) in masks)
                        triangles.Add(new BasisMeshRegionData.Triangle { number = (uint)number, index0 = indices[number * 3], index1 = indices[number * 3 + 1], index2 = indices[number * 3 + 2], mask = mask[0] });
                }
                else
                {
                    var indices = data.GetIndexData<uint>();
                    foreach (var (number, mask) in masks)
                        triangles.Add(new BasisMeshRegionData.Triangle { number = (uint)number, index0 = indices[number * 3], index1 = indices[number * 3 + 1], index2 = indices[number * 3 + 2], mask = mask[0] });
                }
            }

            var regionData = ScriptableObject.CreateInstance<BasisMeshRegionData>();
            regionData.name = $"{renderer.name} mesh regions";
            regionData.regionNames = regions.Select(r => r.Name).ToArray();
            regionData.triangles = triangles.ToArray();
            regionData.extraMasks = extraMasks.ToArray();
            if (!regionData.Validate((int)IndexCountOf(mesh), mesh.vertexCount, out var problem))
            {
                Report.Error("regions-invalid", $"The mesh regions of \"{renderer.name}\" are invalid ({problem}).", renderer);
                Object.DestroyImmediate(regionData);
                regions.Clear();
                return;
            }

            for (var r = 0; r < regions.Count; r++)
            {
                var region = r;
                if (!Enumerable.Range(0, triangles.Count).Any(t => regionData.InRegion(t, region)))
                {
                    Report.Warn("empty-region", $"The mesh region \"{regions[r].Name}\" of \"{renderer.name}\" selects no triangle.", renderer);
                }
            }

            _saveAsset?.Invoke(regionData);
            var component = renderer.gameObject.AddComponent<BasisMeshRegionSelector>();
            component.data = regionData;
            component.regionVisible = regions.Select(r => r.BaseVisible).ToArray();
            RegionChecks.Add(new MARegionCheck(renderer, component, regionData));
        }

        private static long IndexCountOf(Mesh mesh)
        {
            using var dataArray = Mesh.AcquireReadOnlyMeshData(mesh);
            var data = dataArray[0];
            return data.indexFormat == IndexFormat.UInt16 ? data.GetIndexData<ushort>().Length : data.GetIndexData<uint>().Length;
        }

        // ---------- Vixxy controls ----------

        private void EmitControls()
        {
            // The dynamic rules, per component.
            var rulesOfComponent = new Dictionary<ReactiveComponent, List<Rule>>();
            foreach (var key in KeyOrder)
            {
                var plan = Plans[key];
                foreach (var rule in plan.Dynamic)
                {
                    if ((key.Kind == PropKind.ShapeDelete || key.Kind == PropKind.MeshCut) && !_regionsOfKey.ContainsKey(key)) continue;
                    if (!rulesOfComponent.TryGetValue(rule.Component, out var list)) rulesOfComponent[rule.Component] = list = new List<Rule>();
                    list.Add(rule);
                }
            }

            // Modular Avatar: the last component in hierarchy order wins. Vixxy: the earliest control (depth-first, Hierarchy window order) wins. So the controls are
            // the first children of the container (itself the first child of the avatar root), in reverse hierarchy order.
            var ordered = rulesOfComponent.Keys.OrderByDescending(c => rulesOfComponent[c][0].Order).ToList();
            for (var index = 0; index < ordered.Count; index++)
            {
                var component = ordered[index];
                var rules = rulesOfComponent[component];
                var cond = DynamicCondOf(rules[0]);

                var go = new GameObject($"MA {component.gameObject.name} ({ShortTypeName(component)})");
                go.transform.SetParent(Container(), false);
                go.transform.SetSiblingIndex(index);

                var control = go.AddComponent<HVRVixxyControl>();
                control.networked = false;
                control.transition = HVRVixxyTransitionMode.None;

                List<float> values;
                bool[] active;
                if (cond.Menu != null)
                {
                    // Listens to the address of the menu.
                    values = cond.Menu.Param.ChoiceValues();
                    control.address = new HVRAddressSelector { path = cond.Menu.Param.Name };
                    control.defaultValue = cond.Menu.Param.DefaultValue;
                    if (cond.DependsOnObjects)
                    {
                        // While the component is inactive in the hierarchy, the control acts as if the menu item was not selected, whatever the menu says.
                        var notSelected = values.First(v => !cond.Menu.InRange(v));
                        AddCondition(go, component.transform, HVRComponentConditionCheck.AreAllDisabled, notSelected, HVRComponentConditionEffect.DoNotOverride, 0f);
                    }
                    active = values.Select(v => cond.Menu.InRange(v) ^ cond.Inverted).ToArray();
                }
                else
                {
                    // Only depends on objects that can change: the component condition gives the value (1 = the component is active in the hierarchy).
                    values = new List<float> { 0f, 1f };
                    active = new[] { cond.Inverted, !cond.Inverted };
                    control.defaultValue = 0f;
                    AddCondition(go, component.transform, HVRComponentConditionCheck.AreAllEnabled, 1f, HVRComponentConditionEffect.OverrideValue, 0f);
                }

                control.choices = values.Select((v, i) => new HVRVixxyChoiceControl { title = active[i] ? "Active" : "Inactive", value = v }).ToArray();
                var opacities = active.Select(a => a ? 1f : 0f).ToArray();

                var activations = new List<HVRVixxyActivation>();
                var subjectsByTarget = new Dictionary<GameObject, HVRVixxySubject>();
                var subjectOrder = new List<HVRVixxySubject>();
                foreach (var rule in rules) AddItems(rule, values.Count, opacities, activations, subjectsByTarget, subjectOrder);
                control.activations = activations.ToArray();
                control.subjects = subjectOrder.ToArray();

                GeneratedControls.Add(control);
                EmitGradualMoves(go, control, rules, active);
                ControlOf[component] = control;
            }
        }

        /// The subject is a Transform: only whether its GameObject is active in the hierarchy counts.
        private static void AddCondition(GameObject go, Transform subject, HVRComponentConditionCheck check, float output,
            HVRComponentConditionEffect otherwise, float otherwiseOutput)
        {
            var condition = go.AddComponent<HVRComponentCondition>();
            condition.priorities = new[]
            {
                new HVRComponentConditionPriority
                {
                    subjects = new Component[] { subject },
                    condition = check,
                    effect = HVRComponentConditionEffect.OverrideValue,
                    output = output,
                }
            };
            condition.fallbackEffect = otherwise;
            condition.fallbackOutput = otherwiseOutput;
        }

        private static string ShortTypeName(Component component) => component switch
        {
            ModularAvatarObjectToggle => "Object Toggle",
            ModularAvatarShapeChanger => "Shape Changer",
            ModularAvatarMaterialSetter => "Material Setter",
            ModularAvatarMaterialSwap => "Material Swap",
            ModularAvatarMeshCutter => "Mesh Cutter",
            ModularAvatarReactiveMove => "Reactive Move",
            _ => component.GetType().Name,
        };

        private void AddItems(Rule rule, int choiceCount, float[] opacities, List<HVRVixxyActivation> activations,
            Dictionary<GameObject, HVRVixxySubject> subjectsByTarget, List<HVRVixxySubject> subjectOrder)
        {
            var key = rule.Key;
            var act = rule.Act;
            switch (key.Kind)
            {
                case PropKind.ObjectActive:
                    activations.Add(new HVRVixxyActivation
                    {
                        component = ((GameObject)key.Target).transform,
                        threshold = ActivationThreshold.Strict,
                        choices = Enumerable.Repeat(act.Active, choiceCount).ToArray(),
                        opacities = (float[])opacities.Clone(),
                    });
                    break;
                case PropKind.BlendShape:
                    SubjectOf(((Component)key.Target).gameObject).properties.Add(new HVRVixxyPropertyFloat
                    {
                        fullClassName = typeof(SkinnedMeshRenderer).FullName,
                        variant = HVRVixxyPropertyVariant.BlendShape,
                        propertyName = key.Name,
                        choices = Enumerable.Repeat(act.Value, choiceCount).ToArray(),
                        opacities = (float[])opacities.Clone(),
                    });
                    break;
                case PropKind.MaterialSlot:
                    SubjectOf(((Component)key.Target).gameObject).properties.Add(new HVRVixxyPropertyMaterial
                    {
                        fullClassName = key.Target.GetType().FullName,
                        variant = HVRVixxyPropertyVariant.Standard,
                        propertyName = $"{HVRVixxyControl.MaterialSwapPrefix}{key.Index}]",
                        choices = Enumerable.Repeat(act.Material, choiceCount).ToArray(),
                        opacities = (float[])opacities.Clone(),
                    });
                    break;
                case PropKind.Move:
                    if (Moves.TryGetValue(key, out var move)) move.AddInstant(act.Move!, SubjectOf(((Transform)key.Target).gameObject), SubjectOf, activations, opacities);
                    break;
                case PropKind.ShapeDelete:
                case PropKind.MeshCut:
                    if (!_regionsOfKey.TryGetValue(key, out var regions)) break;
                    foreach (var region in regions)
                    {
                        if (!RegionsOf[(SkinnedMeshRenderer)key.Target].Contains(region)) continue; // left out (see BakeRegions)
                        var visible = act.Hide == null || !act.Hide.Equals(region.Selector);
                        SubjectOf(((Component)key.Target).gameObject).properties.Add(new HVRVixxyPropertyBool
                        {
                            fullClassName = typeof(BasisMeshRegionSelector).FullName,
                            variant = HVRVixxyPropertyVariant.MeshRegion,
                            propertyName = region.Name,
                            choices = Enumerable.Repeat(visible, choiceCount).ToArray(),
                            opacities = (float[])opacities.Clone(),
                        });
                    }
                    break;
            }

            HVRVixxySubject SubjectOf(GameObject target) => SubjectFor(target, subjectsByTarget, subjectOrder);
        }

        private static HVRVixxySubject SubjectFor(GameObject target, Dictionary<GameObject, HVRVixxySubject> subjectsByTarget, List<HVRVixxySubject> subjectOrder)
        {
            if (subjectsByTarget.TryGetValue(target, out var subject)) return subject;
            subject = new HVRVixxySubject
            {
                selection = HVRVixxySelection.Normal,
                targets = new[] { target },
                childrenOf = Array.Empty<GameObject>(),
                exceptions = Array.Empty<GameObject>(),
                properties = new List<HVRVixxyPropertyBase>(),
            };
            subjectsByTarget[target] = subject;
            subjectOrder.Add(subject);
            return subject;
        }

        /// The weights that change gradually are on a second control with a transition. It goes from 0 to 1 whatever the values of the menu are: the first
        /// control toggles an empty object, and the second one follows the state of that object.
        private void EmitGradualMoves(GameObject go, HVRVixxyControl control, List<Rule> rules, bool[] active)
        {
            var gradual = rules.Where(r => r.Act.Move is { IsGradual: true } && Moves.ContainsKey(r.Key)).ToList();
            if (gradual.Count == 0) return;

            var startsActive = IsInitiallyActive(gradual[0]);
            var state = new GameObject("State");
            state.transform.SetParent(go.transform, false);
            state.SetActive(startsActive);
            control.activations = control.activations.Append(new HVRVixxyActivation
            {
                component = state.transform,
                threshold = ActivationThreshold.Strict,
                choices = (bool[])active.Clone(),
                opacities = active.Select(_ => 1f).ToArray(),
            }).ToArray();

            var transition = new GameObject("Transition");
            transition.transform.SetParent(go.transform, false);
            var second = transition.AddComponent<HVRVixxyControl>();
            second.networked = false;
            second.transition = HVRVixxyTransitionMode.Advanced;
            second.filters = MAMoveConstraints.Transition(gradual[0].Act.Move!.TransitionTime);

            // A transition starts from 0 when the avatar loads: 0 is the state at that time, so that nothing moves then.
            var opacities = startsActive ? new[] { 1f, 0f } : new[] { 0f, 1f };
            second.defaultValue = 0f;
            second.choices = new[]
            {
                new HVRVixxyChoiceControl { title = startsActive ? "Active" : "Inactive", value = 0f },
                new HVRVixxyChoiceControl { title = startsActive ? "Inactive" : "Active", value = 1f },
            };
            AddCondition(transition, state.transform, HVRComponentConditionCheck.AreAllEnabled, startsActive ? 0f : 1f, HVRComponentConditionEffect.OverrideValue, startsActive ? 1f : 0f);

            var subjectsByTarget = new Dictionary<GameObject, HVRVixxySubject>();
            var subjectOrder = new List<HVRVixxySubject>();
            foreach (var rule in gradual)
            {
                Moves[rule.Key].AddSources(rule.Act.Move!, target => SubjectFor(target, subjectsByTarget, subjectOrder), opacities);
            }
            second.activations = Array.Empty<HVRVixxyActivation>();
            second.subjects = subjectOrder.ToArray();
            GeneratedControls.Add(second);
        }

        // ---------- build-time state ----------

        private void ApplyStatic()
        {
            foreach (var key in KeyOrder)
            {
                var act = Plans[key].Base;
                if (act == null) continue;
                switch (key.Kind)
                {
                    case PropKind.ObjectActive:
                        ((GameObject)key.Target).SetActive(act.Active);
                        break;
                    case PropKind.BlendShape:
                    {
                        var renderer = (SkinnedMeshRenderer)key.Target;
                        var index = renderer.sharedMesh != null ? renderer.sharedMesh.GetBlendShapeIndex(key.Name) : -1;
                        if (index >= 0) renderer.SetBlendShapeWeight(index, act.Value);
                        break;
                    }
                    case PropKind.MaterialSlot:
                    {
                        var renderer = (Renderer)key.Target;
                        var materials = renderer.sharedMaterials;
                        if (key.Index < materials.Length)
                        {
                            materials[key.Index] = act.Material;
                            renderer.sharedMaterials = materials;
                        }
                        break;
                    }
                    // ShapeDelete / MeshCut: removed from the mesh, or the starting visibility of a region (BuildMeshes).
                }
            }
        }
    }
}
