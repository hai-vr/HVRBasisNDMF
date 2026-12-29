using System;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using Basis.Scripts.Constraints;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// World Fixed Object with the constraint solver of Basis: the object stays where it is in the world, whatever the avatar does.
    public partial class MAReactiveRuntimeTests
    {
        /// After the reactive components, as in the build.
        private void ConvertWorldFixed()
        {
            var assembly = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "HVR.Basis.NDMF.ModularAvatar");
            var type = assembly.GetType("HVR.Basis.NDMF.ModularAvatar.MAWorldFixedConverter", true);
            type.GetMethod("Convert").Invoke(System.Activator.CreateInstance(type, new object[] { _avatar }), null);
        }

        private void ConvertAndStartWithWorldFixed() => ConvertAndStart(worldFixed: true);

        private static void Solve() => BasisConstraintSystem.Complete(BasisConstraintSystem.Schedule());

        private static void AssertPose(Transform t, Vector3 position, Quaternion rotation, string message = "")
        {
            Assert.Less(Vector3.Distance(position, t.position), 1e-3f, $"position {t.position}, expected {position} {message}");
            Assert.Less(Quaternion.Angle(rotation, t.rotation), 0.1f, $"rotation {message}");
        }

        [Test]
        public void WorldFixedObject_StaysInPlace_WhileTheAvatarMoves()
        {
            var hand = Child(Child(_avatar, "Arm"), "Hand");
            hand.transform.localPosition = new Vector3(0.5f, 1f, 0f);
            var sign = Child(hand, "Sign");
            sign.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 2f), Quaternion.Euler(0f, 30f, 0f));
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var follower = Child(hand, "Follower");
            ConvertAndStartWithWorldFixed();

            var random = new System.Random(1);
            for (var step = 0; step < 50; step++)
            {
                _avatar.transform.SetPositionAndRotation(new Vector3(random.Next(-50, 50), random.Next(-5, 5), random.Next(-50, 50)),
                    Quaternion.Euler(random.Next(-40, 40), random.Next(360), random.Next(-40, 40)));
                hand.transform.localRotation = Quaternion.Euler(random.Next(360), 0f, 0f);
                Solve();
                AssertPose(sign.transform, new Vector3(0.5f, 1f, 2f), Quaternion.Euler(0f, 30f, 0f), $"step {step}");
                Assert.Greater(Vector3.Distance(follower.transform.position, sign.transform.position), 0.01f, "the rest of the avatar moves");
            }
        }

        [Test]
        public void WorldFixedObject_WhenTheAvatarLoadsAwayFromTheOrigin()
        {
            var sign = Child(_avatar, "Sign");
            sign.transform.localPosition = new Vector3(0f, 1f, 2f);
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            _avatar.transform.SetPositionAndRotation(new Vector3(100f, 3f, 20f), Quaternion.Euler(0f, 90f, 0f));
            ConvertAndStartWithWorldFixed();
            Solve();
            AssertPose(sign.transform, new Vector3(0f, 1f, 2f), Quaternion.identity, "the place it had relative to the avatar becomes its place in the world");
        }

        [Test]
        public void WorldFixedObject_StaysInPlace_WhenTheObjectAboveTheAvatarMoves()
        {
            // The local avatar is below the player object, which moves.
            var player = new GameObject("Player");
            _toDestroy.Add(player);
            _avatar.transform.SetParent(player.transform, false);
            var sign = Child(_avatar, "Sign");
            sign.transform.localPosition = Vector3.up;
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            ConvertAndStartWithWorldFixed();
            player.transform.SetPositionAndRotation(new Vector3(7f, 0f, 7f), Quaternion.Euler(0f, 45f, 0f));
            Solve();
            AssertPose(sign.transform, Vector3.up, Quaternion.identity);
        }

        [Test]
        public void WorldFixedObject_ScalesWithTheAvatar_AsTheConstraintOfModularAvatarDoes()
        {
            var sign = Child(_avatar, "Sign");
            sign.transform.localPosition = new Vector3(0f, 1f, 2f);
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            ConvertAndStartWithWorldFixed();
            _avatar.transform.localScale = Vector3.one * 1.5f;
            _avatar.transform.position = new Vector3(5f, 0f, 0f);
            Solve();
            AssertPose(sign.transform, new Vector3(0f, 1.5f, 3f), Quaternion.identity);
            Assert.Less(Vector3.Distance(Vector3.one * 1.5f, sign.transform.lossyScale), 1e-4f);
        }

        [Test]
        public void WorldFixedObject_TurnedOffAndOn_IsStillInPlace()
        {
            var sign = Child(_avatar, "Sign", false);
            sign.transform.localPosition = Vector3.forward;
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var item = Child(_avatar, "Hat");
            Menu(item);
            Toggle(item, sign, true);
            ConvertAndStartWithWorldFixed();
            Assert.IsFalse(sign.activeInHierarchy);

            for (var i = 0; i < 3; i++)
            {
                _avatar.transform.position = new Vector3(i * 3f, 0f, 1f);
                Set(AutoHat, 1f);
                Solve();
                Assert.IsTrue(sign.activeInHierarchy);
                AssertPose(sign.transform, Vector3.forward, Quaternion.identity);
                Set(AutoHat, 0f);
                Assert.IsFalse(sign.activeInHierarchy);
            }
        }

        [Test]
        public void WorldFixedObject_HidesWithItsOriginalParents([Values(false, true)] bool startsOn)
        {
            var outfit = Child(_avatar, "Outfit", startsOn);
            var bag = Child(outfit, "Bag");
            var sign = Child(bag, "Sign");
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var reference = Child(bag, "Reference"); // stays below its parents: the sign must always be in the same state
            var item = Child(_avatar, "Hat");
            Menu(item, isDefault: startsOn);
            Toggle(item, outfit, true);
            Toggle(item, outfit, false, true);
            var bagItem = Child(_avatar, "Bag item");
            Menu(bagItem, "HideBag");
            Toggle(bagItem, bag, false);
            // A chain: while the bag shows, it hides something else, which holds another fixed object.
            var other = Child(_avatar, "Other");
            var otherSign = Child(other, "Other sign");
            otherSign.AddComponent<ModularAvatarWorldFixedObject>();
            Toggle(bag, other, false);
            ConvertAndStartWithWorldFixed();

            var random = new System.Random(3);
            var states = new System.Collections.Generic.HashSet<(bool, bool)>();
            for (var step = 0; step < 40; step++)
            {
                Set(random.Next(2) == 0 ? AutoHat : "HideBag", random.Next(2));
                Frame();
                Assert.AreEqual(reference.activeInHierarchy, sign.activeInHierarchy, $"step {step}");
                Assert.AreEqual(other.activeInHierarchy, otherSign.activeInHierarchy, $"step {step}");
                Assert.AreEqual(!reference.activeInHierarchy, otherSign.activeInHierarchy, $"step {step}");
                states.Add((outfit.activeSelf, bag.activeSelf));
            }
            Assert.AreEqual(4, states.Count, "the test must go through all the states");
        }

        [Test]
        public void ReactiveComponentOnAWorldFixedObject_StillWorks()
        {
            var body = Grid(_avatar, "Body");
            var outfit = Child(_avatar, "Outfit", false);
            var sign = Child(outfit, "Sign");
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            Shape(sign, body, "Left", ShapeChangeType.Set, 80f);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Toggle(item, outfit, true);
            ConvertAndStartWithWorldFixed();
            Assert.AreEqual(0f, body.GetBlendShapeWeight(0));
            Set(AutoHat, 1f);
            Frame();
            Assert.AreEqual(80f, body.GetBlendShapeWeight(0), 0.01f);
            Set(AutoHat, 0f);
            Frame();
            Assert.AreEqual(0f, body.GetBlendShapeWeight(0), 0.01f);
        }
    }
}
