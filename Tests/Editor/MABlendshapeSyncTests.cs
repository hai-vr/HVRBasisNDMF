using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// Blendshape Sync, for Shape Changers and for the Vixxy controls that the avatar already has. See MABlendshapeSyncRuntimeTests for the weights while they change.
    public class MABlendshapeSyncTests
    {
        private MAFixture _f;
        private GameObject _avatar;
        private SkinnedMeshRenderer _body, _shirt, _scarf;

        [SetUp]
        public void SetUp()
        {
            _f = new MAFixture();
            _avatar = _f.Avatar();
            _body = _f.GridRenderer(_avatar, "Body");
            _shirt = _f.GridRenderer(_avatar, "Shirt");
            _scarf = _f.GridRenderer(_avatar, "Scarf");
        }

        [TearDown] public void TearDown() => _f.TearDown();

        private static void Sync(SkinnedMeshRenderer follower, SkinnedMeshRenderer source, string shape, string local = "", params (float from, float to)[] curve)
        {
            if (!follower.TryGetComponent<ModularAvatarBlendshapeSync>(out var sync)) sync = follower.gameObject.AddComponent<ModularAvatarBlendshapeSync>();
            sync.Bindings.Add(new BlendshapeBinding
            {
                ReferenceMesh = MAFixture.Ref(source.gameObject), Blendshape = shape, LocalBlendshape = local,
                RemapCurveIsValid = curve.Length > 0, RemapCurve = new AnimationCurve(curve.Select(k => new Keyframe(k.from, k.to)).ToArray()),
            });
        }

        private HVRVixxyControl Control(HVRVixxyProperty<float> property, params GameObject[] targets)
        {
            var control = MAFixture.Child(_avatar, "Control").AddComponent<HVRVixxyControl>();
            control.choices = property.choices.Select((_, i) => new HVRVixxyChoiceControl { title = $"{i}", value = i }).ToArray();
            control.subjects = new[] { new HVRVixxySubject { targets = targets, properties = new List<HVRVixxyPropertyBase> { property } } };
            return control;
        }

        private static HVRVixxyPropertyFloat Shape(string name, params float[] choices) => new()
        {
            fullClassName = typeof(SkinnedMeshRenderer).FullName, variant = HVRVixxyPropertyVariant.BlendShape, propertyName = name, choices = choices,
        };

        private MAReactiveConverter Convert()
        {
            var converter = new MAReactiveConverter(_avatar, asset => _f.ToDestroy.Add(asset));
            converter.Convert();
            return converter;
        }

        private static float Weight(SkinnedMeshRenderer renderer, string shape) => renderer.GetBlendShapeWeight(renderer.sharedMesh.GetBlendShapeIndex(shape));

        private static HVRVixxyPropertyFloat PropertyOf(HVRVixxyControl control, SkinnedMeshRenderer renderer, string shape) => (HVRVixxyPropertyFloat)control.subjects
            .Where(s => s.targets.Contains(renderer.gameObject)).SelectMany(s => s.properties).SingleOrDefault(p => p.propertyName == shape);

        [Test]
        public void Control_AlsoChangesTheSyncedShape_WithTheCurveAndTheOpacities()
        {
            Sync(_shirt, _body, "Size", "Left", (0f, 10f), (100f, 60f));
            var property = Shape("Size", 0f, 50f, 100f);
            property.opacities = new[] { 0f, 0.5f, 1f };
            var control = Control(property, _body.gameObject);

            Convert();

            var synced = PropertyOf(control, _shirt, "Left");
            CollectionAssert.AreEqual(new[] { 10f, 35f, 60f }, synced.choices);
            CollectionAssert.AreEqual(new[] { 0f, 0.5f, 1f }, synced.opacities);
            Assert.AreNotSame(property.opacities, synced.opacities);
            Assert.AreEqual(HVRVixxyPropertyVariant.BlendShape, synced.variant);
            CollectionAssert.AreEqual(new[] { 0f, 50f, 100f }, PropertyOf(control, _body, "Size").choices, "the original is not changed");
            Assert.AreEqual(2, control.subjects.Length);
        }

        [Test]
        public void Curve_WithSeveralKeys_AndOutsideOfThem()
        {
            Sync(_shirt, _body, "Size", "", (0f, 0f), (50f, 100f), (100f, 0f));
            var control = Control(Shape("Size", -10f, 0f, 25f, 50f, 75f, 100f, 110f), _body.gameObject);
            Convert();
            CollectionAssert.AreEqual(new[] { -20f, 0f, 50f, 100f, 50f, 0f, -20f }, PropertyOf(control, _shirt, "Size").choices);
        }

        [Test]
        public void Control_GoesThroughSeveralSyncs_AndEndsWithLoops()
        {
            Sync(_shirt, _body, "Size", "", (0f, 0f), (100f, 50f));
            Sync(_scarf, _shirt, "Size", "Left", (0f, 100f), (100f, 0f));
            Sync(_body, _scarf, "Left", "Size");
            var control = Control(Shape("Size", 0f, 100f), _body.gameObject);
            Convert();
            CollectionAssert.AreEqual(new[] { 0f, 50f }, PropertyOf(control, _shirt, "Size").choices);
            CollectionAssert.AreEqual(new[] { 100f, 50f }, PropertyOf(control, _scarf, "Left").choices);
            CollectionAssert.AreEqual(new[] { 0f, 100f }, PropertyOf(control, _body, "Size").choices);
        }

        [Test]
        public void ControlThatChangesTheSyncedShapeItself_IsNotChanged([Values(false, true)] bool everything)
        {
            Sync(_shirt, _body, "Size", "", (0f, 0f), (100f, 50f));
            var control = Control(Shape("Size", 0f, 100f), _body.gameObject, _shirt.gameObject);
            if (everything) control.subjects[0].selection = HVRVixxySelection.Everything;
            Convert();
            Assert.AreEqual(1, control.subjects.Length);
            Assert.AreEqual(1, control.subjects[0].properties.Count);
        }

        [Test]
        public void OtherShapesAndOtherControls_AreNotChanged()
        {
            Sync(_shirt, _body, "Size");
            Sync(_shirt, _body, "Missing", "Left");
            var other = Control(Shape("Left", 0f, 100f), _body.gameObject);
            var follower = Control(Shape("Size", 0f, 100f), _shirt.gameObject);
            Convert();
            Assert.AreEqual(1, other.subjects.Length);
            Assert.AreEqual(1, follower.subjects.Length, "a sync goes one way");
        }

        [Test]
        public void StartingWeight_FollowsTheSource()
        {
            Sync(_shirt, _body, "Size", "", (0f, 10f), (100f, 60f));
            Sync(_scarf, _shirt, "Size", "Left");
            _body.SetBlendShapeWeight(_body.sharedMesh.GetBlendShapeIndex("Size"), 40f);
            Convert();
            Assert.AreEqual(30f, Weight(_shirt, "Size"), 1e-4f);
            Assert.AreEqual(30f, Weight(_scarf, "Left"), 1e-4f);
        }

        [Test]
        public void ShapeChanger_UsesTheCurve([Values(false, true)] bool toggled)
        {
            Sync(_shirt, _body, "Size", "", (0f, 10f), (100f, 60f));
            var changer = MAFixture.Child(_avatar, "Changer");
            if (toggled) MAFixture.Toggle(changer);
            MAFixture.ShapeChanger(changer, _body, "Size", ShapeChangeType.Set, 60f);

            var converter = Convert();

            if (toggled) CollectionAssert.AreEqual(new[] { 40f, 40f }, PropertyOf(converter.GeneratedControls.Single(), _shirt, "Size").choices);
            Assert.AreEqual(toggled ? 10f : 40f, Weight(_shirt, "Size"), 1e-4f);
        }

        [Test]
        public void ShapeChangerOfTheSyncedShapeItself_Wins()
        {
            Sync(_shirt, _body, "Size");
            _body.SetBlendShapeWeight(_body.sharedMesh.GetBlendShapeIndex("Size"), 40f);
            MAFixture.ShapeChanger(MAFixture.Child(_avatar, "Changer"), _shirt, "Size", ShapeChangeType.Set, 70f);
            Convert();
            Assert.AreEqual(70f, Weight(_shirt, "Size"), 1e-4f);
        }
    }
}
