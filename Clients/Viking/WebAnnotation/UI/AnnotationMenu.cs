using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.Common;
using Viking.UI;
using Viking.UI.WPF;
using VikingXNAGraphics;
using WebAnnotation.UI;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotation.View;
using WebAnnotation.ViewModel;
using WebAnnotation.WPF.Forms;

namespace WebAnnotation
{
    [MenuAttribute("Annotation")]
    internal class AnnotationMenu : Viking.Common.IMenuFactory, Viking.Common.IPreferencesMenuContributor
    {
        private static MergeStructuresForm? _MergeStructuresForm = null;
        private static WebAnnotation.WPF.Forms.AnnotationPreferencesDialog? _preferencesDialog = null;
        private static ToolStripMenuItem? menuPenMode;
        private static ToolStripMenuItem? menuShowPenActionButtons;
        private static ToolStripMenuItem? menuAutoPolygonizeCircles;
        /// <summary>Cancels the running opacity preview pass. Read and replaced only under <see cref="_circleOpacityUpdateLock"/>.</summary>
        private static CancellationTokenSource? _opacityUpdateCancellationTokenSource;
        private static System.Threading.Timer? _circleOpacityUpdateTimer;
        /// <summary>Guards the circle debounce timer and pending values, and <see cref="_opacityUpdateCancellationTokenSource"/>.</summary>
        private static readonly object _circleOpacityUpdateLock = new();
        private static double _pendingCircleOpacityParentless;
        private static double _pendingCircleOpacityWithParent;

        /// <summary>Shortest time between the starts of two label relayout passes while the Label rotation slider moves.</summary>
        internal static readonly TimeSpan LabelRelayoutInterval = TimeSpan.FromMilliseconds(50);

        /// <summary>Guards <see cref="_labelRelayoutTimer"/>, <see cref="_labelRelayoutTicket"/>, <see cref="_labelRelayoutCancellation"/> and <see cref="_lastLabelRelayoutStart"/>.</summary>
        private static readonly object _labelRelayoutLock = new();

        /// <summary>The next relayout pass, when one is scheduled and has not started. A request while it waits needs no new pass.</summary>
        private static System.Threading.Timer? _labelRelayoutTimer;

        /// <summary>Identifies the request <see cref="_labelRelayoutTimer"/> serves; cleared when its pass starts.</summary>
        private static object? _labelRelayoutTicket;

        /// <summary>Cancels the running relayout pass; replaced when the next pass starts.</summary>
        private static CancellationTokenSource? _labelRelayoutCancellation;

        /// <summary><see cref="Stopwatch"/> timestamp of the last pass start, 0 before the first.</summary>
        private static long _lastLabelRelayoutStart;

        System.Windows.Forms.ToolStripItem Viking.Common.IMenuFactory.CreateMenuItem()
        {
            //Create a menu containing each of our bookmarks
            ToolStripMenuItem menuRoot = new("Annotation");

            ToolStripMenuItem menuFavoriteTypes = new("Choose Favorited Structure Types");
            menuFavoriteTypes.Click += OnChooseFavoriteStructureTypes;
            menuRoot.DropDownItems.Add(menuFavoriteTypes);

            if (Global.Export != null)
            {
                //Create the option to hide bookmarks on the display
                ToolStripMenuItem menuExport = new("Export");

                //Create the option to hide bookmarks on the display
                ToolStripMenuItem menuExportMotifs = new("Motifs");

                ToolStripMenuItem menuExportMotifTLP = new("To Tulip Format");
                menuExportMotifTLP.Click += OnExportMotifsTLP;


                menuExportMotifs.DropDownItems.Add(menuExportMotifTLP);
                menuExport.DropDownItems.Add(menuExportMotifs);

                menuRoot.DropDownItems.Add(menuExport);
            }

            menuPenMode = new ToolStripMenuItem("Pen Mode")
            {
                Checked = WebAnnotation.Global.PenMode,
                ShortcutKeyDisplayString = "*"
            };
            menuPenMode.Click += OnPenMode;
            menuRoot.DropDownItems.Add(menuPenMode);

            menuShowPenActionButtons = new ToolStripMenuItem("Show Pen Action Buttons")
            {
                Checked = Global.ShowPenActionButtons
            };
            menuShowPenActionButtons.Click += OnShowPenActionButtons;
            menuRoot.DropDownItems.Add(menuShowPenActionButtons);

            menuAutoPolygonizeCircles = new ToolStripMenuItem("Auto Polygonize Circles")
            {
                Checked = Global.AnnotationSettings.AutoPolygonizeCircles
            };
            menuAutoPolygonizeCircles.Click += OnAutoPolygonizeCircles;
            menuRoot.DropDownItems.Add(menuAutoPolygonizeCircles);

            ToolStripMenuItem menuRandomizeColors = new("Randomize All Colors")
            {
                ToolTipText = "Gives every cell a new random display color. Only changes what you see; nothing is saved and reloading restores the original colors."
            };
            menuRandomizeColors.Click += OnRandomizeAllColors;
            menuRoot.DropDownItems.Add(menuRandomizeColors);

            ToolStripMenuItem menuSelectSegmentation = new("Select Segmentation Service…");
            menuSelectSegmentation.Click += OnSelectSegmentationService;
            menuRoot.DropDownItems.Add(menuSelectSegmentation);

            ToolStripMenuItem menuUpdateVolumePositions = new("Update Volume Positions…")
            {
                ToolTipText = "Recomputes the stored volume positions under the volume's default alignment. Run it after a section's alignment (.stos) changes."
            };
            menuUpdateVolumePositions.Click += OnUpdateVolumePositions;
            ToolStripSeparator menuUpdateVolumePositionsSeparator = new();
            menuUpdateVolumePositions.Visible = VolumeAccessRoles.HasReviewAccess();
            menuUpdateVolumePositionsSeparator.Visible = menuUpdateVolumePositions.Visible;
            menuRoot.DropDownOpening += (_, _) =>
            {
                bool canReview = VolumeAccessRoles.HasReviewAccess();
                menuUpdateVolumePositions.Visible = canReview;
                menuUpdateVolumePositionsSeparator.Visible = canReview;
            };
            menuRoot.DropDownItems.Add(menuUpdateVolumePositionsSeparator);
            menuRoot.DropDownItems.Add(menuUpdateVolumePositions);


            return menuRoot;
        }

        public ToolStripMenuItem GetPreferencesMenuItem()
        {
            var item = new ToolStripMenuItem("Annotation...");
            item.Click += OnPreferences;
            return item;
        }

        public static void OnExportMotifsTLP(object sender, EventArgs e)
        {
            Debug.Print("OnExportMotifsTLP");

            Global.Export.OpenMotif();
        }

        public static void OnChooseFavoriteStructureTypes(object sender, EventArgs e)
        {
            Debug.Print("OnChooseFavoriteStructureTypes");
            UI.Forms.SelectStructureTypeForm StructureIDChoiceForm = new();
            Annotation.ViewModels.FavoriteStructureIDsViewModel favorite_view_model = new(Global.UserFavoriteStructureTypes);
            StructureIDChoiceForm.DataContext = favorite_view_model;
            StructureIDChoiceForm.Show();
        }

        /// <summary>
        /// Annotation menu: re-rolls the random display color of every loaded cell. Display only, see <see cref="StructureColors"/>.
        /// </summary>
        private static void OnRandomizeAllColors(object sender, EventArgs e)
        {
            try
            {
                int recolored = StructureColors.RandomizeAll();
                Debug.WriteLine($"Randomized the display color of {recolored} cells");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error randomizing colors: {ex.Message}");
            }
        }

