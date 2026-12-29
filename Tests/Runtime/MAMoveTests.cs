using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;
using Random = System.Random;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// Reactive Move, with the constraint solver of Basis.
    public partial class MAReactiveRuntimeTests
    {
        private static ModularAvatarReactiveMove Move(GameObject go, GameObject toMove, GameObject whereTo, float seconds = 0f, bool fix = false, bool scale = false, bool inverted = false)
        {
            var move = go.AddComponent<ModularAvatarReactiveMove>();
            move.ToMove = Ref(toMove);
            move.WhereTo = whereTo != null ? Ref(whereTo) : new AvatarObjectReference();
            move.TransitionTime = seconds;
            move.FixToWorld = fix;
            move.SetsScale = scale;
            move.Inverted = inverted;
            return move;
        }

        private static GameObject At(GameObject go, Vector3 position, Vector3 angles = default, float scale = 1f)
        {
            go.transform.localPosition = position;
            go.transform.localRotation = Quaternion.Euler(angles);
            go.transform.localScale = Vector3.one * scale;
            return go;
        }

        /// One frame of Basis: the controls, then the constraints.
        private static void MoveFrame()
        {
            Frame();
            Solve();
        }

        private static void SetAndSolve(string parameter, float value)
        {
            Set(parameter, value);
            Solve();
        }

        // ---------- instant ----------

        [Test]
        public void Move_GoesToTheTarget_FollowsIt_AndComesBackAtOnce()
        {
            var back = At(Child(_avatar, "Back"), new Vector3(0f, 1f, -0.2f), new Vector3(0f, 90f, 0f));
            var hand = At(Child(_avatar, "Hand"), new Vector3(1f, 1f, 0f), new Vector3(30f, 0f, 0f), 2f);
            var sword = At(Child(back, "Sword"), new Vector3(0.1f, 0f, 0f), new Vector3(0f, 0f, 45f), 0.5f);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, hand);
            ConvertAndStart();
            Solve();

            for (var i = 0; i < 3; i++)
            {
                _avatar.transform.SetPositionAndRotation(new Vector3(i * 5f, 0f, 3f), Quaternion.Euler(0f, i * 70f, 0f));
                SetAndSolve(AutoHat, 1f);
                AssertPose(sword.transform, hand.transform.position, hand.transform.rotation, "at the target");
                hand.transform.localPosition += Vector3.up * 0.3f;
                hand.transform.localRotation *= Quaternion.Euler(0f, 20f, 0f);
                MoveFrame();
                AssertPose(sword.transform, hand.transform.position, hand.transform.rotation, "follows the target");
                Assert.AreEqual(0.5f, sword.transform.localScale.x, 1e-4f, "the scale is not part of this move");

                SetAndSolve(AutoHat, 0f);
                AssertPose(sword.transform, back.transform.TransformPoint(new Vector3(0.1f, 0f, 0f)), back.transform.rotation * Quaternion.Euler(0f, 0f, 45f), "back at rest");
                back.transform.localPosition += Vector3.right * 0.1f;
                MoveFrame();
                AssertPose(sword.transform, back.transform.TransformPoint(new Vector3(0.1f, 0f, 0f)), back.transform.rotation * Quaternion.Euler(0f, 0f, 45f), "follows its parent");
            }
        }

        [Test]
        public void Move_OfTheScaleOnly()
        {
            var sword = At(Child(At(Child(_avatar, "Back"), default, default, 2f), "Sword"), Vector3.up, default, 0.5f);
            var big = At(Child(_avatar, "Big"), Vector3.right, default, 3f);
            var item = Child(_avatar, "Hat");
            Menu(item);
            var move = Move(item, sword, big, scale: true);
            move.SetsPosition = false;
            move.SetsRotation = false;
            ConvertAndStart();
            Solve();
            Assert.AreEqual(1f, sword.transform.lossyScale.x, 1e-3f);
            SetAndSolve(AutoHat, 1f);
            Assert.AreEqual(3f, sword.transform.lossyScale.x, 1e-3f);
            AssertPose(sword.transform, new Vector3(0f, 2f, 0f), Quaternion.identity);
            SetAndSolve(AutoHat, 0f);
            Assert.AreEqual(1f, sword.transform.lossyScale.x, 1e-3f);
        }

        [Test]
        public void Move_AlwaysActive_NeedsNoControl()
        {
            var sword = Child(_avatar, "Sword");
            var hand = At(Child(_avatar, "Hand"), Vector3.up);
            Move(Child(_avatar, "Mover"), sword, hand, 0.5f);
            ConvertAndStart();
            Solve();
            AssertPose(sword.transform, Vector3.up, Quaternion.identity);
            Assert.IsEmpty(_avatar.GetComponentsInChildren<HVRVixxyControl>(true));
        }

        [Test]
        public void Move_WithNoTarget_CancelsAnEarlierMove()
        {
            var sword = Child(_avatar, "Sword");
            Move(Child(_avatar, "Mover"), sword, At(Child(_avatar, "Hand"), Vector3.up));
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, null);
            ConvertAndStart();
            Solve();
            AssertPose(sword.transform, Vector3.up, Quaternion.identity);
            SetAndSolve(AutoHat, 1f);
            AssertPose(sword.transform, Vector3.zero, Quaternion.identity);
            SetAndSolve(AutoHat, 0f);
            AssertPose(sword.transform, Vector3.up, Quaternion.identity);
        }

        // ---------- fixed to the world ----------

        [TestCase(false)]
        [TestCase(true)]
        public void Move_FixedToTheWorld_StaysWhereItWasWhenItBecameActive(bool selfReference)
        {
            var hand = At(Child(_avatar, "Hand"), new Vector3(1f, 1f, 0f));
            var sword = Child(hand, "Sword");
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, selfReference ? sword : null, fix: !selfReference);
            ConvertAndStart();
            for (var i = 1; i < 4; i++)
            {
                _avatar.transform.SetPositionAndRotation(new Vector3(i * 10f, 0f, 0f), Quaternion.Euler(0f, i * 50f, 0f));
                MoveFrame();
                var (position, rotation) = (hand.transform.position, hand.transform.rotation);
                AssertPose(sword.transform, position, rotation, "in the hand");
                SetAndSolve(AutoHat, 1f);
                AssertPose(sword.transform, position, rotation, "dropped");
                for (var step = 0; step < 60; step++)
                {
                    _avatar.transform.position += new Vector3(0.5f, 0f, step % 5 - 2);
                    _avatar.transform.Rotate(0f, 33f, 0f);
                    MoveFrame();
                    AssertPose(sword.transform, position, rotation, "stays there");
                }
                SetAndSolve(AutoHat, 0f);
                AssertPose(sword.transform, hand.transform.position, hand.transform.rotation, "back in the hand");
            }
        }

        [Test]
        public void Move_FixedToTheWorld_AfterAMoveToATarget_StaysAtTheTarget([Values(0f, 0.1f)] float seconds)
        {
            var sword = Child(_avatar, "Sword");
            var hand = At(Child(_avatar, "Hand"), new Vector3(1f, 1f, 0f), new Vector3(0f, 90f, 0f), 2f);
            var drop = Child(_avatar, "Drop");
            Menu(drop, "Drop", automatic: false, value: 1);
            Move(drop, sword, null, fix: true, scale: true);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, hand, seconds, scale: true); // the last one wins
            ConvertAndStart();
            for (var i = 1; i < 4; i++)
            {
                SetAndSolve("Drop", 0f);
                SetAndSolve(AutoHat, 1f);
                SetAndSolve("Drop", 1f);
                for (var frame = 0; frame < 200; frame++) MoveFrame();
                _avatar.transform.position += new Vector3(3f, 0f, i);
                MoveFrame();
                AssertPose(sword.transform, hand.transform.position, hand.transform.rotation, "in the hand");
                var position = hand.transform.position;
                SetAndSolve(AutoHat, 0f);
                for (var frame = 0; frame < 200; frame++)
                {
                    _avatar.transform.position += new Vector3(0.01f, 0f, 0f);
                    MoveFrame();
                    AssertPose(sword.transform, position, hand.transform.rotation, "dropped from the hand");
                    Assert.AreEqual(2f, sword.transform.lossyScale.x, 1e-3f);
                }
            }
        }

        [Test]
        public void GradualMove_OfAnObjectFixedToTheWorld_StartsFromThere()
        {
            var sword = Child(_avatar, "Sword");
            var hand = At(Child(_avatar, "Hand"), Vector3.up);
            var drop = Child(_avatar, "Drop");
            Menu(drop, "Drop", automatic: false, value: 1);
            Move(drop, sword, null, fix: true);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, hand, Time.deltaTime * 60f);
            ConvertAndStart();
            for (var round = 0; round < 3; round++)
            {
                SetAndSolve("Drop", 0f);
                SetAndSolve("Drop", 1f);
                var dropped = sword.transform.position;
                _avatar.transform.position += new Vector3(4f, 0f, 1f);
                _avatar.transform.Rotate(0f, 40f, 0f);
                MoveFrame();
                AssertPose(sword.transform, dropped, sword.transform.rotation, "dropped");

                SetAndSolve(AutoHat, 1f);
                var way = Vector3.Distance(dropped, hand.transform.position);
                var last = dropped;
                for (var frame = 0; frame < 130; frame++)
                {
                    var step = Vector3.Distance(last, sword.transform.position);
                    Assert.Less(step, way * 0.35f, $"no jump, round {round}, frame {frame}, from {last} to {sword.transform.position}, dropped at {dropped}, hand at {hand.transform.position}");
                    last = sword.transform.position;
                    MoveFrame();
                }
                AssertPose(sword.transform, hand.transform.position, hand.transform.rotation, "arrived");
                SetAndSolve(AutoHat, 0f);
                for (var frame = 0; frame < 130; frame++) MoveFrame(); // see GradualMove_ActiveAgainSoonAfter_StartsPartOfTheWay
            }
        }

        [Test]
        public void Move_OfAnObjectWithAConstraint_LeavesThatConstraintAlone()
        {
            var sword = Child(_avatar, "Sword");
            var existing = sword.AddComponent<BasisPositionConstraint>();
            existing.weight = 0.25f;
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, At(Child(_avatar, "Hand"), Vector3.up, new Vector3(0f, 90f, 0f)));
            ConvertAndStart();
            SetAndSolve(AutoHat, 1f);
            Assert.AreSame(existing, sword.GetComponents<BasisPositionConstraint>().Single());
            Assert.AreEqual(0.25f, existing.weight);
            Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 90f, 0f), sword.transform.rotation), 0.1f, "the rotation still moves");
        }

        // ---------- gradual ----------

        /// How much of the way is done after some time, in Modular Avatar.
        private static float Done(float time, float transitionTime) => 1f - Mathf.Exp(-time * 6f / transitionTime);

        [Test]
        public void GradualMove_HasTheMotionOfModularAvatar_AndComesBackAtOnce()
        {
            var sword = At(Child(_avatar, "Sword"), Vector3.left);
            var hand = At(Child(_avatar, "Hand"), Vector3.right, new Vector3(0f, 90f, 0f));
            var item = Child(_avatar, "Hat");
            Menu(item);
            var seconds = Time.deltaTime * 60f; // 60 frames, as the time does not advance during a test
            Move(item, sword, hand, seconds);
            ConvertAndStart();
            Solve();
            AssertPose(sword.transform, Vector3.left, Quaternion.identity);

            for (var round = 0; round < 2; round++)
            {
                SetAndSolve(AutoHat, 1f);
                AssertPose(sword.transform, Vector3.left, Quaternion.identity, "starts at rest");
                for (var frame = 1; frame <= 60; frame++)
                {
                    MoveFrame();
                    var done = Done(frame * Time.deltaTime, seconds);
                    Assert.AreEqual(Mathf.Lerp(-1f, 1f, done), sword.transform.position.x, 2e-3f, $"frame {frame}");
                    Assert.Less(Quaternion.Angle(Quaternion.Euler(0f, 90f * done, 0f), sword.transform.rotation), 3f, $"frame {frame}");
                }
                AssertClose(Vector3.right, sword, 0.01f, "arrived after the transition time");
                for (var frame = 0; frame < 60; frame++) MoveFrame();
                AssertPose(sword.transform, Vector3.right, hand.transform.rotation);

                SetAndSolve(AutoHat, 0f);
                AssertPose(sword.transform, Vector3.left, Quaternion.identity, "back at once, as in Modular Avatar");
                for (var frame = 0; frame < 130; frame++)
                {
                    MoveFrame();
                    AssertPose(sword.transform, Vector3.left, Quaternion.identity, "and stays");
                }
            }
        }

        private static void AssertClose(Vector3 expected, GameObject o, float distance, string message) =>
            Assert.Less(Vector3.Distance(expected, o.transform.position), distance, $"{message}: at {o.transform.position}, expected {expected}");

        [Test]
        public void GradualMove_ActiveWhenTheAvatarLoads_IsAlreadyThere([Values(false, true)] bool inverted)
        {
            var sword = Child(_avatar, "Sword");
            var hand = At(Child(_avatar, "Hand"), Vector3.right);
            var item = Child(_avatar, "Hat");
            Menu(item, isDefault: !inverted);
            var seconds = Time.deltaTime * 60f;
            Move(item, sword, hand, seconds, inverted: inverted);
            ConvertAndStart();
            Solve();
            var (on, off) = inverted ? (0f, 1f) : (1f, 0f);
            for (var frame = 0; frame < 10; frame++)
            {
                AssertPose(sword.transform, Vector3.right, Quaternion.identity, "no transition at the start");
                MoveFrame();
            }
            SetAndSolve(AutoHat, off);
            AssertPose(sword.transform, Vector3.zero, Quaternion.identity);
            for (var frame = 0; frame < 130; frame++) MoveFrame();
            SetAndSolve(AutoHat, on);
            for (var frame = 0; frame < 10; frame++) MoveFrame();
            AssertClose(Vector3.right * Done(10 * Time.deltaTime, seconds), sword, 0.01f, "on its way");
        }

        [Test]
        public void GradualMove_ToATargetThatMoves_ArrivesOnIt()
        {
            var sword = At(Child(_avatar, "Sword"), Vector3.left);
            var hand = At(Child(_avatar, "Hand"), Vector3.right);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, hand, Time.deltaTime * 40f);
            ConvertAndStart();
            SetAndSolve(AutoHat, 1f);
            var share = 1f;
            for (var frame = 0; frame < 90; frame++)
            {
                _avatar.transform.position += new Vector3(0.2f, 0f, 0.1f);
                hand.transform.localPosition += new Vector3(0f, 0.02f, 0f);
                MoveFrame();
                var rest = _avatar.transform.TransformPoint(Vector3.left);
                var left = Vector3.Distance(hand.transform.position, sword.transform.position) / Vector3.Distance(hand.transform.position, rest);
                Assert.LessOrEqual(left, share + 1e-4f, $"always closer, frame {frame}");
                share = left;
            }
            AssertPose(sword.transform, hand.transform.position, hand.transform.rotation);
        }

        [Test]
        public void GradualMove_FromOneTargetToAnother_DoesNotJump()
        {
            // Both are values of the same parameter: one turns off in the frame when the other one turns on.
            var sword = Child(_avatar, "Sword");
            var seconds = Time.deltaTime * 60f;
            var targets = new List<GameObject>();
            for (var i = 0; i < 3; i++)
            {
                var item = Child(_avatar, $"Item {i}");
                Menu(item, "Where", automatic: false, value: i + 1);
                targets.Add(At(Child(_avatar, $"Target {i}"), Quaternion.Euler(0f, 0f, i * 120f) * Vector3.right));
                Move(item, sword, targets[i], seconds);
            }
            ConvertAndStart();
            SetAndSolve("Where", 1f);
            for (var frame = 0; frame < 130; frame++) MoveFrame();

            foreach (var next in new[] { 3, 1, 2, 3, 2, 1 })
            {
                var last = sword.transform.position;
                Set("Where", next);
                for (var frame = 0; frame < 131; frame++)
                {
                    MoveFrame();
                    // The fastest a single transition over the longest way (1.74) can go is 10% of it in a frame. Two take part here.
                    Assert.Less(Vector3.Distance(last, sword.transform.position), 0.35f, $"to {next}, frame {frame}");
                    last = sword.transform.position;
                    if (frame == 60) AssertClose(targets[next - 1].transform.position, sword, 0.02f, "arrived after the transition time");
                }
                AssertPose(sword.transform, targets[next - 1].transform.position, Quaternion.identity);
            }
        }

        /// Different from Modular Avatar, where it would start from the beginning: the transition of Vixxy goes back to 0 as slowly as it goes to 1.
        [Test]
        public void GradualMove_ActiveAgainSoonAfter_StartsPartOfTheWay()
        {
            var sword = Child(_avatar, "Sword");
            var item = Child(_avatar, "Hat");
            Menu(item);
            var seconds = Time.deltaTime * 60f;
            Move(item, sword, At(Child(_avatar, "Hand"), Vector3.right), seconds);
            ConvertAndStart();
            SetAndSolve(AutoHat, 1f);
            for (var frame = 0; frame < 130; frame++) MoveFrame();
            SetAndSolve(AutoHat, 0f);
            for (var frame = 0; frame < 10; frame++) MoveFrame();
            AssertPose(sword.transform, Vector3.zero, Quaternion.identity, "at rest");
            SetAndSolve(AutoHat, 1f);
            AssertClose(Vector3.right * (1f - Done(10 * Time.deltaTime, seconds)), sword, 0.05f, "part of the way");
        }

        [Test]
        public void GradualMove_Interrupted_ComesBackAtOnce_AndCanStartAgain()
        {
            var sword = Child(_avatar, "Sword");
            var hand = At(Child(_avatar, "Hand"), Vector3.right);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, sword, hand, Time.deltaTime * 60f);
            ConvertAndStart();
            Solve();
            for (var round = 0; round < 5; round++)
            {
                SetAndSolve(AutoHat, 1f);
                for (var frame = 0; frame < round * 3; frame++) MoveFrame();
                SetAndSolve(AutoHat, 0f);
                AssertPose(sword.transform, Vector3.zero, Quaternion.identity, $"round {round}");
            }
            SetAndSolve(AutoHat, 1f);
            for (var frame = 0; frame < 130; frame++) MoveFrame();
            AssertPose(sword.transform, Vector3.right, Quaternion.identity);
        }

        // ---------- in the random avatars (see MAParityTests) ----------

        private sealed class ExpectedMove
        {
            public Transform WhereTo;
            public bool Fix;
            public override string ToString() => Fix ? " world" : WhereTo != null ? $" {WhereTo.name}" : " rest";
        }

        private sealed class Place
        {
            public readonly Transform Parent;
            public readonly Vector3 Position, Scale, WorldPosition, WorldScale;
            public readonly Quaternion Rotation, WorldRotation;

            public Place(Transform t)
            {
                Parent = t.parent;
                (Position, Rotation, Scale) = (t.localPosition, t.localRotation, t.localScale);
                (WorldPosition, WorldRotation, WorldScale) = (t.position, t.rotation, t.lossyScale);
            }
        }

        /// Adds objects that move, and Reactive Moves on the objects that are already there.
        private string AddRandomMoves(Random random, int seed, List<GameObject> objects)
        {
            bool Chance(int percent) => random.Next(100) < percent;
            GameObject Placed(GameObject go) => At(go, new Vector3(random.Next(-9, 10), random.Next(-9, 10), random.Next(-9, 10)) * 0.1f,
                new Vector3(random.Next(-80, 80), random.Next(360), random.Next(360)), random.Next(5, 20) * 0.1f);

            var description = "";
            var targets = Enumerable.Range(0, 3).Select(i => Placed(Child(Chance(50) ? _avatar : objects[random.Next(objects.Count)], $"S{seed}T{i}"))).ToList();
            for (var i = 0; i < 2; i++)
            {
                // Modular Avatar leaves out the parents of the object from the conditions. They only matter while it shows, except for what stays in the world.
                var canFix = Chance(40);
                var moved = Placed(Child(canFix ? _avatar : objects[random.Next(objects.Count)], $"S{seed}M{i}"));
                for (var n = random.Next(1, 4); n > 0; n--)
                {
                    var go = objects[random.Next(objects.Count)];
                    if (go.GetComponent<ModularAvatarReactiveMove>() != null) continue;
                    var fix = canFix && Chance(50);
                    var target = Chance(10) ? null : targets[random.Next(targets.Count)];
                    var move = Move(go, moved, target, Chance(50) ? 0.1f : 0f, fix, !canFix && Chance(50), Chance(25));
                    move.SetsRotation = Chance(70);
                    description += $"{go.name}: moves {moved.name} (in {moved.transform.parent.name}) to {(fix ? "the world" : target != null ? target.name : "nothing")} in {move.TransitionTime} s, inverted {move.Inverted}, " +
                                   $"rotation {move.SetsRotation}, scale {move.SetsScale}\n";
                }
                targets.Add(moved); // the next one can go to this one
            }
            return description;
        }

        /// Enough frames for all the transitions to end.
        private static void Settle(MoveExpectations moves)
        {
            Solve();
            if (!moves.Any) return;
            var frames = Mathf.CeilToInt(0.1f / 6f * 12f / Time.deltaTime) + 3;
            for (var i = 0; i < frames; i++) MoveFrame();
        }

        private sealed class MoveExpectations
        {
            private readonly GameObject _avatar;
            private readonly Dictionary<Transform, Place> _authored;
            private readonly Dictionary<Transform, Place> _before;
            private readonly Dictionary<ExpectedProperty, Place> _fixed = new();

            public bool Any => _authored.Count > 0;

            public MoveExpectations(GameObject avatar, List<ExpectedProperty> properties, Dictionary<Transform, Place> authored)
            {
                _avatar = avatar;
                _authored = authored;
                _before = new Dictionary<Transform, Place>(authored);
            }

            /// The avatar goes elsewhere, and then the menu changes.
            public void BeforeStep(Random random)
            {
                if (!Any) return;
                _avatar.transform.SetPositionAndRotation(new Vector3(_before.Count, 0.3f, 2f) + _avatar.transform.position * 0.5f, _avatar.transform.rotation * Quaternion.Euler(0f, 50f, 0f));
                MoveFrame();
                foreach (var t in _authored.Keys) _before[t] = new Place(t);
            }

            /// Empty when the object is where Modular Avatar puts it.
            public string Check(ExpectedProperty property, object value)
            {
                var moved = (Transform)property.Target;
                var move = (ExpectedMove)value;
                if (move is not { Fix: true }) _fixed.Remove(property);
                else if (!_fixed.ContainsKey(property)) _fixed[property] = _before[moved];
                if (!moved.gameObject.activeInHierarchy) return "";

                var rest = _authored[moved];
                var place = move is { Fix: true } ? _fixed[property] : null;
                switch (property.Shape)
                {
                    case "Position":
                        var position = place?.WorldPosition ?? (move?.WhereTo != null ? move.WhereTo.position : rest.Parent.TransformPoint(rest.Position));
                        return Vector3.Distance(position, moved.position) < 5e-3f ? "" : $"expected{move} {position}, was {moved.position}";
                    case "Rotation":
                        var rotation = place?.WorldRotation ?? (move?.WhereTo != null ? move.WhereTo.rotation : rest.Parent.rotation * rest.Rotation);
                        return Quaternion.Angle(rotation, moved.rotation) < 0.5f ? "" : $"expected{move} {rotation.eulerAngles}, was {moved.rotation.eulerAngles}";
                    default:
                        var scale = move?.WhereTo != null ? move.WhereTo.lossyScale : Vector3.Scale(rest.Parent.lossyScale, rest.Scale);
                        return Vector3.Distance(scale, moved.lossyScale) < 5e-3f ? "" : $"expected{move} {scale}, was {moved.lossyScale}";
                }
            }
        }
    }
}
