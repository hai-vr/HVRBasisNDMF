#nullable enable
using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using UnityEditor;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Sub-menus that take their items from another object ("Source object override" of a Menu Item).
    ///
    /// A Vixxy sub-menu holds the menu items that are below it in the hierarchy. A Vixxy menu item can be on another object than its control, so the sub-menu gets
    /// its own menu items for the controls of the other object, and the objects of the avatar stay where they are.
    ///
    /// The menu items leave the other object, so that they are in the menu once. They stay when the other object is (in) a sub-menu itself: they are in both.
    internal sealed class MASubMenus
    {
        private readonly GameObject _avatar;
        private readonly List<HVRVixxyMenuItem> _items = new();
        private readonly Dictionary<HVRVixxyMenuItem, ModularAvatarMenuItem> _subMenus = new();
        private readonly Dictionary<HVRVixxyMenuItem, Transform> _sourceOf = new();

        public MASubMenus(GameObject avatar)
        {
            _avatar = avatar;
        }

        /// The menu items that were made from Modular Avatar ones.
        public void Add(HVRVixxyMenuItem item, ModularAvatarMenuItem? subMenu = null)
        {
            if (!_items.Contains(item)) _items.Add(item);
            if (subMenu != null) _subMenus[item] = subMenu;
        }

        public void TakeItemsFromOtherObjects(MAReactiveConverter.Reporter report)
        {
            foreach (var (item, mami) in _subMenus)
            {
                if (mami.MenuSource != SubmenuSource.Children || mami.menuSource_otherObjectChildren == null) continue;
                var source = mami.menuSource_otherObjectChildren.transform;
                if (source == item.transform || !source.IsChildOf(_avatar.transform)) continue;
                if (source.IsChildOf(item.transform) && SubMenuAbove(source) == item) continue; // already in it
                _sourceOf[item] = source;
            }
            if (_sourceOf.Count == 0) return;

            // In the order of the hierarchy, as they show in the menu.
            var order = _avatar.GetComponentsInChildren<HVRVixxyMenuItem>(true).Select((item, index) => (item, index)).ToDictionary(p => p.item, p => p.index);
            _items.Sort((a, b) => order[a].CompareTo(order[b]));

            foreach (var item in _items.Where(_sourceOf.ContainsKey).ToList())
            {
                if (!Contains(item, item, new HashSet<HVRVixxyMenuItem>())) continue;
                report.Warn("submenu-loop", $"The sub-menu \"{MAMenuConverter.TitleOf(_subMenus[item])}\" takes its items from an object that has this sub-menu in it: it only shows its own children.", _subMenus[item]);
                _sourceOf.Remove(item);
            }

            var taken = new HashSet<HVRVixxyMenuItem>();
            foreach (var source in _sourceOf.Values.Distinct())
            {
                if (SubMenuAbove(source) == null) taken.UnionWith(_items.Where(item => item.transform != source && item.transform.IsChildOf(source)));
            }

            foreach (var item in _items.Where(i => _sourceOf.ContainsKey(i) && !taken.Contains(i)).ToList()) Fill(item.transform, _sourceOf[item]);
            foreach (var item in taken) Object.DestroyImmediate(item);
        }

        private void Fill(Transform subMenu, Transform source)
        {
            foreach (var item in ItemsIn(source).ToList())
            {
                var go = new GameObject(item.gameObject.name);
                go.transform.SetParent(subMenu, false);
                EditorUtility.CopySerialized(item, go.AddComponent<HVRVixxyMenuItem>());
                if (_subMenus.ContainsKey(item)) Fill(go.transform, SourceOf(item));
            }
        }

        private Transform SourceOf(HVRVixxyMenuItem subMenu) => _sourceOf.TryGetValue(subMenu, out var source) ? source : subMenu.transform;

        /// The items of the menu of an object, without what is in its sub-menus.
        private IEnumerable<HVRVixxyMenuItem> ItemsIn(Transform source)
        {
            return _items.Where(item =>
            {
                if (item.transform == source || !item.transform.IsChildOf(source)) return false;
                for (var cursor = item.transform.parent; cursor != source; cursor = cursor.parent)
                {
                    if (cursor.TryGetComponent<HVRVixxyMenuItem>(out var above) && _subMenus.ContainsKey(above)) return false;
                }
                return true;
            });
        }

        private bool Contains(HVRVixxyMenuItem subMenu, HVRVixxyMenuItem searched, HashSet<HVRVixxyMenuItem> visited)
        {
            if (!visited.Add(subMenu)) return false;
            return ItemsIn(SourceOf(subMenu)).Any(item => item == searched || _subMenus.ContainsKey(item) && Contains(item, searched, visited));
        }

        /// The sub-menu that the object is, or is in.
        private HVRVixxyMenuItem? SubMenuAbove(Transform transform)
        {
            for (var cursor = transform; cursor != null && cursor != _avatar.transform; cursor = cursor.parent)
            {
                if (cursor.TryGetComponent<HVRVixxyMenuItem>(out var item) && (item.control == null || _subMenus.ContainsKey(item))) return item;
            }
            return null;
        }
    }
}