        public static void OnPreferences(object sender, EventArgs e)
        {
            Debug.Print("OnPreferences");

            // If dialog already exists and is open, just focus it
            if (_preferencesDialog != null && !_preferencesDialog.IsClosed)
            {
                _preferencesDialog.Focus();
                return;
            }

            // Create ViewModel and load current settings
            AnnotationPreferencesDialogViewModel viewModel = new();
            int? sceneWidth = AnnotationOverlay.CurrentOverlay?.Parent?.Scene?.Viewport.Width;
            double? sceneDownsample = AnnotationOverlay.CurrentOverlay?.Parent?.Camera?.Downsample;
            viewModel.LoadCurrentSettings(
                Global.AnnotationSettings.NumSectionsInMemory,
                Global.AnnotationSettings.NumSectionsLoading,
                Global.AnnotationSettings.LocationTextScaleFactor,
                Global.AnnotationSettings.ReferenceLocationTextScaleFactor,
                Global.AnnotationSettings.DefaultClosedLineWidth,
                Global.AnnotationSettings.DefaultLocationJumpDownsample,
                Global.AnnotationSettings.AdjacentLocationRadiusScalar,
                Global.AnnotationSettings.NumClosedCurveInterpolationPointsForDisplay,
                Global.AnnotationSettings.PenSimplifyThreshold,
                Global.AnnotationSettings.MinRadius,
                Global.AnnotationSettings.PolygonOpacityParentless,
                Global.AnnotationSettings.PolygonOpacityWithParent,
                Global.AnnotationSettings.CircleOpacityParentless,
                Global.AnnotationSettings.CircleOpacityWithParent,
                Global.AnnotationSettings.SegmentationPointRadius,
                // Named from here on: both lines added preferences, so the positional order is not shared.
                segmentationHoleDropFraction: Global.AnnotationSettings.SegmentationHoleDropFraction,
                segmentationEdgeCleanupRadius: Global.AnnotationSettings.SegmentationEdgeCleanupRadius,
                polygonPointDiameter: Global.AnnotationSettings.PolygonPointDiameter,
                smallestRenderedSize: Global.AnnotationSettings.SmallestRenderedSize,
                polygonVertexPointsVisibleAtWidthFraction: Global.AnnotationSettings.PolygonVertexPointsVisibleAtWidthFraction,
                polygonVertexPointsHiddenAtWidthFraction: Global.AnnotationSettings.PolygonVertexPointsHiddenAtWidthFraction,
                autoPolygonizeCircles: Global.AnnotationSettings.AutoPolygonizeCircles,
                autoPolygonizeMinRadiusNanometers: Global.AnnotationSettings.AutoPolygonizeMinRadiusNanometers,
                autoPolygonizeMaxDownsample: Global.AnnotationSettings.AutoPolygonizeMaxDownsample,
                autoPolygonizeOverlayMasks: Global.AnnotationSettings.AutoPolygonizeOverlayMasks,
                autoPolygonizeOverlayPrompts: Global.AnnotationSettings.AutoPolygonizeOverlayPrompts,
                autoPolygonizeHideSegmentationRings: Global.AnnotationSettings.AutoPolygonizeHideSegmentationRings,
                segmentationMaskThreshold: Global.AnnotationSettings.SegmentationMaskThreshold,
                segmentationUseMaskInput: Global.AnnotationSettings.SegmentationUseMaskInput,
                sceneWidthPixels: sceneWidth,
                sceneDownsample: sceneDownsample,
                correctionShimEnabled: Global.AnnotationSettings.CorrectionShimEnabled,
                correctionShimFadeStartDownsample: Global.AnnotationSettings.CorrectionShimFadeStartDownsample,
                correctionShimFadeEndDownsample: Global.AnnotationSettings.CorrectionShimFadeEndDownsample,
                correctionShimShowOffset: Global.AnnotationSettings.CorrectionShimShowOffset,
                polygonPointOpacity: Global.AnnotationSettings.PolygonPointOpacity,
                hidePolygonPointsInPenMode: Global.AnnotationSettings.HidePolygonPointsInPenMode,
                segmentationEdgeSnapEnabled: Global.AnnotationSettings.SegmentationEdgeSnapEnabled,
                segmentationSmoothingSigma: Global.AnnotationSettings.SegmentationSmoothingSigma,
                segmentationMinFeatureNanometers: Global.AnnotationSettings.SegmentationMinFeatureNanometers,
                autoPolygonizeShimmerEnabled: Global.AnnotationSettings.AutoPolygonizeShimmerEnabled,
                autoPolygonizeShimmerBrightness: Global.AnnotationSettings.AutoPolygonizeShimmerBrightness,
                autoPolygonizeShimmerDurationMs: Global.AnnotationSettings.AutoPolygonizeShimmerDurationMs,
                segmentLinkedAnnotations: Global.AnnotationSettings.SegmentLinkedAnnotations,
                locationLinkWaistPixels: Global.AnnotationSettings.LocationLinkWaistPixels,
                locationLinkDrawUnderMarkers: Global.AnnotationSettings.LocationLinkDrawUnderMarkers,
                locationLinkVisibilityPercent: Global.AnnotationSettings.LocationLinkVisibilityPercent,
                locationLinkLabels: Global.AnnotationSettings.LocationLinkLabels,
                hideAnnotationSeconds: Global.AnnotationSettings.HideAnnotationSeconds,
                labelOutlineEnabled: Global.AnnotationSettings.LabelOutlineEnabled,
                labelOutlineWhiteText: Global.AnnotationSettings.LabelOutlineWhiteText,
                barrelButton: Viking.UI.BarrelButtonBinding.Format(Global.AnnotationSettings.BarrelButton),
                labelRotation: Global.AnnotationSettings.LabelRotation,
                autoPolygonizeShimmerStyle: Global.AnnotationSettings.AutoPolygonizeShimmerStyle,
                colorBlindCellColors: Global.AnnotationSettings.ColorBlindCellColors
            );

            VikingXNA.Scene? scene = AnnotationOverlay.CurrentOverlay?.Parent?.Scene;
            if (scene != null)
                viewModel.NanometersPerPixel = scene.ScreenPixelSizeInVolume * Global.Scale.X;

            // Initialize static accessor properties
            CircleView.SmallestRenderedSizeAccessor = () => Global.AnnotationSettings.SmallestRenderedSize;
            LocationCanvasView.SmallestRenderedSizeAccessor = () => Global.AnnotationSettings.SmallestRenderedSize;

            viewModel.PropertyChanged += (_, e) =>
            {
                bool refreshAll = string.IsNullOrEmpty(e.PropertyName);

                ApplyLiveSettings(viewModel, e.PropertyName);

                if (AnnotationOverlay.CurrentOverlay?.Parent?.CurrentCommand is not SegmentationCommand command)
                    return;

                if (refreshAll ||
                    e.PropertyName == nameof(viewModel.SegmentationHoleDropFraction) ||
                    e.PropertyName == nameof(viewModel.SegmentationEdgeCleanupRadius))
                {
                    command.RefreshPolygonsFromLastMask(
                        viewModel.SegmentationHoleDropFraction,
                        viewModel.SegmentationEdgeCleanupRadius);
                }
                if (refreshAll || e.PropertyName == nameof(viewModel.SegmentationPointRadius))
                    command.RefreshPromptPointViews(viewModel.SegmentationPointRadius);
            };

            // Set once a slider has rewritten in-memory opacity, so Cancel knows a preview needs undoing.
            bool opacityPreviewed = false;

            // Wire up real-time preview for polygon opacity changes
            viewModel.PolygonOpacityChanged += (parentlessOpacity, withParentOpacity) =>
            {
                opacityPreviewed = true;

                // Cancel the previous pass; this pass keeps its own token with its own values.
                CancellationToken token = StartNewOpacityPreviewPass();

                _ = Task.Run(() =>
                {
                    try
                    {
                        UpdateVisibleSectionPolygonOpacity(
                            parentlessOpacity,
                            withParentOpacity,
                            token);
                    }
                    catch (OperationCanceledException)
                    {
                        // Cancellation is expected when user adjusts opacity again
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Error updating polygon opacity: {ex.Message}");
                    }
                });
            };

            // Wire up real-time preview for circle opacity changes
            viewModel.CircleOpacityChanged += (parentlessOpacity, withParentOpacity) =>
            {
                opacityPreviewed = true;

                // Use the same throttling mechanism as polygon opacity
                lock (_circleOpacityUpdateLock)
                {
                    _pendingCircleOpacityParentless = parentlessOpacity;
                    _pendingCircleOpacityWithParent = withParentOpacity;

                    _circleOpacityUpdateTimer?.Dispose();
                    System.Threading.Timer? timer = null;
                    timer = new System.Threading.Timer(_ =>
                    {
                        lock (_circleOpacityUpdateLock)
                        {
                            // Disposing a timer does not stop a callback already queued; skip one that was
                            // replaced by a newer slider change or stopped by Cancel.
                            if (!ReferenceEquals(timer, _circleOpacityUpdateTimer))
                                return;

                            CancellationToken token = StartNewOpacityPreviewPass();

                            double parentless = _pendingCircleOpacityParentless;
                            double withParent = _pendingCircleOpacityWithParent;

                            _ = Task.Run(() =>
                            {
                                try
                                {
                                    UpdateVisibleSectionCircleOpacity(
                                        parentless,
                                        withParent,
                                        token);
                                }
                                catch (OperationCanceledException) { }
                                catch (Exception ex)
                                {
                                    Debug.WriteLine($"Error updating circle opacity: {ex.Message}");
                                }
                            });
                        }
                    }, null, 100, Timeout.Infinite);
                    _circleOpacityUpdateTimer = timer;
                }
            };

            viewModel.ExpandAdvancedSettings = PenSetupDiscovery.ShouldExpandAdvancedSettings;
            _preferencesDialog = new WebAnnotation.WPF.Forms.AnnotationPreferencesDialog(viewModel);

            // Wire up event handlers to save settings
            _preferencesDialog.ApplyClicked += (s, args) => SaveSettingsFromViewModel(viewModel);
            _preferencesDialog.OkClicked += (s, args) => SaveSettingsFromViewModel(viewModel);
            // Live settings wrote Global before Cancel; the reverted view model holds the values to restore.
            _preferencesDialog.CancelClicked += (s, args) =>
            {
                ApplyLiveSettings(viewModel, null);

                // Opacity sliders preview by rewriting in-memory views; Global keeps the last applied values.
                if (opacityPreviewed)
                    RestoreOpacityPreview();
            };

            // When user confirms Reset to Defaults: persist defaults and reload ViewModel from Global
            _preferencesDialog.ResetToDefaultsRequested += (s, args) =>
            {
                ResetStoredSettingsAndRelayLabels(Global.AnnotationSettings.ResetToDefaults);
                viewModel.LoadCurrentSettings(
                    Global.AnnotationSettings.NumSectionsInMemory,
                    Global.AnnotationSettings.NumSectionsLoading,
                    Global.AnnotationSettings.LocationTextScaleFactor,
                    Global.AnnotationSettings.ReferenceLocationTextScaleFactor,
                    Global.AnnotationSettings.DefaultClosedLineWidth,
                    Global.AnnotationSettings.DefaultLocationJumpDownsample,
                    Global.AnnotationSettings.AdjacentLocationRadiusScalar,
                    Global.AnnotationSettings.NumClosedCurveInterpolationPointsForDisplay,
                    Global.AnnotationSettings.PenSimplifyThreshold,
                    Global.AnnotationSettings.MinRadius,
                    Global.AnnotationSettings.PolygonOpacityParentless,
                    Global.AnnotationSettings.PolygonOpacityWithParent,
                    Global.AnnotationSettings.CircleOpacityParentless,
                    Global.AnnotationSettings.CircleOpacityWithParent,
                    Global.AnnotationSettings.SegmentationPointRadius,
                    Global.AnnotationSettings.PolygonPointDiameter,
                    Global.AnnotationSettings.SmallestRenderedSize,
                    Global.AnnotationSettings.PolygonVertexPointsVisibleAtWidthFraction,
                    Global.AnnotationSettings.PolygonVertexPointsHiddenAtWidthFraction,
                    sceneWidth,
                    sceneDownsample,
                    Global.AnnotationSettings.CorrectionShimEnabled,
                    Global.AnnotationSettings.CorrectionShimFadeStartDownsample,
                    Global.AnnotationSettings.CorrectionShimFadeEndDownsample,
                    Global.AnnotationSettings.CorrectionShimShowOffset,
                    labelOutlineEnabled: Global.AnnotationSettings.LabelOutlineEnabled,
                    labelOutlineWhiteText: Global.AnnotationSettings.LabelOutlineWhiteText,
                    barrelButton: Viking.UI.BarrelButtonBinding.Format(Global.AnnotationSettings.BarrelButton),
                    labelRotation: Global.AnnotationSettings.LabelRotation,
                    autoPolygonizeShimmerStyle: Global.AnnotationSettings.AutoPolygonizeShimmerStyle
                );
            };

            // Modeless, and given the keyboard: a plain Show() from the Forms loop gets no typed digits or arrow keys
            Viking.UI.ModelessWindow.ShowFromWinForms(_preferencesDialog);
        }

