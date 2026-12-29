using System;
using System.Collections.Generic;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// Visible Head Accessory with the constraint solver of Basis, while the head moves.
    public partial class MAReactiveRuntimeTests
    {
        private void ConvertAndStartWithVisibleHead(GameObject head)
        {
            ConvertAndStart(thenConvert: () =>
            {
                var type = TypeOf("HVR.Basis.NDMF.ModularAvatar", "HVR.Basis.NDMF.ModularAvatar.MAVisibleHeadConverter");
                var converter = System.Activator.CreateInstance(type, new object[] { _avatar, head.transform, new List<Transform>(), null });
                type.GetMethod("Convert").Invoke(converter, null);
            });
        }

        [Test]
        public void VisibleHeadAccessory_FollowsTheHead_InFirstPersonAndNot()
        {
            var neck = At(Child(_avatar, "Neck"), new Vector3(0f, 1.4f, 0f));
            var head = At(Child(neck, "Head"), new Vector3(0f, 0.1f, 0f), default, 1.2f);
            var hair = At(Child(head, "Hair"), new Vector3(0f, 0.2f, 0f), new Vector3(20f, 0f, 0f), 0.8f);
            var hat = At(Child(hair, "Hat"), new Vector3(0f, 0.1f, 0.1f), new Vector3(0f, 45f, 0f), 1.5f);
            var reference = At(Child(hair, "Reference"), hat.transform.localPosition, new Vector3(0f, 45f, 0f), 1.5f); // stays in the head
            hat.AddComponent<ModularAvatarVisibleHeadAccessory>();
            ConvertAndStartWithVisibleHead(head);

            var random = new System.Random(1);
            for (var step = 0; step < 60; step++)
            {
                At(_avatar, new Vector3(random.Next(-20, 20), 0f, random.Next(-20, 20)), new Vector3(0f, random.Next(360), 0f), random.Next(5, 20) * 0.1f);
                neck.transform.localRotation = Quaternion.Euler(random.Next(-30, 30), random.Next(-30, 30), 0f);
                head.transform.localRotation = Quaternion.Euler(random.Next(-40, 40), random.Next(-70, 70), random.Next(-20, 20));
                head.transform.localPosition = new Vector3(0f, 0.1f + random.Next(5) * 0.01f, 0f);

                head.transform.localScale = Vector3.one * 1.2f;
                var (position, rotation, scale) = (reference.transform.position, reference.transform.rotation, reference.transform.lossyScale);
                if (step % 3 != 0) head.transform.localScale = Vector3.zero;
                Solve();
                AssertPose(hat.transform, position, rotation, $"step {step}");
                Assert.Less(Vector3.Distance(scale, hat.transform.lossyScale), 1e-3f, $"step {step}");
                head.transform.localScale = step % 2 == 0 ? Vector3.zero : Vector3.one * 1.2f; // Basis changes it again for each camera
                AssertPose(hat.transform, position, rotation, $"step {step}, for another camera");
                Assert.Less(Vector3.Distance(scale, hat.transform.lossyScale), 1e-3f, $"step {step}");
            }
        }

        [Test]
        public void VisibleHeadAccessory_HidesWithItsOriginalParents([Values(false, true)] bool startsOn)
        {
            var head = Child(Child(_avatar, "Neck"), "Head");
            var hair = Child(head, "Hair", startsOn);
            var bun = Child(hair, "Bun");
            var clip = Child(bun, "Clip");
            clip.AddComponent<ModularAvatarVisibleHeadAccessory>();
            var reference = Child(bun, "Reference");
            var item = Child(_avatar, "Hat");
            Menu(item, isDefault: startsOn);
            Toggle(item, hair, true);
            Toggle(item, hair, false, true);
            var bunItem = Child(_avatar, "Bun item");
            Menu(bunItem, "HideBun");
            Toggle(bunItem, bun, false);
            ConvertAndStartWithVisibleHead(head);

            var random = new System.Random(3);
            var states = new HashSet<(bool, bool)>();
            for (var step = 0; step < 40; step++)
            {
                Set(random.Next(2) == 0 ? AutoHat : "HideBun", random.Next(2));
                Frame();
                Assert.AreEqual(reference.activeInHierarchy, clip.activeInHierarchy, $"step {step}");
                states.Add((hair.activeSelf, bun.activeSelf));
            }
            Assert.AreEqual(4, states.Count, "the test must go through all the states");
        }
    }
}
