#nullable enable
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using HVR.Vixxy;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    internal enum MoveChannel { Position, Rotation, Scale }

    /// Where a Reactive Move takes one channel of an object.
    internal sealed class MoveAct
    {
        /// Null: the object stays at (or goes back to) its original place.
        public Transform? WhereTo;
        /// Stays where it was in the world when the move became active.
        public bool FixToWorld;
        /// Seconds. The object gets closer by the same fraction in every moment, with a time constant of one sixth of this.
        public float TransitionTime;

        public bool IsGradual => TransitionTime > 0f && WhereTo != null;
    }

    /// The constraint which carries out the Reactive Moves of one channel (position, rotation or scale) of one object.
    ///
    /// Its first source is the "rest", an empty object at the original place, and the others are the targets. The layers of Vixxy choose the weights of
    /// the sources, which always add up to 1, and the weight of the constraint: 0 when no move is active, which puts the object back at once.
    ///
    /// The constraints of Basis can't freeze an object in the world. When a move needs it, a "latch" goes with the object: it is not below anything that
    /// moves, and has the constraint above, while the object only follows the latch. When the object must be frozen, the constraint of the latch is disabled.
    internal sealed class MAMoveConstraints
    {
        private const float TimeConstantsPerTransition = 6f;

        private readonly Transform _object;
        private readonly MoveChannel _channel;
        private readonly Transform _rest;
        private readonly List<Transform> _sources = new();
        /// On the object: its weight is 0 when no move is active.
        private readonly BasisConstraintBase _constraint;
        /// What has the targets as sources: on the latch if there is one, otherwise the same as above.
        private readonly BasisConstraintBase _mover;
        private readonly BasisConstraintBase? _latch;

        public MAMoveConstraints(Transform toMove, MoveChannel channel, IReadOnlyList<MoveAct> acts, System.Func<Transform> worldRoot)
        {
            _object = toMove;
            _channel = channel;
            _rest = new GameObject($"MA {toMove.name} ({channel} at rest)").transform;
            _sources.Add(_rest);
            _sources.AddRange(acts.Select(a => a.WhereTo).Where(t => t != null).Distinct()!);
            if (acts.Any(a => a.FixToWorld))
            {
                var latch = new GameObject($"MA {toMove.name} ({channel} in the world)").transform;
                latch.SetParent(worldRoot(), false);
                toMove.GetPositionAndRotation(out var worldPosition, out var worldRotation);
                latch.SetPositionAndRotation(worldPosition, worldRotation);
                // The solver only updates what has an enabled constraint: this one is always enabled, and keeps the latch where it is below the world root.
                // It is of another type than the one that follows the object, as Vixxy finds a component by its type. It never writes a rotation, which
                // would not be exact.
                BasisConstraintBase hold;
                if (channel == MoveChannel.Scale)
                {
                    var position = latch.gameObject.AddComponent<BasisPositionConstraint>();
                    position.translationAxis = BasisConstraintAxes.None;
                    hold = position;
                }
                else
                {
                    var scale = latch.gameObject.AddComponent<BasisScaleConstraint>();
                    scale.scalingAxis = BasisConstraintAxes.None;
                    hold = scale;
                }
                hold.locked = true;
                hold.AddSource(new BasisConstraintSourceEntry(latch.parent));

                // The latch is also a source of its own constraint. It makes the solver do this constraint after the other one, and a transition that starts
                // while the object is frozen starts from there.
                _sources.Add(latch);
                _mover = _latch = AddConstraint(latch.gameObject, 1f, _sources);
                _constraint = AddConstraint(toMove.gameObject, 0f, new[] { latch });
            }
            else
            {
                _mover = _constraint = AddConstraint(toMove.gameObject, 0f, _sources);
            }
            PlaceRest();
        }

        /// Vixxy only changes the first component of a type: the object must not have one already.
        public static System.Type TypeOf(MoveChannel channel) => channel switch
        {
            MoveChannel.Position => typeof(BasisPositionConstraint),
            MoveChannel.Rotation => typeof(BasisRotationConstraint),
            _ => typeof(BasisScaleConstraint),
        };

        /// The object may have been moved to another parent since.
        public void PlaceRest()
        {
            if (_object == null || _rest == null || _constraint == null) return;
            _rest.SetParent(_object.parent, false);
            _object.GetLocalPositionAndRotation(out var position, out var rotation);
            _rest.SetLocalPositionAndRotation(position, rotation);
            _rest.localScale = _object.localScale;
            _constraint.CaptureRest();
        }

        private BasisConstraintBase AddConstraint(GameObject target, float weight, IReadOnlyList<Transform> sources)
        {
            var constraint = (BasisConstraintBase)target.AddComponent(TypeOf(_channel));
            constraint.weight = weight;
            for (var i = 0; i < sources.Count; i++) constraint.AddSource(new BasisConstraintSourceEntry(sources[i], i == 0 ? 1f : 0f));
            return constraint;
        }

        private int SourceOf(MoveAct act) => act.FixToWorld ? _sources.Count - 1 : act.WhereTo != null ? _sources.IndexOf(act.WhereTo) : 0;

        /// What is always active, below all the layers.
        public void SetBase(MoveAct act)
        {
            _constraint.weight = SourceOf(act) == 0 ? 0f : 1f;
            for (var i = 0; i < _sources.Count; i++) _mover.SetSource(i, new BasisConstraintSourceEntry(_sources[i], i == SourceOf(act) ? 1f : 0f));
            if (_latch != null) _latch.enabled = !act.FixToWorld;
        }

        /// What happens at once: everything, except the weights of the sources when they change gradually.
        public void AddInstant(MoveAct act, HVRVixxySubject onObject, System.Func<GameObject, HVRVixxySubject> subjectOf, List<HVRVixxyActivation> activations, float[] opacities)
        {
            AddFloat(onObject, _constraint, "weight", SourceOf(act) == 0 ? 0f : 1f, opacities);
            if (!act.IsGradual) AddSources(act, subjectOf, opacities);
            if (_latch == null) return;
            activations.Add(new HVRVixxyActivation
            {
                component = _latch,
                threshold = ActivationThreshold.Strict,
                choices = opacities.Select(_ => !act.FixToWorld).ToArray(),
                opacities = (float[])opacities.Clone(),
            });
        }

        public void AddSources(MoveAct act, System.Func<GameObject, HVRVixxySubject> subjectOf, float[] opacities)
        {
            var selected = SourceOf(act);
            for (var i = 0; i < _sources.Count; i++) AddFloat(subjectOf(_mover.gameObject), _mover, $"sources.Array.data[{i}].weight", i == selected ? 1f : 0f, opacities);
        }

        private static void AddFloat(HVRVixxySubject subject, BasisConstraintBase constraint, string property, float value, float[] opacities)
        {
            subject.properties.Add(new HVRVixxyPropertyFloat
            {
                fullClassName = constraint.GetType().FullName,
                variant = HVRVixxyPropertyVariant.Standard,
                propertyName = property,
                choices = opacities.Select(_ => value).ToArray(),
                opacities = (float[])opacities.Clone(),
            });
        }

        /// The same motion as in Modular Avatar.
        public static List<HVRVixxyFilterBase> Transition(float transitionTime) => new()
        {
            new HVRSmoothVixxyFilter { secondsPerUnit = transitionTime / TimeConstantsPerTransition }
        };
    }
}