        /// <summary>
        /// Writes the settings that preview live into <see cref="Global.AnnotationSettings"/>, so the view shows them
        /// while the dialog is open. Called with the changed property's name as the user edits, and with null or empty
        /// (every live setting) when the view model is reverted or reset and on Cancel, which restores the values from
        /// opening or the last Apply. Settings not listed here take effect on Apply/OK.
        /// </summary>
        internal static void ApplyLiveSettings(AnnotationPreferencesDialogViewModel viewModel, string? propertyName)
        {
            bool all = string.IsNullOrEmpty(propertyName);
            bool Changed(string name) => all || propertyName == name;

            // Apply max downsample as the slider moves so a view that is now allowed can
            // start auto-segment without waiting for Apply/OK (Global setter restarts idle).
            if (Changed(nameof(viewModel.AutoPolygonizeMaxDownsample)))
                Global.AnnotationSettings.AutoPolygonizeMaxDownsample = viewModel.AutoPolygonizeMaxDownsample;

            // Live-apply the SAM2 request settings. The Global setters debounce and re-segment the
            // active command and the auto-polygonize view, so a slider drag sends one request.
            if (Changed(nameof(viewModel.SegmentationMaskThreshold)))
                Global.AnnotationSettings.SegmentationMaskThreshold = viewModel.SegmentationMaskThreshold;
            if (Changed(nameof(viewModel.SegmentationUseMaskInput)))
                Global.AnnotationSettings.SegmentationUseMaskInput = viewModel.SegmentationUseMaskInput;
            // Client-side: the setter retraces what is on screen from the stored masks, so no request is sent.
            if (Changed(nameof(viewModel.SegmentationEdgeSnapEnabled)))
                Global.AnnotationSettings.SegmentationEdgeSnapEnabled = viewModel.SegmentationEdgeSnapEnabled;
            if (Changed(nameof(viewModel.SegmentationMinFeatureNanometers)))
                Global.AnnotationSettings.SegmentationMinFeatureNanometers = viewModel.SegmentationMinFeatureNanometers;

            // The overlay setters refresh the auto-polygonize view themselves.
            if (Changed(nameof(viewModel.AutoPolygonizeOverlayMasks)))
                Global.AnnotationSettings.AutoPolygonizeOverlayMasks = viewModel.AutoPolygonizeOverlayMasks;
            if (Changed(nameof(viewModel.AutoPolygonizeOverlayPrompts)))
                Global.AnnotationSettings.AutoPolygonizeOverlayPrompts = viewModel.AutoPolygonizeOverlayPrompts;
            if (Changed(nameof(viewModel.AutoPolygonizeHideSegmentationRings)))
                Global.AnnotationSettings.AutoPolygonizeHideSegmentationRings = viewModel.AutoPolygonizeHideSegmentationRings;

            // Read when a shimmer starts, so the next one uses them.
            if (Changed(nameof(viewModel.AutoPolygonizeShimmerEnabled)))
                Global.AnnotationSettings.AutoPolygonizeShimmerEnabled = viewModel.AutoPolygonizeShimmerEnabled;
            if (Changed(nameof(viewModel.AutoPolygonizeShimmerBrightness)))
                Global.AnnotationSettings.AutoPolygonizeShimmerBrightness = viewModel.AutoPolygonizeShimmerBrightness;
            if (Changed(nameof(viewModel.AutoPolygonizeShimmerDurationMs)))
                Global.AnnotationSettings.AutoPolygonizeShimmerDurationMs = viewModel.AutoPolygonizeShimmerDurationMs;
            if (Changed(nameof(viewModel.AutoPolygonizeShimmerStyle)))
                Global.AnnotationSettings.AutoPolygonizeShimmerStyle = viewModel.AutoPolygonizeShimmerStyle;

            // The setters copy these into the shim settings the viewer reads; refresh it as Apply does.
            bool shimChanged = false;
            if (Changed(nameof(viewModel.CorrectionShimEnabled)))
            {
                Global.AnnotationSettings.CorrectionShimEnabled = viewModel.CorrectionShimEnabled;
                shimChanged = true;
            }
            if (Changed(nameof(viewModel.CorrectionShimFadeStartDownsample)))
            {
                Global.AnnotationSettings.CorrectionShimFadeStartDownsample = viewModel.CorrectionShimFadeStartDownsample;
                shimChanged = true;
            }
            if (Changed(nameof(viewModel.CorrectionShimFadeEndDownsample)))
            {
                Global.AnnotationSettings.CorrectionShimFadeEndDownsample = viewModel.CorrectionShimFadeEndDownsample;
                shimChanged = true;
            }
            if (Changed(nameof(viewModel.CorrectionShimShowOffset)))
            {
                Global.AnnotationSettings.CorrectionShimShowOffset = viewModel.CorrectionShimShowOffset;
                shimChanged = true;
            }
            if (shimChanged)
                Viking.UI.State.ViewerControl?.RefreshCorrectionShim();

            // Read each time they are drawn, so writing Global and redrawing is the whole preview. The polygon vertex
            // show/hide width fractions are not here: each setter clamps against the other's stored value, so writing
            // them one at a time could clamp against a value the dialog is about to change.
            bool redraw = false;
            void Drawn(string name, Action apply)
            {
                if (!Changed(name))
                    return;
                apply();
                redraw = true;
            }

            Drawn(nameof(viewModel.ColorBlindCellColors),
                () => Global.AnnotationSettings.ColorBlindCellColors = viewModel.ColorBlindCellColors);
            Drawn(nameof(viewModel.LocationLinkWaistPixels),
                () => Global.AnnotationSettings.LocationLinkWaistPixels = viewModel.LocationLinkWaistPixels);
            Drawn(nameof(viewModel.LocationLinkDrawUnderMarkers),
                () => Global.AnnotationSettings.LocationLinkDrawUnderMarkers = viewModel.LocationLinkDrawUnderMarkers);
            Drawn(nameof(viewModel.LocationLinkVisibilityPercent),
                () => Global.AnnotationSettings.LocationLinkVisibilityPercent = viewModel.LocationLinkVisibilityPercent);
            Drawn(nameof(viewModel.LocationLinkLabels),
                () => Global.AnnotationSettings.LocationLinkLabels = viewModel.LocationLinkLabels);
            Drawn(nameof(viewModel.PolygonPointDiameter),
                () => Global.AnnotationSettings.PolygonPointDiameter = viewModel.PolygonPointDiameter);
            Drawn(nameof(viewModel.LabelOutlineEnabled),
                () => Global.AnnotationSettings.LabelOutlineEnabled = viewModel.LabelOutlineEnabled);
            Drawn(nameof(viewModel.LabelOutlineWhiteText),
                () => Global.AnnotationSettings.LabelOutlineWhiteText = viewModel.LabelOutlineWhiteText);
            Drawn(nameof(viewModel.PolygonPointOpacity),
                () => Global.AnnotationSettings.PolygonPointOpacity = viewModel.PolygonPointOpacity);
            Drawn(nameof(viewModel.HidePolygonPointsInPenMode),
                () => Global.AnnotationSettings.HidePolygonPointsInPenMode = viewModel.HidePolygonPointsInPenMode);
            Drawn(nameof(viewModel.SmallestRenderedSize),
                () => Global.AnnotationSettings.SmallestRenderedSize = viewModel.SmallestRenderedSize);

            if (redraw)
                AnnotationOverlay.CurrentOverlay?.InvalidateParent();

            ApplyLiveLabelRotation(viewModel, propertyName);
        }

