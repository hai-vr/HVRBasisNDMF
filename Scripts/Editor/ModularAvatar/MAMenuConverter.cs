#nullable enable
using System.Collections.Generic;
using System.Linq;
using HVR.Basis.Comms;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar menu items -> Vixxy controls and Vixxy menu items.
    /// Parameter assignment is a port of Modular Avatar 1.19.0 ParameterAssignerPass (MIT, Copyright (c) 2022 bd_), which only runs on
    /// VRChat. The declared parameters are those of the MA Parameters components, as Basis has no expression parameters asset.
    internal static class MAMenuConverter
    {
        internal const string AutomaticParameterPrefix = "__MA/AutoParam/";

        /// Modular Avatar ParameterAssignerPass.ShouldAssignParametersToMami.
        internal static bool ShouldAssignParametersToMami(ModularAvatarMenuItem item, Transform avatarRoot)
        {
            if (!IsToggleOrButton(item)) return false;

            foreach (var rc in item.GetComponentsInChildren<ReactiveComponent>(true))
            {
                if (rc.transform == item.transform) return true;
                if (ClosestActiveMenuItem(rc.transform, avatarRoot) == item) return true;
            }

            return false;
        }

        /// What rc.GetComponentInParent gives in Modular Avatar: it skips the menu items of inactive objects. The avatar itself counts as active,
        /// because it is made inactive while it is converted in play mode.
        internal static ModularAvatarMenuItem? ClosestActiveMenuItem(Transform from, Transform avatarRoot)
        {
            for (var cursor = from; cursor != null; cursor = cursor.parent)
            {
                if (cursor.TryGetComponent<ModularAvatarMenuItem>(out var item) && IsActiveInAvatar(cursor, avatarRoot)) return item;
                if (cursor == avatarRoot) break;
            }
            return null;
        }

        private static bool IsActiveInAvatar(Transform transform, Transform avatarRoot)
        {
            for (var cursor = transform; cursor != null && cursor != avatarRoot; cursor = cursor.parent)
            {
                if (!cursor.gameObject.activeSelf) return false;
            }
            return true;
        }

        private static bool IsToggleOrButton(ModularAvatarMenuItem item) =>
            item.PortableControl.Type == PortableControlType.Toggle || item.PortableControl.Type == PortableControlType.Button;

        /// The parameter of every menu item that has one, with the value each item selects and the default value of the parameter.
        internal static Dictionary<string, MenuParam> AssignParameters(GameObject avatarRoot, MAParameterScopes scopes, out Dictionary<ModularAvatarMenuItem, MenuParam> paramOfItem)
        {
            var byName = new Dictionary<string, MenuParam>();
            var order = new List<(MenuParam param, List<ModularAvatarMenuItem> list)>();
            var lists = new Dictionary<MenuParam, List<ModularAvatarMenuItem>>();
            paramOfItem = new Dictionary<ModularAvatarMenuItem, MenuParam>();

            foreach (var mami in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                var paramName = mami.PortableControl.Parameter;
                if (string.IsNullOrWhiteSpace(paramName))
                {
                    if (!ShouldAssignParametersToMami(mami, avatarRoot.transform)) continue;
                    // Two toggles that have the same name stay independent.
                    paramName = scopes.Unique(mami, AutomaticParameterPrefix + mami.gameObject.name);
                }
                else
                {
                    paramName = scopes.Resolve(mami, paramName);
                }

                if (!byName.TryGetValue(paramName, out var param))
                {
                    param = new MenuParam { Name = paramName };
                    byName[paramName] = param;
                    lists[param] = new List<ModularAvatarMenuItem>();
                    order.Add((param, lists[param]));
                }
                if (IsToggleOrButton(mami)) param.Items.Add(mami);
                paramOfItem[mami] = param;

                if (mami.automaticValue && scopes.DeclaredParameters.TryGetValue(paramName, out var declared) && declared.Type == ParameterSyncType.Bool)
                {
                    // A declared Bool has one activation value. The menu does not own its default.
                    param.Values[mami] = 1f;
                    param.IsConfiguredBool = true;
                    continue;
                }
                lists[param].Add(mami);
            }

            foreach (var (param, list) in order)
            {
                scopes.DeclaredParameters.TryGetValue(param.Name, out var declared);
                AssignValues(param, list, declared);
            }

            return byName;
        }

        private static void AssignValues(MenuParam param, List<ModularAvatarMenuItem> list, MAParameterScopes.Declared? declared)
        {
            var declaredDefault = declared != null && declared.HasDefault ? declared.Default : 0f;
            if (declared != null)
            {
                param.Saved = declared.Saved;
                param.Synced = !declared.LocalOnly;
                param.DefaultValue = declaredDefault;
            }
            if (list.Count == 0) return;

            int? defaultValue = null;
            var replacesDeclaredDefault = false;
            if (!Mathf.Approximately(0f, declaredDefault))
            {
                defaultValue = (int)declaredDefault;
            }
            else
            {
                var floatDefault = list.FirstOrDefault(m => m.isDefault && !m.automaticValue)?.PortableControl.Value;
                if (floatDefault.HasValue) defaultValue = (int)floatDefault.Value;
                if (list.Count == 1 && list[0].isDefault && list[0].automaticValue)
                {
                    // A single entry is an on-off toggle: 1 is its selected value.
                    defaultValue = 1;
                    replacesDeclaredDefault = true;
                }
            }

            var usedValues = new HashSet<int>();
            if (defaultValue.HasValue) usedValues.Add(defaultValue.Value);
            foreach (var item in list)
            {
                if (!item.automaticValue) usedValues.Add((int)item.PortableControl.Value);
            }

            var allocatedDefaultForSelectedAutomatic = false;
            if (!defaultValue.HasValue)
            {
                for (var i = 0; i < 256; i++)
                {
                    if (!usedValues.Contains(i))
                    {
                        defaultValue = i;
                        usedValues.Add(i);
                        break;
                    }
                }
                allocatedDefaultForSelectedAutomatic = list.Any(m => m.automaticValue && m.isDefault);
            }

            if (allocatedDefaultForSelectedAutomatic || (declared is { HasDefault: false } && list.Any(m => m.automaticValue))) replacesDeclaredDefault = true;

            var nextValue = 1;
            foreach (var mami in list)
            {
                float value;
                if (!mami.automaticValue)
                {
                    value = mami.PortableControl.Value;
                }
                else if (mami.isDefault)
                {
                    value = defaultValue.GetValueOrDefault();
                }
                else if (declared != null && declared.Type != ParameterSyncType.Int)
                {
                    // A Float has few good choices: a single toggle is 1 (and off by default), several are the opposite of the default.
                    if (list.Count == 1)
                    {
                        value = 1f;
                        defaultValue = 0;
                        replacesDeclaredDefault = true;
                    }
                    else
                    {
                        value = defaultValue is 0 or null ? 1f : 0f;
                    }
                }
                else
                {
                    while (usedValues.Contains(nextValue) && nextValue < 256) nextValue++;
                    value = nextValue;
                    usedValues.Add(nextValue);
                }

                param.Values[mami] = value;
                if (declared == null)
                {
                    param.Saved |= mami.isSaved;
                    param.Synced |= mami.isSynced;
                }
            }

            if (declared == null || (replacesDeclaredDefault && !param.IsConfiguredBool)) param.DefaultValue = defaultValue.GetValueOrDefault();
        }

        /// The condition of the closest menu item (Modular Avatar AssignMenuItemParameter): the parameter equals the item's value, +/- 0.005.
        internal static MenuCond? ConditionOf(ModularAvatarMenuItem mami, Dictionary<ModularAvatarMenuItem, MenuParam> paramOfItem)
        {
            if (!paramOfItem.TryGetValue(mami, out var param)) return null;
            var value = param.Values[mami];
            return new MenuCond { Param = param, Lo = value - 0.005f, Hi = value + 0.005f };
        }

        internal static string TitleOf(ModularAvatarMenuItem mami) => string.IsNullOrEmpty(mami.label) ? mami.gameObject.name : mami.label;

        /// Creates the Vixxy controls and menu items for the menu. Returns the number of menu entries created.
        internal static int EmitMenu(GameObject avatarRoot, Dictionary<string, MenuParam> parameters, MAParameterScopes scopes, MAReactiveConverter.Reporter report)
        {
            var created = 0;

            // Toggles, buttons and radio groups: one control per parameter, on the first menu item of that parameter.
            foreach (var param in parameters.Values)
            {
                if (!param.IsDrivenByMenu) continue;
                var host = param.Items[0];
                var values = param.ChoiceValues();
                var control = host.gameObject.AddComponent<HVRVixxyControl>();
                control.address = new HVRAddressSelector { path = param.Name };
                control.choices = values.Select(value => new HVRVixxyChoiceControl { title = ChoiceTitle(param, value), value = value }).ToArray();
                control.defaultValue = param.DefaultValue;
                control.networked = param.Synced;
                control.transition = HVRVixxyTransitionMode.None;

                var menuItem = host.gameObject.AddComponent<HVRVixxyMenuItem>();
                menuItem.control = control;
                menuItem.titleSelection = HVRVixxyTitleSelection.UseCustomTitle;
                menuItem.title = param.Items.Count == 1 ? TitleOf(host) : ParamTitle(param);
                menuItem.icon = host.PortableControl.Icon;
                menuItem.presentation = HVRVixxyControlPresentation.Default;
                menuItem.remember = param.Saved ? HVRVixxyRememberScope.RememberInThisAvatar : HVRVixxyRememberScope.DoNotRemember;
                created++;
            }

            foreach (var mami in avatarRoot.GetComponentsInChildren<ModularAvatarMenuItem>(true))
            {
                var portable = mami.PortableControl;
                switch (portable.Type)
                {
                    case PortableControlType.SubMenu:
                    {
                        // Vixxy convention: a menu item with no control is a sub-menu; its items are its children.
                        // Also for the "Menu Asset" source: a VRChat menu asset has no equivalent on Basis, but the sub-menu stays.
                        if (mami.MenuSource == SubmenuSource.Children && mami.menuSource_otherObjectChildren != null && mami.menuSource_otherObjectChildren != mami.gameObject)
                        {
                            report.Warn("submenu-other-object", $"The sub-menu \"{TitleOf(mami)}\" takes its items from another object; on Basis, a sub-menu holds its own children only.", mami);
                        }
                        if (mami.TryGetComponent<HVRVixxyMenuItem>(out _)) break;
                        var folder = mami.gameObject.AddComponent<HVRVixxyMenuItem>();
                        folder.titleSelection = HVRVixxyTitleSelection.UseCustomTitle;
                        folder.title = TitleOf(mami);
                        folder.icon = portable.Icon;
                        created++;
                        break;
                    }
                    case PortableControlType.RadialPuppet:
                    {
                        var address = portable.SubParameters.Count > 0 ? portable.SubParameters[0] : "";
                        if (string.IsNullOrWhiteSpace(address)) break;
                        address = scopes.Resolve(mami, address);
                        scopes.DeclaredParameters.TryGetValue(address, out var declared);
                        var control = mami.gameObject.AddComponent<HVRVixxyControl>();
                        control.address = new HVRAddressSelector { path = address };
                        control.choices = new[]
                        {
                            new HVRVixxyChoiceControl { title = "0%", value = 0f },
                            new HVRVixxyChoiceControl { title = "100%", value = 1f },
                        };
                        control.defaultValue = declared is { HasDefault: true } ? Mathf.Clamp01(declared.Default) : 0f;
                        control.networked = declared != null ? !declared.LocalOnly : mami.isSynced;
                        control.transition = HVRVixxyTransitionMode.None;
                        var menuItem = mami.gameObject.AddComponent<HVRVixxyMenuItem>();
                        menuItem.control = control;
                        menuItem.titleSelection = HVRVixxyTitleSelection.UseCustomTitle;
                        menuItem.title = TitleOf(mami);
                        menuItem.icon = portable.Icon;
                        menuItem.presentation = HVRVixxyControlPresentation.Slider;
                        menuItem.remember = (declared != null ? declared.Saved : mami.isSaved) ? HVRVixxyRememberScope.RememberInThisAvatar : HVRVixxyRememberScope.DoNotRemember;
                        created++;
                        break;
                    }
                    case PortableControlType.TwoAxisPuppet:
                    case PortableControlType.FourAxisPuppet:
                        report.Warn("axis-puppet", $"The menu item \"{TitleOf(mami)}\" is a {portable.Type}, which Basis does not support: it was left out of the menu.", mami);
                        break;
                }
            }

            return created;
        }

        private static string ParamTitle(MenuParam param)
        {
            if (param.Name.StartsWith(AutomaticParameterPrefix)) return param.Items[0].gameObject.name;

            // Items that all sit in the same sub-menu: the sub-menu's title.
            var parents = param.Items.Select(item => item.transform.parent).Distinct().ToList();
            if (parents.Count == 1 && parents[0] != null && parents[0].TryGetComponent<ModularAvatarMenuItem>(out var parentMami))
            {
                if (parentMami.PortableControl.Type == PortableControlType.SubMenu) return TitleOf(parentMami);
            }

            var chosen = param.Items[0].PortableControl.Parameter; // param.Name can be a generated name
            return string.IsNullOrWhiteSpace(chosen) ? param.Name : chosen;
        }

        private static string ChoiceTitle(MenuParam param, float value)
        {
            // A single item is a two-state toggle: ON / OFF. Several items are named after the item that selects each value.
            if (param.Items.Count == 1) return Mathf.Approximately(param.Values[param.Items[0]], value) ? "ON" : "OFF";

            foreach (var item in param.Items)
            {
                if (Mathf.Approximately(param.Values[item], value)) return TitleOf(item);
            }
            return "OFF";
        }
    }
}
