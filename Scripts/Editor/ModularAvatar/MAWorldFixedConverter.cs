#nullable enable
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar only processes World Fixed Object for VRChat. This does the same thing for Basis: the objects are moved below a "world root",
    /// a child of the avatar with a parent constraint that keeps it at the world origin.
    ///
    /// The source of the constraint is the prefab that Modular Avatar uses for this: a prefab is not part of the avatar, so it never moves.
    internal sealed class MAWorldFixedConverter
    {
        internal const string FixedPrefabGuid = "78828bfbcb4cb4ce3b00de044eb2d927";
        internal const string WorldRootName = "(MA WorldFixedRoot)";

        public readonly MAReactiveConverter.Reporter Report = new();

        private readonly Transform _avatar;
        private readonly Dictionary<Transform, Transform> _standIns = new();

        public MAWorldFixedConverter(GameObject avatarRoot)
        {
            _avatar = avatarRoot.transform;
        }

        public void Convert()
        {
            var components = _avatar.GetComponentsInChildren<ModularAvatarWorldFixedObject>(true);
            if (components.Length == 0) return;

            var prefab = FixedPrefab();
            if (prefab == null)
            {
                Report.Error("world-fixed", "World Fixed Object: the prefab of Modular Avatar for the world origin was not found.", components[0]);
                return;
            }

            var activationsOf = new Dictionary<Transform, List<HVRVixxyControl>>();
            foreach (var control in _avatar.GetComponentsInChildren<HVRVixxyControl>(true))
            {
                if (control.activations == null) continue;
                foreach (var activation in control.activations)
                {
                    if (activation == null || activation.component is not Transform target) continue;
                    if (!activationsOf.TryGetValue(target, out var controls)) activationsOf[target] = controls = new List<HVRVixxyControl>();
                    if (!controls.Contains(control)) controls.Add(control);
                }
            }

            // The parents are looked up before anything moves: an object can be inside another one that is also fixed to the world.
            var parentsOf = components.ToDictionary(c => c, c => ToggledParents(c.transform, activationsOf));
            foreach (var component in components)
            {
                var target = component.transform;
                if (target == _avatar)
                {
                    Report.Warn("world-fixed", "World Fixed Object does nothing on the root of the avatar.", component);
                    continue;
                }

                var parent = WorldRoot(_avatar, prefab);
                foreach (var original in parentsOf[component]) parent = StandIn(original, parent, activationsOf[original]);

                target.SetParent(parent, true);
                GameObjectUtility.EnsureUniqueNameForSibling(target.gameObject);
            }
            foreach (var component in components) Object.DestroyImmediate(component);
        }

        /// From the avatar root down: the parents that a control turns on and off.
        private List<Transform> ToggledParents(Transform target, Dictionary<Transform, List<HVRVixxyControl>> activationsOf)
        {
            var parents = new List<Transform>();
            for (var cursor = target.parent; cursor != null && cursor != _avatar; cursor = cursor.parent)
            {
                if (activationsOf.ContainsKey(cursor)) parents.Insert(0, cursor);
            }
            return parents;
        }

        /// The object is no longer below this parent, but it must still turn off with it: an empty object takes its place, toggled by the same controls.
        private Transform StandIn(Transform original, Transform parent, List<HVRVixxyControl> controls)
        {
            if (_standIns.TryGetValue(original, out var existing)) return existing;

            var standIn = new GameObject(original.name);
            standIn.transform.SetParent(parent, false);
            standIn.SetActive(original.gameObject.activeSelf);
            GameObjectUtility.EnsureUniqueNameForSibling(standIn);
            _standIns.Add(original, standIn.transform);

            foreach (var control in controls)
            {
                control.activations = control.activations.SelectMany(activation => activation?.component != original
                    ? new[] { activation }
                    : new[] { activation, new HVRVixxyActivation
                    {
                        component = standIn.transform,
                        threshold = activation.threshold,
                        choices = (bool[]?)activation.choices?.Clone(),
                        opacities = (float[]?)activation.opacities?.Clone(),
                    } }).ToArray();
            }
            return standIn.transform;
        }

        /// The prefab that never moves, or null if it is not there.
        internal static GameObject? FixedPrefab() => AssetDatabase.LoadAssetAtPath<GameObject>(AssetDatabase.GUIDToAssetPath(FixedPrefabGuid));

        /// Reactive Move can need it too, earlier in the build.
        internal static Transform WorldRoot(Transform avatar, GameObject prefab)
        {
            foreach (Transform child in avatar)
            {
                if (child.name == WorldRootName && child.TryGetComponent<BasisParentConstraint>(out _)) return child;
            }

            var root = new GameObject(WorldRootName);
            root.transform.SetParent(avatar, false);
            GameObjectUtility.EnsureUniqueNameForSibling(root);

            var constraint = root.AddComponent<BasisParentConstraint>();
            constraint.AddSource(new BasisConstraintSourceEntry(prefab.transform));
            return root.transform;
        }
    }
}