        /// <summary>
        /// The Label rotation part of <see cref="ApplyLiveSettings"/>: writes the view model's rotation into
        /// <see cref="Global.AnnotationSettings.LabelRotation"/> and asks for a <see cref="RequestLabelRelayout"/> when
        /// <paramref name="propertyName"/> is that property or null/empty and the value differs. Labels are laid out when
        /// built, not when drawn, so a new rotation needs a relayout. Cancel and the title-bar X reach here through the
        /// view model's empty-name change (RevertToOriginal raises it), which relays labels back after the user moved the
        /// slider or reset the settings. Only a changed value relays: those paths pass every setting, and relaying every
        /// loaded label for nothing is not free.
        /// </summary>
        /// <returns>True when the stored rotation changed and a relayout was requested.</returns>
        internal static bool ApplyLiveLabelRotation(AnnotationPreferencesDialogViewModel viewModel, string? propertyName)
        {
            if (!string.IsNullOrEmpty(propertyName) && propertyName != nameof(viewModel.LabelRotation))
                return false;
            if (Global.AnnotationSettings.LabelRotation == viewModel.LabelRotation)
                return false;

            Global.AnnotationSettings.LabelRotation = viewModel.LabelRotation;
            RequestLabelRelayout();
            return true;
        }

        /// <summary>
        /// The stored-settings half of Reset to Defaults in Viking's and Jotunn's Annotation Preferences: runs
        /// <paramref name="resetStoredSettings"/> (<c>Global.AnnotationSettings.ResetToDefaults</c> in both dialogs) and asks
        /// for a <see cref="RequestLabelRelayout"/> when that changed the stored Label rotation. The reset writes the stored
        /// value directly, so the view model reloaded or reset afterwards matches it and
        /// <see cref="ApplyLiveLabelRotation"/> would not relay labels built at the old value. Unlike Legacy, whose dialog
        /// resets only the view model, dev's reset writes Global first, so this is where the relayout comes from.
        /// </summary>
        /// <returns>True when the stored rotation changed and a relayout was requested.</returns>
        internal static bool ResetStoredSettingsAndRelayLabels(Action resetStoredSettings)
        {
            if (resetStoredSettings is null)
                throw new ArgumentNullException(nameof(resetStoredSettings));

            double rotationBeforeReset = Global.AnnotationSettings.LabelRotation;
            resetStoredSettings();
            if (Global.AnnotationSettings.LabelRotation == rotationBeforeReset)
                return false;

            RequestLabelRelayout();
            return true;
        }

