#nullable enable
using System.Collections.Generic;
using System.Linq;
using HVR.Vixxy;
using UnityEngine;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// When an object is taken out of its parents, it must still turn off with them: empty objects take their place, toggled by the same controls.
    internal static class MAStandIns
    {
        /// The controls that turn each object on and off.
        public static Dictionary<Transform, List<HVRVixxyControl>> ActivationsOf(Transform avatar)
        {
            var activationsOf = new Dictionary<Transform, List<HVRVixxyControl>>();
            foreach (var control in avatar.GetComponentsInChildren<HVRVixxyControl>(true))
            {
                if (control.activations == null) continue;
                foreach (var activation in control.activations)
                {
                    if (activation == null || activation.component is not Transform target) continue;
                    if (!activationsOf.TryGetValue(target, out var controls)) activationsOf[target] = controls = new List<HVRVixxyControl>();
                    if (!controls.Contains(control)) controls.Add(control);
                }
            }
            return activationsOf;
        }

        /// The stand-in is on and off at the same time as the original.
        public static void CopyActiveState(Transform original, Transform standIn, Dictionary<Transform, List<HVRVixxyControl>> activationsOf)
        {
            standIn.gameObject.SetActive(original.gameObject.activeSelf);
            if (!activationsOf.TryGetValue(original, out var controls)) return;
            foreach (var control in controls)
            {
                control.activations = control.activations.SelectMany(activation => activation?.component != original
                    ? new[] { activation }
                    : new[] { activation, new HVRVixxyActivation
                    {
                        component = standIn,
                        threshold = activation.threshold,
                        choices = (bool[]?)activation.choices?.Clone(),
                        opacities = (float[]?)activation.opacities?.Clone(),
                    } }).ToArray();
            }
        }
    }
}
