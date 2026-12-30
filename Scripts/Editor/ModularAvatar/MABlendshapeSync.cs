#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar Blendshape Sync: a blend shape follows the blend shape of another mesh, through a remap curve.
    ///
    /// On VRChat, Modular Avatar gives a copy of each animation curve to the shapes that are synced to it. Here, the Vixxy controls that change a blend shape also
    /// change the shapes that are synced to it, with the same opacities, transition and priority.
    internal sealed class MABlendshapeSync
    {
        internal readonly struct Target
        {
            public readonly SkinnedMeshRenderer Renderer;
            public readonly string Shape;
            private readonly Func<float, float> _remap;

            public Target(SkinnedMeshRenderer renderer, string shape, Func<float, float> remap)
            {
                Renderer = renderer;
                Shape = shape;
                _remap = remap;
            }

            public float Remap(float weight) => _remap(weight);
        }

        private readonly Dictionary<(SkinnedMeshRenderer, string), List<Target>> _direct = new();
        private readonly Dictionary<(SkinnedMeshRenderer, string), List<Target>> _all = new();

        public MABlendshapeSync(GameObject avatarRoot)
        {
            foreach (var sync in avatarRoot.GetComponentsInChildren<ModularAvatarBlendshapeSync>(true))
            {
                if (!sync.TryGetComponent<SkinnedMeshRenderer>(out var renderer)) continue;
                foreach (var binding in sync.Bindings)
                {
                    var reference = binding.ReferenceMesh?.Get(sync);
                    if (reference == null || !reference.TryGetComponent<SkinnedMeshRenderer>(out var source)) continue;

                    var shape = string.IsNullOrWhiteSpace(binding.LocalBlendshape) ? binding.Blendshape : binding.LocalBlendshape;
                    if (!Has(source, binding.Blendshape) || !Has(renderer, shape)) continue;

                    if (!_direct.TryGetValue((source, binding.Blendshape), out var targets)) _direct[(source, binding.Blendshape)] = targets = new List<Target>();
                    targets.Add(new Target(renderer, shape, RemapOf(binding)));
                }
            }
        }

        private static bool Has(SkinnedMeshRenderer renderer, string shape) => renderer.sharedMesh != null && renderer.sharedMesh.GetBlendShapeIndex(shape) >= 0;

        /// Everything that follows this shape, also through other synced shapes. Does not have the shape itself.
        public IReadOnlyList<Target> TargetsOf(SkinnedMeshRenderer renderer, string shape)
        {
            if (_all.TryGetValue((renderer, shape), out var found)) return found;

            found = new List<Target>();
            var visited = new HashSet<(SkinnedMeshRenderer, string)> { (renderer, shape) };
            var queue = new Queue<Target>();
            queue.Enqueue(new Target(renderer, shape, weight => weight));
            while (queue.Count > 0)
            {
                var current = queue.Dequeue();
                if (!_direct.TryGetValue((current.Renderer, current.Shape), out var next)) continue;
                foreach (var target in next)
                {
                    if (!visited.Add((target.Renderer, target.Shape))) continue;
                    var composed = new Target(target.Renderer, target.Shape, weight => target.Remap(current.Remap(weight)));
                    found.Add(composed);
                    queue.Enqueue(composed);
                }
            }
            return _all[(renderer, shape)] = found;
        }

        /// The Vixxy controls that the avatar already has. A synced shape that the control changes itself is left as it is.
        public void AddToControls(IEnumerable<HVRVixxyControl> controls, Transform context)
        {
            if (_direct.Count == 0) return;
            foreach (var control in controls)
            {
                if (control.subjects == null) continue;

                var changed = new List<(SkinnedMeshRenderer renderer, HVRVixxyPropertyBase property)>();
                foreach (var subject in control.subjects)
                {
                    if (subject?.properties == null) continue;
                    var properties = subject.properties.Where(p => p is { variant: HVRVixxyPropertyVariant.BlendShape } and (HVRVixxyPropertyFloat or HVRVixxyPropertyInt)).ToList();
                    if (properties.Count == 0) continue;
                    foreach (var target in HVRVixxyControl.ResolveSubjectObjects(subject, context))
                    {
                        if (!target.TryGetComponent<SkinnedMeshRenderer>(out var renderer)) continue;
                        foreach (var property in properties)
                        {
                            if (Has(renderer, property.propertyName)) changed.Add((renderer, property));
                        }
                    }
                }

                var taken = new HashSet<(SkinnedMeshRenderer, string)>(changed.Select(c => (c.renderer, c.property.propertyName)));
                var added = new Dictionary<SkinnedMeshRenderer, HVRVixxySubject>();
                foreach (var (renderer, property) in changed)
                {
                    foreach (var target in TargetsOf(renderer, property.propertyName))
                    {
                        if (!taken.Add((target.Renderer, target.Shape))) continue;
                        if (!added.TryGetValue(target.Renderer, out var subject))
                        {
                            added[target.Renderer] = subject = new HVRVixxySubject
                            {
                                selection = HVRVixxySelection.Normal,
                                targets = new[] { target.Renderer.gameObject },
                                childrenOf = Array.Empty<GameObject>(),
                                exceptions = Array.Empty<GameObject>(),
                                properties = new List<HVRVixxyPropertyBase>(),
                            };
                        }
                        subject.properties.Add(new HVRVixxyPropertyFloat
                        {
                            fullClassName = typeof(SkinnedMeshRenderer).FullName,
                            variant = HVRVixxyPropertyVariant.BlendShape,
                            propertyName = target.Shape,
                            choices = WeightsOf(property).Select(target.Remap).ToArray(),
                            opacities = (float[]?)property.opacities?.Clone(),
                        });
                    }
                }
                if (added.Count > 0) control.subjects = control.subjects.Concat(added.Values).ToArray();
            }
        }

        private static IEnumerable<float> WeightsOf(HVRVixxyPropertyBase property) => property switch
        {
            HVRVixxyPropertyFloat p => p.choices,
            HVRVixxyPropertyInt p => p.choices.Select(value => (float)value),
            _ => Array.Empty<float>(),
        };

        /// The weights that the synced shapes start with, before any Shape Changer: Modular Avatar also does this while the avatar is edited.
        public void ApplyStatic()
        {
            var followers = new HashSet<(SkinnedMeshRenderer, string)>(_direct.Values.SelectMany(targets => targets).Select(t => (t.Renderer, t.Shape)));
            foreach (var (renderer, shape) in _direct.Keys)
            {
                if (followers.Contains((renderer, shape))) continue; // it gets its own weight from another one
                var weight = renderer.GetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(shape));
                foreach (var target in TargetsOf(renderer, shape))
                {
                    target.Renderer.SetBlendShapeWeight(target.Renderer.sharedMesh.GetBlendShapeIndex(target.Shape), target.Remap(weight));
                }
            }
        }

        /// Modular Avatar ModularAvatarBlendshapeSync.RemapCurve (internal): straight lines between the keys, and the first and last ones go on outside of them.
        private static Func<float, float> RemapOf(BlendshapeBinding binding)
        {
            var keys = binding.RemapCurveIsValid && binding.RemapCurve != null ? binding.RemapCurve.keys : Array.Empty<Keyframe>();
            if (keys.Length < 2) return weight => weight;
            return weight =>
            {
                var i = 0;
                while (i < keys.Length - 2 && weight > keys[i + 1].time) i++;
                var slope = ((double)keys[i + 1].value - keys[i].value) / ((double)keys[i + 1].time - keys[i].time);
                return (float)(keys[i].value + slope * ((double)weight - keys[i].time));
            };
        }
    }
}