        /// <summary>
        /// Asks for the polygon and closed-curve labels of every loaded section to be laid out again with the current
        /// <see cref="Global.AnnotationSettings.LabelRotation"/>. Throttled, not debounced, so labels follow a slider
        /// drag: a pass starts at most once per <see cref="LabelRelayoutInterval"/>, a request while one waits is covered
        /// by it, and the last request always gets a pass. Each pass reads the setting as it lays out, so the newest value
        /// wins; starting a pass cancels the one still running. Safe to call from any thread. Viking's preferences and
        /// Jotunn's (MainWindowShell.OnAnnotationPreferences) both call it.
        /// </summary>
        internal static void RequestLabelRelayout()
        {
            lock (_labelRelayoutLock)
            {
                if (_labelRelayoutTimer != null)
                    return;

                double sinceLastMs = _lastLabelRelayoutStart == 0
                    ? double.MaxValue
                    : PolygonViewTimingLog.ToMilliseconds(Stopwatch.GetTimestamp() - _lastLabelRelayoutStart);
                long dueMs = (long)Math.Max(0, LabelRelayoutInterval.TotalMilliseconds - sinceLastMs);

                // The ticket, not the timer, identifies the request: a due time of 0 can fire the callback before the
                // constructor returns, and the callback compares under this lock, after the field is set.
                object ticket = new();
                _labelRelayoutTicket = ticket;
                _labelRelayoutTimer = new System.Threading.Timer(StartLabelRelayoutPass, ticket, dueMs, Timeout.Infinite);
            }
        }

        /// <summary>
        /// Timer callback for <see cref="RequestLabelRelayout"/>: cancels the running pass and runs a new one on the
        /// thread pool. Skips a callback whose request was already served.
        /// </summary>
        private static void StartLabelRelayoutPass(object? ticket)
        {
            CancellationToken token;
            lock (_labelRelayoutLock)
            {
                if (ticket is null || !ReferenceEquals(ticket, _labelRelayoutTicket))
                    return;

                _labelRelayoutTicket = null;
                _labelRelayoutTimer?.Dispose();
                _labelRelayoutTimer = null;
                _labelRelayoutCancellation?.Cancel();
                _labelRelayoutCancellation?.Dispose();
                _labelRelayoutCancellation = new CancellationTokenSource();
                token = _labelRelayoutCancellation.Token;
                _lastLabelRelayoutStart = Stopwatch.GetTimestamp();
            }

            _ = Task.Run(() =>
            {
                try
                {
                    RelayoutLoadedLabels(token);
                }
                catch (OperationCanceledException)
                {
                    // A newer pass replaced this one; it relays every section again.
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Error relaying out labels: {ex.Message}");
                }
            });
        }

        /// <summary>
        /// Rebuilds the labels of every <see cref="LocationPolygonView"/> and <see cref="LocationClosedCurveView"/> in
        /// the loaded sections: the current and adjacent sections first, redrawn as soon as they are done, then the rest.
        /// Each view reuses its cached <see cref="Geometry.LabelLayout"/>, so this costs a fit per label, not a layout.
        /// Runs on the thread pool; <see cref="LocationPolygonView.CreateLabelObjects"/> locks each view's labels.
        /// In Jotunn, which has no <see cref="AnnotationOverlay.CurrentOverlay"/>, the scene's section comes first and
        /// <see cref="Viking.TileLoadEnvironment.RequestRender"/> redraws; sections the scene does not hold are skipped.
        /// Writes the pass time to the trace, and to the polygon view timing log when a pass is slower than
        /// <see cref="LabelRelayoutInterval"/>.
        /// </summary>
        /// <returns>How many labels were rebuilt.</returns>
        /// <exception cref="OperationCanceledException">A newer pass started.</exception>
        internal static int RelayoutLoadedLabels(CancellationToken cancellationToken)
        {
            // Checked before anything touches AnnotationOverlay, whose type initializer needs an open volume.
            if (Viking.UI.State.volume?.SectionViewModels is null)
                return 0;

            long start = Stopwatch.GetTimestamp();
            List<int> visible = GetVisibleSectionNumbers();
            if (visible.Count == 0 && Viking.TileLoadEnvironment.GetSectionNumber?.Invoke() is int sceneSection)
                visible.Add(sceneSection);
            IEnumerable<int> loaded = Viking.UI.State.volume?.SectionViewModels?.Keys.ToArray() ?? [];
            int[] order = [.. visible, .. loaded.Where(n => !visible.Contains(n))];

            ParallelOptions parallelOptions = new()
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Environment.ProcessorCount,
            };

            int labels = 0;
            double visibleMs = 0;
            for (int i = 0; i < order.Length; i++)
            {
                cancellationToken.ThrowIfCancellationRequested();
                SectionAnnotationsView? section = AnnotationOverlay.GetAnnotationsForSection(order[i]);
                if (section != null)
                {
                    LocationCanvasView[] views;
                    try
                    {
                        views = [.. section.GetLocations()];
                    }
                    catch (InvalidOperationException)
                    {
                        // The section's views changed while copying; the next pass, or the view's own build, covers it.
                        continue;
                    }

                    Parallel.ForEach(views, parallelOptions, view =>
                    {
                        Geometry.LabelPlacementKind? kind = view switch
                        {
                            LocationPolygonView polygon => polygon.CreateLabelObjects(),
                            LocationClosedCurveView curve => curve.CreateLabelObjects(),
                            _ => null,
                        };
                        if (kind.HasValue)
                            Interlocked.Increment(ref labels);
                    });
                }

                if (i < visible.Count)
                {
                    RedrawAfterRelayout();
                    if (i == visible.Count - 1)
                        visibleMs = PolygonViewTimingLog.ToMilliseconds(Stopwatch.GetTimestamp() - start);
                }
            }

            RedrawAfterRelayout();

            double totalMs = PolygonViewTimingLog.ToMilliseconds(Stopwatch.GetTimestamp() - start);
            string line = FormattableString.Invariant(
                $"label-relayout ms={totalMs:F1} visible_ms={visibleMs:F1} sections={order.Length} labels={labels} rotation={Global.AnnotationSettings.LabelRotation:F2}");
            if (totalMs > LabelRelayoutInterval.TotalMilliseconds)
                PolygonViewTimingLog.Write(line);
            else
                Trace.WriteLine(line);

            return labels;
        }

        /// <summary>Redraws Viking's viewer, or Jotunn's scene, after a relayout pass changed labels.</summary>
        private static void RedrawAfterRelayout()
        {
            AnnotationOverlay.CurrentOverlay?.InvalidateParent();
            Viking.TileLoadEnvironment.RequestRender?.Invoke();
        }

        /// <summary>
        /// Undoes the Annotation Preferences opacity preview: stops a pending circle debounce and any running
        /// preview pass, then puts every polygon and circle in memory back to the opacities in
        /// <see cref="Global.AnnotationSettings"/>. Called on the UI thread when the dialog is cancelled.
        /// </summary>
        private static void RestoreOpacityPreview()
        {
            lock (_circleOpacityUpdateLock)
            {
                _circleOpacityUpdateTimer?.Dispose();
                _circleOpacityUpdateTimer = null;
                // Cancel without replacing: the running pass holds this token. Under the lock, so it cannot
                // race StartNewOpacityPreviewPass disposing the same source.
                _opacityUpdateCancellationTokenSource?.Cancel();
            }

            UpdateAllPolygonOpacityInMemory(
                Global.AnnotationSettings.PolygonOpacityParentless,
                Global.AnnotationSettings.PolygonOpacityWithParent);
            UpdateAllCircleOpacityInMemory(
                Global.AnnotationSettings.CircleOpacityParentless,
                Global.AnnotationSettings.CircleOpacityWithParent);
        }

