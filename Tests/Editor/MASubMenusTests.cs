using System.Linq;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using NUnit.Framework;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// Sub-menus that take their items from another object. The menu is written as the Freehand menu shows it: a menu item without a control is a sub-menu,
    /// and holds the menu items below it.
    public class MASubMenusTests
    {
        private MAFixture _f;
        private GameObject _avatar, _outfit;

        [SetUp]
        public void SetUp()
        {
            _f = new MAFixture();
            _avatar = _f.Avatar();
            _outfit = MAFixture.Child(_avatar, "Outfit");
            Toggle(_outfit, "Hat");
            Toggle(_outfit, "Shirt");
        }

        [TearDown] public void TearDown() => _f.TearDown();

        private static GameObject SubMenu(GameObject parent, string name, GameObject source = null)
        {
            var go = MAFixture.Child(parent, name);
            MAFixture.Toggle(go, type: PortableControlType.SubMenu).menuSource_otherObjectChildren = source;
            return go;
        }

        /// With a parameter: a toggle that has none, and that nothing depends on, has no control.
        private static void Toggle(GameObject parent, string name) => MAFixture.Toggle(MAFixture.Child(parent, name), name);

        private MAReactiveConverter Convert()
        {
            var converter = new MAReactiveConverter(_avatar, asset => _f.ToDestroy.Add(asset));
            converter.Convert();
            return converter;
        }

        private string Menu() => Menu(_avatar.transform);

        private static string Menu(Transform parent)
        {
            var entries = parent.Cast<Transform>().Select(child =>
            {
                if (!child.TryGetComponent<HVRVixxyMenuItem>(out var item)) return Menu(child);
                if (!item.TryResolveActualControl(out _)) return $"{item.ResolveTitle()}({Menu(child)})";
                var below = Menu(child);
                return item.ResolveTitle() + (below.Length > 0 ? " " + below : "");
            });
            return string.Join(" ", entries.Where(e => e.Length > 0));
        }

        [Test]
        public void SubMenu_HasTheItemsOfTheOtherObject()
        {
            var clothes = SubMenu(_avatar, "Clothes", _outfit);
            var converter = Convert();

            Assert.AreEqual("Clothes(Hat Shirt)", Menu());
            Assert.IsEmpty(converter.Report.Messages);
            var hat = _outfit.transform.Find("Hat");
            Assert.IsNotNull(hat, "the objects stay where they are");
            var item = clothes.transform.Find("Hat").GetComponent<HVRVixxyMenuItem>();
            Assert.IsTrue(item.TryResolveActualControl(out var control));
            Assert.AreSame(hat.GetComponent<HVRVixxyControl>(), control);
            Assert.AreEqual(2, _avatar.GetComponentsInChildren<HVRVixxyControl>(true).Length, "no second control");
        }

        [Test]
        public void SubMenusInTheOtherObject_AlsoWithAnotherObject()
        {
            var props = MAFixture.Child(_avatar, "Props");
            Toggle(props, "Sword");
            var more = SubMenu(_outfit, "More");
            Toggle(more, "Belt");
            SubMenu(more, "Held", props);
            SubMenu(_avatar, "Clothes", _outfit);
            Convert();
            Assert.AreEqual("Clothes(Hat Shirt More(Belt Held(Sword)))", Menu());
        }

        [Test]
        public void OtherObjectThatIsASubMenu_KeepsItsItems()
        {
            var tops = SubMenu(_avatar, "Tops");
            Toggle(tops, "Coat");
            SubMenu(_avatar, "Clothes", tops);
            Convert();
            Assert.AreEqual("Hat Shirt Tops(Coat) Clothes(Coat)", Menu());
        }

        [Test]
        public void TwoSubMenus_WithTheSameObject()
        {
            SubMenu(_avatar, "A", _outfit);
            SubMenu(_avatar, "B", _outfit);
            Convert();
            Assert.AreEqual("A(Hat Shirt) B(Hat Shirt)", Menu());
        }

        [Test]
        public void ObjectInsideOfTheSubMenu_ChangesNothing()
        {
            var clothes = SubMenu(_avatar, "Clothes");
            _outfit.transform.SetParent(clothes.transform, false);
            clothes.GetComponent<ModularAvatarMenuItem>().menuSource_otherObjectChildren = _outfit;
            Convert();
            Assert.AreEqual("Clothes(Hat Shirt)", Menu());
            Assert.IsNotNull(_outfit.transform.Find("Hat").GetComponent<HVRVixxyMenuItem>());
        }

        [Test]
        public void Loops_KeepEveryItem([Values(false, true)] bool twoSubMenus)
        {
            var other = MAFixture.Child(_avatar, "Other");
            SubMenu(_outfit, "Clothes", twoSubMenus ? other : _outfit);
            if (twoSubMenus) SubMenu(other, "Back", _outfit);
            var converter = Convert();
            Assert.AreEqual(1, converter.Report.Messages.Count);
            Assert.AreEqual(MAReactiveSeverity.Warning, converter.Report.Messages[0].Severity);
            Assert.AreEqual(twoSubMenus ? "Back(Hat Shirt Clothes())" : "Hat Shirt Clothes()", Menu());
        }
    }
}
