using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.PlayTests
{
    /// Blendshape Sync with several Vixxy controls that the avatar already has.
    public partial class MAReactiveRuntimeTests
    {
        [Test]
        public void BlendshapeSync_FollowsTheVixxyControls_AtEveryValue()
        {
            var body = Grid(_avatar, "Body");
            var shirt = Grid(_avatar, "Shirt");
            body.SetBlendShapeWeight(1, 20f);
            shirt.gameObject.AddComponent<ModularAvatarBlendshapeSync>().Bindings.Add(new BlendshapeBinding
            {
                ReferenceMesh = Ref(body.gameObject), Blendshape = "Size", LocalBlendshape = "Left",
                RemapCurveIsValid = true, RemapCurve = new AnimationCurve(new Keyframe(0f, 90f), new Keyframe(100f, 10f)),
            });
            // The first one has priority, as much as its opacity.
            Control("SyncFirst", new[] { 0f, 1f }, new[] { 70f, 30f }, new[] { 0f, 1f });
            Control("SyncSecond", new[] { 0f, 0.5f, 1f }, new[] { 0f, 80f, 100f }, new[] { 0f, 1f, 1f });
            ConvertAndStart();

            var random = new System.Random(1);
            var seen = new HashSet<float>();
            for (var step = 0; step < 100; step++)
            {
                AcquisitionSubmit(random.Next(2) == 0 ? "SyncFirst" : "SyncSecond", random.Next(3) == 0 ? random.Next(2) : (float)random.NextDouble());
                Frame();
                var weight = body.GetBlendShapeWeight(1);
                Assert.AreEqual(90f - weight * 0.8f, shirt.GetBlendShapeWeight(0), 0.01f, $"step {step}, body {weight}");
                seen.Add(Mathf.Round(weight));
            }
            Assert.Greater(seen.Count, 20, "the test must go through many weights");

            void Control(string address, float[] values, float[] weights, float[] opacities)
            {
                var control = Child(_avatar, address).AddComponent<HVRVixxyControl>();
                control.address = new HVRAddressSelector { path = address };
                control.networked = false;
                control.choices = values.Select(v => new HVRVixxyChoiceControl { title = $"{v}", value = v }).ToArray();
                control.subjects = new[]
                {
                    new HVRVixxySubject
                    {
                        targets = new[] { body.gameObject },
                        properties = new List<HVRVixxyPropertyBase>
                        {
                            new HVRVixxyPropertyFloat
                            {
                                fullClassName = typeof(SkinnedMeshRenderer).FullName, variant = HVRVixxyPropertyVariant.BlendShape, propertyName = "Size",
                                choices = weights, opacities = opacities,
                            },
                        },
                    },
                };
            }
        }
    }
}