        /// <summary>
        /// Cancels the running opacity preview pass and returns the token for a new one. Swaps the shared
        /// source under <see cref="_circleOpacityUpdateLock"/> so the polygon handler (UI thread) and the circle
        /// debounce timer (threadpool) never cancel a source the other just disposed. Callers capture the
        /// returned token before starting their task, so a task queued earlier cannot pick up a newer token
        /// and then write its older opacity values after the newer pass.
        /// </summary>
        /// <returns>An uncancelled token owned by the caller's preview pass.</returns>
        private static CancellationToken StartNewOpacityPreviewPass()
        {
            lock (_circleOpacityUpdateLock)
            {
                _opacityUpdateCancellationTokenSource?.Cancel();
                _opacityUpdateCancellationTokenSource?.Dispose();
                _opacityUpdateCancellationTokenSource = new CancellationTokenSource();
                return _opacityUpdateCancellationTokenSource.Token;
            }
        }

        private static void SaveSettingsFromViewModel(WebAnnotation.WPF.Forms.AnnotationPreferencesDialogViewModel viewModel)
        {
            Global.AnnotationSettings.NumSectionsInMemory = viewModel.NumSectionsInMemory;
            Global.AnnotationSettings.NumSectionsLoading = viewModel.NumSectionsLoading;
            Global.AnnotationSettings.LocationTextScaleFactor = viewModel.LocationTextScaleFactor;
            Global.AnnotationSettings.ReferenceLocationTextScaleFactor = viewModel.ReferenceLocationTextScaleFactor;
            Global.AnnotationSettings.DefaultClosedLineWidth = viewModel.DefaultClosedLineWidth;
            Global.AnnotationSettings.DefaultLocationJumpDownsample = viewModel.DefaultLocationJumpDownsample;
            Global.AnnotationSettings.AdjacentLocationRadiusScalar = viewModel.AdjacentLocationRadiusScalar;
            Global.AnnotationSettings.LocationLinkWaistPixels = viewModel.LocationLinkWaistPixels;
            Global.AnnotationSettings.LocationLinkDrawUnderMarkers = viewModel.LocationLinkDrawUnderMarkers;
            Global.AnnotationSettings.LocationLinkVisibilityPercent = viewModel.LocationLinkVisibilityPercent;
            Global.AnnotationSettings.LocationLinkLabels = viewModel.LocationLinkLabels;
            Global.AnnotationSettings.ColorBlindCellColors = viewModel.ColorBlindCellColors;
            Global.AnnotationSettings.HideAnnotationSeconds = viewModel.HideAnnotationSeconds;
            Global.AnnotationSettings.LabelOutlineEnabled = viewModel.LabelOutlineEnabled;
            Global.AnnotationSettings.LabelOutlineWhiteText = viewModel.LabelOutlineWhiteText;
            // Normally already applied live by the slider; relay labels only if it was not.
            if (Global.AnnotationSettings.LabelRotation != viewModel.LabelRotation)
            {
                Global.AnnotationSettings.LabelRotation = viewModel.LabelRotation;
                RequestLabelRelayout();
            }
            Global.AnnotationSettings.NumClosedCurveInterpolationPointsForDisplay = viewModel.NumClosedCurveInterpolationPointsForDisplay;
            Global.AnnotationSettings.PenSimplifyThreshold = viewModel.PenSimplifyThreshold;
            Global.AnnotationSettings.MinRadius = viewModel.MinRadius;
            Global.AnnotationSettings.SegmentationPointRadius = viewModel.SegmentationPointRadius;
            Global.AnnotationSettings.PolygonPointDiameter = viewModel.PolygonPointDiameter;
            Global.AnnotationSettings.SegmentationHoleDropFraction = viewModel.SegmentationHoleDropFraction;
            Global.AnnotationSettings.SegmentationEdgeCleanupRadius = viewModel.SegmentationEdgeCleanupRadius;
            Global.AnnotationSettings.SegmentationMaskThreshold = viewModel.SegmentationMaskThreshold;
            Global.AnnotationSettings.SegmentationUseMaskInput = viewModel.SegmentationUseMaskInput;
            Global.AnnotationSettings.SegmentationEdgeSnapEnabled = viewModel.SegmentationEdgeSnapEnabled;
            Global.AnnotationSettings.SegmentationSmoothingSigma = viewModel.SegmentationSmoothingSigma;
            Global.AnnotationSettings.SegmentationMinFeatureNanometers = viewModel.SegmentationMinFeatureNanometers;
            Global.AnnotationSettings.AutoPolygonizeCircles = viewModel.AutoPolygonizeCircles;
            Global.AnnotationSettings.AutoPolygonizeMinRadiusNanometers = viewModel.AutoPolygonizeMinRadiusNanometers;
            Global.AnnotationSettings.AutoPolygonizeMaxDownsample = viewModel.AutoPolygonizeMaxDownsample;
            Global.AnnotationSettings.AutoPolygonizeOverlayMasks = viewModel.AutoPolygonizeOverlayMasks;
            Global.AnnotationSettings.AutoPolygonizeOverlayPrompts = viewModel.AutoPolygonizeOverlayPrompts;
            Global.AnnotationSettings.AutoPolygonizeHideSegmentationRings = viewModel.AutoPolygonizeHideSegmentationRings;
            Global.AnnotationSettings.AutoPolygonizeShimmerEnabled = viewModel.AutoPolygonizeShimmerEnabled;
            Global.AnnotationSettings.SegmentLinkedAnnotations = viewModel.SegmentLinkedAnnotations;
            Global.AnnotationSettings.AutoPolygonizeShimmerBrightness = viewModel.AutoPolygonizeShimmerBrightness;
            Global.AnnotationSettings.AutoPolygonizeShimmerDurationMs = viewModel.AutoPolygonizeShimmerDurationMs;
            Global.AnnotationSettings.AutoPolygonizeShimmerStyle = viewModel.AutoPolygonizeShimmerStyle;
            // Setter no-ops when the value is unchanged (e.g. already live-applied from the slider).
            // Always re-arm idle so a view that is now in range starts without a camera nudge.
            if (Global.AnnotationSettings.AutoPolygonizeCircles)
                AnnotationOverlay.CurrentOverlay?.RequestAutoPolygonizeIdlePass();
            if (menuAutoPolygonizeCircles != null)
                menuAutoPolygonizeCircles.Checked = viewModel.AutoPolygonizeCircles;
            Global.AnnotationSettings.PolygonPointOpacity = viewModel.PolygonPointOpacity;
            Global.AnnotationSettings.HidePolygonPointsInPenMode = viewModel.HidePolygonPointsInPenMode;
            Global.AnnotationSettings.BarrelButton = Viking.UI.BarrelButtonBinding.Parse(viewModel.BarrelButton);
            Global.AnnotationSettings.SmallestRenderedSize = viewModel.SmallestRenderedSize;
            Global.AnnotationSettings.PolygonVertexPointsVisibleAtWidthFraction = viewModel.PolygonVertexPointsVisibleAtWidthFraction;
            Global.AnnotationSettings.PolygonVertexPointsHiddenAtWidthFraction = viewModel.PolygonVertexPointsHiddenAtWidthFraction;
            Global.AnnotationSettings.CorrectionShimEnabled = viewModel.CorrectionShimEnabled;
            Global.AnnotationSettings.CorrectionShimFadeStartDownsample = viewModel.CorrectionShimFadeStartDownsample;
            Global.AnnotationSettings.CorrectionShimFadeEndDownsample = viewModel.CorrectionShimFadeEndDownsample;
            Global.AnnotationSettings.CorrectionShimShowOffset = viewModel.CorrectionShimShowOffset;
            Viking.UI.State.ViewerControl?.RefreshCorrectionShim();

            // Update static accessor properties
            VikingXNAGraphics.CircleView.SmallestRenderedSizeAccessor = () => Global.AnnotationSettings.SmallestRenderedSize;
            WebAnnotation.View.LocationCanvasView.SmallestRenderedSizeAccessor = () => Global.AnnotationSettings.SmallestRenderedSize;

            float oldParentlessOpacity = Global.AnnotationSettings.PolygonOpacityParentless;
            float oldWithParentOpacity = Global.AnnotationSettings.PolygonOpacityWithParent;

            Global.AnnotationSettings.PolygonOpacityParentless = (float)viewModel.PolygonOpacityParentless;
            Global.AnnotationSettings.PolygonOpacityWithParent = (float)viewModel.PolygonOpacityWithParent;

            // Update all polygons in memory if opacity has changed
            if (oldParentlessOpacity != Global.AnnotationSettings.PolygonOpacityParentless ||
                oldWithParentOpacity != Global.AnnotationSettings.PolygonOpacityWithParent)
            {
                UpdateAllPolygonOpacityInMemory(
                    Global.AnnotationSettings.PolygonOpacityParentless,
                    Global.AnnotationSettings.PolygonOpacityWithParent);
            }

            float oldCircleOpacityParentless = Global.AnnotationSettings.CircleOpacityParentless;
            float oldCircleOpacityWithParent = Global.AnnotationSettings.CircleOpacityWithParent;

            Global.AnnotationSettings.CircleOpacityParentless = (float)viewModel.CircleOpacityParentless;
            Global.AnnotationSettings.CircleOpacityWithParent = (float)viewModel.CircleOpacityWithParent;

            // Update all circles in memory if opacity has changed
            if (oldCircleOpacityParentless != Global.AnnotationSettings.CircleOpacityParentless ||
                oldCircleOpacityWithParent != Global.AnnotationSettings.CircleOpacityWithParent)
            {
                UpdateAllCircleOpacityInMemory(
                    Global.AnnotationSettings.CircleOpacityParentless,
                    Global.AnnotationSettings.CircleOpacityWithParent);
            }
        }

