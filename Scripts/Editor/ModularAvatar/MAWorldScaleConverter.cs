#nullable enable
using Basis.Scripts.BasisSdk.Constraints;
using nadena.dev.modular_avatar.core;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar only processes World Scale Object for VRChat. This does the same thing for Basis: a scale constraint keeps the scale of the object
    /// in the world at 1, with the same source as for World Fixed Object.
    internal sealed class MAWorldScaleConverter
    {
        public readonly MAReactiveConverter.Reporter Report = new();

        private readonly Transform _avatar;

        public MAWorldScaleConverter(GameObject avatarRoot)
        {
            _avatar = avatarRoot.transform;
        }

        public void Convert()
        {
            var components = _avatar.GetComponentsInChildren<ModularAvatarWorldScaleObject>(true);
            if (components.Length == 0) return;

            var prefab = MAWorldFixedConverter.FixedPrefab();
            if (prefab == null)
            {
                Report.Error("world-scale", "World Scale Object: the prefab of Modular Avatar for the world origin was not found.", components[0]);
                return;
            }

            foreach (var component in components)
            {
                if (component.transform == _avatar)
                {
                    // Basis sets the scale of the root, for the height of the player.
                    Report.Warn("world-scale", "World Scale Object does nothing on the root of the avatar.", component);
                }
                else
                {
                    var constraint = component.gameObject.AddComponent<BasisScaleConstraint>();
                    constraint.AddSource(new BasisConstraintSourceEntry(prefab.transform));
                    constraint.CaptureRest();
                }
                Object.DestroyImmediate(component);
            }
        }
    }
}
