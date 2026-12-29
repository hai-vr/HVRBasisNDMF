using System;
using System.Linq;
using System.Reflection;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.Constraints;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// World Fixed Object: what the conversion makes. See MAWorldFixedRuntimeTests for where the objects are when the avatar moves.
    public class MAWorldFixedTests
    {
        private MAFixture _f;

        [SetUp] public void SetUp() => _f = new MAFixture();
        [TearDown] public void TearDown() => _f.TearDown();

        private static MAWorldFixedConverter Convert(GameObject avatar)
        {
            var converter = new MAWorldFixedConverter(avatar);
            converter.Convert();
            return converter;
        }

        private static Transform WorldRoot(GameObject avatar) => avatar.transform.Find(MAWorldFixedConverter.WorldRootName);

        private static HVRVixxyControl Control(GameObject avatar, string name, GameObject target, bool active)
        {
            var control = MAFixture.Child(avatar, name).AddComponent<HVRVixxyControl>();
            control.choices = new[] { new HVRVixxyChoiceControl { value = 0f }, new HVRVixxyChoiceControl { value = 1f } };
            control.activations = new[]
            {
                new HVRVixxyActivation { component = target.transform, threshold = ActivationThreshold.Strict, choices = new[] { active, active }, opacities = new[] { 0f, 1f } }
            };
            return control;
        }

        [Test]
        public void NoComponent_ChangesNothing()
        {
            var avatar = _f.Avatar();
            MAFixture.Child(avatar, "Hat");
            Convert(avatar);
            Assert.AreEqual(1, avatar.transform.childCount);
        }

        [Test]
        public void Object_MovesBelowAConstrainedRoot_AndKeepsItsPose()
        {
            var avatar = _f.Avatar();
            avatar.transform.SetPositionAndRotation(new Vector3(3f, 1f, -2f), Quaternion.Euler(0f, 40f, 0f));
            var arm = MAFixture.Child(avatar, "Arm");
            arm.transform.localPosition = new Vector3(0.5f, 1.2f, 0f);
            arm.transform.localScale = Vector3.one * 2f;
            var sign = MAFixture.Child(arm, "Sign");
            sign.transform.SetLocalPositionAndRotation(new Vector3(0f, 0f, 1f), Quaternion.Euler(10f, 20f, 30f));
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var (position, rotation, scale) = (sign.transform.position, sign.transform.rotation, sign.transform.lossyScale);

            Assert.IsEmpty(Convert(avatar).Report.Messages);

            var root = WorldRoot(avatar);
            Assert.AreSame(root, sign.transform.parent);
            Assert.Less(Vector3.Distance(position, sign.transform.position), 1e-4f);
            Assert.Less(Quaternion.Angle(rotation, sign.transform.rotation), 0.05f);
            Assert.Less(Vector3.Distance(scale, sign.transform.lossyScale), 1e-4f);
            Assert.IsNull(sign.GetComponent<ModularAvatarWorldFixedObject>());

            var constraint = root.GetComponent<BasisParentConstraint>();
            Assert.AreEqual(1, constraint.sourceCount);
            var source = constraint.GetSource(0).sourceTransform;
            Assert.IsTrue(EditorUtility.IsPersistent(source), "a prefab, which never moves");
            Assert.AreEqual(Vector3.zero, source.position);
            Assert.AreEqual(Quaternion.identity, source.rotation);
            Assert.AreEqual(1f, constraint.weight);
            Assert.IsTrue(constraint.constraintActive);
            CollectionAssert.AreEqual(new[] { Vector3.zero }, constraint.translationOffsets);
            CollectionAssert.AreEqual(new[] { Vector3.zero }, constraint.rotationOffsets);
        }

        [Test]
        public void SeveralObjects_ShareTheRoot_AndHaveUniqueNames()
        {
            var avatar = _f.Avatar();
            var objects = new[] { "Left", "Right" }.Select(side => MAFixture.Child(MAFixture.Child(avatar, side), "Sign")).ToArray();
            foreach (var o in objects) o.AddComponent<ModularAvatarWorldFixedObject>();
            Convert(avatar);
            Assert.AreEqual(1, avatar.GetComponentsInChildren<BasisParentConstraint>(true).Length);
            Assert.IsTrue(objects.All(o => o.transform.parent == WorldRoot(avatar)));
            Assert.AreNotEqual(objects[0].name, objects[1].name);
        }

        [Test]
        public void ObjectInsideAnotherFixedObject_GetsToTheRootToo()
        {
            var avatar = _f.Avatar();
            var outer = MAFixture.Child(avatar, "Outer");
            var inner = MAFixture.Child(MAFixture.Child(outer, "Between"), "Inner");
            outer.AddComponent<ModularAvatarWorldFixedObject>();
            inner.AddComponent<ModularAvatarWorldFixedObject>();
            Convert(avatar);
            Assert.AreSame(WorldRoot(avatar), outer.transform.parent);
            Assert.AreSame(WorldRoot(avatar), inner.transform.parent);
        }

        [Test]
        public void OnTheAvatarRoot_IsIgnoredWithAWarning()
        {
            var avatar = _f.Avatar();
            avatar.AddComponent<ModularAvatarWorldFixedObject>();
            Assert.AreEqual(1, Convert(avatar).Report.Messages.Count);
            Assert.IsNull(WorldRoot(avatar));
        }

        [Test]
        public void ToggledParents_GetStandIns_ToggledByTheSameControls()
        {
            var avatar = _f.Avatar();
            var outfit = MAFixture.Child(avatar, "Outfit", false);
            var still = MAFixture.Child(outfit, "Never toggled");
            var bag = MAFixture.Child(still, "Bag");
            var first = MAFixture.Child(bag, "First");
            var second = MAFixture.Child(outfit, "Second");
            first.AddComponent<ModularAvatarWorldFixedObject>();
            second.AddComponent<ModularAvatarWorldFixedObject>();
            var showOutfit = Control(avatar, "Show outfit", outfit, true);
            var hideOutfit = Control(avatar, "Hide outfit", outfit, false);
            var hideBag = Control(avatar, "Hide bag", bag, false);
            var toggleFirst = Control(avatar, "Toggle first", first, true);

            Convert(avatar);

            var root = WorldRoot(avatar);
            Assert.AreEqual(1, root.childCount, "one stand-in for the outfit");
            var outfitStandIn = root.GetChild(0);
            Assert.IsFalse(outfitStandIn.gameObject.activeSelf, "starts in the state of the outfit");
            Assert.AreSame(outfitStandIn, second.transform.parent);
            var bagStandIn = first.transform.parent;
            Assert.AreSame(outfitStandIn, bagStandIn.parent, "the object that is never toggled has no stand-in");
            Assert.IsTrue(bagStandIn.gameObject.activeSelf);

            foreach (var (control, original, standIn) in new[] { (showOutfit, outfit, outfitStandIn), (hideOutfit, outfit, outfitStandIn), (hideBag, bag, bagStandIn) })
            {
                Assert.AreEqual(2, control.activations.Length, control.name);
                Assert.AreSame(original.transform, control.activations[0].component);
                Assert.AreSame(standIn, control.activations[1].component);
                CollectionAssert.AreEqual(control.activations[0].choices, control.activations[1].choices);
                CollectionAssert.AreEqual(control.activations[0].opacities, control.activations[1].opacities);
                Assert.AreEqual(control.activations[0].threshold, control.activations[1].threshold);
                Assert.AreNotSame(control.activations[0].choices, control.activations[1].choices);
            }
            Assert.AreEqual(1, toggleFirst.activations.Length, "the object itself moved: its own toggle still refers to it");
        }

        /// Modular Avatar's own processor also compiles without the VRChat SDK (with the constraint of Unity), but it is only used for VRChat.
        [Test]
        public void Hierarchy_IsTheOneModularAvatarMakes([NUnit.Framework.Range(0, 19)] int seed)
        {
            var ours = RandomAvatar(seed);
            var theirs = RandomAvatar(seed);

            Convert(ours);
            RunModularAvatar(theirs);

            var ourObjects = ours.GetComponentsInChildren<BoxCollider>(true).ToDictionary(c => c.size.x, c => c.transform);
            var theirObjects = theirs.GetComponentsInChildren<BoxCollider>(true).ToDictionary(c => c.size.x, c => c.transform);
            Assert.AreEqual(theirObjects.Count, ourObjects.Count);
            Assert.AreEqual(theirs.GetComponentsInChildren<Transform>(true).Length, ours.GetComponentsInChildren<Transform>(true).Length);
            foreach (var (id, their) in theirObjects)
            {
                var our = ourObjects[id];
                Assert.AreEqual(Id(their.parent), Id(our.parent), $"parent of object {id}");
                Assert.Less(Vector3.Distance(their.localPosition, our.localPosition), 1e-4f, $"position of object {id}");
                Assert.Less(Quaternion.Angle(their.localRotation, our.localRotation), 0.05f, $"rotation of object {id}");
                Assert.Less(Vector3.Distance(their.localScale, our.localScale), 1e-4f, $"scale of object {id}");
                Assert.AreEqual(their.gameObject.activeSelf, our.gameObject.activeSelf);
            }
            Assert.IsEmpty(ours.GetComponentsInChildren<ModularAvatarWorldFixedObject>(true));
        }

        private static string Id(Transform t) => t.TryGetComponent<BoxCollider>(out var box) ? box.size.x.ToString() : t.name;

        private GameObject RandomAvatar(int seed)
        {
            var random = new System.Random(seed);
            float Next(float range) => (float)(random.NextDouble() * 2 - 1) * range;
            var avatar = _f.Avatar();
            var objects = new System.Collections.Generic.List<GameObject> { avatar };
            for (var i = 0; i < 15; i++)
            {
                var o = MAFixture.Child(objects[random.Next(objects.Count)], $"Object {i}", random.Next(4) != 0);
                o.transform.SetLocalPositionAndRotation(new Vector3(Next(1f), Next(1f), Next(1f)), Quaternion.Euler(Next(90f), Next(180f), Next(180f)));
                o.transform.localScale = Vector3.one * (1f + Next(0.5f));
                o.AddComponent<BoxCollider>().size = Vector3.one * (i + 1); // which object it is
                if (i == 3 || random.Next(4) == 0) o.AddComponent<ModularAvatarWorldFixedObject>();
                objects.Add(o);
            }
            return avatar;
        }

        private static void RunModularAvatar(GameObject avatar)
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var assembly = AppDomain.CurrentDomain.GetAssemblies().First(a => a.GetName().Name == "nadena.dev.modular-avatar.core.editor");
            var context = new BuildContext(avatar, null);
            context.ActivateExtensionContextRecursive(typeof(AnimatorServicesContext));
            var maContext = assembly.GetType("nadena.dev.modular_avatar.core.editor.BuildContext", true).GetConstructors(any)
                .First(c => c.GetParameters().Length == 1 && c.GetParameters()[0].ParameterType == typeof(BuildContext)).Invoke(new object[] { context });
            var type = assembly.GetType("nadena.dev.modular_avatar.core.editor.WorldFixedObjectProcessor", true);
            type.GetMethod("Process", any, null, new[] { maContext.GetType() }, null).Invoke(System.Activator.CreateInstance(type, true), new[] { maContext });
        }

        [Test]
        public void ThroughNDMF_WithAMenuItem_AndAToggledParent()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            var outfit = MAFixture.Child(avatar, "Outfit", false);
            var sign = MAFixture.Child(outfit, "Sign");
            sign.AddComponent<BoxCollider>(); // Modular Avatar removes the objects that have nothing
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var menu = MAFixture.Child(avatar, "Menu");
            MAFixture.Toggle(menu);
            MAFixture.ObjectToggle(menu, outfit, true);

            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);

            var root = WorldRoot(avatar);
            Assert.NotNull(root, "the component is still there when the pass runs");
            Assert.AreEqual(1, root.GetComponent<BasisParentConstraint>().sourceCount);
            Assert.AreSame(root, sign.transform.parent.parent);
            Assert.IsFalse(sign.activeInHierarchy);
            Assert.IsTrue(avatar.GetComponentsInChildren<HVRVixxyControl>(true)
                .Any(c => c.activations != null && c.activations.Any(a => a.component == sign.transform.parent)), "toggled with the outfit");
        }

        /// The object is moved by Bone Proxy after the conversion: its rest must follow. The Reactive Move and World Fixed Object share the world root.
        [Test]
        public void ThroughNDMF_ReactiveMove_OnAnObjectThatIsMovedDuringTheBuild()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            avatar.AddComponent<Animator>(); // Bone Proxy ignores its target without one
            var hand = MAFixture.Child(avatar, "Hand");
            hand.transform.localPosition = Vector3.right;
            var sword = MAFixture.Child(avatar, "Sword");
            sword.transform.localPosition = Vector3.up;
            sword.AddComponent<BoxCollider>();
            var proxy = sword.AddComponent<ModularAvatarBoneProxy>();
            proxy.target = hand.transform;
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var sign = MAFixture.Child(avatar, "Sign");
            sign.AddComponent<BoxCollider>();
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            var menu = MAFixture.Child(avatar, "Menu");
            MAFixture.Toggle(menu);
            var move = menu.AddComponent<ModularAvatarReactiveMove>();
            move.ToMove = MAFixture.Ref(sword);
            move.FixToWorld = true;

            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);

            Assert.AreSame(hand.transform, sword.transform.parent);
            var constraint = sword.GetComponent<BasisPositionConstraint>();
            var latch = constraint.GetSource(0).sourceTransform;
            Assert.AreSame(WorldRoot(avatar), latch.parent);
            var rest = latch.GetComponent<BasisPositionConstraint>().GetSource(0).sourceTransform;
            Assert.AreSame(hand.transform, rest.parent);
            Assert.Less(Vector3.Distance(sword.transform.position, rest.position), 1e-4f);
            Assert.Less(Vector3.Distance(sword.transform.localPosition, constraint.translationAtRest), 1e-4f);
            Assert.AreEqual(1, avatar.GetComponentsInChildren<BasisParentConstraint>(true).Length, "one world root");
            Assert.AreSame(WorldRoot(avatar), sign.transform.parent);
        }

        [Test]
        public void ThroughNDMF_EditorOnlyObject_StaysWhereItIs()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            var sign = MAFixture.Child(avatar, "Sign");
            sign.tag = "EditorOnly";
            sign.AddComponent<ModularAvatarWorldFixedObject>();
            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);
            Assert.IsNull(WorldRoot(avatar));
        }
    }
}