        /// <summary>
        /// Applies opacity to a view based on whether it has a parent structure
        /// </summary>
        private static void ApplyOpacityToView(LocationCanvasView view, float parentlessOpacity, float withParentOpacity)
        {
            if (view is IColorView colorView)
            {
                bool hasParent = view.Parent?.ParentID.HasValue ?? false;
                float targetOpacity = hasParent ? withParentOpacity : parentlessOpacity;

                var currentColor = colorView.Color;
                colorView.Color = currentColor.SetAlpha(targetOpacity);
            }
        }

        /// <summary>
        /// Updates opacity for views of a specific type in the specified sections using parallel processing
        /// </summary>
        private static void UpdateOpacityForSections<T>(
            IEnumerable<int> sectionNumbers,
            float parentlessOpacity,
            float withParentOpacity,
            CancellationToken cancellationToken = default) where T : LocationCanvasView, IColorView
        {
            if (Viking.UI.State.volume?.SectionViewModels is null)
                return;

            // Collect sections that exist and have annotations loaded
            List<SectionAnnotationsView> sectionsToProcess = [];

            foreach (var sectionNumber in sectionNumbers)
            {
                cancellationToken.ThrowIfCancellationRequested();

                SectionAnnotationsView sectionAnnotations = AnnotationOverlay.GetAnnotationsForSection(sectionNumber);
                if (sectionAnnotations != null)
                {
                    sectionsToProcess.Add(sectionAnnotations);
                }
            }

            if (sectionsToProcess.Count == 0)
                return;

            // Process all sections in parallel
            ParallelOptions parallelOptions = new()
            {
                CancellationToken = cancellationToken,
                MaxDegreeOfParallelism = Environment.ProcessorCount,
            };

            Parallel.ForEach(sectionsToProcess, parallelOptions, sectionAnnotations =>
            {
                try
                {
                    // Collect all views of the specified type from this section
                    List<T> views = [.. sectionAnnotations.GetLocations().OfType<T>()];

                    if (views.Count == 0)
                        return;

                    // Update all views in this section in parallel
                    Parallel.ForEach(views, parallelOptions, view =>
                    {
                        try
                        {
                            ApplyOpacityToView(view, parentlessOpacity, withParentOpacity);
                        }
                        catch
                        {
                            // Skip views that aren't ready for updates yet
                        }
                    });
                }
                catch
                {
                    // Skip sections that have issues
                }
            });
        }

        /// <summary>
        /// Updates opacity for polygons in the specified sections using parallel processing
        /// </summary>
        private static void UpdatePolygonOpacityForSections(
            IEnumerable<int> sectionNumbers,
            float parentlessOpacity,
            float withParentOpacity,
            CancellationToken cancellationToken = default)
        {
            UpdateOpacityForSections<LocationPolygonView>(
                sectionNumbers,
                parentlessOpacity,
                withParentOpacity,
                cancellationToken);
        }

        /// <summary>
        /// Updates opacity for all polygon views in memory using parallel processing
        /// </summary>
        private static void UpdateAllPolygonOpacityInMemory(
            float parentlessOpacity,
            float withParentOpacity)
        {
            if (Viking.UI.State.volume?.SectionViewModels is null)
                return;

            try
            {
                // Get all section numbers that might have annotations loaded
                var allSectionNumbers = Viking.UI.State.volume.SectionViewModels.Keys;

                // Update polygons in all sections
                UpdatePolygonOpacityForSections(
                    allSectionNumbers,
                    parentlessOpacity,
                    withParentOpacity);

                // Trigger redraw
                AnnotationOverlay.CurrentOverlay?.InvalidateParent();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating all polygon opacity in memory: {ex.Message}");
            }
        }

        /// <summary>
        /// Helper method to collect visible section numbers (current and adjacent sections)
        /// </summary>
        private static List<int> GetVisibleSectionNumbers()
        {
            if (AnnotationOverlay.CurrentOverlay is null)
                return [];

            var overlay = AnnotationOverlay.CurrentOverlay;
            var currentSection = overlay.Parent.Section;

            // Collect visible section numbers: current first, then adjacent
            List<int> visibleSectionNumbers = [currentSection.Number];

            if (currentSection.ReferenceSectionAbove != null)
            {
                visibleSectionNumbers.Add(currentSection.ReferenceSectionAbove.Number);
            }

            if (currentSection.ReferenceSectionBelow != null)
            {
                visibleSectionNumbers.Add(currentSection.ReferenceSectionBelow.Number);
            }

            return visibleSectionNumbers;
        }

        /// <summary>
        /// Updates opacity for circles in the specified sections using parallel processing
        /// </summary>
        private static void UpdateCircleOpacityForSections(
            IEnumerable<int> sectionNumbers,
            float parentlessOpacity,
            float withParentOpacity,
            CancellationToken cancellationToken = default)
        {
            UpdateOpacityForSections<LocationCircleView>(
                sectionNumbers,
                parentlessOpacity,
                withParentOpacity,
                cancellationToken);
        }

        /// <summary>
        /// Updates opacity for all circle views in memory using parallel processing
        /// </summary>
        private static void UpdateAllCircleOpacityInMemory(
            float parentlessOpacity,
            float withParentOpacity)
        {
            if (Viking.UI.State.volume?.SectionViewModels is null)
                return;

            try
            {
                // Get all section numbers that might have annotations loaded
                var allSectionNumbers = Viking.UI.State.volume.SectionViewModels.Keys;

                // Update circles in all sections
                UpdateCircleOpacityForSections(
                    allSectionNumbers,
                    parentlessOpacity,
                    withParentOpacity);

                // Trigger redraw
                AnnotationOverlay.CurrentOverlay?.InvalidateParent();
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error updating all circle opacity in memory: {ex.Message}");
            }
        }

