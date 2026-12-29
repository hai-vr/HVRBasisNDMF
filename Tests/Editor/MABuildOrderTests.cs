using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Basis.Scripts.BasisSdk;
using Basis.Scripts.BasisSdk.MeshRegions;
using nadena.dev.ndmf;
using NUnit.Framework;
using UnityEngine;
using Object = UnityEngine.Object;

namespace HVR.Basis.NDMF.ModularAvatar.Tests
{
    /// When the conversion runs in the build, and what happens when the mesh changes after it.
    public class MABuildOrderTests
    {
        private MAFixture _f;

        [SetUp] public void SetUp() => _f = new MAFixture();
        [TearDown] public void TearDown() => _f.TearDown();

        /// All the passes of a Basis build, in order.
        private static (List<string> passes, List<string> names, string log) Passes()
        {
            const BindingFlags any = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic;
            var type = typeof(AvatarProcessor).Assembly.GetType("nadena.dev.ndmf.PluginResolver", true);
            var constructor = type.GetConstructors(any).First(c => c.GetParameters().Length == 2 && c.GetParameters()[1].ParameterType == typeof(bool));
            var resolver = constructor.Invoke(new object[] { BasisFrameworkPlatform.Instance, false });

            var passes = new List<string>();
            var names = new List<string>();
            foreach (var phase in (IEnumerable)type.GetProperty("Passes", any).GetValue(resolver))
            {
                foreach (var pass in (IEnumerable)phase.GetType().GetField("Item2").GetValue(phase))
                {
                    var instance = pass.GetType().GetProperty("InstantiatedPass", any).GetValue(pass);
                    passes.Add((string)typeof(AvatarProcessor).Assembly.GetType("nadena.dev.ndmf.IPass", true).GetProperty("QualifiedName", any).GetValue(instance));
                    names.Add((string)pass.GetType().GetProperty("Description", any).GetValue(pass));
                }
            }

            return (passes, names, string.Join("\n", passes.Zip(names, (a, b) => $"{a} [{b}]")));
        }

        /// The passes are referred to by name, as they are internal to Modular Avatar: this fails if an update of Modular Avatar renames them.
        [Test]
        public void ConversionRunsRightBeforeTheReactivePassOfModularAvatar()
        {
            var (passes, names, log) = Passes();
            var convert = names.IndexOf(BasisMAReactivePlugin.ConvertPassName);
            var reactive = passes.IndexOf(BasisMAReactivePlugin.ReactivePass);
            Assert.GreaterOrEqual(convert, 0, log);
            Assert.GreaterOrEqual(reactive, 0, log);
            Assert.AreEqual("Reactive Components", names[reactive], log);
            Assert.AreEqual(BasisMAReactivePlugin.LastPassBeforeReactive, passes[convert - 1], log);
            Assert.Less(convert, reactive, log);
            Assert.Less(reactive, passes.IndexOf("nadena.dev.modular_avatar.core.editor.plugin.MergeArmaturePluginPass"), log);
        }

        [Test]
        public void HeadAndWorldObjectsRunRightAfterMoveTo_AsInModularAvatarForVRChat()
        {
            var (passes, names, log) = Passes();
            var convert = names.IndexOf(BasisMAReactivePlugin.VisibleHeadPassName);
            Assert.GreaterOrEqual(convert, 1, log);
            Assert.AreEqual(BasisMAReactivePlugin.MoveToPass, passes[convert - 1], log);
            Assert.AreEqual(BasisMAReactivePlugin.WorldFixedPassName, names[convert + 1], log);
            Assert.AreEqual(BasisMAReactivePlugin.WorldScalePassName, names[convert + 2], log);
            Assert.Greater(passes.IndexOf(BasisMAReactivePlugin.ReplaceObjectPass), convert, log);
        }

        [Test]
        public void ThroughNDMF_EditorOnlyComponentsAreIgnored_AndRegionsSurviveTheBuild()
        {
            var avatar = new GameObject("NDMF Avatar");
            _f.ToDestroy.Add(avatar);
            avatar.AddComponent<BasisAvatar>();
            var body = _f.GridRenderer(avatar, "Body");
            var original = MAInternals.Triangles(body.sharedMesh).Count;
            var cut = MAFixture.Child(avatar, "Cut");
            MAFixture.Toggle(cut);
            MAFixture.AxisCutter(cut, body, Vector3.zero, Vector3.right);
            var editorOnly = MAFixture.Child(avatar, "Editor only");
            editorOnly.tag = "EditorOnly";
            MAFixture.AxisCutter(editorOnly, body, Vector3.zero, Vector3.up);

            AvatarProcessor.ProcessAvatar(avatar, BasisFrameworkPlatform.Instance);

            Assert.AreEqual(original, MAInternals.Triangles(body.sharedMesh).Count, "the EditorOnly cutter would have removed triangles");
            var selector = body.GetComponent<BasisMeshRegionSelector>();
            Assert.NotNull(selector, "regions are kept when nothing changed the mesh");
            CollectionAssert.AreEqual(new[] { "Cut Cut" }, selector.data.regionNames);
        }

        private (SkinnedMeshRenderer, MARegionCheck) WithARegion()
        {
            var avatar = _f.Avatar();
            var body = _f.GridRenderer(avatar, "Body");
            var cut = MAFixture.Child(avatar, "Cut");
            MAFixture.Toggle(cut);
            MAFixture.AxisCutter(cut, body, Vector3.zero, Vector3.right);
            var converter = new MAReactiveConverter(avatar);
            converter.Convert();
            return (body, converter.RegionChecks.Single());
        }

        private Mesh Copy(Mesh mesh)
        {
            var copy = Object.Instantiate(mesh);
            _f.ToDestroy.Add(copy);
            return copy;
        }

        [Test]
        public void RegionCheck_Passes_WhenTheTrianglesAreTheSame()
        {
            var (body, check) = WithARegion();
            Assert.IsNull(check.Run());
            var copy = Copy(body.sharedMesh);
            copy.colors = copy.vertices.Select(_ => Color.red).ToArray();
            copy.vertices = copy.vertices.Select(v => v * 2f).ToArray();
            body.sharedMesh = copy;
            Assert.IsNull(check.Run());
            Assert.NotNull(body.GetComponent<BasisMeshRegionSelector>());
        }

        [TestCase("reorder")]
        [TestCase("remove")]
        [TestCase("null")]
        public void RegionCheck_RemovesTheRegions_WhenTheTrianglesChanged(string change)
        {
            var (body, check) = WithARegion();
            var copy = Copy(body.sharedMesh);
            var triangles = copy.triangles;
            copy.triangles = change == "reorder"
                ? Enumerable.Range(0, triangles.Length / 3).Reverse().SelectMany(t => new[] { triangles[t * 3], triangles[t * 3 + 1], triangles[t * 3 + 2] }).ToArray()
                : triangles.Take(3).ToArray();
            body.sharedMesh = change == "null" ? null : copy;
            StringAssert.Contains("Body", check.Run());
            Assert.IsNull(body.GetComponent<BasisMeshRegionSelector>());
        }

        [Test]
        public void RegionCheck_Reports_WhenTheRendererIsGone()
        {
            var (body, check) = WithARegion();
            Object.DestroyImmediate(body.gameObject);
            StringAssert.Contains("Body", check.Run());
        }
    }
}
