using System;
using System.Collections;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Reflection;
using Basis.Scripts.BasisSdk.MeshRegions;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using nadena.dev.modular_avatar.core.vertex_filters;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// Random avatars: after each change of the menu, the objects, blend shapes, materials and visible triangles must be what Modular Avatar gives.
    ///
    /// The rules (which component changes what, in which order, depending on which objects) and the triangles to hide come from Modular Avatar's own
    /// ReactiveObjectAnalyzer and mesh code, called by reflection before the conversion. Only their evaluation is written here. The menu conditions
    /// are added here too, as Modular Avatar only compiles them with the VRChat SDK.
    public partial class MAReactiveRuntimeTests
    {
        private const BindingFlags AnyMember = BindingFlags.Static | BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
        private const int SeedsPerCase = 25;
        private const int StepsPerSeed = 12;

        private static Type TypeOf(string assembly, string name) =>
            AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == assembly).GetType(name, true);

        private static object Get(object target, string member)
        {
            for (var type = target.GetType(); type != null; type = type.BaseType)
            {
                var field = type.GetField(member, AnyMember | BindingFlags.DeclaredOnly);
                if (field != null) return field.GetValue(target);
                var property = type.GetProperty(member, AnyMember | BindingFlags.DeclaredOnly);
                if (property != null) return property.GetValue(target);
            }
            throw new MissingMemberException(target.GetType().Name, member);
        }

        private sealed class ExpectedRule
        {
            public bool Inverted;
            public List<GameObject> Objects;
            public ModularAvatarMenuItem Menu;
            public object Value; // bool, float, Material, the triangles to hide (null: none), or a move
        }

        private sealed class ExpectedProperty
        {
            public string Kind;
            public Object Target;
            public string Shape;
            public int Slot;
            public object Authored;
            public readonly List<ExpectedRule> Rules = new();
        }

        private sealed class Coverage
        {
            public int Rules, MenuAndObject, Inverted, Chained, Triangles, Materials, Shapes, Toggles, Renamed, Changes, Moves, Fixed;
            public override string ToString() => $"rules {Rules}, menu and object {MenuAndObject}, inverted {Inverted}, chained {Chained}, " +
                                                 $"triangle sets {Triangles}, materials {Materials}, blend shapes {Shapes}, toggles {Toggles}, renamed parameters {Renamed}, moves {Moves}, fixed to the world {Fixed}, state changes {Changes}";
        }

        [Test]
        public void RandomAvatars_MatchModularAvatar([NUnit.Framework.Range(0, 15)] int group)
        {
            var coverage = new Coverage();
            var failures = new List<string>();
            for (var seed = group * SeedsPerCase; seed < (group + 1) * SeedsPerCase; seed++)
            {
                if (seed > group * SeedsPerCase)
                {
                    TearDown();
                    SetUp();
                }
                var problem = CheckRandomAvatar(seed, coverage);
                if (problem != null) failures.Add(problem);
            }

            Debug.Log($"Parity group {group}: {failures.Count} failures, {coverage}");
            Assert.IsEmpty(failures, string.Join("\n\n----------\n", failures.OrderBy(f => f.Length).Take(3)));
            Assert.Greater(coverage.MenuAndObject, 0, coverage.ToString());
            Assert.Greater(coverage.Inverted, 0, coverage.ToString());
            Assert.Greater(coverage.Chained, 0, coverage.ToString());
            Assert.Greater(coverage.Triangles, 0, coverage.ToString());
            Assert.Greater(coverage.Materials, 0, coverage.ToString());
            Assert.Greater(coverage.Moves, 0, coverage.ToString());
            Assert.Greater(coverage.Changes, 50, coverage.ToString());
        }

        /// Returns the first difference, or null.
        private string CheckRandomAvatar(int seed, Coverage coverage)
        {
            var random = new Random(seed);
            var (objects, renderers, description) = BuildRandomAvatar(random, seed);
            description += AddRandomMoves(new Random(seed + 100000), seed, objects);
            var properties = AnalyzeWithModularAvatar(coverage);
            var authored = objects.ToDictionary(o => o, o => o.activeSelf);
            var originalTriangles = renderers.ToDictionary(r => r, r => PositionTriangles(r.sharedMesh, _ => true));

            var authoredPlaces = properties.Where(p => p.Kind == "move").Select(p => (Transform)p.Target).Distinct().ToDictionary(t => t, t => new Place(t));
            if (random.Next(2) == 0) _avatar.SetActive(true);
            var type = TypeOf("HVR.Basis.NDMF.ModularAvatar", "HVR.Basis.NDMF.ModularAvatar.MAReactiveConverter");
            var converter = System.Activator.CreateInstance(type, AnyMember, null, new object[] { _avatar, null }, null);
            type.GetMethod("Convert").Invoke(converter, null);
            var networking = _avatar.transform.Find("HVR.Networking");
            if (networking != null) Object.DestroyImmediate(networking.gameObject);
            // Outside of an avatar, a control initializes (and gives its default value to the address) when its object first becomes active. On an avatar,
            // it happens once, when it loads. So the controls of the menu items that start inactive are left out: they only drive the menu, not the avatar.
            // The generated controls are on objects that are always active.
            _avatar.SetActive(false);
            foreach (var item in _avatar.GetComponentsInChildren<HVRVixxyMenuItem>(true)) Object.DestroyImmediate(item);
            foreach (var control in _avatar.GetComponentsInChildren<HVRVixxyControl>(true))
            {
                var startsActive = true;
                for (var cursor = control.transform; cursor != _avatar.transform; cursor = cursor.parent) startsActive &= cursor.gameObject.activeSelf;
                if (!startsActive) Object.DestroyImmediate(control);
            }
            var controls = _avatar.GetComponentsInChildren<HVRVixxyControl>(true);
            foreach (var control in controls) control.networked = false;
            _avatar.SetActive(true);

            var values = new Dictionary<string, float>();
            var choices = new Dictionary<string, List<float>>();
            foreach (DictionaryEntry entry in (IDictionary)Get(converter, "Parameters"))
            {
                var name = (string)entry.Key;
                values[name] = (float)Get(entry.Value, "DefaultValue");
                if (name.Contains("$")) coverage.Renamed++;
                if ((bool)Get(entry.Value, "IsDrivenByMenu")) choices[name] = (List<float>)entry.Value.GetType().GetMethod("ChoiceValues").Invoke(entry.Value, null);
            }
            var menu = new Dictionary<ModularAvatarMenuItem, (string name, float value)>();
            foreach (DictionaryEntry entry in (IDictionary)Get(converter, "_paramOfItem"))
            {
                var item = (ModularAvatarMenuItem)entry.Key;
                menu[item] = ((string)Get(entry.Value, "Name"), (float)((IDictionary)Get(entry.Value, "Values"))[item]);
            }

            var moves = new MoveExpectations(_avatar, properties, authoredPlaces);
            Frame();
            Settle(moves);
            var history = $"seed {seed}\n{description}\nstart";
            var problem = "";
            var previous = Check();
            if (previous == null) return Failure();
            for (var step = 0; step < StepsPerSeed && choices.Count > 0; step++)
            {
                for (var n = random.Next(4) == 0 ? 2 : 1; n > 0; n--) // sometimes two parameters in the same frame
                {
                    var name = choices.Keys.ElementAt(random.Next(choices.Count));
                    var value = choices[name][random.Next(choices[name].Count)];
                    values[name] = value;
                    history += $"\n{name} = {value}";
                    AcquisitionSubmit(name, value);
                }
                moves.BeforeStep(random);
                Frame();
                Settle(moves);
                var current = Check();
                if (current == null) return Failure();
                if (current != previous) coverage.Changes++;
                previous = current;
            }

            return null;

            string Failure()
            {
                var states = string.Join("\n", controls.Where(c => c != null).Select(c => $"{c.name}: {c.Address} acts with {c._actuatedValue}, choices {string.Join(",", c.choices.Select(x => x.value))}" +
                    $", {string.Join(" ", c.activations.Select(a => $"{a.component.name} {string.Join("/", a.choices)} at {string.Join("/", a.opacities)}"))}"));
                return $"{problem}\n{history}\n{states}";
            }

            bool Same<T>(T expected, T actual, string what)
            {
                if (Equals(expected, actual)) return true;
                problem = $"{what}: expected {expected}, was {actual}";
                return false;
            }

            string Check()
            {
                bool IsActive(ExpectedRule rule, Dictionary<GameObject, bool> active)
                {
                    var on = rule.Objects.All(o => active[o]);
                    if (on && rule.Menu != null && menu.TryGetValue(rule.Menu, out var condition)) on = Mathf.Abs(values[condition.name] - condition.value) < 0.005f;
                    return on ^ rule.Inverted;
                }

                // The state of the objects depends on the state of other objects, without loops.
                var states = new Dictionary<GameObject, bool>(authored);
                for (var pass = 0; pass < 20; pass++)
                {
                    var next = new Dictionary<GameObject, bool>(authored);
                    foreach (var property in properties.Where(p => p.Kind == "active"))
                    {
                        var last = property.Rules.LastOrDefault(r => IsActive(r, states));
                        if (last != null) next[(GameObject)property.Target] = (bool)last.Value;
                    }
                    if (next.All(kvp => states[kvp.Key] == kvp.Value)) break;
                    states = next;
                    if (!Same(true, pass < 19, "no loop in the test avatar")) return null;
                }

                var result = "";
                foreach (var o in objects)
                {
                    if (!Same(states[o], o.activeSelf, $"active state of {o.name}")) return null;
                    result += states[o] ? "1" : "0";
                }

                var hidden = renderers.ToDictionary(r => r, _ => new HashSet<string>());
                foreach (var property in properties)
                {
                    var last = property.Rules.LastOrDefault(r => IsActive(r, states));
                    switch (property.Kind)
                    {
                        case "shape":
                            var renderer = (SkinnedMeshRenderer)property.Target;
                            var weight = (float)(last != null ? last.Value : property.Authored);
                            var actualWeight = Mathf.Round(renderer.GetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(property.Shape)) * 1000f) / 1000f;
                            if (!Same(weight, actualWeight, $"blend shape {property.Shape} of {renderer.name}")) return null;
                            result += " " + weight;
                            break;
                        case "material":
                            var material = (Material)(last != null ? last.Value : property.Authored);
                            var actual = ((Renderer)property.Target).sharedMaterials[property.Slot];
                            if (!Same(material.name, actual.name.Replace(" (Instance)", ""), $"material {property.Slot} of {property.Target.name}")) return null;
                            result += " " + material.name;
                            break;
                        case "move":
                            var difference = moves.Check(property, last?.Value);
                            if (!Same("", difference, $"{property.Shape} of {property.Target.name}")) return null;
                            result += last?.Value;
                            break;
                        case "triangles":
                            if (last?.Value != null) hidden[(SkinnedMeshRenderer)property.Target].UnionWith((HashSet<string>)last.Value);
                            break;
                    }
                }

                foreach (var renderer in renderers)
                {
                    var selector = renderer.GetComponent<BasisMeshRegionSelector>();
                    var hiddenNumbers = new HashSet<int>();
                    if (selector != null)
                    {
                        for (var t = 0; t < selector.data.triangles.Length; t++)
                        for (var r = 0; r < selector.regionVisible.Length; r++)
                            if (!selector.regionVisible[r] && selector.data.InRegion(t, r)) hiddenNumbers.Add((int)selector.data.triangles[t].number);
                    }
                    var expected = originalTriangles[renderer].Except(hidden[renderer]).OrderBy(t => t).ToList();
                    var visible = PositionTriangles(renderer.sharedMesh, n => !hiddenNumbers.Contains(n)).OrderBy(t => t).ToList();
                    // Modular Avatar leaves out the parents of the mesh from the conditions of a Mesh Cutter: they only matter while the mesh shows.
                    if (renderer.gameObject.activeInHierarchy && !Same(string.Join("\n", expected), string.Join("\n", visible), $"visible triangles of {renderer.name} ({expected.Count} expected, {visible.Count} visible)")) return null;
                    result += " " + expected.Count;
                }
                return result;
            }
        }

        private static void AcquisitionSubmit(string name, float value) =>
            HVR.Basis.Comms.AcquisitionService.SceneInstance.Submit(HVR.Basis.Comms.HVRAddress.AddressToId(name), value);

        /// Triangles by the position of their corners, as cutting a mesh renumbers its vertices.
        private static HashSet<string> PositionTriangles(Mesh mesh, Func<int, bool> filter)
        {
            var vertices = mesh.vertices;
            var triangles = mesh.triangles;
            var result = new HashSet<string>();
            for (var i = 0; i < triangles.Length; i += 3)
            {
                if (!filter(i / 3) || triangles[i] == triangles[i + 1]) continue; // cutting a whole mesh leaves an empty triangle
                result.Add(string.Join("|", new[] { vertices[triangles[i]], vertices[triangles[i + 1]], vertices[triangles[i + 2]] }
                    .Select(v => $"{v.x:F3},{v.y:F3}").OrderBy(v => v, StringComparer.Ordinal)));
            }
            return result;
        }

        private List<ExpectedProperty> AnalyzeWithModularAvatar(Coverage coverage)
        {
            var analyzerType = TypeOf("nadena.dev.modular-avatar.core.editor", "nadena.dev.modular_avatar.core.editor.ReactiveObjectAnalyzer");
            var constructor = analyzerType.GetConstructors(AnyMember).First(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType.Name == "ComputeContext");
            var analysis = analyzerType.GetMethod("Analyze", AnyMember).Invoke(constructor.Invoke(new object[] { null }), new object[] { _avatar });
            var filterPrimitives = TypeOf("HVR.Basis.NDMF.ModularAvatar.Tests", "HVR.Basis.NDMF.ModularAvatar.Tests.MAInternals").GetMethod("FilterPrimitivesOnly", AnyMember);

            var properties = new List<ExpectedProperty>();
            foreach (DictionaryEntry entry in (IDictionary)Get(analysis, "Shapes"))
            {
                var property = new ExpectedProperty();
                foreach (var rule in (IEnumerable)Get(entry.Value, "actionGroups"))
                {
                    var action = Get(rule, "Action");
                    var expected = new ExpectedRule
                    {
                        Inverted = (bool)Get(rule, "Inverted"),
                        Objects = ((IEnumerable)Get(rule, "ControllingConditions")).Cast<object>().Select(c => (GameObject)Get(c, "ReferenceObject")).Where(o => o != null).ToList(),
                        Menu = ClosestMenuItem((Component)Get(rule, "ControllingObject")),
                    };
                    switch (action.GetType().Name)
                    {
                        case "DriveActiveState":
                            property.Kind = "active";
                            property.Target = (GameObject)Get(action, "Target");
                            expected.Value = Get(action, "Active");
                            coverage.Toggles++;
                            break;
                        case "SetShapeKey":
                            property.Kind = "shape";
                            var smr = (SkinnedMeshRenderer)Get(action, "Renderer");
                            property.Target = smr;
                            property.Shape = (string)Get(action, "ShapeName");
                            property.Authored = smr.GetBlendShapeWeight(smr.sharedMesh.GetBlendShapeIndex(property.Shape));
                            expected.Value = Get(action, "Value");
                            coverage.Shapes++;
                            break;
                        case "SetMaterial":
                            property.Kind = "material";
                            property.Target = (Renderer)Get(action, "Renderer");
                            property.Slot = (int)Get(action, "MaterialIndex");
                            property.Authored = ((Renderer)property.Target).sharedMaterials[property.Slot];
                            expected.Value = Get(action, "Material");
                            coverage.Materials++;
                            break;
                        case "HideMeshSection":
                            property.Kind = "triangles";
                            var renderer = (SkinnedMeshRenderer)Get(Get(action, "Target"), "Renderer");
                            property.Target = renderer;
                            var selector = Get(action, "Selector");
                            if (selector != null)
                            {
                                var kept = (Mesh)filterPrimitives.Invoke(null, new object[] { renderer, renderer.sharedMesh, selector });
                                var removed = PositionTriangles(renderer.sharedMesh, _ => true);
                                removed.ExceptWith(PositionTriangles(kept, _ => true));
                                if (kept != renderer.sharedMesh) Object.DestroyImmediate(kept);
                                expected.Value = removed;
                                coverage.Triangles++;
                            }
                            break;
                        case "ReactiveMoveAction":
                            property.Kind = "move";
                            property.Target = (Transform)Get(action, "ToMove");
                            property.Shape = Get(action, "Channel").ToString();
                            expected.Value = new ExpectedMove { WhereTo = (Transform)Get(action, "WhereTo"), Fix = (bool)Get(action, "FixToWorld") };
                            coverage.Moves++;
                            if (((ExpectedMove)expected.Value).Fix) coverage.Fixed++;
                            break;
                        default:
                            throw new InvalidOperationException(action.GetType().Name);
                    }
                    property.Rules.Add(expected);
                    coverage.Rules++;
                    if (expected.Inverted) coverage.Inverted++;
                }
                properties.Add(property);
            }

            var toggled = new HashSet<Object>(properties.Where(p => p.Kind == "active").Select(p => p.Target));
            foreach (var rule in properties.SelectMany(p => p.Rules))
            {
                if (!rule.Objects.Any(toggled.Contains)) continue;
                coverage.Chained++;
                if (rule.Menu != null) coverage.MenuAndObject++;
            }
            return properties;
        }

        /// Modular Avatar: the menu item closest to the component, on its object or above, whatever the active states.
        private ModularAvatarMenuItem ClosestMenuItem(Component component)
        {
            for (var cursor = component.transform; cursor != null && cursor != _avatar.transform; cursor = cursor.parent)
            {
                if (cursor.TryGetComponent<ModularAvatarMenuItem>(out var item)) return item;
            }
            return null;
        }

        private (List<GameObject> objects, List<SkinnedMeshRenderer> renderers, string description) BuildRandomAvatar(Random random, int seed)
        {
            var description = "";
            bool Chance(int percent) => random.Next(100) < percent;
            T Pick<T>(IReadOnlyList<T> list) => list[random.Next(list.Count)];

            var materials = new[] { "MatA", "MatB", "MatC", "MatD" }.Select(NewMaterial).ToArray();
            var parents = new List<GameObject> { _avatar };
            for (var i = 0; i < random.Next(9, 16); i++)
            {
                var parent = Pick(parents);
                parents.Add(Child(parent, $"S{seed}O{i}", !Chance(20)));
            }
            var objects = parents.Skip(1).ToList();
            var renderers = new List<SkinnedMeshRenderer>();
            for (var i = 0; i < 2; i++)
            {
                var renderer = Grid(Pick(parents), $"S{seed}R{i}", new[] { Pick(materials), Pick(materials) });
                renderer.SetBlendShapeWeight(1, random.Next(0, 5) * 10f);
                renderers.Add(renderer);
                objects.Add(renderer.gameObject);
            }
            if (Chance(40))
            {
                var sync = renderers[1].gameObject.AddComponent<ModularAvatarBlendshapeSync>();
                sync.Bindings.Add(new BlendshapeBinding { ReferenceMesh = Ref(renderers[0].gameObject), Blendshape = "Size", LocalBlendshape = Chance(50) ? "Left" : "" });
                // Modular Avatar keeps the weights the same while the avatar is edited.
                renderers[1].SetBlendShapeWeight(sync.Bindings[0].LocalBlendshape == "Left" ? 0 : 1, renderers[0].GetBlendShapeWeight(1));
                description += "blendshape sync\n";
            }

            // The addresses are shared by the whole test run: the names have the seed.
            var names = new[] { $"S{seed}X", $"S{seed}Y" };
            foreach (var go in objects.Take(objects.Count - 2))
            {
                if (Chance(35))
                {
                    var item = Menu(go, Chance(50) ? "" : Pick(names), Chance(30), Chance(60), random.Next(0, 4));
                    if (Chance(15)) item.PortableControl.Type = PortableControlType.Button;
                    else if (Chance(15)) item.PortableControl.Type = PortableControlType.SubMenu;
                    description += $"{go.name}: {item.PortableControl.Type} '{item.PortableControl.Parameter}' default {item.isDefault} automatic {item.automaticValue} value {item.PortableControl.Value}\n";
                }
                if (Chance(12))
                {
                    var parameters = go.AddComponent<ModularAvatarParameters>();
                    foreach (var name in names)
                    {
                        if (Chance(30)) continue;
                        parameters.parameters.Add(new ParameterConfig
                        {
                            nameOrPrefix = name, remapTo = Chance(20) ? Pick(names) + "'" : "", internalParameter = Chance(30), syncType = (ParameterSyncType)random.Next(4),
                            defaultValue = Chance(40) ? random.Next(0, 3) : 0f, hasExplicitDefaultValue = Chance(30), saved = Chance(50), localOnly = Chance(30),
                        });
                        var p = parameters.parameters[^1];
                        description += $"{go.name}: MA Parameters {p.nameOrPrefix} -> '{p.remapTo}' internal {p.internalParameter} {p.syncType} default {p.defaultValue} ({p.hasExplicitDefaultValue})\n";
                    }
                }
            }

            // Which object decides the state of which other: no loops, and short chains (Vixxy settles at least 5 in a frame).
            var affects = new Dictionary<GameObject, HashSet<GameObject>>();
            int Depth(GameObject go, int limit) => limit == 0 ? 0 : affects.TryGetValue(go, out var next) ? 1 + next.Max(n => Depth(n, limit - 1)) : 0;

            for (var i = 0; i < random.Next(5, 11); i++)
            {
                var go = Pick(objects);
                ReactiveComponent component = null;
                switch (random.Next(6))
                {
                    case 0:
                    case 1:
                    {
                        if (go.GetComponent<ModularAvatarObjectToggle>() != null) continue;
                        var targets = new List<ToggledObject>();
                        for (var n = random.Next(1, 4); n > 0; n--)
                        {
                            var target = Pick(objects);
                            var added = new List<GameObject>();
                            for (var cursor = go; cursor != _avatar; cursor = cursor.transform.parent.gameObject)
                            {
                                if (!affects.TryGetValue(cursor, out var set)) affects[cursor] = set = new HashSet<GameObject>();
                                if (set.Add(target)) added.Add(cursor);
                            }
                            if (objects.Any(o => Depth(o, 6) > 3))
                            {
                                foreach (var cursor in added)
                                {
                                    affects[cursor].Remove(target);
                                    if (affects[cursor].Count == 0) affects.Remove(cursor);
                                }
                                continue;
                            }
                            targets.Add(new ToggledObject { Object = Ref(target), Active = Chance(50) });
                            description += $"{go.name}: toggles {target.name} {targets[^1].Active}\n";
                        }
                        if (targets.Count == 0) continue;
                        var toggle = go.AddComponent<ModularAvatarObjectToggle>();
                        toggle.Objects.AddRange(targets);
                        component = toggle;
                        break;
                    }
                    case 2:
                    case 3:
                    {
                        if (go.GetComponent<ModularAvatarShapeChanger>() != null) continue;
                        var changer = go.AddComponent<ModularAvatarShapeChanger>();
                        for (var n = random.Next(1, 4); n > 0; n--)
                        {
                            var shape = new ChangedShape
                            {
                                Object = Ref(Pick(renderers).gameObject), ShapeName = Chance(60) ? "Left" : "Size",
                                ChangeType = Chance(50) ? ShapeChangeType.Delete : ShapeChangeType.Set, Value = random.Next(0, 11) * 10f,
                            };
                            // Deleting "Size" removes the whole mesh; it is rare on real avatars, and leaves nothing to compare.
                            if (shape.ShapeName == "Size") shape.ChangeType = ShapeChangeType.Set;
                            changer.Shapes.Add(shape);
                            description += $"{go.name}: shape {shape.ShapeName} {shape.ChangeType} {shape.Value}\n";
                        }
                        component = changer;
                        break;
                    }
                    case 4:
                    {
                        if (Chance(50))
                        {
                            if (go.GetComponent<ModularAvatarMaterialSetter>() != null) continue;
                            var setter = go.AddComponent<ModularAvatarMaterialSetter>();
                            setter.Objects.Add(new MaterialSwitchObject { Object = Ref(Pick(renderers).gameObject), MaterialIndex = random.Next(0, 3), Material = Pick(materials) });
                            component = setter;
                        }
                        else
                        {
                            if (go.GetComponent<ModularAvatarMaterialSwap>() != null) continue;
                            var swap = go.AddComponent<ModularAvatarMaterialSwap>();
                            swap.Swaps.Add(new MatSwap { From = Pick(materials), To = Pick(materials) });
                            if (Chance(30)) swap.Root = Ref(Pick(objects));
                            component = swap;
                        }
                        description += $"{go.name}: {component.GetType().Name}\n";
                        break;
                    }
                    case 5:
                    {
                        if (go.GetComponent<ModularAvatarMeshCutter>() != null) continue;
                        var cutter = go.AddComponent<ModularAvatarMeshCutter>();
                        cutter.Object = Ref(Pick(renderers).gameObject);
                        cutter.MultiMode = Chance(50) ? MeshCutterMultiMode.VertexUnion : MeshCutterMultiMode.VertexIntersection;
                        for (var n = random.Next(1, 3); n > 0; n--)
                        {
                            var filter = go.AddComponent<VertexFilterByAxisComponent>();
                            filter.Center = new Vector3(random.Next(-3, 4) * 0.1f, random.Next(-3, 4) * 0.1f, 0f);
                            filter.Axis = Pick(new[] { Vector3.right, Vector3.left, Vector3.up, Vector3.down });
                        }
                        component = cutter;
                        description += $"{go.name}: cutter\n";
                        break;
                    }
                }
                component.Inverted = Chance(25);
                if (component.Inverted) description += "  (inverted)\n";
            }
            foreach (var go in objects) description += $"{go.name} in {go.transform.parent.name}, active {go.activeSelf}\n";
            return (objects, renderers, description);
        }
    }
}
