#nullable enable
using System;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// The MA Parameters components of an avatar: how they rename the parameters of the menu items below them, and the default value,
    /// saved and synced settings they declare. Port of Modular Avatar 1.19.0 RenameParametersHook and MAParametersIntrospection
    /// (MIT, Copyright (c) 2022 bd_), which only run on VRChat. PhysBone prefixes do not apply to Basis.
    internal sealed class MAParameterScopes
    {
        /// What the MA Parameters components declare for one parameter, once renamed.
        internal sealed class Declared
        {
            public ParameterSyncType Type;
            public bool LocalOnly;
            public bool Saved;
            public bool HasDefault;
            public float Default;
        }

        /// By effective name. Only the parameters that have a type: the others ("Animator only") are not menu parameters.
        public readonly Dictionary<string, Declared> DeclaredParameters = new();

        private readonly Transform _root;
        private readonly Dictionary<Transform, Dictionary<string, string>> _renamesAt = new();
        private readonly Dictionary<(Component, string), string> _uniqueNames = new();
        private readonly HashSet<string> _usedUniqueNames = new();

        public MAParameterScopes(GameObject avatarRoot)
        {
            _root = avatarRoot.transform;
            foreach (var (name, declared) in Walk(_root, new Dictionary<string, string>()))
            {
                if (declared.Type != ParameterSyncType.NotSynced) DeclaredParameters[name] = declared;
            }
        }

        /// The effective name of a parameter used by a component on this object.
        public string Resolve(Component user, string name) =>
            _renamesAt.TryGetValue(user.transform, out var renames) && renames.TryGetValue(name, out var renamed) ? renamed : name;

        /// A name that no other component gets: the name, and a hash of the path of the component. It is the same on every computer and in every build,
        /// as it is an address on the network and in the saved values.
        public string Unique(Component owner, string name)
        {
            if (_uniqueNames.TryGetValue((owner, name), out var existing)) return existing;

            var unique = $"{name}${PathHash(owner.transform)}";
            for (var i = 0; !_usedUniqueNames.Add(unique); i++) unique = $"{name}${unique}.{i}"; // objects that have the same path
            _uniqueNames[(owner, name)] = unique;
            return unique;
        }

        private string PathHash(Transform transform)
        {
            var path = "";
            for (var cursor = transform; cursor != null && cursor != _root; cursor = cursor.parent)
            {
                path = path.Length == 0 ? cursor.name : $"{cursor.name}/{path}";
            }

            using var sha = SHA256.Create();
            var bytes = sha.ComputeHash(Encoding.UTF8.GetBytes(path));
            var hash = new StringBuilder();
            for (var i = 0; i < 6; i++) hash.AppendFormat("{0:x2}", bytes[i]);
            return hash.ToString();
        }

        private Dictionary<string, Declared> Walk(Transform transform, Dictionary<string, string> renames)
        {
            var result = new Dictionary<string, Declared>();
            if (transform.TryGetComponent<ModularAvatarParameters>(out var component) && component.parameters != null)
            {
                renames = new Dictionary<string, string>(renames);
                foreach (var parameter in component.parameters)
                {
                    if (parameter.isPrefix || string.IsNullOrEmpty(parameter.nameOrPrefix)) continue;

                    string renamed;
                    if (parameter.internalParameter) renamed = Unique(component, parameter.nameOrPrefix);
                    else if (string.IsNullOrEmpty(parameter.remapTo)) continue;
                    else renamed = parameter.remapTo;

                    // The new name can itself be renamed by a component above.
                    renames[parameter.nameOrPrefix] = renames.TryGetValue(renamed, out var above) ? above : renamed;
                }

                foreach (var parameter in component.parameters)
                {
                    if (parameter.isPrefix || string.IsNullOrEmpty(parameter.nameOrPrefix)) continue;
                    var name = renames.TryGetValue(parameter.nameOrPrefix, out var renamed) ? renamed : parameter.nameOrPrefix;
                    var declared = new Declared
                    {
                        Type = parameter.syncType,
                        LocalOnly = parameter.localOnly || parameter.syncType == ParameterSyncType.NotSynced,
                        Saved = parameter.saved,
                        HasDefault = parameter.HasDefaultValue,
                        Default = parameter.defaultValue,
                    };
                    if (result.TryGetValue(name, out var existing)) MergeSibling(existing, declared);
                    else result[name] = declared;
                }
            }
            _renamesAt[transform] = renames;

            var below = new Dictionary<string, Declared>();
            foreach (Transform child in transform)
            {
                foreach (var (name, declared) in Walk(child, renames))
                {
                    if (below.TryGetValue(name, out var existing)) MergeSibling(existing, declared);
                    else below[name] = declared;
                }
            }
            foreach (var (name, declared) in below)
            {
                // A component above has the last word, except on what it does not set.
                if (result.TryGetValue(name, out var existing)) MergeTypeAndDefault(existing, declared);
                else result[name] = declared;
            }

            return result;
        }

        private static void MergeSibling(Declared into, Declared other)
        {
            MergeTypeAndDefault(into, other);
            into.Saved |= other.Saved;
            into.LocalOnly &= other.LocalOnly;
        }

        private static void MergeTypeAndDefault(Declared into, Declared other)
        {
            if (into.Type == ParameterSyncType.NotSynced)
            {
                into.Type = other.Type;
                into.LocalOnly = other.LocalOnly;
            }
            if (!into.HasDefault && other.HasDefault)
            {
                into.HasDefault = true;
                into.Default = other.Default;
            }
        }
    }
}
