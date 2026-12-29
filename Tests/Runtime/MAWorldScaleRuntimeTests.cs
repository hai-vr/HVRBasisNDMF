using System;
using System.Linq;
using Basis.Scripts.BasisSdk.Constraints;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// World Scale Object with the constraint solver of Basis: the size of the object in the world is always the same.
    public partial class MAReactiveRuntimeTests
    {
        /// After World Fixed Object, as in the build.
        private void ConvertAndStartWithWorldScale()
        {
            ConvertAndStart(worldFixed: true);
            _avatar.SetActive(false);
            var type = TypeOf("HVR.Basis.NDMF.ModularAvatar", "HVR.Basis.NDMF.ModularAvatar.MAWorldScaleConverter");
            type.GetMethod("Convert").Invoke(System.Activator.CreateInstance(type, new object[] { _avatar }), null);
            _avatar.SetActive(true);
        }

        private static void AssertScale(float expected, GameObject o, string message = "") =>
            Assert.Less(Vector3.Distance(Vector3.one * expected, o.transform.lossyScale), 1e-3f, $"scale {o.transform.lossyScale}, expected {expected} {message}");

        [Test]
        public void WorldScaleObject_KeepsItsSize_AndFollowsItsParent()
        {
            var hand = Child(Child(_avatar, "Arm"), "Hand");
            var phone = At(Child(hand, "Phone"), new Vector3(0f, 0.2f, 0f), new Vector3(10f, 0f, 0f), 0.5f);
            phone.AddComponent<ModularAvatarWorldScaleObject>();
            var screen = At(Child(phone, "Screen"), Vector3.zero, default, 0.3f);
            var other = Child(hand, "Other");
            ConvertAndStartWithWorldScale();
            Solve();
            AssertScale(1f, phone, "whatever its own scale was, as in Modular Avatar");

            var random = new System.Random(1);
            for (var step = 0; step < 50; step++)
            {
                var (avatarScale, handScale) = (random.Next(2, 40) * 0.1f, random.Next(2, 30) * 0.1f);
                At(_avatar, new Vector3(random.Next(-50, 50), 0f, random.Next(-50, 50)), new Vector3(0f, random.Next(360), 0f), avatarScale);
                At(hand, new Vector3(0.5f, 1f, 0f), new Vector3(random.Next(360), random.Next(360), 0f), handScale);
                Solve();
                AssertScale(1f, phone, $"step {step}");
                AssertScale(0.3f, screen, "what is inside keeps its scale relative to the object");
                AssertScale(avatarScale * handScale, other, "the rest changes");
                AssertPose(phone.transform, hand.transform.TransformPoint(new Vector3(0f, 0.2f, 0f)), hand.transform.rotation * Quaternion.Euler(10f, 0f, 0f), "still held");
            }
        }

        [Test]
        public void WorldScaleObject_FixedToTheWorld_KeepsItsSizeToo()
        {
            var sign = Child(Child(_avatar, "Hand"), "Sign");
            sign.transform.localPosition = Vector3.forward;
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            sign.AddComponent<ModularAvatarWorldScaleObject>();
            ConvertAndStartWithWorldScale();
            for (var step = 1; step < 5; step++)
            {
                _avatar.transform.position = new Vector3(step * 3f, 0f, 1f);
                Solve();
                AssertPose(sign.transform, Vector3.forward, Quaternion.identity);
                AssertScale(1f, sign);
            }
            _avatar.transform.localScale = Vector3.one * 2f;
            Solve();
            AssertScale(1f, sign);
        }

        [Test]
        public void WorldScaleObject_InsideAnother()
        {
            var outer = Child(_avatar, "Outer");
            outer.AddComponent<ModularAvatarWorldScaleObject>();
            var inner = At(Child(At(Child(outer, "Between"), Vector3.zero, default, 3f), "Inner"), Vector3.zero, default, 2f);
            inner.AddComponent<ModularAvatarWorldScaleObject>();
            ConvertAndStartWithWorldScale();
            foreach (var scale in new[] { 1f, 2f, 0.4f })
            {
                _avatar.transform.localScale = Vector3.one * scale;
                Solve();
                Solve(); // the size of the outer one is known one frame later, as there is an object between them
                AssertScale(1f, outer);
                AssertScale(1f, inner);
            }
        }

        [Test]
        public void WorldScaleObject_TurnedOffAndOn()
        {
            var phone = Child(_avatar, "Phone", false);
            phone.AddComponent<ModularAvatarWorldScaleObject>();
            var item = Child(_avatar, "Hat");
            Menu(item);
            Toggle(item, phone, true);
            ConvertAndStartWithWorldScale();
            for (var i = 1; i < 4; i++)
            {
                _avatar.transform.localScale = Vector3.one * (i * 0.7f);
                SetAndSolve(AutoHat, 1f);
                Assert.IsTrue(phone.activeInHierarchy);
                AssertScale(1f, phone);
                SetAndSolve(AutoHat, 0f);
                Assert.IsFalse(phone.activeInHierarchy);
            }
        }

        [Test]
        public void WorldScaleObject_MovedByAReactiveMove_KeepsItsSize()
        {
            var phone = Child(_avatar, "Phone");
            phone.AddComponent<ModularAvatarWorldScaleObject>();
            var hand = At(Child(_avatar, "Hand"), Vector3.up, new Vector3(0f, 90f, 0f), 3f);
            var item = Child(_avatar, "Hat");
            Menu(item);
            Move(item, phone, hand, scale: true);
            ConvertAndStartWithWorldScale();
            Assert.AreEqual(1, phone.GetComponents<BasisScaleConstraint>().Length);
            _avatar.transform.localScale = Vector3.one * 2f;
            foreach (var on in new[] { 0f, 1f, 0f })
            {
                SetAndSolve(AutoHat, on);
                AssertScale(1f, phone);
                AssertPose(phone.transform, on * 2f * Vector3.up, Quaternion.Euler(0f, on * 90f, 0f));
            }
        }
    }
}
