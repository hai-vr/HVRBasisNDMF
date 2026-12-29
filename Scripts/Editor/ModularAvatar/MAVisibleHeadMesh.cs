#nullable enable
using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk.MeshRegions;
using HVR.Basis.NDMF.ModularAvatar.MAPort;
using Unity.Collections;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar
{
    /// A mesh that is attached to both a visible accessory and the rest of the head: as in Modular Avatar, everything that touches the accessory is visible.
    /// The vertices of these triangles that are attached to the rest of the head are duplicated, and the duplicates are attached to the copies of the bones.
    ///
    /// The index buffer keeps its layout, with the same triangles at the same places: Mesh LODs and mesh regions stay valid.
    internal static class MAVisibleHeadMesh
    {
        /// Returns a bone that moves by itself, if the accessory is attached to it: these vertices are left as they are, as a copy of the bone would not move.
        public static Transform? Split(SkinnedMeshRenderer renderer, HashSet<Transform> visible, HashSet<Transform> hidden, HashSet<Transform> movesByItself,
            Func<Transform, Transform> copyOf, Action<Object>? saveAsset)
        {
            var bones = renderer.bones;
            if (!bones.Any(b => b != null && hidden.Contains(b))) return null;

            var original = renderer.sharedMesh;
            var vertexCount = original.vertexCount;
            var weights = original.GetAllBoneWeights().ToArray();
            var weightsPerVertex = original.GetBonesPerVertex().ToArray();
            if (weightsPerVertex.Length != vertexCount) return null;

            var firstWeight = new int[vertexCount];
            var isVisible = new bool[vertexCount];
            var isHidden = new bool[vertexCount];
            var stuckOn = new Transform?[vertexCount];
            for (int v = 0, w = 0; v < vertexCount; v++)
            {
                firstWeight[v] = w;
                for (var end = w + weightsPerVertex[v]; w < end; w++)
                {
                    var bone = weights[w].weight > 0f && weights[w].boneIndex < bones.Length ? bones[weights[w].boneIndex] : null;
                    if (bone == null) continue;
                    if (visible.Contains(bone)) isVisible[v] = true;
                    else if (!hidden.Contains(bone)) continue;
                    else if (movesByItself.Contains(bone)) stuckOn[v] = bone;
                    else isHidden[v] = true;
                }
            }

            // The vertices to duplicate, and where they are used.
            var indices = Indices(original);
            var duplicateOf = new int[vertexCount];
            var uses = new List<(int index, int vertex, int baseVertex)>();
            Transform? stuck = null;
            for (var s = 0; s < original.subMeshCount; s++)
            {
                var size = original.GetTopology(s) switch { MeshTopology.Triangles => 3, MeshTopology.Quads => 4, _ => 0 };
                if (size == 0) continue;
                var baseVertex = (int)original.GetBaseVertex(s);
                for (var lod = 0; lod < LodCount(original, s); lod++)
                {
                    var (start, length) = original.GetSubmeshIndexRange(s, lod);
                    for (var i = start; i + size <= start + length; i += size)
                    {
                        var touches = false;
                        for (var n = 0; n < size; n++) touches |= isVisible[indices[i + n] + baseVertex];
                        if (!touches) continue;
                        for (var n = 0; n < size; n++)
                        {
                            var vertex = (int)indices[i + n] + baseVertex;
                            if (stuckOn[vertex] != null) stuck = stuckOn[vertex];
                            if (!isHidden[vertex]) continue;
                            duplicateOf[vertex] = 1;
                            uses.Add((i + n, vertex, baseVertex));
                        }
                    }
                }
            }
            if (uses.Count == 0) return stuck;

            var newToOriginal = new List<int>(Enumerable.Range(0, vertexCount));
            for (var v = 0; v < vertexCount; v++)
            {
                if (duplicateOf[v] == 0) continue;
                duplicateOf[v] = newToOriginal.Count;
                newToOriginal.Add(v);
            }

            var mesh = Object.Instantiate(original);
            mesh.name = original.name;
            var map = newToOriginal.ToArray();
            MeshVertexCopyUtil.TransferVertexData(mesh, original, map);
            MeshVertexCopyUtil.TransferShapes(mesh, original, map);

            foreach (var (index, vertex, baseVertex) in uses) indices[index] = (uint)(duplicateOf[vertex] - baseVertex);
            SetIndices(mesh, indices);

            // The duplicates have the same weights, on the copies of the bones.
            var newBones = new List<Transform>(bones);
            var bindposes = new List<Matrix4x4>(original.bindposes);
            var copyIndex = new Dictionary<int, int>();
            var newWeights = new List<BoneWeight1>(weights);
            var newWeightsPerVertex = new List<byte>(weightsPerVertex);
            for (var v = vertexCount; v < map.Length; v++)
            {
                newWeightsPerVertex.Add(weightsPerVertex[map[v]]);
                for (var w = 0; w < weightsPerVertex[map[v]]; w++)
                {
                    var weight = weights[firstWeight[map[v]] + w];
                    var bone = weight.boneIndex < bones.Length ? bones[weight.boneIndex] : null;
                    if (bone != null && hidden.Contains(bone) && !movesByItself.Contains(bone))
                    {
                        if (!copyIndex.TryGetValue(weight.boneIndex, out var copy))
                        {
                            copyIndex[weight.boneIndex] = copy = newBones.Count;
                            newBones.Add(copyOf(bone));
                            bindposes.Add(bindposes[weight.boneIndex]);
                        }
                        weight.boneIndex = copy;
                    }
                    newWeights.Add(weight);
                }
            }
            using (var perVertex = new NativeArray<byte>(newWeightsPerVertex.ToArray(), Allocator.Temp))
            using (var all = new NativeArray<BoneWeight1>(newWeights.ToArray(), Allocator.Temp))
            {
                mesh.SetBoneWeights(perVertex, all);
            }
            mesh.bindposes = bindposes.ToArray();
            mesh.bounds = original.bounds;
            saveAsset?.Invoke(mesh);

            renderer.sharedMesh = mesh;
            renderer.bones = newBones.ToArray();
            UpdateRegions(renderer, indices, saveAsset);
            return stuck;
        }

        private static int LodCount(Mesh mesh, int subMesh)
        {
#if UNITY_6000_2_OR_NEWER
            return Math.Max(1, mesh.GetLods(subMesh).Length);
#else
            return 1;
#endif
        }

        /// The whole index buffer, without the base vertex of the sub-meshes.
        internal static uint[] Indices(Mesh mesh)
        {
            using var meshes = Mesh.AcquireReadOnlyMeshData(mesh);
            return meshes[0].indexFormat == IndexFormat.UInt16
                ? meshes[0].GetIndexData<ushort>().ToArray().Select(i => (uint)i).ToArray()
                : meshes[0].GetIndexData<uint>().ToArray();
        }

        private static void SetIndices(Mesh mesh, uint[] indices)
        {
            const MeshUpdateFlags flags = MeshUpdateFlags.DontRecalculateBounds | MeshUpdateFlags.DontValidateIndices;

            if (mesh.indexFormat == IndexFormat.UInt16 && indices.All(i => i <= ushort.MaxValue))
            {
                mesh.SetIndexBufferData(indices.Select(i => (ushort)i).ToArray(), 0, 0, indices.Length, flags);
                return;
            }
            if (mesh.indexFormat == IndexFormat.UInt32)
            {
                mesh.SetIndexBufferData(indices, 0, 0, indices.Length, flags);
                return;
            }

            // Changing the format clears the sub-meshes and their LODs.
            var subMeshes = Enumerable.Range(0, mesh.subMeshCount).Select(mesh.GetSubMesh).ToArray();
#if UNITY_6000_2_OR_NEWER
            var lodCount = mesh.lodCount;
            var lods = Enumerable.Range(0, mesh.subMeshCount).Select(s => mesh.GetLods(s)).ToArray();
#endif
            mesh.SetIndexBufferParams(indices.Length, IndexFormat.UInt32);
            mesh.SetIndexBufferData(indices, 0, 0, indices.Length, flags);
            mesh.subMeshCount = subMeshes.Length;
            for (var s = 0; s < subMeshes.Length; s++) mesh.SetSubMesh(s, subMeshes[s], flags);
#if UNITY_6000_2_OR_NEWER
            if (lodCount <= 1) return;
            mesh.lodCount = lodCount;
            for (var s = 0; s < lods.Length; s++) mesh.SetLods(lods[s], s, flags);
#endif
        }

        /// Mesh regions have the original indices of their triangles, to show them again.
        private static void UpdateRegions(SkinnedMeshRenderer renderer, uint[] indices, Action<Object>? saveAsset)
        {
            foreach (var selector in renderer.GetComponents<BasisMeshRegionSelector>())
            {
                if (selector.data == null) continue;
                var data = Object.Instantiate(selector.data); // it can be an asset of the project
                data.name = selector.data.name;
                for (var t = 0; t < data.triangles.Length; t++)
                {
                    ref var triangle = ref data.triangles[t];
                    var first = (long)triangle.number * 3;
                    if (first + 2 >= indices.Length) continue;
                    (triangle.index0, triangle.index1, triangle.index2) = (indices[first], indices[first + 1], indices[first + 2]);
                }
                saveAsset?.Invoke(data);
                selector.data = data;
            }
        }
    }
}
