using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// MA Parameters: names, defaults, saved and synced. The expected values follow the source of Modular Avatar 1.19.0 (RenameParametersHook,
    /// ParameterAssignerPass), which cannot run here as it is only compiled with the VRChat SDK.
    public class MAParametersTests
    {
        private MAFixture _f;
        private GameObject _avatar;

        [SetUp]
        public void SetUp()
        {
            _f = new MAFixture();
            _avatar = _f.Avatar();
        }

        [TearDown] public void TearDown() => _f.TearDown();

        private MAReactiveConverter Convert()
        {
            var converter = new MAReactiveConverter(_avatar);
            converter.Convert();
            return converter;
        }

        private static ParameterConfig Config(string name, ParameterSyncType type = ParameterSyncType.Int, float value = 0f, bool explicitDefault = false,
            string remapTo = "", bool isInternal = false, bool saved = false, bool localOnly = false) => new()
        {
            nameOrPrefix = name, syncType = type, defaultValue = value, hasExplicitDefaultValue = explicitDefault, remapTo = remapTo,
            internalParameter = isInternal, saved = saved, localOnly = localOnly,
        };

        private static void Parameters(GameObject go, params ParameterConfig[] configs) =>
            go.AddComponent<ModularAvatarParameters>().parameters = configs.ToList();

        private ModularAvatarMenuItem Item(GameObject parent, string name, string parameter, bool isDefault = false, bool automatic = true, float value = 1f)
        {
            var go = MAFixture.Child(parent, name);
            var item = MAFixture.Toggle(go, parameter, isDefault, automatic, value);
            MAFixture.ObjectToggle(go, MAFixture.Child(_avatar, name + " target"), true);
            return item;
        }

        [Test]
        public void TogglesWithTheSameName_AreIndependent()
        {
            Item(MAFixture.Child(_avatar, "Outfit 1"), "Hat", "");
            Item(MAFixture.Child(_avatar, "Outfit 2"), "Hat", "");
            CollectionAssert.AreEquivalent(new[] { MAFixture.Auto("Outfit 1/Hat"), MAFixture.Auto("Outfit 2/Hat") }, Convert().Parameters.Keys);
        }

        [Test]
        public void TogglesWithTheSamePath_AreIndependent()
        {
            Item(_avatar, "Hat", "");
            Item(_avatar, "Hat", "");
            Assert.AreEqual(2, Convert().Parameters.Count);
        }

        [Test]
        public void AutomaticName_IsTheOneOfModularAvatar()
        {
            Item(_avatar, "Hat", "");
            Assert.AreEqual("__MA/AutoParam/Hat$dc34efd49ed7", Convert().Parameters.Keys.Single());
        }

        [Test]
        public void InternalParameters_AreIndependent_AndTheMenuShowsTheChosenName()
        {
            foreach (var outfit in new[] { "Outfit 1", "Outfit 2" })
            {
                var go = MAFixture.Child(_avatar, outfit);
                Parameters(go, Config("Color", isInternal: true));
                Item(go, "Red", "Color");
                Item(go, "Blue", "Color");
            }

            var c = Convert();
            Assert.AreEqual(2, c.Parameters.Count);
            Assert.IsTrue(c.Parameters.Keys.All(k => k.StartsWith("Color$")));
            Assert.IsTrue(c.Parameters.Values.All(p => p.Items.Count == 2));
            Assert.IsTrue(_avatar.GetComponentsInChildren<HVRVixxyMenuItem>(true).All(m => m.title == "Color"));
        }

        [Test]
        public void RemapTo_JoinsTheParameters()
        {
            var one = MAFixture.Child(_avatar, "One");
            Parameters(one, Config("A", remapTo: "Shared"));
            Item(one, "X", "A");
            Item(_avatar, "Y", "Shared");
            Assert.AreEqual(2, Convert().Parameters["Shared"].Items.Count);
        }

        [Test]
        public void RemapTo_IsItselfRenamedByAComponentAbove()
        {
            var outer = MAFixture.Child(_avatar, "Outer");
            Parameters(outer, Config("Middle", remapTo: "Final"));
            var inner = MAFixture.Child(outer, "Inner");
            Parameters(inner, Config("A", remapTo: "Middle"));
            Item(inner, "X", "A");
            CollectionAssert.AreEqual(new[] { "Final" }, Convert().Parameters.Keys);
        }

        [Test]
        public void Renames_OnlyApplyBelowTheComponent()
        {
            var one = MAFixture.Child(_avatar, "One");
            Parameters(one, Config("A", remapTo: "B"));
            Item(one, "X", "A");
            Item(_avatar, "Y", "A");
            CollectionAssert.AreEquivalent(new[] { "A", "B" }, Convert().Parameters.Keys);
        }

        [TestCase(ParameterSyncType.Int, 2f, 2f)]
        [TestCase(ParameterSyncType.Float, 2f, 2f)]
        [TestCase(ParameterSyncType.NotSynced, 2f, 0f)] // "Animator only" does not declare a menu parameter
        public void DeclaredDefault_IsTheDefault(ParameterSyncType type, float declared, float expected)
        {
            Parameters(_avatar, Config("Mode", type, declared));
            Item(_avatar, "A", "Mode", automatic: false, value: 1f);
            Item(_avatar, "B", "Mode", automatic: false, value: 2f);
            Assert.AreEqual(expected, Convert().Parameters["Mode"].DefaultValue);
        }

        [Test]
        public void DeclaredDefault_AutomaticValuesDoNotUseIt_AndTheDefaultItemTakesIt()
        {
            Parameters(_avatar, Config("Mode", value: 1f));
            var a = Item(_avatar, "A", "Mode");
            var b = Item(_avatar, "B", "Mode", isDefault: true);
            var param = Convert().Parameters["Mode"];
            Assert.AreEqual(1f, param.DefaultValue);
            Assert.AreEqual(2f, param.Values[a]);
            Assert.AreEqual(1f, param.Values[b]);
        }

        [TestCase(0f, false)]
        [TestCase(1f, true)]
        public void DeclaredBool_TheItemIsOne_AndTheDeclaredDefaultWins(float declared, bool on)
        {
            Parameters(_avatar, Config("Hat", ParameterSyncType.Bool, declared, explicitDefault: true));
            var item = Item(_avatar, "Hat", "Hat", isDefault: !on);
            var param = Convert().Parameters["Hat"];
            Assert.AreEqual(1f, param.Values[item]);
            Assert.AreEqual(declared, param.DefaultValue);
        }

        [Test]
        public void DeclaredWithoutADefault_TheMenuGivesTheDefault()
        {
            Parameters(_avatar, Config("Hat"));
            Item(_avatar, "Hat", "Hat", isDefault: true);
            Assert.AreEqual(1f, Convert().Parameters["Hat"].DefaultValue);
        }

        [Test]
        public void ExplicitZeroDefault_WithManualDefaultItem_StaysZero()
        {
            Parameters(_avatar, Config("Mode", explicitDefault: true));
            Item(_avatar, "A", "Mode", isDefault: true, automatic: false, value: 3f);
            Assert.AreEqual(0f, Convert().Parameters["Mode"].DefaultValue);
        }

        [Test]
        public void DeclaredFloat_AutomaticValues_AreTheOppositeOfTheDefault()
        {
            Parameters(_avatar, Config("F", ParameterSyncType.Float, 1f));
            var a = Item(_avatar, "A", "F");
            var b = Item(_avatar, "B", "F", isDefault: true);
            var param = Convert().Parameters["F"];
            Assert.AreEqual(0f, param.Values[a]);
            Assert.AreEqual(1f, param.Values[b]);
        }

        [TestCase(true, false)]
        [TestCase(false, true)]
        public void DeclaredSavedAndSynced_ReplaceThoseOfTheMenuItem(bool saved, bool localOnly)
        {
            Parameters(_avatar, Config("Hat", saved: saved, localOnly: localOnly));
            var item = Item(_avatar, "Hat", "Hat");
            item.isSaved = !saved;
            item.isSynced = localOnly;
            var param = Convert().Parameters["Hat"];
            Assert.AreEqual(saved, param.Saved);
            Assert.AreEqual(!localOnly, param.Synced);
            Assert.AreEqual(!localOnly, item.GetComponent<HVRVixxyControl>().networked);
        }

        [Test]
        public void ComponentAbove_WinsOverTheOneBelow_ExceptForWhatItDoesNotSet()
        {
            Parameters(_avatar, Config("A", value: 2f, saved: false), Config("B"));
            var below = MAFixture.Child(_avatar, "Below");
            Parameters(below, Config("A", value: 3f, saved: true), Config("B", value: 3f));
            Item(below, "X", "A", automatic: false);
            Item(below, "Y", "B", automatic: false);
            var c = Convert();
            Assert.AreEqual(2f, c.Parameters["A"].DefaultValue);
            Assert.IsFalse(c.Parameters["A"].Saved);
            Assert.AreEqual(3f, c.Parameters["B"].DefaultValue);
        }

        [Test]
        public void RadialPuppet_UsesTheRenamedParameter_AndItsDeclaredDefault()
        {
            Parameters(_avatar, Config("Size", ParameterSyncType.Float, 0.25f, remapTo: "Body Size", localOnly: true));
            var go = MAFixture.Child(_avatar, "Size");
            var item = MAFixture.Toggle(go, type: PortableControlType.RadialPuppet);
            item.PortableControl.SubParameters = System.Collections.Immutable.ImmutableList.Create("Size");
            Convert();
            var control = go.GetComponent<HVRVixxyControl>();
            Assert.AreEqual("Body Size", control.address.path);
            Assert.AreEqual(0.25f, control.defaultValue);
            Assert.IsFalse(control.networked);
        }

        [TestCase(0f, false)]
        [TestCase(1f, true)]
        public void ParameterThatNoMenuItemSets_KeepsItsDeclaredDefaultForever(float declared, bool active)
        {
            Parameters(_avatar, Config("Open", ParameterSyncType.Bool, declared, explicitDefault: true));
            var go = MAFixture.Child(_avatar, "Folder");
            MAFixture.Toggle(go, "Open", type: PortableControlType.SubMenu);
            var target = MAFixture.Child(_avatar, "Target", false);
            MAFixture.ObjectToggle(go, target, true);
            var c = Convert();
            Assert.IsEmpty(c.GeneratedControls);
            Assert.AreEqual(active, target.activeSelf);
        }

        /// Our lookup of the closest menu item, against the Unity function that Modular Avatar calls.
        [Test]
        public void ClosestActiveMenuItem_IsWhatUnityGives([NUnit.Framework.Range(0, 19)] int seed)
        {
            var random = new System.Random(seed);
            var all = new List<GameObject> { _avatar };
            for (var i = 0; i < 40; i++)
            {
                var go = MAFixture.Child(all[random.Next(all.Count)], "O" + i, random.Next(4) != 0);
                if (random.Next(3) == 0) MAFixture.Toggle(go);
                all.Add(go);
            }
            foreach (var go in all)
            {
                Assert.AreSame(go.GetComponentInParent<ModularAvatarMenuItem>(), MAMenuConverter.ClosestActiveMenuItem(go.transform, _avatar.transform), go.name);
            }
        }
    }
}
