#nullable enable
using Basis.Scripts.BasisSdk.MeshRegions;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Mesh regions refer to triangles by number. If a build step that runs after the conversion reorders, merges or removes triangles, the
    /// regions would hide the wrong ones. This finds it at the end of the build.
    internal sealed class MARegionCheck
    {
        private readonly string _rendererName;
        private readonly SkinnedMeshRenderer _renderer;
        private readonly BasisMeshRegionSelector _selector;
        private readonly BasisMeshRegionData _data;

        public MARegionCheck(SkinnedMeshRenderer renderer, BasisMeshRegionSelector selector, BasisMeshRegionData data)
        {
            _rendererName = renderer.name;
            _renderer = renderer;
            _selector = selector;
            _data = data;
        }

        /// The problem, or null. When there is one, the regions are removed from the avatar: showing all of the mesh is better than showing wrong triangles.
        public string? Run()
        {
            if (_renderer == null || _selector == null) return $"\"{_rendererName}\" was removed or merged by another build step, so its mesh regions are lost: these parts of the mesh can no longer be hidden.";
            if (_renderer.sharedMesh != null && Matches(_renderer.sharedMesh)) return null;

            Object.DestroyImmediate(_selector);
            return $"The mesh of \"{_rendererName}\" was changed by another build step after its mesh regions were made, so they were removed: these parts of the mesh can no longer be hidden.";
        }

        private bool Matches(Mesh mesh)
        {
            using var meshes = Mesh.AcquireReadOnlyMeshData(mesh);
            var data = meshes[0];
            if (data.indexFormat == IndexFormat.UInt16)
            {
                var indices = data.GetIndexData<ushort>();
                foreach (var t in _data.triangles)
                {
                    var i = (long)t.number * 3;
                    if (i + 2 >= indices.Length || indices[(int)i] != t.index0 || indices[(int)i + 1] != t.index1 || indices[(int)i + 2] != t.index2) return false;
                }
            }
            else
            {
                var indices = data.GetIndexData<uint>();
                foreach (var t in _data.triangles)
                {
                    var i = (long)t.number * 3;
                    if (i + 2 >= indices.Length || indices[(int)i] != t.index0 || indices[(int)i + 1] != t.index1 || indices[(int)i + 2] != t.index2) return false;
                }
            }
            return true;
        }
    }
}
