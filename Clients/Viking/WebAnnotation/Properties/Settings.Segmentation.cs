using System;
using System.Configuration;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Xml.Linq;

namespace WebAnnotation.Properties
{
    internal sealed partial class Settings
    {
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("0.03")]
        public double SegmentationHoleDropFraction
        {
            get => (double)this[nameof(SegmentationHoleDropFraction)];
            set => this[nameof(SegmentationHoleDropFraction)] = value;
        }

        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("8")]
        public int SegmentationEdgeCleanupRadius
        {
            get => (int)this[nameof(SegmentationEdgeCleanupRadius)];
            set => this[nameof(SegmentationEdgeCleanupRadius)] = value;
        }

        /// <summary>
        /// SAM2 logit a pixel must exceed to be object; sent as SegmentTilesRequest.MaskThreshold.
        /// SAM2's own default is 0; Viking starts at 0.5 to trim the slight over-segmentation.
        /// Keep in step with <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_SEGMENTATION_MASK_THRESHOLD"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("0.5")]
        public double SegmentationMaskThreshold
        {
            get => (double)this[nameof(SegmentationMaskThreshold)];
            set => this[nameof(SegmentationMaskThreshold)] = value;
        }

        /// <summary>
        /// Sent as SegmentTilesRequest.UseMaskInput: the server runs a second SAM2 pass seeded with the first pass's logits.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool SegmentationUseMaskInput
        {
            get => (bool)this[nameof(SegmentationUseMaskInput)];
            set => this[nameof(SegmentationUseMaskInput)] = value;
        }

        /// <summary>
        /// Narrowest part of a SAM2 mask Viking keeps, in nanometers. Anything thinner is cut before the outline is traced,
        /// because no cytoplasm connection can be narrower than a membrane (about 7 to 10 nm). 0 keeps everything.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("10")]
        public double SegmentationMinFeatureNanometers
        {
            get => (double)this[nameof(SegmentationMinFeatureNanometers)];
            set => this[nameof(SegmentationMinFeatureNanometers)] = value;
        }

        /// <summary>
        /// Standard deviation, in logit samples (four pixels each), of the smoothing applied to the logits before they are
        /// traced. 0 traces them as sent. Read when a response is decoded, so it applies to the next segmentation.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("0.5")]
        public double SegmentationSmoothingSigma
        {
            get => (double)this[nameof(SegmentationSmoothingSigma)];
            set => this[nameof(SegmentationSmoothingSigma)] = value;
        }

        /// <summary>
        /// When true Viking moves each traced SAM2 contour onto the nearest strong bright-to-dark edge of the captured
        /// image (<c>SegmentationEdgeSnap</c>). Client-side only: nothing is sent to the server, and a change retraces
        /// the proposals already on screen from their stored masks.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool SegmentationEdgeSnapEnabled
        {
            get => (bool)this[nameof(SegmentationEdgeSnapEnabled)];
            set => this[nameof(SegmentationEdgeSnapEnabled)] = value;
        }

        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeCircles
        {
            get => (bool)this[nameof(AutoPolygonizeCircles)];
            set => this[nameof(AutoPolygonizeCircles)] = value;
        }

        /// <summary>
        /// True after the user toggles Auto Polygonize Circles. Until then the role default applies
        /// (review/admin on, annotate off) and this flag stays false across restarts.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeCirclesUserSet
        {
            get => (bool)this[nameof(AutoPolygonizeCirclesUserSet)];
            set => this[nameof(AutoPolygonizeCirclesUserSet)] = value;
        }

        /// <summary>
        /// Minimum circle radius, in nanometers, for auto-polygonize.
        /// Default <see cref="DefaultAutoPolygonizeMinRadiusNanometers"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("40")]
        public double AutoPolygonizeMinRadiusNanometers
        {
            get => (double)this[nameof(AutoPolygonizeMinRadiusNanometers)];
            set => this[nameof(AutoPolygonizeMinRadiusNanometers)] = value;
        }

        /// <summary>
        /// True after <see cref="MigrateLegacyAutoPolygonizeMinRadius"/> has run for this user.config.
        /// Stops a later explicit choice of the old 75 nm default from being rewritten to 40.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeMinRadiusMigrated
        {
            get => (bool)this[nameof(AutoPolygonizeMinRadiusMigrated)];
            set => this[nameof(AutoPolygonizeMinRadiusMigrated)] = value;
        }

        /// <summary>Factory default for <see cref="AutoPolygonizeMinRadiusNanometers"/>. Keep in step with the settings attribute.</summary>
        internal const double DefaultAutoPolygonizeMinRadiusNanometers = 40.0;

        /// <summary>
        /// First shipped default. Any settings save wrote it into user.config, so a version
        /// upgrade kept restoring 75 even after the factory default changed.
        /// </summary>
        internal const double LegacyAutoPolygonizeMinRadiusNanometers = 75.0;

        /// <summary>
        /// Coarsest camera downsample at which auto-segment still runs. A coarser view is skipped.
        /// Default 2, so downsample 2 runs and DS 3 does not. The preference allows 1 to 6;
        /// <see cref="WebAnnotation.Global.AnnotationSettings.AutoPolygonizeMaxDownsample"/> clamps a saved value above 6.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("2")]
        public double AutoPolygonizeMaxDownsample
        {
            get => (double)this[nameof(AutoPolygonizeMaxDownsample)];
            set => this[nameof(AutoPolygonizeMaxDownsample)] = value;
        }

        /// <summary>
        /// True plays a one-shot shimmer over each newly shown auto-polygonize proposal.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool AutoPolygonizeShimmerEnabled
        {
            get => (bool)this[nameof(AutoPolygonizeShimmerEnabled)];
            set => this[nameof(AutoPolygonizeShimmerEnabled)] = value;
        }

        /// <summary>
        /// True runs the interactive segmentation step (with accept, cancel and skip buttons) after the user
        /// drags a linked annotation onto the next section. False places the dragged polygon as it is.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool SegmentLinkedAnnotations
        {
            get => (bool)this[nameof(SegmentLinkedAnnotations)];
            set => this[nameof(SegmentLinkedAnnotations)] = value;
        }

        /// <summary>
        /// True settles a saved outline's overlap with a same-type neighbour by segmentation after the trim: the contested
        /// area is split along the boundary SAM2 sees. False keeps the trim (the neighbour keeps the overlap).
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool SettleOverlapsWithSegmentation
        {
            get => (bool)this[nameof(SettleOverlapsWithSegmentation)];
            set => this[nameof(SettleOverlapsWithSegmentation)] = value;
        }

        /// <summary>
        /// Peak alpha of the shimmer lines, 0.1 to 1. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_SHIMMER_BRIGHTNESS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("0.6")]
        public double AutoPolygonizeShimmerBrightness
        {
            get => (double)this[nameof(AutoPolygonizeShimmerBrightness)];
            set => this[nameof(AutoPolygonizeShimmerBrightness)] = value;
        }

        /// <summary>
        /// Milliseconds the shimmer takes to cross a proposal, 250 to 1000. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_SHIMMER_DURATION_MS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("750")]
        public int AutoPolygonizeShimmerDurationMs
        {
            get => (int)this[nameof(AutoPolygonizeShimmerDurationMs)];
            set => this[nameof(AutoPolygonizeShimmerDurationMs)] = value;
        }

        /// <summary>
        /// Shimmer look as the integer of <see cref="WebAnnotation.WPF.Forms.AutoPolygonizeShimmerStyle"/>
        /// (0 Sweep, 1 Ripple, 2 Random). Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_SHIMMER_STYLE"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("2")]
        public int AutoPolygonizeShimmerStyle
        {
            get => (int)this[nameof(AutoPolygonizeShimmerStyle)];
            set => this[nameof(AutoPolygonizeShimmerStyle)] = value;
        }

        /// <summary>
        /// True shows the accept and hide buttons inside each auto-segmentation proposal. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTONS_ENABLED"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool AutoPolygonizeButtonsEnabled
        {
            get => (bool)this[nameof(AutoPolygonizeButtonsEnabled)];
            set => this[nameof(AutoPolygonizeButtonsEnabled)] = value;
        }

        /// <summary>
        /// True shows the closed-eye hide button on each annotation. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_PEN_HIDE_BUTTONS_ENABLED"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("True")]
        public bool PenHideButtonsEnabled
        {
            get => (bool)this[nameof(PenHideButtonsEnabled)];
            set => this[nameof(PenHideButtonsEnabled)] = value;
        }

        /// <summary>
        /// Milliseconds an annotation takes to fade out when Del or its closed eye hides it, 0 (instant) to 1000. Keep the
        /// default in step with <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_HIDE_FADE_OUT_MS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("500")]
        public int HideFadeOutMs
        {
            get => (int)this[nameof(HideFadeOutMs)];
            set => this[nameof(HideFadeOutMs)] = value;
        }

        /// <summary>
        /// Proposal button diameter in screen pixels at 1x; the buttons keep this size in the image. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTON_SIZE_PIXELS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("56")]
        public int AutoPolygonizeButtonSizePixels
        {
            get => (int)this[nameof(AutoPolygonizeButtonSizePixels)];
            set => this[nameof(AutoPolygonizeButtonSizePixels)] = value;
        }

        /// <summary>
        /// Smallest proposal button diameter, in screen pixels, that can be clicked; smaller buttons fade out. Keep the
        /// default in step with <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTON_MIN_PIXELS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("12")]
        public int AutoPolygonizeButtonMinPixels
        {
            get => (int)this[nameof(AutoPolygonizeButtonMinPixels)];
            set => this[nameof(AutoPolygonizeButtonMinPixels)] = value;
        }

        /// <summary>
        /// Opacity of the proposal buttons, 0.3 to 1. Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTON_OPACITY"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("0.75")]
        public double AutoPolygonizeButtonOpacity
        {
            get => (double)this[nameof(AutoPolygonizeButtonOpacity)];
            set => this[nameof(AutoPolygonizeButtonOpacity)] = value;
        }

        /// <summary>
        /// Milliseconds after the first click is released before a proposal button shows "?" and takes the second click.
        /// Keep the default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTON_CONFIRM_DELAY_MS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("300")]
        public int AutoPolygonizeButtonConfirmDelayMs
        {
            get => (int)this[nameof(AutoPolygonizeButtonConfirmDelayMs)];
            set => this[nameof(AutoPolygonizeButtonConfirmDelayMs)] = value;
        }

        /// <summary>
        /// Seconds a clicked proposal button waits for its second click before it returns to its check or X. Keep the
        /// default in step with
        /// <see cref="WebAnnotation.Global.AnnotationSettings.DEFAULT_AUTOPOLYGONIZE_BUTTON_CONFIRM_TIMEOUT_SECONDS"/>.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("2")]
        public double AutoPolygonizeButtonConfirmTimeoutSeconds
        {
            get => (double)this[nameof(AutoPolygonizeButtonConfirmTimeoutSeconds)];
            set => this[nameof(AutoPolygonizeButtonConfirmTimeoutSeconds)] = value;
        }

        /// <summary>
        /// Stored mask-overlay choice. Debug builds ignore this until
        /// <see cref="AutoPolygonizeOverlayMasksUserSet"/> is true.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeOverlayMasks
        {
            get => (bool)this[nameof(AutoPolygonizeOverlayMasks)];
            set => this[nameof(AutoPolygonizeOverlayMasks)] = value;
        }

        /// <summary>
        /// True after the user toggles Overlay returned masks. Until then debug builds
        /// show masks and release builds do not, and this flag stays false across restarts.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeOverlayMasksUserSet
        {
            get => (bool)this[nameof(AutoPolygonizeOverlayMasksUserSet)];
            set => this[nameof(AutoPolygonizeOverlayMasksUserSet)] = value;
        }

        /// <summary>
        /// Stored prompt-dot choice. Debug builds ignore this until
        /// <see cref="AutoPolygonizeOverlayPromptsUserSet"/> is true.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeOverlayPrompts
        {
            get => (bool)this[nameof(AutoPolygonizeOverlayPrompts)];
            set => this[nameof(AutoPolygonizeOverlayPrompts)] = value;
        }

        /// <summary>
        /// True after the user toggles foreground/background prompt dots. Until then debug builds
        /// show the dots and release builds do not, and this flag stays false across restarts.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeOverlayPromptsUserSet
        {
            get => (bool)this[nameof(AutoPolygonizeOverlayPromptsUserSet)];
            set => this[nameof(AutoPolygonizeOverlayPromptsUserSet)] = value;
        }

        /// <summary>
        /// When true, auto-polygonize outlines are omitted while the mask overlay is visible.
        /// Ignored while masks are off, which always draws the rings.
        /// </summary>
        [global::System.Configuration.UserScopedSettingAttribute()]
        [global::System.Diagnostics.DebuggerNonUserCodeAttribute()]
        [global::System.Configuration.DefaultSettingValueAttribute("False")]
        public bool AutoPolygonizeHideSegmentationRings
        {
            get => (bool)this[nameof(AutoPolygonizeHideSegmentationRings)];
            set => this[nameof(AutoPolygonizeHideSegmentationRings)] = value;
        }

        /// <summary>
        /// Copies this settings section from the previous Viking.exe version once, then applies
        /// <see cref="MigrateLegacyAutoPolygonizeMinRadius"/>.
        /// Viking's startup upgrade only migrates Viking.Properties.Settings, so a version bump
        /// otherwise drops annotation preferences, including the mask overlay.
        /// A same-version user.config that already has this section is not upgraded again.
        /// The min-radius migration still runs until its flag is set.
        /// Called from <see cref="WebAnnotation.Global.AnnotationSettings"/> before any setting is read.
        /// </summary>
        internal static void UpgradeFromPreviousVersionIfNeeded()
        {
            try
            {
                if (!CurrentVersionHasSavedSettings())
                {
                    Default.Upgrade();
                    Default.Save();
                }

                MigrateLegacyAutoPolygonizeMinRadius();
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[WebAnnotation] Settings upgrade failed: {ex.Message}");
            }
        }

        /// <summary>
        /// True when this Viking version's user.config already contains the WebAnnotation section.
        /// The section is not declared on Viking.exe, so this reads the file instead of ConfigurationManager.
        /// A new version folder has no file, which is the only time <see cref="ApplicationSettingsBase.Upgrade"/> should run.
        /// </summary>
        private static bool CurrentVersionHasSavedSettings()
        {
            Configuration config = ConfigurationManager.OpenExeConfiguration(ConfigurationUserLevel.PerUserRoamingAndLocal);
            if (string.IsNullOrEmpty(config.FilePath) || !File.Exists(config.FilePath))
                return false;

            XDocument document = XDocument.Load(config.FilePath);
            string sectionName = typeof(Settings).FullName;
            return document.Descendants().Any(element => element.Name.LocalName == sectionName);
        }

        /// <summary>
        /// Replaces a stored 75 nm min radius with <see cref="DefaultAutoPolygonizeMinRadiusNanometers"/> once.
        /// Called on startup from <see cref="UpgradeFromPreviousVersionIfNeeded"/> until the flag is set.
        /// A radius the user chose is left alone. After the flag is set, an explicit 75 nm stays 75.
        /// </summary>
        private static void MigrateLegacyAutoPolygonizeMinRadius()
        {
            if (Default.AutoPolygonizeMinRadiusMigrated)
                return;

            double resolved = ResolveAutoPolygonizeMinRadiusNanometers(
                Default.AutoPolygonizeMinRadiusNanometers,
                alreadyMigrated: false);
            if (Math.Abs(Default.AutoPolygonizeMinRadiusNanometers - resolved) > 0.001)
                Default.AutoPolygonizeMinRadiusNanometers = resolved;

            Default.AutoPolygonizeMinRadiusMigrated = true;
            Default.Save();
        }

        /// <summary>
        /// Radius to keep when applying the one-time 75 nm to 40 nm default change.
        /// Tests call this directly. <paramref name="alreadyMigrated"/> keeps an explicit 75 nm.
        /// </summary>
        /// <param name="savedNanometers">Value stored in user.config, or the factory default when none is stored.</param>
        /// <param name="alreadyMigrated">True after this migration has already run for that user.config.</param>
        internal static double ResolveAutoPolygonizeMinRadiusNanometers(double savedNanometers, bool alreadyMigrated)
        {
            if (alreadyMigrated)
                return savedNanometers;

            if (Math.Abs(savedNanometers - LegacyAutoPolygonizeMinRadiusNanometers) < 0.001)
                return DefaultAutoPolygonizeMinRadiusNanometers;

            return savedNanometers;
        }
    }
}