        /// <summary>
        /// Updates opacity for visible section circle views in real-time for preview using parallel processing
        /// </summary>
        private static void UpdateVisibleSectionCircleOpacity(
            double parentlessOpacity,
            double withParentOpacity,
            CancellationToken cancellationToken)
        {
            if (AnnotationOverlay.CurrentOverlay is null)
                return;

            var overlay = AnnotationOverlay.CurrentOverlay;
            var visibleSectionNumbers = GetVisibleSectionNumbers();

            if (visibleSectionNumbers.Count == 0)
                return;

            // Update circles in visible sections
            UpdateCircleOpacityForSections(
                visibleSectionNumbers,
                (float)parentlessOpacity,
                (float)withParentOpacity,
                cancellationToken);

            // Trigger redraw on UI thread
            overlay.InvalidateParent();
        }

        /// <summary>
        /// Updates opacity for visible section polygon views in real-time for preview using parallel processing
        /// </summary>
        private static void UpdateVisibleSectionPolygonOpacity(
            double parentlessOpacity,
            double withParentOpacity,
            CancellationToken cancellationToken)
        {
            if (AnnotationOverlay.CurrentOverlay is null)
                return;

            var overlay = AnnotationOverlay.CurrentOverlay;
            var visibleSectionNumbers = GetVisibleSectionNumbers();

            if (visibleSectionNumbers.Count == 0)
                return;

            // Update polygons in visible sections
            UpdatePolygonOpacityForSections(
                visibleSectionNumbers,
                (float)parentlessOpacity,
                (float)withParentOpacity,
                cancellationToken);

            // Trigger redraw on UI thread
            overlay.InvalidateParent();
        }

        [MenuItem("Show Pen Input Window")]
        public static void OnShowPenInputWindow(object sender, EventArgs e)
        {
            Debug.Print("OnShowPenInputWindow");

            if (Global.PenAnnotationForm is null || Global.PenAnnotationForm.IsDisposed)
            {
                Global.PenAnnotationForm = new UI.Forms.PenAnnotationViewForm(Viking.UI.State.ViewerForm.Section);
                Global.PenAnnotationForm.Show();
            }
            else
            {
                Global.PenAnnotationForm.Visible = !Global.PenAnnotationForm.Visible;
            }
        }

        [MenuItem("Open Last Modified Location")]
        public static void GoToLastModifiedLocation(object sender, EventArgs e) => AnnotationOverlay.GotoLastModifiedLocation();

        /// <summary>
        /// Toggles Pen Mode (menu, toolbar, status chip, and the <c>*</c> hotkey in
        /// <see cref="AnnotationOverlay.OnKeyDown"/>). Refreshes chips/toolbar/menu checkmarks.
        /// </summary>
        public static void OnPenMode(object sender, EventArgs e)
        {
            Global.PenMode = !Global.PenMode;
            AnnotationStatusChips.Refresh();
        }

        /// <summary>
        /// Toggles the circular choice buttons shown after a pen stroke.
        /// </summary>
        public static void OnShowPenActionButtons(object sender, EventArgs e)
        {
            Global.ShowPenActionButtons = !Global.ShowPenActionButtons;
            menuShowPenActionButtons.Checked = Global.ShowPenActionButtons;
        }

        public static void OnAutoPolygonizeCircles(object sender, EventArgs e)
        {
            Global.AnnotationSettings.AutoPolygonizeCircles = !Global.AnnotationSettings.AutoPolygonizeCircles;
            AnnotationStatusChips.Refresh();
        }

        /// <summary>
        /// Keeps Annotation menu checkmarks aligned with toolbar buttons and status chips.
        /// Called after toggles and from <see cref="UI.AnnotationModeToolbar.SyncFromSettings"/>.
        /// </summary>
        internal static void SyncModeMenuChecked(bool penMode, bool autoPolygonize)
        {
            if (menuPenMode != null)
                menuPenMode.Checked = penMode;
            if (menuAutoPolygonizeCircles != null)
                menuAutoPolygonizeCircles.Checked = autoPolygonize;
        }

        /// <summary>
        /// Opens the login-stage segmentation picker mid-session and applies Select or None.
        /// </summary>
        public static void OnSelectSegmentationService(object sender, EventArgs e) => SelectSegmentationService();

        /// <summary>As <see cref="OnSelectSegmentationService"/>; true when the user confirmed a choice (a service or None).</summary>
        public static bool SelectSegmentationService()
        {
            if (State.UserBearerToken == null || string.IsNullOrEmpty(State.UserBearerToken.AccessToken))
            {
                MessageBox.Show(
                    "A signed-in bearer token is required to list segmentation services.\n\nSign in again, then retry.",
                    "Select Segmentation Service",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return false;
            }

            string identityUrl = State.IdentityServerUrl
                ?? Viking.Tokens.TokenStore.BearerTokenAuthority;
            if (string.IsNullOrWhiteSpace(identityUrl))
            {
                MessageBox.Show(
                    "The Identity Server URL for this session is unknown.\n\nSign in again, then retry.",
                    "Select Segmentation Service",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return false;
            }

            IntPtr ownerHandle = IntPtr.Zero;
            if (State.Appwindow != null && State.Appwindow.IsHandleCreated)
                ownerHandle = State.Appwindow.Handle;

            bool? confirmed = SegmentationServiceSelectionWindow.ShowDialog(
                ownerHandle,
                State.UserBearerToken,
                identityUrl,
                SegmentationServiceSession.CurrentEndpoint(),
                State.RecentSegmentationServiceUrls,
                out string? selectedEndpoint,
                SegmentationServiceHealth.LastError);

            if (confirmed != true)
                return false;

            SegmentationServiceSession.ApplyEndpoint(selectedEndpoint);
            return true;
        }

        private static void OnUpdateVolumePositions(object sender, EventArgs e)
        {
            if (!VolumeAccessRoles.HasReviewAccess())
                return;

            _ = VolumePositionUpdateLauncher.RunAsync();
        }

        [MenuItem("Open Structure")]
        public static void ShowStructure(object sender, EventArgs e)
        {
            Debug.Print("Show Structure");
            WebAnnotation.AnnotationOverlay.CurrentOverlay.OpenFindStructureForm();
        }

        [MenuItem("Go to Structure ID")]
        public static void GotoStructure(object sender, EventArgs e)
        {
            Debug.Print("Go to Structure ID");

            WebAnnotation.AnnotationOverlay.CurrentOverlay.OpenGotoStructureForm();
        }

        [MenuItem("Go to Location ID")]
        public static void GotoLocation(object sender, EventArgs e)
        {
            Debug.Print("Go to Location ID");

            WebAnnotation.AnnotationOverlay.CurrentOverlay.OpenGotoLocationForm();
        }

        [MenuItem("Merge Structures")]
        public static void MergeStructures(object sender, EventArgs e)
        {
            Debug.Print("Merge Structures");

            if (_MergeStructuresForm is null)
            {
                _MergeStructuresForm = new MergeStructuresForm();
            }
            else if (_MergeStructuresForm.IsDisposed)
            {
                _MergeStructuresForm = new MergeStructuresForm();
            }

            _MergeStructuresForm.ShowDialog();
            _MergeStructuresForm.Focus();
        }

        [MenuItem("Export")]
        public static void Export(object sender, EventArgs e) => Debug.Print("Export");


    }

    [MenuAttribute("menuEdit")]
    internal class AnnotationEditMenu
    {
        [MenuItem("Annotation Preferences")]
        public static void OnAnnotationPreferences(object sender, EventArgs e) => AnnotationMenu.OnPreferences(sender, e);
    }
}
