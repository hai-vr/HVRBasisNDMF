#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using GatorDragonGames.JigglePhysics;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar only processes Visible Head Accessory for VRChat, where a component can keep the scale of a bone in first person. Basis scales the head
    /// bone to zero in first person, and nothing below it can have a size.
    ///
    /// So the accessories are taken out of the head. They go below a copy of the head (and of the objects between the head and the accessory), which is next to
    /// the head and follows it: the scale of the head has no effect on its position and rotation. Meshes that are attached to both an accessory and the rest
    /// of the head are split where they meet, see <see cref="MAVisibleHeadMesh"/>.
    internal sealed class MAVisibleHeadConverter
    {
        public readonly MAReactiveConverter.Reporter Report = new();

        private readonly Transform _avatar;
        private readonly Transform? _head;
        private readonly Action<Object>? _saveAsset;
        private readonly HashSet<Transform> _humanBones;
        private readonly Dictionary<Transform, Transform> _copies = new();
        private readonly HashSet<Transform> _jiggled = new(); // what a jiggle rig moves relative to its root
        private readonly HashSet<Transform> _movesByItself = new();
        private Dictionary<Transform, List<HVRVixxyControl>> _activationsOf = new();

        /// humanBones: the other bones that Basis moves, such as the eyes.
        public MAVisibleHeadConverter(GameObject avatarRoot, Transform? head, IEnumerable<Transform> humanBones, Action<Object>? saveAsset)
        {
            _avatar = avatarRoot.transform;
            _head = head;
            _humanBones = new HashSet<Transform>(humanBones);
            _saveAsset = saveAsset;
        }

        public static MAVisibleHeadConverter ForAvatar(GameObject avatarRoot, Action<Object>? saveAsset)
        {
            var bones = new List<Transform>();
            Transform? head = null;
            if (avatarRoot.TryGetComponent<Animator>(out var animator) && animator.avatar != null && animator.isHuman)
            {
                head = animator.GetBoneTransform(HumanBodyBones.Head);
                for (var bone = HumanBodyBones.Hips; bone < HumanBodyBones.LastBone; bone++)
                {
                    var transform = animator.GetBoneTransform(bone);
                    if (transform != null) bones.Add(transform);
                }
            }
            return new MAVisibleHeadConverter(avatarRoot, head, bones, saveAsset);
        }

        public void Convert()
        {
            var components = _avatar.GetComponentsInChildren<ModularAvatarVisibleHeadAccessory>(true);
            if (components.Length == 0) return;

            FindWhatMovesByItself();
            var accessories = components.Where(IsReady).Select(c => c.transform).ToList();
            foreach (var component in components) Object.DestroyImmediate(component);
            if (accessories.Count == 0) return;

            var visible = new HashSet<Transform>(accessories.SelectMany(a => a.GetComponentsInChildren<Transform>(true)));
            var hidden = new HashSet<Transform>(_head!.GetComponentsInChildren<Transform>(true));
            hidden.ExceptWith(visible);

            _activationsOf = MAStandIns.ActivationsOf(_avatar);
            foreach (var accessory in accessories)
            {
                accessory.SetParent(CopyOf(accessory.parent), false);
                GameObjectUtility.EnsureUniqueNameForSibling(accessory.gameObject);
            }

            foreach (var renderer in _avatar.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                if (renderer.sharedMesh == null || !renderer.bones.Any(b => b != null && visible.Contains(b))) continue;

                // The bounds have the scale of the root bone: with none, the mesh would never be in view.
                var root = renderer.rootBone != null ? renderer.rootBone : renderer.transform;
                if (hidden.Contains(root)) renderer.rootBone = CopyOf(root);

                var stuck = MAVisibleHeadMesh.Split(renderer, visible, hidden, _movesByItself, CopyOf, _saveAsset);
                if (stuck != null)
                {
                    Report.Warn("visible-head-mesh", $"The mesh \"{renderer.name}\" goes from a Visible Head Accessory to \"{stuck.name}\", which moves by itself: the part between them is not shown correctly in first person.", renderer);
                }
            }
        }

        private bool IsReady(ModularAvatarVisibleHeadAccessory component)
        {
            var target = component.transform;
            if (_head == null || target == _head || !target.IsChildOf(_head))
            {
                Report.Warn("visible-head", $"The Visible Head Accessory on \"{target.name}\" does nothing: it is not below the head of the avatar.", component);
                return false;
            }

            for (var cursor = target.parent; cursor != _head; cursor = cursor.parent)
            {
                if (cursor.TryGetComponent<ModularAvatarVisibleHeadAccessory>(out _)) return false; // the parent is enough
            }

            if (_jiggled.Contains(target))
            {
                Report.Warn("visible-head-moves", $"The Visible Head Accessory on \"{target.name}\" does nothing: it is moved by a jiggle rig. Put it on the first bone of the jiggle rig.", component);
                return false;
            }
            for (var cursor = target.parent; cursor != _head; cursor = cursor.parent)
            {
                if (!_movesByItself.Contains(cursor)) continue;
                Report.Warn("visible-head-moves", $"The Visible Head Accessory on \"{target.name}\" does nothing: it is below \"{cursor.name}\", which moves by itself.", component);
                return false;
            }

            var bone = target.GetComponentsInChildren<Transform>(true).FirstOrDefault(_humanBones.Contains);
            if (bone != null)
            {
                Report.Warn("visible-head-bone", $"The Visible Head Accessory on \"{target.name}\" does nothing: \"{bone.name}\" is a bone of the humanoid avatar, which can't be taken out of the head.", component);
                return false;
            }
            return true;
        }

        private void FindWhatMovesByItself()
        {
            foreach (var rig in _avatar.GetComponentsInChildren<JiggleRig>(true))
            {
                var data = rig.GetJiggleRigData();
                if (data.rootBone == null) continue;
                var excluded = new HashSet<Transform>(data.excludedTransforms ?? Array.Empty<Transform>());
                if (excluded.Contains(data.rootBone)) continue;
                _movesByItself.Add(data.rootBone);
                AddChildren(data.rootBone);

                void AddChildren(Transform bone)
                {
                    foreach (Transform child in bone)
                    {
                        if (excluded.Contains(child)) continue;
                        _jiggled.Add(child);
                        AddChildren(child);
                    }
                }
            }
            _movesByItself.UnionWith(_jiggled);
            _movesByItself.UnionWith(_humanBones);
            foreach (var constraint in _avatar.GetComponentsInChildren<BasisConstraintBase>(true)) _movesByItself.Add(constraint.transform);
            if (_head != null) _movesByItself.Remove(_head); // the copy follows it
        }

        /// The same place as the original, which is the head or below it, but with a size in first person.
        private Transform CopyOf(Transform original)
        {
            if (_copies.TryGetValue(original, out var existing)) return existing;

            var isHead = original == _head;
            var copy = new GameObject(isHead ? $"{original.name} (MA visible in first person)" : original.name).transform;
            copy.SetParent(isHead ? original.parent : CopyOf(original.parent), false);
            original.GetLocalPositionAndRotation(out var position, out var rotation);
            copy.SetLocalPositionAndRotation(position, rotation);
            copy.localScale = original.localScale;
            GameObjectUtility.EnsureUniqueNameForSibling(copy.gameObject);
            _copies.Add(original, copy);

            if (isHead)
            {
                var constraint = copy.gameObject.AddComponent<BasisParentConstraint>();
                constraint.AddSource(new BasisConstraintSourceEntry(original));
                constraint.CaptureRest();
            }
            MAStandIns.CopyActiveState(original, copy, _activationsOf);
            return copy;
        }
    }
}
