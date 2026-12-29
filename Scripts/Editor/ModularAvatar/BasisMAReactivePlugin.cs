#nullable enable
using System;
using System.Collections.Generic;
using HVR.Basis.NDMF.ModularAvatar;
using nadena.dev.ndmf;
using nadena.dev.ndmf.animator;
using nadena.dev.ndmf.localization;

[assembly: ExportsPlugin(typeof(BasisMAReactivePlugin))]
namespace HVR.Basis.NDMF.ModularAvatar
{
    /// Modular Avatar reactive components and menu items on Basis, through Vixxy and Basis Mesh Regions. See <see cref="MAReactiveConverter"/>.
    ///
    /// The conversion takes the place of Modular Avatar's own reactive pass: it runs after everything that Modular Avatar does before this pass
    /// (EditorOnly components are gone, Mesh Settings and Scale Adjuster are applied), and before Merge Armature moves objects around.
    [RunsOnPlatforms("org.basisvr.basis-framework")]
    public class BasisMAReactivePlugin : Plugin<BasisMAReactivePlugin>
    {
        internal const string ConvertPassName = "Convert Modular Avatar reactive components to Vixxy";

        // The passes of Modular Avatar are internal, and they can only be referred to by name.
        internal const string LastPassBeforeReactive = "nadena.dev.modular_avatar.core.editor.ScaleAdjusterPass";
        internal const string ReactivePass = "nadena.dev.modular-avatar/sequence#1/anonymous#3";
        internal const string VisibleHeadPassName = "Convert Modular Avatar Visible Head Accessory";
        internal const string WorldFixedPassName = "Convert Modular Avatar World Fixed Object";
        internal const string WorldScalePassName = "Convert Modular Avatar World Scale Object";
        internal const string MoveToPass = "nadena.dev.modular_avatar.core.editor.MoveToPluginPass";
        internal const string ReplaceObjectPass = "nadena.dev.modular_avatar.core.editor.plugin.ReplaceObjectPluginPass";
        private const string ModularAvatarContext = "nadena.dev.modular_avatar.core.editor.ModularAvatarContext";

        public override string QualifiedName => "dev.hai-vr.basis.ndmf.modular-avatar-reactive";
        public override string DisplayName => "Basis: Modular Avatar reactive components";

        private static readonly Localizer Localizer = new("en-US", () => new List<(string, Func<string, string>)>
        {
            ("en-US", key => key.EndsWith(":description") ? "{0}" : key.StartsWith("hvr.ma.") ? "Modular Avatar on Basis" : null!)
        });

        private sealed class RegionChecks
        {
            public readonly List<MARegionCheck> List = new();
        }

        private sealed class Moves
        {
            public readonly List<MAMoveConstraints> List = new();
        }

        /// Never runs: WaitFor takes a pass, and only uses its name. (AfterPass takes a name, but in NDMF it orders the passes the other way around.)
        private sealed class ScaleAdjusterName : Pass<ScaleAdjusterName>
        {
            public override string QualifiedName => LastPassBeforeReactive;
            protected override void Execute(BuildContext context) => throw new NotSupportedException();
        }

        private sealed class MoveToName : Pass<MoveToName>
        {
            public override string QualifiedName => MoveToPass;
            protected override void Execute(BuildContext context) => throw new NotSupportedException();
        }

        protected override void Configure()
        {
            InPhase(BuildPhase.Transforming).WithCompatibleExtension(ModularAvatarContext, sequence => sequence
                .WaitFor(ScaleAdjusterName.Instance)
                .Run(ConvertPassName, Convert)
                .BeforePass(ReactivePass));

            // Where Modular Avatar does it for VRChat: after the objects that follow bones were moved to them.
            InPhase(BuildPhase.Transforming).WithCompatibleExtensions(new[] { ModularAvatarContext, typeof(AnimatorServicesContext).FullName! }, sequence => sequence
                .WaitFor(MoveToName.Instance)
                .Run(VisibleHeadPassName, ConvertVisibleHead)
                .Then.Run(WorldFixedPassName, ConvertWorldFixed)
                .Then.Run(WorldScalePassName, ConvertWorldScale)
                .BeforePass(ReplaceObjectPass));

            InPhase(BuildPhase.PlatformFinish).Run("Check the mesh regions made from Modular Avatar components", CheckRegions)
                .Then.Run("Place the rest of the Modular Avatar moves", PlaceRests);
        }

        private static void Convert(BuildContext context)
        {
            var converter = new MAReactiveConverter(context.AvatarRootObject, asset => context.AssetSaver.SaveAsset(asset));
            converter.Convert();
            foreach (var message in converter.Report.Messages) Report(message);
            context.GetState<RegionChecks>().List.AddRange(converter.RegionChecks);
            context.GetState<Moves>().List.AddRange(converter.Moves.Values);
        }

        private static void ConvertVisibleHead(BuildContext context)
        {
            var converter = MAVisibleHeadConverter.ForAvatar(context.AvatarRootObject, asset => context.AssetSaver.SaveAsset(asset));
            converter.Convert();
            foreach (var message in converter.Report.Messages) Report(message);
        }

        private static void ConvertWorldFixed(BuildContext context)
        {
            var converter = new MAWorldFixedConverter(context.AvatarRootObject);
            converter.Convert();
            foreach (var message in converter.Report.Messages) Report(message);
        }

        private static void ConvertWorldScale(BuildContext context)
        {
            var converter = new MAWorldScaleConverter(context.AvatarRootObject);
            converter.Convert();
            foreach (var message in converter.Report.Messages) Report(message);
        }

        private static void PlaceRests(BuildContext context)
        {
            foreach (var move in context.GetState<Moves>().List) move.PlaceRest();
        }

        private static void CheckRegions(BuildContext context)
        {
            foreach (var check in context.GetState<RegionChecks>().List)
            {
                var problem = check.Run();
                if (problem == null) continue;
                Report(new MAReactiveMessage { Severity = MAReactiveSeverity.Error, Key = "regions-changed", Text = problem });
                BasisDebug.LogError($"[Basis MA reactive] {problem}", BasisDebug.LogTag.Avatar);
            }
        }

        private static void Report(MAReactiveMessage message)
        {
            var severity = message.Severity switch
            {
                MAReactiveSeverity.Error => ErrorSeverity.Error,
                MAReactiveSeverity.Warning => ErrorSeverity.NonFatal,
                _ => ErrorSeverity.Information,
            };
            if (message.Reference != null) ErrorReport.ReportError(Localizer, severity, "hvr.ma." + message.Key, message.Text, message.Reference);
            else ErrorReport.ReportError(Localizer, severity, "hvr.ma." + message.Key, message.Text);
        }
    }
}
