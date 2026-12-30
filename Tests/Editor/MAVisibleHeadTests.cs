using System;
using System.Collections.Generic;
using System.Linq;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.Constraints;
using Basis.Scripts.BasisSdk.MeshRegions;
using GatorDragonGames.JigglePhysics;
using HVR.Vixxy;
using nadena.dev.modular_avatar.core;
using nadena.dev.ndmf;
using NUnit.Framework;
using Unity.Collections;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using Random = System.Random;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// Visible Head Accessory. In first person, Basis sets the scale of the head bone to 0. See MAVisibleHeadRuntimeTests for heads that move.
    public class MAVisibleHeadTests
    {
        private MAFixture _f;
        private GameObject _avatar, _neck, _head;

        [SetUp]
        public void SetUp()
        {
            _f = new MAFixture();
            _avatar = _f.Avatar();
            _neck = MAFixture.Child(_avatar, "Neck");
            _neck.transform.localPosition = new Vector3(0f, 1.4f, 0f);
            _head = MAFixture.Child(_neck, "Head");
            _head.transform.SetLocalPositionAndRotation(new Vector3(0f, 0.1f, 0f), Quaternion.Euler(5f, 0f, 0f));
        }

        [TearDown] public void TearDown() => _f.TearDown();

        private MAVisibleHeadConverter Convert(params GameObject[] humanBones)
        {
            var converter = new MAVisibleHeadConverter(_avatar, _head.transform, humanBones.Select(b => b.transform), asset => _f.ToDestroy.Add(asset));
            converter.Convert();
            Assert.IsEmpty(_avatar.GetComponentsInChildren<ModularAvatarVisibleHeadAccessory>(true));
            return converter;
        }

        private static GameObject Accessory(GameObject parent, string name)
        {
            var go = MAFixture.Child(parent, name);
            go.AddComponent<ModularAvatarVisibleHeadAccessory>();
            return go;
        }

        private void FirstPerson() => _head.transform.localScale = Vector3.zero;

        // ---------- hierarchy ----------

        [Test]
        public void Accessory_KeepsItsPlaceAndSize_WhenTheHeadIsHidden()
        {
            _head.transform.localScale = Vector3.one * 1.1f;
            var hair = MAFixture.Child(_head, "Hair");
            hair.transform.SetLocalPositionAndRotation(new Vector3(0f, 0.2f, 0f), Quaternion.Euler(0f, 30f, 0f));
            hair.transform.localScale = new Vector3(1f, 2f, 1f);
            var clip = Accessory(hair, "Clip");
            clip.transform.SetLocalPositionAndRotation(new Vector3(0.1f, 0f, 0.1f), Quaternion.Euler(0f, 0f, 20f));
            var gem = MAFixture.Child(clip, "Gem");
            gem.transform.localPosition = Vector3.up * 0.05f;
            var glasses = Accessory(_head, "Glasses");
            var before = new[] { clip, gem, glasses }.ToDictionary(o => o, o => o.transform.localToWorldMatrix);

            Assert.IsEmpty(Convert().Report.Messages);
            FirstPerson();

            foreach (var (o, matrix) in before) AssertSame(matrix, o.transform.localToWorldMatrix, o.name);
            Assert.AreSame(clip.transform, gem.transform.parent);
            Assert.AreSame(_head.transform, hair.transform.parent, "the rest stays in the head");
            var copy = glasses.transform.parent;
            Assert.AreSame(_neck.transform, copy.parent);
            Assert.AreSame(copy, clip.transform.parent.parent, "one copy of the head");
            var constraint = _avatar.GetComponentsInChildren<BasisParentConstraint>(true).Single();
            Assert.AreSame(copy, constraint.transform);
            Assert.AreSame(_head.transform, constraint.GetSource(0).sourceTransform);
        }

        private static void AssertSame(Matrix4x4 expected, Matrix4x4 actual, string message)
        {
            for (var i = 0; i < 16; i++) Assert.AreEqual(expected[i], actual[i], 1e-4f, message);
        }

        [Test]
        public void NoComponent_ChangesNothing()
        {
            MAFixture.Child(_head, "Hair");
            Assert.IsEmpty(Convert().Report.Messages);
            Assert.AreEqual(1, _neck.transform.childCount);
        }

        [Test]
        public void Accessory_InsideAnother_MovesWithIt()
        {
            var hat = Accessory(_head, "Hat");
            var feather = Accessory(MAFixture.Child(hat, "Ribbon"), "Feather");
            Assert.IsEmpty(Convert().Report.Messages);
            Assert.AreSame(hat.transform, feather.transform.parent.parent);
        }

        private void AssertIgnored(GameObject accessory, params GameObject[] humanBones)
        {
            var parent = accessory.transform.parent;
            Assert.AreEqual(MAReactiveSeverity.Warning, Convert(humanBones).Report.Messages.Single().Severity);
            Assert.AreSame(parent, accessory.transform.parent);
            Assert.IsEmpty(_avatar.GetComponentsInChildren<BasisParentConstraint>(true));
        }

        [Test] public void NotBelowTheHead_IsIgnoredWithAWarning() => AssertIgnored(Accessory(_neck, "Scarf"));

        [Test]
        public void OnTheHead_IsIgnoredWithAWarning()
        {
            _head.AddComponent<ModularAvatarVisibleHeadAccessory>();
            AssertIgnored(_head);
        }

        [Test]
        public void WithAnEye_IsIgnoredWithAWarning()
        {
            var face = Accessory(_head, "Face");
            AssertIgnored(face, MAFixture.Child(face, "Eye"));
        }

        private void Jiggle(GameObject root, params GameObject[] excluded)
        {
            var go = MAFixture.Child(_avatar, "Jiggle", false);
            go.AddComponent<JiggleRig>().Configure(new JiggleRigData { rootBone = root.transform, excludedTransforms = excluded.Select(e => e.transform).ToArray() });
        }

        [Test]
        public void MovedByAJiggleRig_IsIgnoredWithAWarning()
        {
            var tail = MAFixture.Child(_head, "Ponytail");
            var ribbon = Accessory(MAFixture.Child(tail, "Ponytail 2"), "Ribbon");
            Jiggle(tail);
            AssertIgnored(ribbon);
        }

        [Test]
        public void RootOfAJiggleRig_IsVisible()
        {
            var tail = Accessory(_head, "Ponytail");
            MAFixture.Child(tail, "Ponytail 2");
            Jiggle(tail);
            Assert.IsEmpty(Convert().Report.Messages);
            Assert.AreNotSame(_head.transform, tail.transform.parent);
        }

        [Test]
        public void BelowAnObjectThatMovesByItself_IsIgnoredWithAWarning()
        {
            var holder = MAFixture.Child(_head, "Holder");
            holder.AddComponent<BasisRotationConstraint>();
            AssertIgnored(Accessory(holder, "Hat"));
        }

        // ---------- meshes ----------

        [Test]
        public void RandomMeshes_ShowWhatTouchesAnAccessory_AndOnlyThat([NUnit.Framework.Range(0, 59)] int seed)
        {
            var random = new Random(seed);
            bool Chance(int percent) => random.Next(100) < percent;
            float Between(float min, float max) => min + (float)random.NextDouble() * (max - min);

            var bones = new List<Transform> { _neck.transform, _head.transform };
            for (var i = 0; i < 8; i++)
            {
                var bone = MAFixture.Child(bones[random.Next(1, bones.Count)].gameObject, $"Bone {i}").transform;
                bone.SetLocalPositionAndRotation(new Vector3(Between(-0.3f, 0.3f), Between(-0.3f, 0.3f), Between(-0.3f, 0.3f)), Quaternion.Euler(random.Next(360), random.Next(360), random.Next(360)));
                bone.localScale = new Vector3(Between(0.5f, 1.5f), Between(0.5f, 1.5f), Between(0.5f, 1.5f));
                bones.Add(bone);
            }
            foreach (var bone in bones.Skip(2).OrderBy(_ => random.Next()).Take(random.Next(1, 4))) bone.gameObject.AddComponent<ModularAvatarVisibleHeadAccessory>();
            var visible = new HashSet<Transform>(_avatar.GetComponentsInChildren<ModularAvatarVisibleHeadAccessory>().SelectMany(c => c.GetComponentsInChildren<Transform>()));

            var lods = seed % 3 == 0;
            var materials = Chance(50) ? new Material[2] : null;
            var renderer = _f.GridRenderer(_avatar, "Face", 12, lods, materials, weights: false);
            var mesh = renderer.sharedMesh;
            var perVertex = new List<byte>();
            var weights = new List<BoneWeight1>();
            foreach (var vertex in mesh.vertices)
            {
                // Neighbours mostly have the same bone, as on a real mesh.
                var main = Mathf.Clamp((int)((vertex.x + 0.5f) * bones.Count), 0, bones.Count - 1);
                var count = Chance(60) ? 1 : random.Next(2, 6);
                var used = new List<int> { main };
                while (used.Count < count) { var next = random.Next(bones.Count); if (!used.Contains(next)) used.Add(next); }
                var values = used.Select(_ => Between(0.1f, 1f)).OrderByDescending(w => w).ToArray();
                perVertex.Add((byte)count);
                for (var i = 0; i < count; i++) weights.Add(new BoneWeight1 { boneIndex = used[i], weight = values[i] / values.Sum() });
            }
            using (var a = new NativeArray<byte>(perVertex.ToArray(), Allocator.Temp))
            using (var b = new NativeArray<BoneWeight1>(weights.ToArray(), Allocator.Temp)) mesh.SetBoneWeights(a, b);
            mesh.bindposes = bones.Select(b => b.worldToLocalMatrix * _avatar.transform.localToWorldMatrix).ToArray();
            renderer.bones = bones.ToArray();
            renderer.rootBone = Chance(50) ? _head.transform : null;

            var raw = MAVisibleHeadMesh.Indices(mesh);
            var selector = renderer.gameObject.AddComponent<BasisMeshRegionSelector>();
            var regions = ScriptableObject.CreateInstance<BasisMeshRegionData>();
            _f.ToDestroy.Add(regions);
            regions.regionNames = new[] { "Region" };
            regions.triangles = Enumerable.Range(0, raw.Length / 3).Where(_ => Chance(30))
                .Select(t => new BasisMeshRegionData.Triangle { number = (uint)t, index0 = raw[t * 3], index1 = raw[t * 3 + 1], index2 = raw[t * 3 + 2], mask = 1 }).ToArray();
            selector.data = regions;
            selector.regionVisible = new[] { true };
            var regionsBefore = regions.triangles.ToArray();
            var check = new MARegionCheck(renderer, selector);

            var before = new Corners(renderer);
            var scale = _head.transform.localScale;
            FirstPerson();
            var hiddenBefore = new Corners(renderer);
            _head.transform.localScale = scale;

            Assert.IsEmpty(Convert().Report.Messages);

            // For the others, nothing has changed.
            var after = new Corners(renderer);
            Assert.AreEqual(before.Bones.Length, after.Bones.Length, "same triangles, in all the LODs");
            for (var c = 0; c < before.Bones.Length; c++) Assert.Less(Vector3.Distance(before.Positions[c], after.Positions[c]), 1e-3f, $"corner {c}");
            CollectionAssert.AreEqual(before.Shapes, after.Shapes);

            FirstPerson();
            var hidden = new Corners(renderer);
            var shown = 0;
            for (var c = 0; c < before.Bones.Length; c++)
            {
                var first = c / 3 * 3;
                var touches = Enumerable.Range(first, 3).Any(i => before.Bones[i].Any(visible.Contains));
                if (touches) shown++;
                Assert.Less(Vector3.Distance(touches ? before.Positions[c] : hiddenBefore.Positions[c], hidden.Positions[c]), 1e-3f, $"corner {c}, touches an accessory: {touches}");
            }
            if (renderer.sharedMesh != mesh) Assert.Greater(shown, 0);
            if (renderer.bones.Any(visible.Contains)) Assert.AreNotEqual(0f, (renderer.rootBone != null ? renderer.rootBone : renderer.transform).lossyScale.x, "the bounds have a size");

            Assert.IsNull(check.Run(), "the mesh regions still match");
            CollectionAssert.AreEqual(regionsBefore, regions.triangles, "the original data is not changed");
            var current = renderer.sharedMesh;
            Assert.AreEqual(mesh.subMeshCount, current.subMeshCount);
            for (var s = 0; s < mesh.subMeshCount; s++)
            {
                Assert.AreEqual(mesh.GetSubMesh(s).indexStart, current.GetSubMesh(s).indexStart);
                Assert.AreEqual(mesh.GetSubMesh(s).indexCount, current.GetSubMesh(s).indexCount);
#if UNITY_6000_2_OR_NEWER
                if (lods) Assert.Greater(mesh.GetLods(s).Length, 1, "the test must have LODs");
                Assert.AreEqual(mesh.GetLods(s).Length, current.GetLods(s).Length);
#endif
            }
        }

        /// The corners of all the triangles, in the order of the index buffer: where they are in the world, and what they are attached to.
        private sealed class Corners
        {
            public readonly Vector3[] Positions;
            public readonly Transform[][] Bones;
            public readonly Vector3[] Shapes;

            public Corners(SkinnedMeshRenderer renderer)
            {
                var mesh = renderer.sharedMesh;
                var bones = renderer.bones;
                Assert.AreEqual(bones.Length, mesh.bindposes.Length);
                var matrices = bones.Zip(mesh.bindposes, (b, p) => b.localToWorldMatrix * p).ToArray();
                var vertices = mesh.vertices;
                var weights = mesh.GetAllBoneWeights().ToArray();
                var perVertex = mesh.GetBonesPerVertex().ToArray();
                var positions = new Vector3[vertices.Length];
                var bonesOf = new Transform[vertices.Length][];
                for (int v = 0, w = 0; v < vertices.Length; v++)
                {
                    bonesOf[v] = new Transform[perVertex[v]];
                    for (var i = 0; i < perVertex[v]; i++, w++)
                    {
                        positions[v] += matrices[weights[w].boneIndex].MultiplyPoint3x4(vertices[v]) * weights[w].weight;
                        bonesOf[v][i] = bones[weights[w].boneIndex];
                    }
                }
                var shape = new Vector3[vertices.Length];
                mesh.GetBlendShapeFrameVertices(0, 0, shape, null, null);

                var raw = MAVisibleHeadMesh.Indices(mesh);
                var corners = new int[raw.Length];
                for (var s = 0; s < mesh.subMeshCount; s++)
                {
                    var start = mesh.GetSubMesh(s).indexStart;
                    var end = s + 1 < mesh.subMeshCount ? mesh.GetSubMesh(s + 1).indexStart : raw.Length;
                    for (var i = start; i < end; i++) corners[i] = (int)raw[i] + (int)mesh.GetBaseVertex(s);
                }
                Positions = corners.Select(v => positions[v]).ToArray();
                Bones = corners.Select(v => bonesOf[v]).ToArray();
                Shapes = corners.Select(v => shape[v]).ToArray();
            }
        }

        private SkinnedMeshRenderer HalfAndHalf(Transform left, Transform right, int cells = 8, bool lods = false)
        {
            var renderer = _f.GridRenderer(_avatar, "Face", cells, lods);
            var mesh = renderer.sharedMesh;
            mesh.boneWeights = mesh.vertices.Select(v => new BoneWeight { boneIndex0 = v.x < 0f ? 0 : 1, weight0 = 1f }).ToArray();
            mesh.bindposes = new[] { left, right }.Select(b => b.worldToLocalMatrix * _avatar.transform.localToWorldMatrix).ToArray();
            renderer.bones = new[] { left, right };
            return renderer;
        }

        [Test]
        public void MeshOfTheAccessoryOnly_IsNotChanged_ButItsBoundsAre()
        {
            var hat = Accessory(_head, "Hat");
            var renderer = HalfAndHalf(hat.transform, MAFixture.Child(hat, "Feather").transform);
            renderer.rootBone = _head.transform;
            var mesh = renderer.sharedMesh;
            Assert.IsEmpty(Convert().Report.Messages);
            Assert.AreSame(mesh, renderer.sharedMesh);
            Assert.AreSame(hat.transform.parent, renderer.rootBone);
        }

        [Test]
        public void MeshAttachedToABoneThatMovesByItself_IsNotSplitThere()
        {
            var hat = Accessory(_head, "Hat");
            var tail = MAFixture.Child(_head, "Ponytail");
            var renderer = HalfAndHalf(hat.transform, tail.transform);
            var mesh = renderer.sharedMesh;
            Jiggle(tail);
            Assert.AreEqual("visible-head-mesh", Convert().Report.Messages.Single().Key);
            Assert.AreSame(mesh, renderer.sharedMesh);
        }

        [Test]
        public void MeshThatNoLongerFitsIn16Bits([Values(false, true)] bool lods)
        {
            var hat = Accessory(_head, "Hat");
            var renderer = HalfAndHalf(hat.transform, _head.transform, 254, lods); // 65025 vertices
            var mesh = renderer.sharedMesh;
            mesh.boneWeights = mesh.vertices.Select((v, i) => new BoneWeight { boneIndex0 = i % 2, weight0 = 1f }).ToArray();
            Assert.AreEqual(IndexFormat.UInt16, mesh.indexFormat);
            var before = new Corners(renderer);
            Assert.IsEmpty(Convert().Report.Messages);
            Assert.AreEqual(IndexFormat.UInt32, renderer.sharedMesh.indexFormat);
            Assert.AreEqual(mesh.GetSubMesh(0).indexCount, renderer.sharedMesh.GetSubMesh(0).indexCount);
#if UNITY_6000_2_OR_NEWER
            Assert.AreEqual(lods, mesh.lodCount > 1);
            Assert.AreEqual(mesh.lodCount, renderer.sharedMesh.lodCount);
            CollectionAssert.AreEqual(mesh.GetLods(0), renderer.sharedMesh.GetLods(0));
#endif
            FirstPerson();
            var after = new Corners(renderer);
            Assert.AreEqual(before.Positions.Length, after.Positions.Length);
            for (var c = 0; c < before.Positions.Length; c++)
            {
                var first = c / 3 * 3;
                // Making LODs changes the order of the vertices: some triangles then only have vertices of the head.
                var touches = before.Bones[first][0] == hat.transform || before.Bones[first + 1][0] == hat.transform || before.Bones[first + 2][0] == hat.transform;
                if (!lods && !touches) Assert.Fail("in this mesh, all the triangles touch the hat");
                var expected = touches ? before.Positions[c] : _head.transform.position;
                if ((expected - after.Positions[c]).sqrMagnitude > 1e-6f) Assert.Fail($"corner {c}: expected {expected}, was {after.Positions[c]}");
            }
        }

        // ---------- build ----------

        [Test]
        public void ThroughNDMF_OnAHumanoidAvatar()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            var bones = new Dictionary<string, Transform>();
            void Bone(string name, string parent, float x, float y) // positions in the avatar
            {
                var bone = MAFixture.Child(parent != null ? bones[parent].gameObject : avatar, name).transform;
                bone.position = new Vector3(x, y, 0f);
                bones.Add(name, bone);
            }
            Bone("Hips", null, 0f, 1f);
            Bone("Spine", "Hips", 0f, 1.2f);
            Bone("Head", "Spine", 0f, 1.6f);
            foreach (var (side, x) in new[] { ("Left", -1f), ("Right", 1f) })
            {
                Bone(side + "UpperArm", "Spine", x * 0.2f, 1.45f);
                Bone(side + "LowerArm", side + "UpperArm", x * 0.45f, 1.45f);
                Bone(side + "Hand", side + "LowerArm", x * 0.7f, 1.45f);
                Bone(side + "UpperLeg", "Hips", x * 0.1f, 0.95f);
                Bone(side + "LowerLeg", side + "UpperLeg", x * 0.1f, 0.5f);
                Bone(side + "Foot", side + "LowerLeg", x * 0.1f, 0.08f);
            }
            var human = AvatarBuilder.BuildHumanAvatar(avatar, new HumanDescription
            {
                human = bones.Keys.Select(b => new HumanBone { boneName = b, humanName = b, limit = new HumanLimit { useDefaultValues = true } }).ToArray(),
                skeleton = avatar.GetComponentsInChildren<Transform>().Select(t => new SkeletonBone { name = t.name, position = t.localPosition, rotation = t.localRotation, scale = t.localScale }).ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f, upperLegTwist = 0.5f, lowerLegTwist = 0.5f, armStretch = 0.05f, legStretch = 0.05f,
            });
            _f.ToDestroy.Add(human);
            Assert.IsTrue(human.isValid && human.isHuman, "the test avatar is humanoid");
            avatar.AddComponent<Animator>().avatar = human;

            var hair = MAFixture.Child(bones["Head"].gameObject, "Hair", false);
            var clip = Accessory(hair, "Clip");
            clip.transform.localPosition = Vector3.up * 0.1f;
            clip.AddComponent<BoxCollider>();
            var fixedSign = Accessory(bones["Head"].gameObject, "Sign");
            fixedSign.AddComponent<BoxCollider>();
            fixedSign.AddComponent<ModularAvatarWorldFixedObject>();
            var menu = MAFixture.Child(avatar, "Menu");
            MAFixture.Toggle(menu);
            MAFixture.ObjectToggle(menu, hair, true);
            var position = clip.transform.position;

            // The object of a Bone Proxy starts outside of the head, and the accessory is a child of it.
            var hat = MAFixture.Child(avatar, "Hat");
            hat.transform.localPosition = new Vector3(0f, 1.8f, 0f);
            var proxy = hat.AddComponent<ModularAvatarBoneProxy>();
            proxy.target = bones["Head"];
            proxy.attachmentMode = BoneProxyAttachmentMode.AsChildKeepWorldPose;
            var feather = Accessory(hat, "Feather");
            feather.transform.localPosition = Vector3.up * 0.1f;
            feather.AddComponent<BoxCollider>();
            var featherMatrix = feather.transform.localToWorldMatrix;

            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);

            var head = avatar.GetComponent<Animator>().GetBoneTransform(HumanBodyBones.Head);
            Assert.IsNotNull(head, "still humanoid");
            Assert.IsFalse(clip.transform.IsChildOf(head));
            Assert.AreSame(head.parent, clip.transform.parent.parent.parent);
            Assert.Less(Vector3.Distance(position, clip.transform.position), 1e-4f);
            Assert.IsFalse(clip.transform.parent.gameObject.activeSelf, "off, as the hair is");
            Assert.AreEqual(1, avatar.GetComponentsInChildren<HVRVixxyControl>(true).Count(c => c.activations.Any(a => a.component == clip.transform.parent)), "and toggled with it");
            Assert.AreSame(avatar.transform.Find(MAWorldFixedConverter.WorldRootName), fixedSign.transform.parent);

            Assert.IsFalse(feather.transform.IsChildOf(head));
            Assert.AreSame(head.parent, feather.transform.parent.parent.parent, "below a copy of the hat, in a copy of the head");
            head.localScale = Vector3.zero;
            AssertSame(featherMatrix, feather.transform.localToWorldMatrix, "the feather in first person");
        }
    }
}
