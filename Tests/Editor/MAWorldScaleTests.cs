using System.Linq;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.Constraints;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// World Scale Object: what the conversion makes. See MAWorldScaleRuntimeTests for the size of the objects when the avatar changes.
    public class MAWorldScaleTests
    {
        private MAFixture _f;

        [SetUp] public void SetUp() => _f = new MAFixture();
        [TearDown] public void TearDown() => _f.TearDown();

        private static MAWorldScaleConverter Convert(GameObject avatar)
        {
            var converter = new MAWorldScaleConverter(avatar);
            converter.Convert();
            return converter;
        }

        private static void AssertConstraint(GameObject go)
        {
            var constraint = go.GetComponents<BasisScaleConstraint>().Single();
            Assert.AreEqual(1, constraint.sourceCount);
            var source = constraint.GetSource(0);
            Assert.AreEqual(1f, source.weight);
            Assert.IsTrue(EditorUtility.IsPersistent(source.sourceTransform), "a prefab, which never changes");
            Assert.AreEqual(Vector3.one, source.sourceTransform.lossyScale);
            Assert.AreEqual(1f, constraint.weight);
            Assert.AreEqual(Vector3.one, constraint.scaleOffset);
            Assert.IsTrue(constraint.constraintActive);
            Assert.IsNull(go.GetComponent<ModularAvatarWorldScaleObject>());
        }

        [Test]
        public void Object_GetsAScaleConstraint_AndStaysWhereItIs()
        {
            var avatar = _f.Avatar();
            var hand = MAFixture.Child(avatar, "Hand");
            var phone = MAFixture.Child(hand, "Phone", false);
            phone.AddComponent<ModularAvatarWorldScaleObject>();
            var other = MAFixture.Child(hand, "Other");

            Assert.IsEmpty(Convert(avatar).Report.Messages);

            AssertConstraint(phone);
            Assert.AreSame(hand.transform, phone.transform.parent);
            Assert.IsNull(other.GetComponent<BasisScaleConstraint>());
        }

        [Test]
        public void OnTheRootOfTheAvatar_IsIgnoredWithAWarning()
        {
            var avatar = _f.Avatar();
            avatar.AddComponent<ModularAvatarWorldScaleObject>();
            Assert.AreEqual(MAReactiveSeverity.Warning, Convert(avatar).Report.Messages.Single().Severity);
            Assert.IsNull(avatar.GetComponent<BasisScaleConstraint>());
            Assert.IsNull(avatar.GetComponent<ModularAvatarWorldScaleObject>());
        }

        [Test]
        public void ThroughNDMF_WithWorldFixedObject()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            var hand = MAFixture.Child(avatar, "Hand");
            var phone = MAFixture.Child(hand, "Phone");
            phone.AddComponent<BoxCollider>();
            phone.AddComponent<ModularAvatarWorldScaleObject>();
            var sign = MAFixture.Child(hand, "Sign");
            sign.AddComponent<BoxCollider>();
            sign.AddComponent<ModularAvatarWorldScaleObject>();
            sign.AddComponent<ModularAvatarWorldFixedObject>();

            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);

            AssertConstraint(phone);
            AssertConstraint(sign);
            Assert.AreSame(avatar.transform.Find(MAWorldFixedConverter.WorldRootName), sign.transform.parent);
        }
    }
}
