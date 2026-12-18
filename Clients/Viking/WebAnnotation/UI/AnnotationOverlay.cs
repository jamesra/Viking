using rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd;
using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Data;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Interop;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.Common;
using Viking.UI.Commands;
using Viking.ViewModels;
using Viking.VolumeModel;
using VikingXNAGraphics;
using VikingXNAWinForms;
using WebAnnotation.Actions;
using WebAnnotation.UI;
using WebAnnotation.UI.Commands;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotation.UI.AutoPolygonize;
using WebAnnotation.ReviewFeed;
using WebAnnotation.View;
using WebAnnotation.ViewModel;
using WebAnnotationModel;

using KeyBinding = Viking.UI.KeyBinding;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation
{
    /// <summary>
    /// Chooses stroke placement versus click-to-place for structure placement commands.
    /// Pen Mode still treats the mouse as a pen except when a hotkey started placement.
    /// </summary>
    internal static class PlacementInput
    {
        /// <summary>
        /// True when Pen Mode is on and the placement command was not started by a hotkey.
        /// Called by the structure placement queues; canvas free-draw does not use this.
        /// </summary>
        internal static bool UsePenStroke(bool penMode, bool startedByHotkey) => penMode && !startedByHotkey;
    }

    [Viking.Common.SectionOverlay("Annotation")]
    internal partial class AnnotationOverlay : Viking.Common.ISectionOverlayExtension, Viking.Common.IHelp, Viking.Common.IHandleOverlayMouseDoubleClick, ICanvasViewHitTesting, Viking.UI.ICanvasButtonProvider
    {
        public static float LocationTextScaleFactor => Global.AnnotationSettings.LocationTextScaleFactor;
        public static float ReferenceLocationTextScaleFactor => Global.AnnotationSettings.ReferenceLocationTextScaleFactor;
        private Viking.UI.Controls.SectionViewerControl _Parent;
        public Viking.UI.Controls.SectionViewerControl Parent => _Parent;

        /// <summary>
        /// Volume whose <see cref="VolumeViewModel.TransformChanged"/> <see cref="SetParent"/> subscribed to; <see cref="Shutdown"/> unsubscribes it.
        /// </summary>
        private VolumeViewModel? _subscribedVolume;

        /// <summary>
        /// Section whose <see cref="SectionViewModel.TransformChanged"/> <see cref="OnSectionChanged"/> last subscribed to; the only
        /// section subscribed, kept equal to the parent's current section until <see cref="Shutdown"/>.
        /// Written on the section-change worker and read by <see cref="Shutdown"/> on the UI thread; guarded by <see cref="_transformSubscriptionLock"/>.
        /// </summary>
        private SectionViewModel? _transformSubscribedSection;

        /// <summary>
        /// Guards <see cref="_transformSubscribedSection"/> and <see cref="_isShutdown"/> so a section-change worker cannot
        /// subscribe to a section after <see cref="Shutdown"/> has unsubscribed. Only event add/remove runs under it; never raise
        /// events or marshal to the UI thread while holding it.
        /// </summary>
        private readonly object _transformSubscriptionLock = new();

        /// <summary>
        /// Set by <see cref="Shutdown"/>; once true, <see cref="OnSectionChanged"/> no longer subscribes to section transforms.
        /// Guarded by <see cref="_transformSubscriptionLock"/>.
        /// </summary>
        private bool _isShutdown;

        /// <summary>Everything Del hid, auto-segmentation rings included; see <see cref="HideAnnotationUnderMouse"/>.</summary>
        private readonly TemporarilyHiddenAnnotations hiddenAnnotations = new();

        /// <summary>What Del hid, for views that draw or hit-test nested link markers themselves.</summary>
        internal TemporarilyHiddenAnnotations HiddenAnnotations => hiddenAnnotations;

        /// <summary>Bumped for each redraw timer so only the newest one runs.</summary>
        private int hiddenAnnotationRedrawGeneration;

        protected TransformChangedEventHandler SectionChangedEventHandler;
        private readonly EventHandler AnnotationChangedEventHandler;

        //private static SectionLocationViewModelCache cacheSectionAnnotations = new SectionLocationViewModelCache(); 
        private static readonly SectionAnnotationsViewModelCache cacheSectionAnnotations = new();

        private static AnnotationOverlay _CurrentOverlay = null;
        public static AnnotationOverlay CurrentOverlay => _CurrentOverlay;

        protected static WebAnnotation.UI.Forms.GoToActionForm GoToLocationForm;
        protected static WebAnnotation.UI.Forms.GoToActionForm GoToStructureForm;
        protected static WebAnnotation.UI.Forms.FindStructureNumberForm FindStructureNumberForm;
        private Geometry.Vector2 LastMouseDownCoords;
        private Geometry.Vector2 LastMouseMoveVolumeCoords;

        /// <summary>
        /// The last object the mouse was over, if any
        /// </summary>
        internal static ICanvasView LastMouseOverObject = null;
        private Viking.UI.PenInputHelper PenPath = null;

        private readonly MouseOverLocationCanvasViewEffect mouseOverEffect = new();
        private AutoCirclePolygonizeController autoPolygonizeController;

        /// <summary>Checkered shading and menu for overlaps between cells; created by the first draw.</summary>
        private WebAnnotation.UI.CellOverlap.CellOverlapOverlay cellOverlap;

        private readonly FlagFeedbackRenderer flagFeedback = new();

        /// <summary>
        /// Plays the short client-side confetti (Terminal turned on) or frown (Off Edge turned on) animation at a location.
        /// Draws only; it makes no tile or server requests. Call from the UI thread after the flag change was saved.
        /// </summary>
        /// <param name="kind">Which animation to play.</param>
        /// <param name="worldAnchor">Volume-space position of the annotation the flag was set on.</param>
        internal void PlayFlagFeedback(FlagFeedbackKind kind, Geometry.Vector2 worldAnchor)
        {
            flagFeedback.Start(kind, worldAnchor);
            _Parent?.Invalidate();
        }

        /// <summary>
        /// True when auto-polygonize is hovering a proposal ring for this location.
        /// Used by circle draw to cut the annotation's alpha in half as a linked highlight.
        /// </summary>
        internal bool IsAutoPolygonizeHoverSource(long locationId)
            => autoPolygonizeController?.IsHoveredSourceLocation(locationId) == true;

        /// <summary>
        /// Adds "Accept segmentation" to the top of a location's context menu when a proposed segmentation is shown for it,
        /// so the user can accept it from the annotation instead of having to right double-click the thin proposal ring. It
        /// does what the ring menu's "Accept polygonalization" does.
        /// </summary>
        internal void AddAcceptSegmentationMenu(System.Windows.Forms.ContextMenuStrip menu, long locationId)
        {
            AutoCirclePolygonizeController? controller = autoPolygonizeController;
            if (controller is null || !controller.TryGetVisibleProposal(locationId, out AutoPolygonizeProposal proposal))
                return;

            System.Windows.Forms.ToolStripMenuItem accept = new("Accept segmentation");
            accept.Click += (_, _) => controller.Accept(proposal);
            menu.Items.Insert(0, accept);
            menu.Items.Insert(1, new System.Windows.Forms.ToolStripSeparator());
        }

        /// <summary>
        /// Per-section cancellation for annotation loads. When section changes we only cancel loads for sections outside the keep set (current ± radius from Global.NumSectionsInMemory).
        /// </summary>
        private readonly Dictionary<int, CancellationTokenSource> _sectionAnnotationLoadBySection = new();
        /// <summary>
        /// Sections that need loading; worker picks by min distance from current Z.
        /// </summary>
        private readonly HashSet<int> _requestedSectionNumbers = new();
        /// <summary>
        /// Sections whose region annotation load is currently running on the worker (removed from requested when started).
        /// </summary>
        private readonly HashSet<int> _loadingSectionNumbers = new();
        /// <summary>
        /// Current section number (Z); worker uses this to prioritize by distance.
        /// </summary>
        private int _currentSectionNumber;
        private readonly object _sectionAnnotationLoadLock = new();
        /// <summary>
        /// Signals the worker when requested set is non-empty.
        /// </summary>
        private readonly SemaphoreSlim _annotationLoadWorkerSignal = new(0);
        private Task _annotationLoadWorkerTask;
        private readonly CancellationTokenSource _annotationLoadWorkerCts = new();

        /// <summary>
        /// Idle poll for locations changed on the visible section(s) since <see cref="Store.Locations"/> last section watermark.
        /// </summary>
        private System.Windows.Forms.Timer _sectionLocationPollTimer;

        static AnnotationOverlay()
        {
            cacheSectionAnnotations.MaxCacheSize = Global.NumSectionsInMemory;

            // Ctrl+G, bookmarks, deep links and Go to partner jump with the viewer's own GoToLocation: forget the last-edited
            // location there too, so Enter after the jump does not link from a location far away (Docs RC).
            Viking.UI.Controls.SectionViewerControl.JumpedToLocation += (sender, e) => Global.LastEditedAnnotationID = NextLastEditedAnnotationID(Global.LastEditedAnnotationID, keepLastEdited: false);

            // Same-volume deep-link activation in the running instance (Viking.exe has no compile-time WebAnnotation ref).
            Viking.UI.State.GoToAnnotationLocation = locId =>
            {
                LocationObj loc = Store.Locations.GetObjectByID(locId, true);
                if (loc is null)
                {
                    if (Viking.UI.State.DemoMode)
                        Trace.WriteLine($"[WebAnnotation] Location ID {locId} could not be loaded: {Store.Locations.LastServerFetchError?.Message ?? "not found"}");
                    else
                        ShowLocationLookupFailure(locId);
                    return false;
                }

                GoToLocation(loc);
                return true;
            };
            Viking.UI.State.ProposeAnnotationLocation = locId => CurrentOverlay?.ProposeLocation(locId);
            // A recording never writes to the server: edits a clip keeps stay in memory, and creating or deleting fails the step.
            if (Viking.UI.State.DemoMode)
                WebAnnotationModel.RecordingWrites.KeepInMemory = true;
            Viking.UI.State.SegmentForRecording = request => CurrentOverlay?.Parent is Viking.UI.Controls.SectionViewerControl viewer
                ? WebAnnotation.UI.Commands.Segmentation.SegmentationDemo.Start(viewer, request)
                : throw new InvalidOperationException("there is no open section viewer");
            Viking.UI.State.CaptureDialogForRecording = WebAnnotation.UI.Forms.GoToDialogCapture.CaptureAsync;
            Viking.UI.State.PenForRecording = origin => CurrentOverlay is AnnotationOverlay overlay && overlay.Parent is Viking.UI.Controls.SectionViewerControl viewer
                ? WebAnnotation.UI.Commands.PenDemo.Start(overlay, viewer, origin)
                : throw new InvalidOperationException("there is no open section viewer with annotations");
            Viking.UI.State.AutoPolygonizeForRecording = request => CurrentOverlay is AnnotationOverlay overlay
                ? overlay.StartAutoPolygonizeForDemo(request)
                : throw new InvalidOperationException("there is no open section viewer with annotations");
            Viking.UI.State.ResegmentForRecording =(locationId, request) => CurrentOverlay?.Parent is Viking.UI.Controls.SectionViewerControl viewer
                ? WebAnnotation.UI.Commands.Segmentation.SegmentationDemo.StartResegment(viewer, locationId, request)
                : throw new InvalidOperationException("there is no open section viewer");
        }

        /// <summary>
        /// A <c>propose=1</c> deep link: puts <paramref name="locationId"/> at the front of the auto-polygonize queue, so its
        /// proposed outline (a gallery reviewer's, when the segmentation server holds one) shows without waiting for the view to
        /// settle. While Auto Polygonize Circles is off the status bar says how to see it.
        /// </summary>
        internal void ProposeLocation(long locationId)
        {
            if (autoPolygonizeController?.Propose(locationId) == true)
                return;

            _Parent?.ShowTransientStatus("Turn on Annotation > Auto Polygonize Circles to see this location's proposed outline.");
        }

        public AnnotationOverlay()
        {
            Global.AnnotationSettings.ApplyBarrelButton();

            SectionChangedEventHandler = new TransformChangedEventHandler(OnSectionTransformChanged);

            AnnotationChangedEventHandler = new EventHandler(OnAnnotationChanged);

            Store.Locations.OnCollectionChanged += new NotifyCollectionChangedEventHandler(OnLocationCollectionChanged);
            Store.LocationLinks.OnCollectionChanged += new NotifyCollectionChangedEventHandler(OnLocationLinksCollectionChanged);

            //    AnnotationCache.AnnotationChanged += AnnotationChangedEventHandler;
            _CurrentOverlay = this;
            Viking.UI.ViewReadiness.Register(IsCurrentViewLoaded);

            // Every save writes the stored volume cache under the open volume's default transform, whatever is on screen.
            Viking.VolumeModel.VolumeCache.DefaultTransforms = () => Viking.UI.State.volume;
        }

        private System.Windows.Forms.Timer _startupLocationRetryTimer;
        private int _startupLocationAttempts;
        private const int MaxStartupLocationAttempts = 20;

        /// <summary>
        /// After the viewer is ready, navigate to a Location ID from viking://open?location=... if present.
        /// Retries while ViewerForm or the annotation store is not ready yet; does not consume the
        /// Location argument until the jump succeeds so a later default-camera recenter cannot win a race
        /// against a lost ID.
        /// </summary>
        private void TryApplyStartupLocation()
        {
            string locStr = Viking.UI.State.StartupArguments?["Location"];
            if (string.IsNullOrWhiteSpace(locStr))
                return;

            if (!long.TryParse(locStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long locID))
                return;

            if (Viking.UI.State.ViewerForm is null)
            {
                ScheduleStartupLocationRetry();
                return;
            }

            LocationObj loc = Store.Locations.GetObjectByID(locID, true);
            if (loc is null)
            {
                if (IsAnnotationAccessDenied(Store.Locations.LastServerFetchError))
                {
                    Viking.UI.State.StartupArguments.Remove("Location");
                    StopStartupLocationRetry();
                    ShowLocationLookupFailure(locID);
                    return;
                }

                if (_startupLocationAttempts < MaxStartupLocationAttempts)
                {
                    ScheduleStartupLocationRetry();
                    return;
                }

                Viking.UI.State.StartupArguments.Remove("Location");
                ShowLocationLookupFailure(locID);
                return;
            }

            bool propose = Viking.UI.State.StartupArguments["Propose"] == "1";
            Viking.UI.State.StartupArguments.Remove("Location");
            Viking.UI.State.StartupArguments.Remove("Propose");
            StopStartupLocationRetry();
            GoToLocation(loc);
            if (propose)
                ProposeLocation(locID);
        }

        /// <summary>
        /// Tells a deep-link user why a Location ID did not load.
        /// A denied GetLocationByID used to share the missing-ID text, which reads as a bad link.
        /// </summary>
        private static void ShowLocationLookupFailure(long locId)
        {
            string volumeLabel = Viking.UI.State.IdentityVolumeName
                ?? Viking.UI.State.volume?.Name
                ?? "(unknown volume)";
            if (IsAnnotationAccessDenied(Store.Locations.LastServerFetchError))
            {
                MessageBox.Show(
                    $"Location ID {locId} could not be loaded in volume {volumeLabel} because the annotation service denied access.\n\nThe ID may still exist. This is not a missing location.",
                    "Go to Location ID",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            MessageBox.Show(
                $"Location ID {locId} was not found in volume {volumeLabel}.\n\nStructure and Location IDs are numbered per volume.",
                "Go to Location ID",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
        }

        /// <summary>
        /// True when a store fetch failed with WCF access denied, including one level of wrapping.
        /// </summary>
        private static bool IsAnnotationAccessDenied(Exception error)
        {
            for (Exception current = error; current != null; current = current.InnerException)
            {
                if (current is System.ServiceModel.Security.SecurityAccessDeniedException)
                    return true;
            }

            return false;
        }

        private void ScheduleStartupLocationRetry()
        {
            _startupLocationAttempts++;
            if (_Parent == null || _Parent.IsDisposed)
                return;

            if (_startupLocationRetryTimer == null)
            {
                _startupLocationRetryTimer = new System.Windows.Forms.Timer { Interval = 300 };
                _startupLocationRetryTimer.Tick += (_, _) =>
                {
                    _startupLocationRetryTimer.Stop();
                    TryApplyStartupLocation();
                };
            }

            _startupLocationRetryTimer.Stop();
            _startupLocationRetryTimer.Start();
        }

        private void StopStartupLocationRetry()
        {
            if (_startupLocationRetryTimer == null)
                return;
            _startupLocationRetryTimer.Stop();
            _startupLocationRetryTimer.Dispose();
            _startupLocationRetryTimer = null;
        }

        /// <summary>
        /// Shows a standard message box when changes to the server do not succeed.
        /// </summary>
        /// <param name="e"></param>
        public static void ShowFaultExceptionMsgBox(Exception e)
        {
            // Saves made off the UI thread show the box on it, owned by the viewer.
            Form viewer = Viking.UI.State.ViewerForm;
            if (viewer is not null && !viewer.IsDisposed && viewer.InvokeRequired)
            {
                viewer.BeginInvoke((System.Action)(() => ShowFaultExceptionMsgBox(e)));
                return;
            }

            // A clip step fails with the reason (record mode refuses creating and deleting) instead of stopping at a box.
            if (Viking.UI.State.NoteForRecording("Change not saved: " + e.Message))
                return;

            MessageBox.Show(
                "The server did not confirm this change, so it was probably not saved.\n\n" +
                "Check your network connection, then make the change again. If it fails again, press Ctrl+C to copy this message and send it to the Viking developers.\n\n" +
                $"Details:\n{e}", "Change not saved", MessageBoxButtons.OK);
        }

        /// <summary>
        /// Updates the maximum cache size for section annotations
        /// </summary>
        /// <param name="maxSize">The new maximum cache size</param>
        public static void UpdateCacheSize(int maxSize) => cacheSectionAnnotations.MaxCacheSize = maxSize;

        /// <summary>
        /// Saves the location store and shows "Change not saved" when it fails. The store reports a failed save (server fault,
        /// network error) by returning false with <c>LastSaveFault</c> set, not by throwing; before 2026-12-07 that return value
        /// was ignored here, so failed saves were silent (Docs RC).
        /// </summary>
        public static bool SaveLocationsWithMessageBoxOnError() => SaveWithMessageBoxOnError(Store.Locations.Save, () => Store.Locations.LastSaveFault);

        /// <summary>As <see cref="SaveLocationsWithMessageBoxOnError"/>, for the structure store.</summary>
        public static bool SaveStructuresWithMessageBoxOnError() => SaveWithMessageBoxOnError(Store.Structures.Save, () => Store.Structures.LastSaveFault);

        /// <summary>As <see cref="SaveLocationsWithMessageBoxOnError"/>, for the location link store.</summary>
        public static bool SaveLocationLinksWithMessageBoxOnError() => SaveWithMessageBoxOnError(Store.LocationLinks.Save, () => Store.LocationLinks.LastSaveFault);

        /// <summary>As <see cref="SaveLocationsWithMessageBoxOnError"/>, for the structure link store (which throws on failure).</summary>
        public static bool SaveStructureLinksWithMessageBoxOnError() => SaveWithMessageBoxOnError(Store.StructureLinks.Save, () => Store.StructureLinks.LastSaveFault);

        /// <summary>
        /// Runs <paramref name="save"/>; on failure (false or an exception) returns false and shows the "Change not saved"
        /// banner (<see cref="ShowSaveFailureNotice"/>). A save that leaves nothing pending in any store hides the banner.
        /// Until 2026-12-16 every failure opened a modal box; decision record 0015 made it a banner.
        /// </summary>
        public static bool SaveWithMessageBoxOnError(Func<bool> save, Func<Exception> lastSaveFault)
        {
            bool saved = WebAnnotation.ViewModel.UnsavedChanges.SaveOrShow(save, lastSaveFault, ShowSaveFailureNotice);
            if (saved && PendingChangeCounts().Sum() == 0)
                OnEverythingSaved();

            return saved;
        }

        /// <summary>No store has unsaved changes: hide the banner and let the next failure show it at once. On the UI thread.</summary>
        private static void OnEverythingSaved()
        {
            Viking.UI.Controls.SectionViewerControl? viewer = Viking.UI.State.ViewerControl;
            if (viewer is not null && !viewer.IsDisposed && viewer.InvokeRequired)
            {
                viewer.BeginInvoke((System.Action)OnEverythingSaved);
                return;
            }

            _saveFailureReminder.Reset();
            viewer?.HideNoticeBanner();
        }

        /// <summary>Throttles the "Change not saved" banner; touched only on the UI thread.</summary>
        private static readonly WebAnnotation.ViewModel.SaveFailureReminder _saveFailureReminder = new();

        /// <summary>The latest save failure, for the banner's Details.</summary>
        private static Exception? _lastSaveFailure;

        /// <summary>
        /// A store save failed: the store keeps the changes and sends them again with the next save. Shows a banner saying so,
        /// with Retry and Details (the cause, copyable), at most once every 2.5 minutes while saves keep failing
        /// (<see cref="WebAnnotation.ViewModel.SaveFailureReminder"/>, decision record 0015). Without a viewer it falls back to
        /// <see cref="ShowFaultExceptionMsgBox"/>.
        /// </summary>
        private static void ShowSaveFailureNotice(Exception failure)
        {
            Trace.WriteLine("Save failed: " + failure, "WebAnnotation");

            Viking.UI.Controls.SectionViewerControl? viewer = Viking.UI.State.ViewerControl;
            if (viewer is null || viewer.IsDisposed)
            {
                ShowFaultExceptionMsgBox(failure);
                return;
            }

            // Saves made off the UI thread show the banner on it.
            if (viewer.InvokeRequired)
            {
                viewer.BeginInvoke((System.Action)(() => ShowSaveFailureNotice(failure)));
                return;
            }

            // A clip step fails with the reason (record mode refuses creating and deleting) instead of showing a banner.
            if (Viking.UI.State.NoteForRecording("Change not saved: " + failure.Message))
                return;

            _lastSaveFailure = failure;
            if (!_saveFailureReminder.ShouldShow(DateTime.UtcNow))
                return;

            viewer.ShowNoticeBanner(
                "Change not saved: the server did not confirm it. Viking sends unsaved changes again with each save.",
                RetryFailedSaves,
                () => $"The server did not confirm a change, so it was probably not saved.\n\nCheck your network connection. To report it, press Copy and send this to the Viking developers.\n\nDetails:\n{_lastSaveFailure}");
        }

        /// <summary>The banner's Retry: saves every store now; a failure shows the banner again at once.</summary>
        private static void RetryFailedSaves()
        {
            _saveFailureReminder.Reset();
            SaveLocationsWithMessageBoxOnError();
            SaveStructuresWithMessageBoxOnError();
            SaveLocationLinksWithMessageBoxOnError();
            SaveStructureLinksWithMessageBoxOnError();
        }

        /// <summary>Changes in the annotation stores that the server has not confirmed (a failed save re-queues them).</summary>
        private static IEnumerable<int> PendingChangeCounts() =>
        [
            Store.Locations.PendingChangeCount,
            Store.Structures.PendingChangeCount,
            Store.LocationLinks.PendingChangeCount,
            Store.StructureLinks.PendingChangeCount,
        ];

        /// <summary>
        /// Closing the viewer with unconfirmed changes: tries one save of every store, then asks whether to close and lose
        /// what is still not saved (No keeps Viking open).
        /// </summary>
        private void OnViewerFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.Cancel)
                return;

            e.Cancel = !WebAnnotation.ViewModel.UnsavedChanges.MayClose(PendingChangeCounts, () =>
            {
                Store.Locations.Save();
                Store.Structures.Save();
                Store.LocationLinks.Save();
                Store.StructureLinks.Save();
            }, question => MessageBox.Show(sender as System.Windows.Forms.IWin32Window, question, "Unsaved changes",
                MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) == DialogResult.Yes);
        }

        /// <summary>Subscribes <see cref="OnViewerFormClosing"/> to the viewer's form, once it has one.</summary>
        private void HookViewerFormClosing()
        {
            Form form = _Parent.FindForm();
            if (form is null)
            {
                _Parent.HandleCreated -= OnParentHandleCreated;
                _Parent.HandleCreated += OnParentHandleCreated;
                return;
            }

            form.FormClosing -= OnViewerFormClosing;
            form.FormClosing += OnViewerFormClosing;
        }

        private void OnParentHandleCreated(object sender, EventArgs e)
        {
            if (_Parent.FindForm() is null)
                return;

            _Parent.HandleCreated -= OnParentHandleCreated;
            HookViewerFormClosing();
        }

        /// <summary>Draw the viewer again because something changed. Safe from any thread; repeated calls post one redraw.</summary>
        public void InvalidateParent() => Parent.RequestRedraw();

        string Viking.Common.ISectionOverlayExtension.Name() => Global.EndpointName;

        int Viking.Common.ISectionOverlayExtension.DrawOrder() => 10;

        /// <summary>
        /// Go to Structure: goes to the structure's location nearest the last mouse-down point on the current section. Only
        /// the locations' positions are downloaded, off the UI thread, then the one location it goes to
        /// (<see cref="WebAnnotation.StructureLocations.StructureGoTo"/>); it returns at once.
        /// </summary>
        public static void GoToStructure(long structureID)
        {
            Geometry.Vector2 lastMouseDown = CurrentOverlay.LastMouseDownCoords;
            Geometry.Vector3 scale = WebAnnotation.StructureLocations.StructureGoTo.GlobalScale;
            Geometry.Vector3 origin = new(lastMouseDown.X * scale.X, lastMouseDown.Y * scale.Y, CurrentOverlay.Parent.Section.Number * scale.Z);
            _ = WebAnnotation.StructureLocations.StructureGoTo.GoToAsync(structureID,
                placed => WebAnnotation.StructureLocations.StructureGoTo.Nearest(placed, origin, scale));
        }

        public static void GoToLocation(long locID) => GoToLocation(locID, keepLastEdited: false);

        /// <param name="keepLastEdited">True for Backspace (return to the last edited location), so Enter still carries on
        /// from it; every other jump forgets it.</param>
        public static void GoToLocation(long locID, bool keepLastEdited)
        {
            LocationObj loc = Store.Locations.GetObjectByID(locID);
            if (loc is null)
            {
                return;
            }

            GoToLocation(loc, keepLastEdited);
        }

        public static void GoToLocation(LocationObj loc) => GoToLocation(loc, keepLastEdited: false);

        /// <param name="keepLastEdited">True for Backspace (return to the last edited location), so Enter still carries on
        /// from it; every other jump forgets it.</param>
        public static void GoToLocation(LocationObj loc, bool keepLastEdited)
        {
            if (loc is null)
            {
                return;
            }

            //Adjust downsample so the location fits nicely in the view
            double downsample = (loc.VolumeWidth() / Viking.UI.State.ViewerForm.Width) * Global.DefaultLocationJumpDownsample;

            // The viewer's jump forgets the last-edited location (JumpedToLocation); Backspace puts it back.
            long? lastEdited = Global.LastEditedAnnotationID;
            Viking.UI.State.ViewerForm.GoToLocation(new Microsoft.Xna.Framework.Vector2((float)loc.Position.X, (float)loc.Position.Y), (int)loc.Z, true, downsample);

            //BUG: This is because the way I handle commands changed dramatically between Plantmap and Viking.  I need to
            //set selected object to null to keep the UI from doing strange things
            Viking.UI.State.SelectedObject = null;
            Global.LastEditedAnnotationID = NextLastEditedAnnotationID(lastEdited, keepLastEdited);
        }

        /// <summary>The last-edited id after a jump: kept for Backspace, forgotten for F12, Ctrl+G and the other jumps.</summary>
        internal static long? NextLastEditedAnnotationID(long? current, bool keepLastEdited) => keepLastEdited ? current : null;

        public int CurrentSectionNumber => _Parent.Section.Number;

        /// <summary>
        /// Returns annotations for section if they exist or null if they do not
        /// </summary>
        /// <param name="SectionNumber"></param>
        public static SectionAnnotationsView GetAnnotationsForSection(int SectionNumber) => cacheSectionAnnotations.Fetch(SectionNumber);

        private static readonly SemaphoreSlim GetOrCreateAnnotationsForSectionSemaphore = new(1);
        /// <summary>
        /// Returns annotations for section if they exist or creates new SectionLocationsViewModel if they do not (async; does not block the calling thread).
        /// </summary>
        public static async Task<SectionAnnotationsView> GetOrCreateAnnotationsForSectionAsync(int SectionNumber)
        {
            SectionAnnotationsView SectionAnnotations = cacheSectionAnnotations.Fetch(SectionNumber);
            if (SectionAnnotations != null)
            {
                return SectionAnnotations;
            }

            if (Viking.UI.State.volume.SectionViewModels.ContainsKey(SectionNumber))
            {
                await GetOrCreateAnnotationsForSectionSemaphore.WaitAsync().ConfigureAwait(false);
                try
                {
                    // Double-check: another thread may have added after our initial Fetch.
                    SectionAnnotations = cacheSectionAnnotations.Fetch(SectionNumber);
                    if (SectionAnnotations != null)
                    {
                        return SectionAnnotations;
                    }

                    SectionAnnotationsView retVal = cacheSectionAnnotations.GetOrAdd(SectionNumber, (k) => new SectionAnnotationsView(Viking.UI.State.volume.SectionViewModels[SectionNumber]));

                    if (object.ReferenceEquals(retVal, cacheSectionAnnotations.Fetch(SectionNumber)))
                    {
                        cacheSectionAnnotations.ReduceCacheFootprint(null);
                    }

                    return retVal;
                }
                finally
                {
                    GetOrCreateAnnotationsForSectionSemaphore.Release();
                }
            }

            return null;
        }

        /// <summary>
        /// Returns annotations for section if they exist or creates new SectionLocationsViewModel if they do not (synchronous; can block the calling thread).
        /// Prefer GetOrCreateAnnotationsForSectionAsync when calling from UI or async code.
        /// </summary>
        public static SectionAnnotationsView GetOrCreateAnnotationsForSection(int SectionNumber)
        {
            return GetOrCreateAnnotationsForSectionAsync(SectionNumber).GetAwaiter().GetResult();
        }

        /// <summary>
        /// The user settings hotkeys (while no other command runs), the overlay's own keys (<see cref="KeyTable"/>), the
        /// auto-polygonize gestures, the auto-polygonize checkbox note and the status bar chips (help window only).
        /// </summary>
        public HelpEntry[] Help
        {
            get
            {
                List<HelpEntry> help = [];
                if (IsCommandDefault())
                {
                    help.AddRange(UserHotkeyHelp());
                }

                help.AddRange(Viking.UI.KeyBindings.Help(KeyTable));

                if (autoPolygonizeController?.IsEnabled == true)
                {
                    help.Add(HelpEntry.For(HelpInput.LeftDoubleClick, "Accept auto polygonalization", where: "on result polyline"));
                    help.Add(HelpEntry.For(HelpInput.RightDoubleClick, "Accept / Reject menu", where: "on result polyline"));
                    if (Global.AnnotationSettings.AutoPolygonizeButtonsEnabled)
                        help.AddRange(AutoPolygonizeProposal.ButtonHelp);
                }

                if (IsCommandDefault() && !Global.PenMode)
                    help.Add(ContinueTraceClickHelp);

                if (PenHideButtonsShown)
                    help.AddRange(PenHideButtonHelp);

                if (revealHiddenButtonOpacity > 0f)
                    help.AddRange(RevealHiddenButtonHelp);

                help.Add(HelpEntry.Text("Checkbox \"Auto polygonize circles in view\" turns idle segmentation off"));
                help.AddRange(AnnotationStatusChips.Help);

                return [.. help];
            }
        }

        public static void GotoLastModifiedLocation()
        {
            Debug.Print("Open Last Modified Location");

            Task task = new(() =>
            {
                WebAnnotationModel.LocationObj lastLocation;
                try
                {
                    lastLocation = WebAnnotationModel.Store.Locations.GetLastModifiedLocation();
                }
                catch (Exception e)
                {
                    // A network or service fault reaches the client; it used to die unobserved in this task.
                    Trace.WriteLine("Open Last Modified Location failed: " + e, "WebAnnotation");
                    Viking.UI.State.MainThreadDispatcher.Invoke(() => MessageBox.Show(
                        $"Could not ask the server for your last edited location.\n\nDetails:\n{e.Message}",
                        "Open Last Modified Location", MessageBoxButtons.OK, MessageBoxIcon.Warning));
                    return;
                }

                if (lastLocation is null)
                {
                    // The WCF server returns null both when nothing is found and when it hit an error, so one message covers both.
                    Viking.UI.State.MainThreadDispatcher.Invoke(() => MessageBox.Show(
                        LastModifiedNotFoundMessage, "Open Last Modified Location", MessageBoxButtons.OK, MessageBoxIcon.Information));
                    return;
                }

                Viking.UI.State.MainThreadDispatcher.Invoke(() => AnnotationOverlay.GoToLocation(lastLocation));
            });
            task.Start();
        }

        /// <summary>Shown when the server returns no last modified location (none under the user's name, or a server error it swallowed).</summary>
        internal const string LastModifiedNotFoundMessage =
            "No last edited location found under your name, or the server could not answer.";

        /// <summary>
        /// Returns the location nearest to the mouse, prefers the locations on the current section
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        public static List<HitTestResult> GetAnnotations(int sectionNumber, Geometry.Vector2 position)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(sectionNumber);
            if (locView == null)
            {
                return null;
            }

            //Get the overlapping locations, filter out non-location annotations
            return [.. HiddenStructureTypes.ExcludeHits(locView.GetAnnotations(position)).Where(hr => hr.obj is LocationCanvasView)];
        }

        /// <summary>
        /// Returns the location nearest to the mouse, prefers the locations on the current section
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        public List<HitTestResult> GetAnnotations(Geometry.Vector2 position)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                return null;
            }

            //Get the overlapping locations, filter out non-location annotations, the ones Del hid and those of types hidden with the eye
            return [.. HiddenStructureTypes.ExcludeHits(hiddenAnnotations.Exclude(locView.GetAnnotations(position))).Where(hr => hr.obj is LocationCanvasView)];
        }

        /// <summary>
        /// Nearest annotation at the point for hover, cursor, and single-click edit.
        /// Auto-polygonize rings are returned only when no annotation is hit so hollow
        /// proposals do not block translate/scale on the circle underneath. Double-click
        /// accept/dismiss uses <see cref="IHandleOverlayMouseDoubleClick"/> instead.
        /// </summary>
        public object ObjectAtPosition(Geometry.Vector2 position, out double distance)
        {
            distance = double.MaxValue;

            // A canvas button is on top: the annotation under it is neither highlighted nor shown in the help bar.
            if (IsUnderCanvasButton(position))
                return null;

            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                return TryProposalAtPosition(position, out distance);
            }

            ICanvasGeometryView bestObj = null;

            List<HitTestResult> listObjects = HiddenStructureTypes.ExcludeHits(hiddenAnnotations.Exclude(locView.GetAnnotations(position)));

            HitTestResult bestHit = listObjects.NearestObjectOnCurrentSectionThenAdjacent(CurrentSectionNumber, preferCloserLocationLinks: true);

            //Use objects on our section, then other sections
            if (bestHit != null)
            {
                distance = bestHit.Distance;

                // A location with link markers returns the marker under the mouse; nothing there falls through to a ring
                HitTestResult expanded = bestHit.ExpandICanvasViewContainer(position);
                bestObj = expanded?.obj as ICanvasGeometryView;
                if (bestObj != null && bestHit.obj is ICanvasViewContainer)
                {
                    distance = expanded.Distance;
                    return bestObj;
                }
            }

            // PreferAnnotationForSingleClick: annotation wins for hover/cursor/edit;
            // proposal only on a miss. Double-click accept/dismiss is preferential.
            return AutoPolygonizeSelection.PreferAnnotationForSingleClick(
                bestObj,
                bestObj is null ? TryProposalAtPosition(position, out distance) : null);
        }


        /// <summary>
        /// Proposal ring hit when idle auto-polygonize is showing overlays. Used after
        /// annotation miss in <see cref="ObjectAtPosition"/> and by preferential double-click.
        /// </summary>
        private object TryProposalAtPosition(Geometry.Vector2 position, out double distance)
        {
            distance = double.MaxValue;
            if (!IsCommandDefault() ||
                autoPolygonizeController is null ||
                !autoPolygonizeController.TryHit(position, out AutoPolygonizeProposal proposal, out double proposalDistance))
            {
                return null;
            }

            distance = proposalDistance;
            return proposal;
        }

        /// <summary>
        /// Accept on left double-click, or open the proposal Accept/Reject menu on right/middle,
        /// even when an annotation owns the same point for single-click edit via
        /// <see cref="ObjectAtPosition"/>.
        /// </summary>
        bool Viking.Common.IHandleOverlayMouseDoubleClick.TryHandleMouseDoubleClick(
            MouseButtons button,
            Geometry.Vector2 worldPosition)
        {
            if (!IsCommandDefault())
                return false;

            // The buttons count their own clicks; a double-click on one must not also accept, open a menu or edit the circle.
            if (autoPolygonizeController?.IsOnButton(worldPosition) == true)
                return true;

            // A right double-click on a shaded overlap gives the area to one of the two cells; Shift opens the cell's own menu instead.
            if ((button == MouseButtons.Right || button == MouseButtons.Middle) &&
                (Viking.UI.InputModifiers.Current & Keys.Shift) == 0 &&
                autoPolygonizeController?.TryHit(worldPosition, out _, out _) != true &&
                cellOverlap is not null && cellOverlap.TryHit(worldPosition, out WebAnnotation.UI.CellOverlap.CellOverlapRegion region) && region is not null)
            {
                WebAnnotation.UI.CellOverlap.CellOverlapOverlay.CreateMenu(region, _Parent).Show(Control.MousePosition);
                return true;
            }

            if (autoPolygonizeController?.TryHit(worldPosition, out AutoPolygonizeProposal proposal, out _) != true)
                return false;

            if (button == MouseButtons.Left)
                return proposal.HandleMouseDoubleClick(button, worldPosition);

            if (button == MouseButtons.Right || button == MouseButtons.Middle)
            {
                proposal.ShowContextMenuAtCursor();
                return true;
            }

            return false;
        }

        /// <summary>
        /// Find the annotations intersecting the provided rectangle on the section, using annotation locations on the screen, not anatomical positions
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        public List<HitTestResult> GetAnnotations(Geometry.Rectangle rect)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                return null;
            }

            List<HitTestResult> listObjects = HiddenStructureTypes.ExcludeHits(locView.GetAnnotations(rect));
            return listObjects;
        }

        /// <summary>
        /// Find the annotations intersecting the provided line on viewed section only, using annotation locations on the screen, not anatomical positions
        /// </summary>
        /// <param name="position"></param>
        /// <returns></returns>
        public static ICanvasView FirstIntersectedObjectOnSection(int CurrentSectionNumber, LineSegment line)
        {
            List<HitTestResult> listObjects = GetAnnotations(line, CurrentSectionNumber);

            HitTestResult bestHit = listObjects.NearestObjectOnCurrentSectionThenAdjacent(CurrentSectionNumber);

            if (bestHit == null)
            {
                return null;
            }
            //Use objects on our section, then other sections

            //This function does not detect contained objects

            return (ICanvasView)bestHit.obj;
        }

        /// <summary>
        /// Finds the circle annotations on one section whose volume circle intersects <paramref name="bounds"/> or lies inside it.
        /// </summary>
        /// <param name="CurrentSectionNumber">Section whose cached annotations are searched.</param>
        /// <param name="bounds">Closed pen loop in volume coordinates.</param>
        /// <returns>The matching circles, or null when the section's annotations are not loaded.</returns>
        public static List<LocationCircleView> IntersectedCirclesOnSection(int CurrentSectionNumber, Polygon bounds)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView is null)
            {
                return null;
            }

            IEnumerable<LocationCanvasView> listObjects = locView.GetLocations(bounds.BoundingBox).Where(o => o.TypeCode == LocationType.CIRCLE);

            IEnumerable<LocationCircleView> listCircles = listObjects.OfType<LocationCircleView>();

            return [.. listCircles.Where(o => o.VolumeCircle.Intersects(bounds) || bounds.Contains(o.VolumeCircle))];
        }

        /// <summary>
        /// Finds the polygon annotations on one section that allow interior holes and whose rendered volume shape
        /// intersects or covers <paramref name="bounds"/>.
        /// </summary>
        /// <param name="CurrentSectionNumber">Section whose cached annotations are searched.</param>
        /// <param name="bounds">Closed pen loop in volume coordinates.</param>
        /// <returns>The matching polygons, or null when the section's annotations are not loaded.</returns>
        public static List<LocationPolygonView> IntersectedPolygonsOnSection(int CurrentSectionNumber, Polygon bounds)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView is null)
            {
                return null;
            }

            IEnumerable<LocationCanvasView> listObjects = locView.GetLocations(bounds.BoundingBox).Where(o => o.TypeCode.AllowsInteriorHoles());

            IEnumerable<LocationPolygonView> listPolygons = listObjects.OfType<LocationPolygonView>();

            return [.. listPolygons.Where(o =>
            {
                Polygon poly = o.VolumeShapeAsRendered.ToPolygon();
                return poly.Intersects(bounds) || poly.Covers(bounds);
            })];
        }

        public static List<HitTestResult> GetAnnotations(LineSegment line, int CurrentSectionNumber)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                return null;
            }

            List<HitTestResult> listObjects = [.. locView.GetLocations(line).Where(o => !HiddenStructureTypes.IsHidden(o)).Select(o => new HitTestResult(o, (int)o.Z, o.VisualHeight, o.DistanceFromCenterNormalized(line.A)))];
            return listObjects;
        }

        public List<HitTestResult> GetAnnotations(LineSegment line) => GetAnnotations(line, CurrentSectionNumber);

        #region ISectionOverlayExtension Members

        public void SetParent(Viking.UI.Controls.SectionViewerControl parent)
        {
            //I'm only expecting this to be set once
            Debug.Assert(_Parent == null, "Not expecting parent to be set twice, OK to ignore, but annotation display may be incorrect");
            _Parent = parent;
            HookViewerFormClosing();

            //Load the locations for the current sections
            _Parent.OnSectionChanged += new SectionChangedEventHandler(OnSectionChanged);
            if (_subscribedVolume is not null)
                _subscribedVolume.TransformChanged -= OnVolumeTransformChanged;
            _subscribedVolume = Viking.UI.State.volume;
            _subscribedVolume.TransformChanged += new TransformChangedEventHandler(OnVolumeTransformChanged);
            _Parent.OnReferenceSectionChanged += new ReferenceSectionChangedEventHandler(OnReferenceSectionChanged);

            _Parent.MouseDown += new MouseEventHandler(OnMouseDown);
            _Parent.MouseMove += new MouseEventHandler(OnMouseMove);
            _Parent.MouseLeave -= OnMouseLeaveViewer;
            _Parent.MouseLeave += OnMouseLeaveViewer;
            _Parent.MouseUp += new MouseEventHandler(OnMouseUp);
            _Parent.KeyDown += new KeyEventHandler(OnKeyDown);
            _Parent.KeyUp += new KeyEventHandler(OnKeyUp);

            _Parent.OnPenMove += new Viking.UI.PenEventHandler(OnPenMove);
            _Parent.OnPenEnterRange += new Viking.UI.PenEventHandler(OnPenEnterRange);
            _Parent.OnPenContact += new Viking.UI.PenEventHandler(OnPenContact);
            _Parent.OnPenLeaveContact += new Viking.UI.PenEventHandler(OnPenLeaveContact);
            _Parent.OnPenLeaveRange += new Viking.UI.PenEventHandler(OnPenLeaveRange);
            _Parent.ButtonLayer.Register(this);
            PenSetupDiscovery.Attach(_Parent);


            _Parent.Camera.PropertyChanged += new System.ComponentModel.PropertyChangedEventHandler(OnCameraPropertyChanged);

            autoPolygonizeController = new AutoCirclePolygonizeController(_Parent, RequestCurrentSectionAnnotationsLoad, hiddenAnnotations)
            {
                ProposalHidden = ScheduleHiddenAnnotationRedraw,
                DrawEyes = DrawProposalEyes,
            };
            cacheSectionAnnotations.EntryEvicted -= OnSectionAnnotationsViewEvicted;
            cacheSectionAnnotations.EntryEvicted += OnSectionAnnotationsViewEvicted;
            if (Global.AnnotationSettings.AutoPolygonizeCircles)
                autoPolygonizeController.SetEnabled(true);

            AnnotationStatusChips.Attach(_Parent);

            // A failed section or region load would otherwise only leave the view empty.
            WebAnnotationModel.ServerLoadErrors.Failed -= OnServerLoadFailed;
            WebAnnotationModel.ServerLoadErrors.Failed += OnServerLoadFailed;

            _Parent.Disposed += OnParentDisposed;

            _currentSectionNumber = _Parent.Section?.Number ?? 0;
            if (_annotationLoadWorkerTask is null || _annotationLoadWorkerTask.IsCompleted)
                _annotationLoadWorkerTask = Task.Run(() => RunAnnotationLoadWorkerAsync(), _annotationLoadWorkerCts.Token);
            RequestSectionAnnotationsLoad(_currentSectionNumber);
            StartSectionLocationPollTimer();

            // ViewerForm is assigned after SectionViewerForm construction; defer until the message pump runs.
            if (_Parent.IsHandleCreated)
                _Parent.BeginInvoke(new System.Action(TryApplyStartupLocation));
            else
                _Parent.HandleCreated += (_, _) => _Parent.BeginInvoke(new System.Action(TryApplyStartupLocation));
        }

        private void OnCameraPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            autoPolygonizeController?.OnCameraChanged();
            if (!ShouldLoadAnnotationsForCameraChange())
                return;
            RequestCurrentSectionAnnotationsLoad();
        }

        /// <summary>
        /// Starts or stops the auto-polygonize controller. Creates it on first enable.
        /// </summary>
        public void SetAutoPolygonizeEnabled(bool enabled)
        {
            autoPolygonizeController ??= new AutoCirclePolygonizeController(_Parent, RequestCurrentSectionAnnotationsLoad, hiddenAnnotations);
            autoPolygonizeController.SetEnabled(enabled);
            AnnotationStatusChips.Refresh();
        }

        /// <summary>Record mode: the <c>autopoly</c> step on this overlay's controller.</summary>
        internal UI.AutoPolygonize.AutoPolygonizeDemo StartAutoPolygonizeForDemo(Viking.Demo.SegmentationDemoRequest request)
        {
            autoPolygonizeController ??= new AutoCirclePolygonizeController(_Parent, RequestCurrentSectionAnnotationsLoad, hiddenAnnotations);
            return new UI.AutoPolygonize.AutoPolygonizeDemo(_Parent, autoPolygonizeController, request);
        }

        /// <summary>
        /// True while idle auto-polygonize holds an in-flight batch. Status chips read this.
        /// </summary>
        internal bool IsAutoPolygonizeBusy => autoPolygonizeController?.IsBusy == true;

        /// <summary>
        /// True while auto-polygonize is on but the camera is coarser than the max-downsample preference,
        /// so no batch will start until the user zooms in. Status chips read this.
        /// </summary>
        internal bool IsAutoPolygonizePausedByZoom => autoPolygonizeController?.IsPausedByZoom == true;

        /// <summary>
        /// Restarts the auto-segment idle wait when it is already on.
        /// Called after the max-downsample preference changes.
        /// </summary>
        public void RequestAutoPolygonizeIdlePass()
        {
            autoPolygonizeController?.RequestIdlePass();
        }

        /// <summary>
        /// Asks auto-polygonize to drop the previous server's screen image and, when the new
        /// endpoint can accept work, segment the current view again.
        /// </summary>
        internal void OnSegmentationEndpointChanged(bool newEndpointIsUsable)
        {
            autoPolygonizeController?.OnSegmentationEndpointChanged(newEndpointIsUsable);
        }

        /// <summary>
        /// Re-segments the current view after a SAM2 request setting (mask threshold, mask_input) changes; after a threshold
        /// change alone (<paramref name="thresholdOnly"/>) proposals the server grew at or below it are retraced instead.
        /// </summary>
        public void OnSegmentationRequestSettingsChanged(bool thresholdOnly = false)
        {
            autoPolygonizeController?.OnSegmentationRequestSettingsChanged(thresholdOnly);
        }

        /// <summary>
        /// Forwards the debug mask-overlay preference so existing proposals attach or dispose GPU textures.
        /// </summary>
        public void SetAutoPolygonizeOverlayMasksEnabled(bool enabled)
        {
            autoPolygonizeController?.OnOverlayMasksChanged(enabled);
        }

        /// <summary>
        /// Forwards the debug prompt-dot preference. Points are already stored on each proposal;
        /// the next draw shows or hides them.
        /// </summary>
        public void SetAutoPolygonizeOverlayPromptsEnabled(bool enabled)
        {
            autoPolygonizeController?.OnOverlayPromptsChanged(enabled);
        }

        /// <summary>
        /// Redraws auto-polygonize proposals after a preference that only changes what is painted,
        /// such as hiding rings while the mask overlay is on.
        /// </summary>
        public void RefreshAutoPolygonizeOverlay()
        {
            autoPolygonizeController?.InvalidateOverlay();
        }

        /// <summary>
        /// Retraces auto-segment rings and mask overlays from the raw server masks
        /// after an edge-cleanup or hole-drop change. No new SegmentImage call.
        /// </summary>
        public void RefreshAutoPolygonizeFromStoredMasks()
        {
            autoPolygonizeController?.RefreshFromStoredMasks();
        }

        private void OnParentDisposed(object sender, EventArgs e)
        {
            WebAnnotationModel.ServerLoadErrors.Failed -= OnServerLoadFailed;
            Shutdown();
        }

        /// <summary>Shows why annotations did not load on the status bar. Raised from store threads; the status bar marshals.</summary>
        private void OnServerLoadFailed(string message) => _Parent?.ShowTransientStatus(message, 12000);

        /// <summary>
        /// Stops auto-polygonize timers, the section location poller, and the annotation-load worker when the viewer is disposed.
        /// Also removes this overlay's handlers from publishers that outlive the viewer (<see cref="Store.Locations"/>,
        /// <see cref="Store.LocationLinks"/>, the volume and the last section subscribed); without this, every closed viewer
        /// stays rooted and keeps processing each location add or remove.
        /// </summary>
        public void Shutdown()
        {
            if (_Parent != null)
                _Parent.Disposed -= OnParentDisposed;

            flagFeedback.Dispose();
            cellOverlap?.Dispose();
            cellOverlap = null;

            Store.Locations.OnCollectionChanged -= OnLocationCollectionChanged;
            Store.LocationLinks.OnCollectionChanged -= OnLocationLinksCollectionChanged;
            if (_subscribedVolume is not null)
            {
                _subscribedVolume.TransformChanged -= OnVolumeTransformChanged;
                _subscribedVolume = null;
            }

            lock (_transformSubscriptionLock)
            {
                _isShutdown = true;
                if (_transformSubscribedSection is not null)
                {
                    _transformSubscribedSection.TransformChanged -= OnSectionTransformChanged;
                    _transformSubscribedSection = null;
                }
            }

            StopStartupLocationRetry();
            StopSectionLocationPollTimer();
            cacheSectionAnnotations.EntryEvicted -= OnSectionAnnotationsViewEvicted;
            autoPolygonizeController?.Stop();
            _ = CellPrefetch.Shared.Cancel();
            try
            {
                _annotationLoadWorkerCts.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }
        }

        /// <summary>
        /// Starts the 30s idle poll that refreshes locations changed on the visible section(s) since the last server watermark.
        /// </summary>
        private void StartSectionLocationPollTimer()
        {
            if (_sectionLocationPollTimer != null)
                return;

            _sectionLocationPollTimer = new System.Windows.Forms.Timer
            {
                Interval = SectionLocationPollPolicy.IntervalMilliseconds
            };
            _sectionLocationPollTimer.Tick += OnSectionLocationPollTick;
            _sectionLocationPollTimer.Start();
        }

        /// <summary>
        /// Stops and disposes the visible-section location poll timer.
        /// </summary>
        private void StopSectionLocationPollTimer()
        {
            if (_sectionLocationPollTimer == null)
                return;

            _sectionLocationPollTimer.Stop();
            _sectionLocationPollTimer.Tick -= OnSectionLocationPollTick;
            _sectionLocationPollTimer.Dispose();
            _sectionLocationPollTimer = null;
        }

        /// <summary>
        /// Incremental <see cref="Store.Locations.GetObjectsForSectionAsynch"/> for the current section and loaded adjacent sections.
        /// Skips sections whose watermark is not seeded yet or that already have a query/load in flight.
        /// </summary>
        private void OnSectionLocationPollTick(object sender, EventArgs e)
        {
            if (_Parent == null || _Parent.IsDisposed || !_Parent.ShowOverlays || Parent?.Scene is null || _Parent.Section is null)
                return;

            foreach (int sectionNumber in GetVisibleSectionNumbersForLocationPoll())
                PollSectionLocations(sectionNumber);
        }

        /// <summary>
        /// Current section plus reference adjacent sections when present (same set AnnotationOverlay already loads for annotations).
        /// </summary>
        private IEnumerable<int> GetVisibleSectionNumbersForLocationPoll()
        {
            SectionViewModel section = _Parent.Section;
            yield return section.Number;
            if (section.ReferenceSectionAbove != null)
                yield return section.ReferenceSectionAbove.Number;
            if (section.ReferenceSectionBelow != null)
                yield return section.ReferenceSectionBelow.Number;
        }

        /// <summary>
        /// One incremental location change query for <paramref name="sectionNumber"/> when policy allows.
        /// </summary>
        private void PollSectionLocations(int sectionNumber)
        {
            if (sectionNumber <= 0)
                return;

            bool loadInFlight;
            lock (_sectionAnnotationLoadLock)
            {
                loadInFlight = _requestedSectionNumbers.Contains(sectionNumber)
                    || _loadingSectionNumbers.Contains(sectionNumber);
            }

            if (!SectionLocationPollPolicy.ShouldPollSection(
                    Store.Locations.GetLastQueryTimeForSection(sectionNumber),
                    Store.Locations.HasOutstandingSectionQuery(sectionNumber),
                    loadInFlight))
            {
                return;
            }

            SectionAnnotationsView view = GetOrCreateAnnotationsForSection(sectionNumber);
            if (view is null)
                return;

            Store.Locations.GetObjectsForSectionAsynch(sectionNumber, locations =>
            {
                if (locations is null || locations.Count == 0)
                    return;
                // Objects already in the store do not raise CollectionChanged; AddLocations is how they enter the canvas.
                view.AddLocations(locations);
                InvalidateParent();
                // Poll returns the whole incremental section set; only rows newer than the Review seed floor
                // (or lookback) enter the change feed so a section dump cannot bury the newest-N list.
                ReviewChangeFeedIngress.PushUpsertsFromPoll(locations);
            });
        }

        /// <summary>
        /// Records store deletes in the Review feed. Called from <see cref="OnLocationCollectionChanged"/>.
        /// </summary>
        static void PushReviewFeedDeletes(NotifyCollectionChangedEventArgs e)
        {
            if (e is null || e.Action != NotifyCollectionChangedAction.Remove || e.OldItems is null)
                return;
            if (!VolumeAccessRoles.HasReviewAccess())
                return;

            var ids = new List<long>(e.OldItems.Count);
            foreach (object item in e.OldItems)
            {
                if (item is LocationObj loc)
                    ids.Add(loc.ID);
            }

            if (ids.Count > 0)
                ReviewChangeFeed.Session.ApplyDeletes(ids, DateTime.UtcNow);
        }

        /// <summary>
        /// Local creates/updates (accept autosegment, new structures, replaces) do not go through the
        /// section poll; push NewItems into the Review feed when CollectionChanged reports them.
        /// </summary>
        static void PushReviewFeedLocalUpserts(NotifyCollectionChangedEventArgs e)
        {
            if (e is null || e.NewItems is null || e.NewItems.Count == 0)
                return;
            if (e.Action != NotifyCollectionChangedAction.Add
                && e.Action != NotifyCollectionChangedAction.Replace)
            {
                return;
            }

            var locations = new List<LocationObj>(e.NewItems.Count);
            foreach (object item in e.NewItems)
            {
                if (item is LocationObj loc)
                    locations.Add(loc);
            }

            ReviewChangeFeedIngress.PushUpserts(locations);
        }

        /// <summary>
        /// Sets the mouse cursor from the hit under the pointer via
        /// <see cref="LocationActionDispatch"/> so unimplemented action methods cannot throw on hover.
        /// </summary>
        protected void UpdateMouseCursor()
        {
            LocationAction action = LocationActionDispatch.GetActionForCursor(
                LastMouseOverObject,
                LastMouseMoveVolumeCoords,
                CurrentSectionNumber,
                Viking.UI.InputModifiers.Current,
                penContact: false);
            _Parent.Cursor = action.GetCursor();
        }

        /// <summary>
        /// Sets the pen cursor from the hit under the stylus via
        /// <see cref="LocationActionDispatch"/> so unimplemented action methods cannot throw on hover.
        /// </summary>
        protected void UpdatePenCursor()
        {
            LocationAction action = LocationActionDispatch.GetActionForCursor(
                LastMouseOverObject,
                LastMouseMoveVolumeCoords,
                CurrentSectionNumber,
                Viking.UI.InputModifiers.Current,
                penContact: true);
            _Parent.Cursor = action.GetCursor();
        }

        protected bool IsCommandDefault()
        {
            if (_Parent.CurrentCommand == null)
            {
                return true;
            }

            //Check if there is a non-default command. we don't want to mess with another active command
            return _Parent.CurrentCommand.GetType() == typeof(Viking.UI.Commands.DefaultCommand) &&
             Parent.CommandQueue.QueueDepth == 0;
        }

        /// <summary>
        /// Start the location action advertised by the cursor at <paramref name="worldPosition"/>.
        /// Hole views are not <see cref="LocationCanvasView"/>; dispatch uses the action interfaces.
        /// Called from mouse-down (including Pen Mode) and pen contact.
        /// </summary>
        /// <returns>True when a command was assigned.</returns>
        private bool TryStartLocationActionCommand(Geometry.Vector2 worldPosition, bool penContact)
        {
            object obj = ObjectAtPosition(worldPosition, out _);

            if (!LocationActionDispatch.TryGetAction(
                    obj,
                    worldPosition,
                    CurrentSectionNumber,
                    Viking.UI.InputModifiers.Current,
                    penContact,
                    out LocationAction action,
                    out long locationId))
            {
                return false;
            }

            LocationObj loc = Store.Locations.GetObjectByID(locationId, false);
            if (loc is null)
                return false;

            Viking.UI.Commands.Command command = action.CreateCommand(Parent, loc, worldPosition);
            if (command is null)
                return false;

            Viking.UI.State.SelectedObject = obj as IUIObjectBasic;
            _Parent.CurrentCommand = command;
            return true;
        }

        private bool RetraceAndReplaceDisabled = false;
        protected void OnMouseMove(object sender, MouseEventArgs e)
        {
            //Trace.WriteLine("On pen move");

            if (_Parent.CurrentCommand == null)
            {
                return;
            }

            //Check if there is a non-default command. we don't want to mess with another active command
            if (!IsCommandDefault())
            {
                return;
            }

            if (RetraceAndReplaceDisabled)
            {
                RetraceAndReplaceDisabled = e.Button.Left();
            }

            //Buttons being pushed means we are in the middle of a default command, probably scrolling, which won't affect the selection
            if (e.Button != MouseButtons.Left && e.Button != MouseButtons.None)
            {
                return;
            }

            //If locations aren't visible they can't be selected
            if (!_Parent.ShowOverlays)
            {
                _Parent.Cursor = Cursors.Default;
                return;
            }

            Geometry.Vector2 WorldPosition = _Parent.ScreenToWorld(e.X, e.Y);
            LastMouseMoveVolumeCoords = WorldPosition;
            autoPolygonizeController?.UpdateHover(WorldPosition);
            UpdateHoveredPenHideButton(e.X, e.Y);

            ICanvasView NextMouseOverObject = ObjectAtPosition(WorldPosition, out double distance) as ICanvasView;
            if (NextMouseOverObject != LastMouseOverObject)
            {
                mouseOverEffect.viewObj = NextMouseOverObject;

                InvalidateParent();
            }

            LastMouseOverObject = NextMouseOverObject;

            UpdateMouseCursor();
        }

        protected void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (_Parent.CurrentCommand == null)
            {
                return;
            }

            //Check if there is a non-default command. we don't want to mess with another active command
            if (!IsCommandDefault())
            {
                return;
            }

            //If locations aren't visible they can't be selected
            if (!_Parent.ShowOverlays)
            {
                return;
            }

            StopPenPath(); //If we are tracking the pen we should stop

            Geometry.Vector2 WorldPosition = _Parent.ScreenToWorld(e.X, e.Y);
            LastMouseDownCoords = WorldPosition;

            //Left mouse button selects objects. In Pen Mode the mouse still emulates a pen
            //after location actions (fill-bucket, etc.) have had a chance to start.
            // Proposal rings do not swallow this path; ObjectAtPosition prefers annotations
            // so translate/scale still start under a ring. Double-click accept/dismiss is separate.
            // Auto-segmentation buttons are pressed through the viewer's button layer (ButtonAt), so a click that gets
            // here missed them and cancels a button waiting for its second click.
            autoPolygonizeController?.CancelButtons();

            if (e.Button == MouseButtons.Left)
            {
                if (TryStartLocationActionCommand(WorldPosition, penContact: false))
                    return;

                // A type chosen in the Structure Types list is an explicit place command.
                // Pen Mode must not turn that click into a one-point stroke that is discarded.
                if (Viking.UI.State.SelectedObject is StructureType st)
                {
                    OnCreateStructure(st.ID, Array.Empty<string>(), LocationType.OPENCURVE, startedByHotkey: true);
                    return;
                }

                if (Global.PenMode)
                {
                    // Starting a stroke here would make the free-draw command current for the second click,
                    // so the ring's double-click accept would go to it instead of DefaultCommand.
                    if (autoPolygonizeController?.TryHit(WorldPosition, out _, out _) == true)
                        return;

                    StartPenPath(WorldPosition);
                    return;
                }

                // ContinueTraceClickHelp
                if (CanContinueLastTrace)
                {
                    OnContinueLastTrace(LastMouseDownCoords);
                }
            }
        }

        /// <summary>Help for the left click above that continues the trace, as Enter and F3 do (Docs RC, 2026-12-08).</summary>
        internal static readonly HelpEntry ContinueTraceClickHelp =
            HelpEntry.For(HelpInput.LeftClick, "Place a location here linked to the last placed one (when that one is on another section)", where: "on empty tissue");

        protected void OnPenEnterRange(object sender, Viking.UI.PenEventArgs e)
        {
        }

        /// <summary>
        /// The pen lifted out of range: nothing is under it any more, so hover effects end as they do when the mouse moves
        /// off (the eye plays its opening backwards, the highlighted annotation is released).
        /// </summary>
        protected void OnPenLeaveRange(object sender, Viking.UI.PenEventArgs e) => ClearPointerHover();

        /// <summary>The mouse left the viewer: end hover effects, as for a pen leaving range.</summary>
        protected void OnMouseLeaveViewer(object? sender, EventArgs e) => ClearPointerHover();

        /// <summary>Ends every hover effect: the eye buttons close and the hovered annotation's highlight goes.</summary>
        private void ClearPointerHover()
        {
            autoPolygonizeController?.ClearHover();
            // A point no button can be at.
            UpdateHoveredPenHideButton(int.MinValue / 2, int.MinValue / 2);
            if (LastMouseOverObject is not null || mouseOverEffect.viewObj is not null)
            {
                mouseOverEffect.viewObj = null;
                LastMouseOverObject = null;
                InvalidateParent();
            }
        }

        protected void OnPenContact(object sender, Viking.UI.PenEventArgs e)
        {
            if (_Parent.CurrentCommand == null)
            {
                return;
            }

            //Check if there is a non-default command. we don't want to mess with another active command
            if (!IsCommandDefault())
            {
                return;
            }

            //If locations aren't visible they can't be selected
            if (!_Parent.ShowOverlays)
            {
                return;
            }

            if (e.Erase)
            {
                return;
            }

            Geometry.Vector2 WorldPosition = _Parent.ScreenToWorld(e.X, e.Y);

            // Auto-segmentation buttons take their taps through the viewer's button layer (ButtonAt); a tap that gets here
            // missed them and cancels a button waiting for its second tap.
            if (PenPath == null)
                autoPolygonizeController?.CancelButtons();

            if (PenPath == null)
            {
                if (TryStartLocationActionCommand(WorldPosition, penContact: true))
                    return;
            }

            /*
                if (command != null)
                {
                    _Parent.CurrentCommand = command;
                }
            */
            /*else if (Global.PenMode)
            {
                //Id we don't have a command to start, begin creating a path
                StartPenPath(WorldPosition);
            }*/
            /*}
            else
            {*/
            StartPenPath(WorldPosition);
            /*
                }
            }
            */
        }

        /// <summary>Lifting the pen after tapping an auto-segmentation button starts its confirm delay.</summary>
        protected void OnPenLeaveContact(object sender, Viking.UI.PenEventArgs e)
        {
            autoPolygonizeController?.ReleaseButton();
        }

        protected void OnPenMove(object sender, Viking.UI.PenEventArgs e)
        {
            //Trace.WriteLine("On pen move");

            if (_Parent.CurrentCommand == null)
            {
                return;
            }

            //Check if there is a non-default command. we don't want to mess with another active command
            if (!IsCommandDefault())
            {
                return;
            }

            Geometry.Vector2 WorldPosition = _Parent.ScreenToWorld(e.X, e.Y);
            LastMouseMoveVolumeCoords = WorldPosition;

            if (e.Erase || e.Inverted)
            {
                mouseOverEffect.viewObj = null;
                LastMouseOverObject = null;

                System.Windows.Forms.Cursor.Current = Cursors.Hand;
                _Parent.Cursor = Cursors.Hand;
            }
            else
            {
                // A hovering pen gets every hover effect the mouse does: the proposal and its buttons highlight too.
                autoPolygonizeController?.UpdateHover(WorldPosition);
                UpdateHoveredPenHideButton(e.X, e.Y);
                ICanvasView NextMouseOverObject = ObjectAtPosition(WorldPosition, out double distance) as ICanvasView;
                if (NextMouseOverObject != LastMouseOverObject)
                {
                    mouseOverEffect.viewObj = NextMouseOverObject;

                    InvalidateParent();
                }

                LastMouseOverObject = NextMouseOverObject;

                UpdatePenCursor();
            }
        }

        /// <summary>
        /// Begin recording the path of the cursor
        /// </summary>
        protected void StartPenPath(Geometry.Vector2 origin)
        {
            AnnotationOverlayPenFreeDrawCommandV2 cmd = new(Parent,
                Color.Yellow,
                Global.DefaultClosedLineWidth,
                (object sender, Geometry.Vector2[] points) =>
                {
                    AnnotationOverlayPenFreeDrawCommandV2 sender_cmd = (AnnotationOverlayPenFreeDrawCommandV2)sender;

                    OnPenPathCompleted(sender_cmd, points);
                });
            _Parent.CurrentCommand = cmd;
            /*
            System.Diagnostics.Debug.Assert(this.PenPath == null);
            this.PenPath = new Viking.UI.PenInputHelper(this.Parent);
            this.PenPath.Push(origin);
            this.PenPath.OnPathChanged += this.OnPenPathChanged;
            this.PenPath.OnPathCompleted += this.OnPenPathCompleted;*/
        }

        /// <summary>Record mode: starts the pen stroke command a pen touch in empty space starts, and returns it.</summary>
        internal AnnotationOverlayPenFreeDrawCommandV2 StartPenPathForDemo(Geometry.Vector2 origin)
        {
            StartPenPath(origin);
            return (AnnotationOverlayPenFreeDrawCommandV2)_Parent.CurrentCommand;
        }

        /// <summary>
        /// Stop recording the path of the cursor
        /// </summary>
        protected void StopPenPath()
        {
            if (PenPath != null)
            {
                PenPath.UnsubscribeEvents();
                PenPath.OnPathChanged -= OnPenPathChanged;
                PenPath.OnPathCompleted -= OnPenPathCompleted;
                PenPath = null;
            }
        }

        /// <summary>
        /// This is called when a AnnotationOverlayPenFreeDrawCommandV2 is completed.  The overlay checks all of the shapes 
        /// intersected to determine the possible interactions.  We then present the options to the user to confirm.
        /// </summary>
        /// <param name="path"></param>
        protected void OnPenPathCompleted(AnnotationOverlayPenFreeDrawCommandV2 sender_cmd, Geometry.Vector2[] path)
        {
            List<IAction> actions = sender_cmd.PossibleActions == null ? new List<IAction>() : [.. sender_cmd.PossibleActions];
            if (path.Length < 2)
            {
                //If we have a point and not a line just return
                return;
            }

            AddConvertCircleActions(sender_cmd, actions);
            AddCutHoleActions(sender_cmd, actions);

            //Check if we should add actions to create new structures
            foreach (ulong favoriteStructureID in Global.UserFavoriteStructureTypes)
            {
                IAction new_action = null;
                if (sender_cmd.Path.HasSelfIntersection)
                {
                    new_action = new WebAnnotation.UI.Actions.Create2DStructureAction(System.Convert.ToInt64(favoriteStructureID), new Polygon(sender_cmd.Path.SimplifiedFirstLoop.EnsureClosedRing()), CurrentSectionNumber);
                }
                else
                {
                    new_action = new WebAnnotation.UI.Actions.Create1DStructureAction(System.Convert.ToInt64(favoriteStructureID), sender_cmd.Path.SimplifiedPath.ToPolyline(), CurrentSectionNumber);
                }

                actions.Add(new_action);
            }

            //ActionConfirmationCommand confirm_command = new ActionConfirmationCommand(this.Parent, actions, path.BoundingBox(), () => { return; });
            ActionSelectionCanvasControl confirm_command = ActionSelectionCanvasControl.CreateViews(Parent, [.. actions]);
            _Parent.CurrentCommand = confirm_command;



            /*
            Geometry.Rectangle bounding_rect = path.BoundingBox();

            IShape2D shape = null;
            if(path.IsValidClosedRing())
            {
                shape = new Polygon(path);
            }
            else
            {
                shape = new Polyline(path, AllowSelfIntersection: true); 
            }

            var intersected = this.ObjectsAtPosition(bounding_rect).Where(i => (i as IPenActionSupport) != null).Select(i => (IPenActionSupport)i).ToArray();

            var intersected_locations = intersected.Select(i => i as IViewLocation).Where(i => i != null).ToArray();

            List<IAction> listActions = new List<IAction>();
            foreach(IPenActionSupport penInteractive in intersected)
            {
                var annotation_actions = penInteractive.GetPenActionsForShapeAnnotation(shape, intersected_locations, this.CurrentSectionNumber);
                if(annotation_actions != null)
                {
                    listActions.AddRange(annotation_actions);
                }
            }

            if (listActions.Count > 0)
            {
                //TODO: Call a command to display all of the actions with buttons and views
                ActionConfirmationCommand confirm_command = new ActionConfirmationCommand(Parent, listActions.ToArray(), null);
                _Parent.CurrentCommand = confirm_command;
            }*/

        }

        /// <summary>
        /// Adds a convert-to-polygon choice for each circle on this section that the closed
        /// pen loop overlaps. The stroke log only includes circles the path entered, so a
        /// loop drawn around a circle would otherwise have no convert button.
        /// Called from <see cref="OnPenPathCompleted"/> before the choice buttons are shown.
        /// Skips a circle that already has a <see cref="WebAnnotation.UI.Actions.ChangeToPolygonAction"/>.
        /// </summary>
        private void AddConvertCircleActions(AnnotationOverlayPenFreeDrawCommandV2 sender, List<IAction> actions)
        {
            if (!sender.Path.HasSelfIntersection)
                return;

            Polygon loop = new(sender.Path.SimplifiedFirstLoop);
            List<LocationCircleView> circles = IntersectedCirclesOnSection(CurrentSectionNumber, loop);
            if (circles is null)
                return;

            foreach (LocationCircleView circle in circles)
            {
                if (actions.OfType<WebAnnotation.UI.Actions.ChangeToPolygonAction>().Any(existing => existing.Location.ID == circle.ID))
                    continue;

                LocationObj location = Store.Locations.GetObjectByID(circle.ID, false);
                if (location is null || location.TypeCode != LocationType.CIRCLE)
                    continue;

                actions.Add(new WebAnnotation.UI.Actions.ChangeToPolygonAction(location, loop));
            }
        }

        /// <summary>
        /// Adds a cut-hole (scissors) choice for each polygon on this section that wholly contains the closed pen loop
        /// without touching one of its interior holes. The stroke log only includes annotations the path crossed,
        /// so a loop drawn entirely inside a polygon would otherwise offer no cut-hole button.
        /// Called from <see cref="OnPenPathCompleted"/> before the choice buttons are shown.
        /// Skips a hole already offered from the stroke log.
        /// </summary>
        private void AddCutHoleActions(AnnotationOverlayPenFreeDrawCommandV2 sender, List<IAction> actions)
        {
            if (!sender.Path.HasSelfIntersection)
                return;

            Polygon loop = new(sender.Path.SimplifiedFirstLoop);
            List<LocationPolygonView> polygons = IntersectedPolygonsOnSection(CurrentSectionNumber, loop);
            if (polygons is null)
                return;

            foreach (LocationPolygonView polygon in polygons)
            {
                foreach (WebAnnotation.UI.Actions.CutHoleAction cutHole in polygon.GetCutHoleActionsForLoop(sender.Path))
                {
                    if (actions.OfType<WebAnnotation.UI.Actions.CutHoleAction>().Any(existing => existing.Equals(cutHole)))
                        continue;

                    actions.Add(cutHole);
                }
            }
        }

        /// <summary>Lifting the button after pressing an auto-segmentation button starts its confirm delay.</summary>
        protected void OnMouseUp(object sender, MouseEventArgs e)
        {
            autoPolygonizeController?.ReleaseButton();
        }

        protected void OnPenPathChanged(object sender, NotifyCollectionChangedEventArgs e)
        {

        }

        protected void OnPenPathCompleted(object sender, Geometry.Vector2[] Path) =>
            /*
* TODO: If the path is a valid shape for the last editted annotation we should continue the last trace. 
if(CanContinueLastTrace)
{
LocationObj lastLoc = Store.Locations.GetObjectByID(Global.LastEditedAnnotationID.Value, false);
switch(lastLoc.TypeCode)
{
case LocationType.CURVEPOLYGON:
case LocationType.POLYGON:
case LocationType.CLOSEDCURVE:
//If we have a closed path type and the user drew a loop then create a new annotation linked to our last editted location.
if(PenPath.HasSelfIntersection)
{
OnContinueLastTrace
}
break;

}
}
*/

            StopPenPath();

        private KeyBinding[]? _keyTable;

        /// <summary>
        /// The keys the overlay handles itself, whatever command is active (<see cref="OverlayKeyTable"/>). A chord in this table
        /// never reaches the user settings hotkeys (<see cref="OverlayHotkeys.IsReserved"/>).
        /// </summary>
        internal IReadOnlyList<KeyBinding> KeyTable => _keyTable ??= OverlayKeyTable.Create(this);

        /// <summary>The settings <see cref="_userHotkeyHelp"/> was built for; a reload of the settings rebuilds it.</summary>
        private UserSettings? _userHotkeyHelpSettings;
        private HelpEntry[] _userHotkeyHelp = [];

        /// <summary>
        /// Help for the user settings hotkeys, built from the loaded <see cref="Hotkey"/> objects that <see cref="OnKeyDown"/>
        /// dispatches. Built, and its unusable hotkeys traced, once per loaded settings.
        /// </summary>
        private HelpEntry[] UserHotkeyHelp()
        {
            UserSettings? settings = Global.UserSettings;
            if (settings is null)
                return [];

            if (!ReferenceEquals(settings, _userHotkeyHelpSettings))
            {
                _userHotkeyHelp = BuildUserHotkeyHelp(settings.Shortcuts.Hotkey, _Parent?.KeyTable,
                    message => Trace.WriteLine(message, "Hotkeys"), HotkeyActionKinds(settings), HotkeyCycleValues(settings));
                _userHotkeyHelpSettings = settings;
            }

            return _userHotkeyHelp;
        }

        /// <summary>The chord a hotkey fires on: its key code plus its modifier flags, as in <see cref="KeyEventArgs.KeyData"/>.</summary>
        internal static Keys ChordOf(Hotkey hotkey) =>
            hotkey.KeyCode | (hotkey.Shift ? Keys.Shift : Keys.None) | (hotkey.Ctrl ? Keys.Control : Keys.None) | (hotkey.Alt ? Keys.Alt : Keys.None);

        /// <summary>
        /// One help entry per hotkey, in the given order: its modifiers, its key (<see cref="HelpInput.Other"/> with the key
        /// name when there is no member for it) and its action. A hotkey that can never fire, because the overlay
        /// (<see cref="OverlayHotkeys"/>) or the viewer (<paramref name="viewerTable"/>) owns its chord or an earlier hotkey
        /// has it, is still listed, with why appended, and reported once to <paramref name="report"/>.
        /// </summary>
        /// <param name="viewerTable">The viewer's keys; null when there is no viewer (tests).</param>
        /// <param name="actionKinds">What kind of action each action name is (<see cref="HotkeyActionKinds"/>). A hotkey for a
        /// known kind is listed under that kind's heading (<see cref="GroupOf"/>), without the words the heading or its marks
        /// say (<see cref="PhraseFor"/>): "Toggle Soma Tag" is "⇌ Soma" under "Structure tags".</param>
        /// <param name="cycleValues">The values each cycling tag action steps through (<see cref="HotkeyCycleValues"/>); its
        /// help says them in order and that the next press removes the tag: "Questionable: Link → Outline → off".</param>
        internal static HelpEntry[] BuildUserHotkeyHelp(IEnumerable<Hotkey> hotkeys, IReadOnlyList<KeyBinding>? viewerTable, System.Action<string>? report,
            IReadOnlyDictionary<string, HotkeyActionKind>? actionKinds = null, IReadOnlyDictionary<string, string[]>? cycleValues = null)
        {
            List<HelpEntry> help = [];
            Dictionary<Keys, Hotkey> firstByChord = [];
            foreach (Hotkey hotkey in hotkeys)
            {
                Keys chord = ChordOf(hotkey);
                string? usedBy = UnavailableBecause(chord, viewerTable)
                    ?? (firstByChord.TryGetValue(chord, out Hotkey? earlier) ? $"the hotkey for {earlier.Action}" : null);
                if (!firstByChord.ContainsKey(chord))
                    firstByChord.Add(chord, hotkey);

                HotkeyActionKind kind = actionKinds is not null && actionKinds.TryGetValue(hotkey.Action, out HotkeyActionKind k) ? k : HotkeyActionKind.Other;
                string description = PhraseFor(kind, hotkey.Action);
                if (cycleValues is not null && cycleValues.TryGetValue(hotkey.Action, out string[]? values) && values.Length > 0)
                    description += ": " + string.Join(" → ", values) + " → off";
                if (usedBy is not null)
                {
                    description += $" (not available: used by {usedBy})";
                    report?.Invoke($"Hotkey {chord} ({hotkey.Action}) never fires: it is used by {usedBy}");
                }

                (HelpInput input, string? label) = Viking.UI.HelpInputKeys.FromKey(hotkey.KeyCode);
                if (input == HelpInput.Other)
                    label = string.IsNullOrWhiteSpace(hotkey.KeyName) ? label : hotkey.KeyName;

                HelpModifiers modifiers = (hotkey.Shift ? HelpModifiers.Shift : HelpModifiers.None) |
                                          (hotkey.Ctrl ? HelpModifiers.Ctrl : HelpModifiers.None) |
                                          (hotkey.Alt ? HelpModifiers.Alt : HelpModifiers.None);
                HelpEntry entry = new HelpEntry(description, modifiers, [input], Label: label).In(HelpSection.AnnotationShortcuts);
                if (kind is HotkeyActionKind.StructureTag or HotkeyActionKind.LocationTag)
                    entry = entry.AsToggle();
                if (GroupOf(kind) is { } group)
                    entry = entry.InGroup(group);

                help.Add(entry);
            }

            return [.. help];
        }

        /// <summary>The kinds of action a user settings hotkey can run, each listed under its own heading in the help.</summary>
        internal enum HotkeyActionKind
        {
            /// <summary>Not one of the kinds below (an action the settings do not define); listed above the groups as named.</summary>
            Other,

            /// <summary><c>CreateStructureCommandAction</c>: starts a new structure of a type.</summary>
            Annotate,

            /// <summary><c>ToggleStructureTagCommandAction</c>: sets or clears a tag on the structure.</summary>
            StructureTag,

            /// <summary><c>ToggleLocationTagCommandAction</c> or <c>ToggleLocationTerminalCommandAction</c>: sets or clears a
            /// tag on the location.</summary>
            LocationTag,

            /// <summary><c>ChangeLocationAnnotationTypeAction</c>: changes the shape type of the location.</summary>
            ConvertAnnotation,
        }

        /// <summary>The help window heading of a kind of hotkey action; null for <see cref="HotkeyActionKind.Other"/>.</summary>
        internal static string? GroupOf(HotkeyActionKind kind) => kind switch
        {
            HotkeyActionKind.Annotate => "Annotate",
            HotkeyActionKind.StructureTag => "Structure tags",
            HotkeyActionKind.LocationTag => "Location tags",
            HotkeyActionKind.ConvertAnnotation => "Convert annotation",
            _ => null,
        };

        /// <summary>
        /// An action's name without the words its heading or ⇌ already say: "Annotate Gap Junction" is "Gap Junction",
        /// "Toggle Soma Tag" is "Soma", "Convert Annotation To Circle" is "To Circle". A name without those words is kept.
        /// </summary>
        internal static string PhraseFor(HotkeyActionKind kind, string action)
        {
            string name = action;
            switch (kind)
            {
                case HotkeyActionKind.Annotate:
                    name = WithoutPrefix(name, "Annotate ");
                    break;
                case HotkeyActionKind.StructureTag or HotkeyActionKind.LocationTag:
                    name = WithoutPrefix(name, "Toggle ");
                    if (name.EndsWith(" Tag", StringComparison.OrdinalIgnoreCase) && name.Length > " Tag".Length)
                        name = name.Substring(0, name.Length - " Tag".Length);
                    break;
                case HotkeyActionKind.ConvertAnnotation:
                    name = WithoutPrefix(name, "Convert Annotation ");
                    break;
            }

            return name;

            static string WithoutPrefix(string text, string prefix) =>
                text.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) && text.Length > prefix.Length ? text.Substring(prefix.Length) : text;
        }

        /// <summary>The kind of each action the settings define, by action name.</summary>
        internal static Dictionary<string, HotkeyActionKind> HotkeyActionKinds(UserSettings settings)
        {
            Dictionary<string, HotkeyActionKind> kinds = new(StringComparer.Ordinal);
            UserSettings.ActionsLocalType? actions = settings.Actions;
            if (actions is null)
                return kinds;

            Add(actions.CreateStructureCommandAction.Select(a => a.Name), HotkeyActionKind.Annotate);
            Add(actions.ToggleStructureTagCommandAction.Select(a => a.Name), HotkeyActionKind.StructureTag);
            Add(actions.ToggleLocationTagCommandAction.Select(a => a.Name), HotkeyActionKind.LocationTag);
            Add(actions.ToggleLocationTerminalCommandAction.Select(a => a.Name), HotkeyActionKind.LocationTag);
            Add(actions.ChangeLocationAnnotationTypeAction.Select(a => a.Name), HotkeyActionKind.ConvertAnnotation);
            return kinds;

            void Add(IEnumerable<string> names, HotkeyActionKind kind)
            {
                foreach (string name in names.Where(n => !string.IsNullOrEmpty(n)))
                {
                    if (!kinds.ContainsKey(name))
                        kinds.Add(name, kind);
                }
            }
        }

        /// <summary>The values of each tag action that cycles (has <c>Values</c>), by action name.</summary>
        internal static Dictionary<string, string[]> HotkeyCycleValues(UserSettings settings)
        {
            Dictionary<string, string[]> cycles = new(StringComparer.Ordinal);
            UserSettings.ActionsLocalType? actions = settings.Actions;
            if (actions is null)
                return cycles;

            foreach ((string name, string values) in actions.ToggleStructureTagCommandAction.Select(a => (a.Name, a.Values))
                         .Concat(actions.ToggleLocationTagCommandAction.Select(a => (a.Name, a.Values))))
            {
                string[] list = AttributeExtensions.ParseValueList(values);
                if (!string.IsNullOrEmpty(name) && list.Length > 0 && !cycles.ContainsKey(name))
                    cycles.Add(name, list);
            }

            return cycles;
        }

        /// <summary>What owns <paramref name="chord"/> before the hotkeys see it: the overlay's or the viewer's binding, else null.</summary>
        internal static string? UnavailableBecause(Keys chord, IReadOnlyList<KeyBinding>? viewerTable)
        {
            if (OverlayHotkeys.ClaimedBy(OverlayHotkeys.Table, chord) is { } overlayKey)
                return $"the annotation overlay ({overlayKey.Help.Description})";

            if (viewerTable is not null && OverlayHotkeys.ClaimedBy(viewerTable, chord) is { } viewerKey)
                return $"the viewer ({viewerKey.Help.Description})";

            return null;
        }


        private void SetFormOwner(System.Windows.Window wpfWindow)
        {
            var form = _Parent.FindForm();
            if (form != null)
            {
                var helper = new WindowInteropHelper(wpfWindow);
                helper.Owner = form.Handle;
            }
        }

        /// <summary>
        /// Places a modeless WPF dialog on the viewer: owned by the viewer form (above Viking, not Topmost)
        /// so other applications can cover it. topRight aligns the dialog's top-right to the viewer's
        /// top-right; otherwise the bottom-right corners match.
        /// </summary>
        private void ShowAnchoredToViewer(System.Windows.Window window, bool topRight)
        {
            window.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
            window.Topmost = false;
            SetFormOwner(window);

            void PositionOnce(object sender, EventArgs e)
            {
                window.ContentRendered -= PositionOnce;
                PositionWindowOnViewer(window, topRight);
            }

            if (window.IsLoaded)
                PositionWindowOnViewer(window, topRight);
            else
                window.ContentRendered += PositionOnce;
        }

        private void PositionWindowOnViewer(System.Windows.Window window, bool topRight)
        {
            if (_Parent is null || !_Parent.IsHandleCreated)
                return;

            System.Drawing.Rectangle viewerScreen = _Parent.RectangleToScreen(_Parent.ClientRectangle);
            double dpiX = 1.0;
            double dpiY = 1.0;
            var source = System.Windows.PresentationSource.FromVisual(window);
            if (source?.CompositionTarget is not null)
            {
                dpiX = source.CompositionTarget.TransformToDevice.M11;
                dpiY = source.CompositionTarget.TransformToDevice.M22;
            }

            double width = window.ActualWidth;
            double height = window.ActualHeight;
            if (width <= 0)
                width = double.IsNaN(window.Width) ? window.MinWidth : window.Width;
            if (height <= 0)
                height = double.IsNaN(window.Height) ? window.MinHeight : window.Height;

            window.Left = (viewerScreen.Right / dpiX) - width;
            window.Top = topRight
                ? viewerScreen.Top / dpiY
                : (viewerScreen.Bottom / dpiY) - height;
        }

        public void OpenGotoStructureForm()
        {
            if (GoToStructureForm == null)
            {
                GoToStructureForm = new UI.Forms.GoToActionForm
                {
                    Title = "Enter Structure ID",
                    Hint = "Goes to the structure's location nearest the point you last clicked on this section.",
                    IsValidInput = (ID) => Store.Structures.GetObjectByID(ID, true) != null,
                    OnGo = GoToStructure
                };
                GoToStructureForm.Closed += GoToStructureForm_Closed;
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(GoToStructureForm);
                ShowAnchoredToViewer(GoToStructureForm, topRight: true);
                GoToStructureForm.Show();
            }
            else
            {
                PositionWindowOnViewer(GoToStructureForm, topRight: true);
                GoToStructureForm.ActivateForNewID();
            }
        }

        public void OpenFindStructureForm()
        {
            if (FindStructureNumberForm == null)
            {
                FindStructureNumberForm = new UI.Forms.FindStructureNumberForm
                {
                    OnFindStructure = (structureId) =>
                    {
                        var structure = Store.Structures.GetObjectByID(structureId);
                        if (structure is null)
                        {
                            System.Windows.MessageBox.Show(
                                $"There is no structure #{structureId} in this volume. Each volume numbers its structures separately, so an ID from another volume points to a different structure or to none. Check that the right volume is open.",
                                "Structure not found", System.Windows.MessageBoxButton.OK);
                            return false;
                        }
                        var structView = new WebAnnotation.ViewModel.Structure(structure);
                        structView.ShowProperties();
                        return true;
                    }
                };
                FindStructureNumberForm.Closed += FindStructureNumberForm_Closed;
                SetFormOwner(FindStructureNumberForm);
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(FindStructureNumberForm);
                FindStructureNumberForm.Show();
            }
            else
            {
                FindStructureNumberForm.Activate();
            }
        }

        private void FindStructureNumberForm_Closed(object sender, EventArgs e) => FindStructureNumberForm = null;

        public void OpenGotoLocationForm()
        {
            if (GoToLocationForm == null)
            {
                GoToLocationForm = new UI.Forms.GoToActionForm
                {
                    Title = "Enter Location ID",
                    IsValidInput = (ID) => Store.Locations.GetObjectByID(ID, true) != null,
                    OnGo = GoToLocation
                };
                GoToLocationForm.Closed += GoToLocationForm_Closed;
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(GoToLocationForm);
                ShowAnchoredToViewer(GoToLocationForm, topRight: false);
                GoToLocationForm.Show();
            }
            else
            {
                PositionWindowOnViewer(GoToLocationForm, topRight: false);
                GoToLocationForm.ActivateForNewID();
            }
        }

        /// <summary>
        /// Builds the overlay's key table. Nested so its handlers reach the overlay's private members without running
        /// <see cref="AnnotationOverlay"/>'s static constructor, which <see cref="OverlayHotkeys"/> (and its tests) must not do.
        /// </summary>
        internal static class OverlayKeyTable
        {
            /// <summary>
            /// The overlay's keys. With a null <paramref name="overlay"/> the handlers do nothing; <see cref="OverlayHotkeys"/>
            /// uses that copy to know which chords are reserved. Rows that return false leave the key unhandled, as the overlay
            /// always did for them, so a command that also binds the key (F5 and Enter in the paint command) still gets it.
            /// </summary>
            internal static KeyBinding[] Create(AnnotationOverlay? overlay) => Viking.UI.KeyBindings.InSection(new KeyBinding[]
            {
                KeyBinding.Do(HelpEntry.For(HelpInput.Tab, "Place a new structure with segmentation"),
                    _ => overlay?.StartNewStructureSegmentation(), anyModifiers: true),
                Unhandled(new HelpEntry("Place a location on this section linked to the last placed one (when that one is on another section)", HelpModifiers.None, [HelpInput.F3, HelpInput.Enter]),
                    () => overlay?.OnContinueLastTrace()),
                Unhandled(HelpEntry.For(HelpInput.F5, "Reload section annotations"), () => overlay?.ResetAnnotations()),
                Unhandled(HelpEntry.For(HelpInput.F6, "Open favorite structure types"), () => overlay?.OpenFavoriteStructureTypes()),
                Unhandled(HelpEntry.For(HelpInput.F7, "Open structure type management"), () => overlay?.OpenStructureTypeManagement()),
                // Plain F8 is the Done tag hotkey in the shipped settings, so only Shift+F8 is the overlay's.
                Unhandled(HelpEntry.For(HelpInput.F8, "Send the circles in view to auto-polygonize again", HelpModifiers.Shift),
                    () => overlay?.autoPolygonizeController?.ResubmitVisible(), anyModifiers: false),
                Unhandled(HelpEntry.For(HelpInput.F11, "Open Go to Structure ID"), () => overlay?.OpenGotoStructureForm()),
                Unhandled(HelpEntry.For(HelpInput.F12, "Open Go to Location ID"), () => overlay?.OpenGotoLocationForm()),
                Unhandled(HelpEntry.For(HelpInput.Backspace, "Return to the last placed location"), () => overlay?.ReturnToLastEditedLocation()),
                KeyBinding.Do(HelpEntry.For(HelpInput.Delete,
                        "Hide the auto-segmentation ring, annotation or link under the mouse for a while (time is in Annotation Preferences) to reach one beneath it; it fades back in"),
                    _ => overlay?.HideAnnotationUnderMouse()),
                KeyBinding.Do(HelpEntry.For(HelpInput.Insert, "Bring back the hidden ring, annotation or link under the mouse now"),
                    _ => overlay?.RestoreAnnotationUnderMouse()),
                // Only while an auto-segmentation button waits for its second click, so Esc otherwise goes on to the command.
                new KeyBinding(HelpEntry.For(HelpInput.Escape, "Cancel the auto-segmentation button waiting for its second click"),
                    _ => overlay?.autoPolygonizeController?.CancelButtons() == true,
                    When: () => overlay?.autoPolygonizeController?.HasWaitingButton == true),
                // Another command (a drag, a pen stroke, the paint command's own Ctrl+Z) keeps Ctrl+Z while it runs.
                new KeyBinding(HelpEntry.For(HelpInput.Z, "Undo the last annotation edit", HelpModifiers.Ctrl),
                    _ => overlay is not null && overlay.UndoLastEditIfIdle()),
                KeyBinding.Do(HelpEntry.For(HelpInput.NumStar, "Pen Mode").AsToggle(), _ => { if (overlay is not null) AnnotationMenu.OnPenMode(overlay, EventArgs.Empty); }, anyModifiers: true),
                KeyBinding.Do(HelpEntry.For(HelpInput.D8, "Pen Mode", HelpModifiers.Shift).AsToggle(), _ => { if (overlay is not null) AnnotationMenu.OnPenMode(overlay, EventArgs.Empty); }),
            }, HelpSection.AlwaysActive);

            /// <summary>A row that runs <paramref name="run"/> and leaves the key unhandled.</summary>
            private static KeyBinding Unhandled(HelpEntry help, System.Action run, bool anyModifiers = true) =>
                new(help, _ => { run(); return false; }, AnyModifiers: anyModifiers);
        }

        /// <summary>F6: the favorite structure types window.</summary>
        private void OpenFavoriteStructureTypes()
        {
            UI.Forms.SelectStructureTypeForm StructureIDChoiceForm = new();
            Annotation.ViewModels.FavoriteStructureIDsViewModel favorite_view_model = new(Global.UserFavoriteStructureTypes);
            StructureIDChoiceForm.DataContext = favorite_view_model;
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(StructureIDChoiceForm);
            StructureIDChoiceForm.Show();
        }

        /// <summary>F7: the structure type management window.</summary>
        private void OpenStructureTypeManagement()
        {
            // The rights the server checks: structure types need write (annotate), link rules need review (q001272).
            WPF.Forms.StructureTypeManagementForm StructureTypeManagementForm = new(() => ViewModel.StructureType.CreateWithPropertiesDialog(null, null),
                canEditTypes: VolumeAccessRoles.MayWriteAnnotations(),
                canEditLinkRules: VolumeAccessRoles.HasReviewAccess(),
                volumeName: Viking.UI.State.volume?.Name,
                // Reviewers and a type's creator may change it (review q001984), the rule a structure delete uses; a type
                // without a creator (a new one, or a server that does not send it) is left to the server.
                mayEditType: type => string.IsNullOrWhiteSpace(type.Username) ||
                                     StructureDeletePrompt.MayDelete(type.Username, Viking.UI.State.UserCredentials?.UserName, VolumeAccessRoles.HasReviewAccess()))
            {
                DataContext = Store.StructureTypes
            };
            System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(StructureTypeManagementForm);
            StructureTypeManagementForm.Show();
        }

        /// <summary>Backspace: the last location edited in this session, else the last one modified on the server.</summary>
        private void ReturnToLastEditedLocation()
        {
            if (Global.LastEditedAnnotationID.HasValue)
                GoToLocation(Global.LastEditedAnnotationID.Value, keepLastEdited: true);
            else
                GotoLastModifiedLocation();
        }

        /// <summary>Ctrl+Z: undoes the last recorded annotation edit; false (key left to the command) while another command runs.</summary>
        private bool UndoLastEditIfIdle()
        {
            if (!IsCommandDefault())
                return false;

            UndoManager.UndoLast();
            return true;
        }

        /// <summary>
        /// Del: hides what a click under the mouse would pick for <see cref="Global.AnnotationSettings.HideAnnotationSeconds"/>,
        /// so an annotation beneath it (for example one from an adjacent section) can be picked and dragged: an
        /// auto-segmentation ring, a location on this or an adjacent section, a location link (a line, or an arrow marker
        /// inside a location) or a structure link. See <see cref="TemporarilyHiddenAnnotations"/>.
        /// </summary>
        private void HideAnnotationUnderMouse()
        {
            if (!IsCommandDefault())
                return;

            // The canvas button under the mouse is on top: Del over a closed-eye button hides its annotation, as the click
            // would. Del over a proposal's accept or hide button falls through to TryHideProposalAt, which hides that proposal.
            System.Drawing.Point client = _Parent.PointToClient(System.Windows.Forms.Control.MousePosition);
            if (_Parent.ButtonLayer.ButtonAt(client.X, client.Y)?.Owner is LocationCanvasView eyeLocation)
            {
                HideLocation(eyeLocation);
                return;
            }

            // An auto-segmentation ring is drawn over the annotations, so a ring under the mouse goes first.
            TimeSpan hideFor = TimeSpan.FromSeconds(Global.AnnotationSettings.HideAnnotationSeconds);
            if (autoPolygonizeController?.TryHideProposalAt(GetMouseWorldPosition(), hideFor,
                    TimeSpan.FromMilliseconds(Global.AnnotationSettings.HideFadeOutMs)) == true)
            {
                ScheduleHiddenAnnotationRedraw();
                return;
            }

            if (!TryGetAnnotationsUnderMouse(out SectionAnnotationsView _, out List<HitTestResult> hits, out Geometry.Vector2 mouse))
                return;

            object target = hiddenAnnotations.PickToHide(hits, CurrentSectionNumber, mouse);
            if (target is not null)
                HideLocation(target);
        }

        /// <summary>
        /// Hides <paramref name="target"/> (a location view, link or key Del can hide) for
        /// <see cref="Global.AnnotationSettings.HideAnnotationSeconds"/>, exactly as Del does; Insert brings it back.
        /// </summary>
        internal void HideLocation(object target)
        {
            TimeSpan hideFor = TimeSpan.FromSeconds(Global.AnnotationSettings.HideAnnotationSeconds);
            TimeSpan fadeOut = TimeSpan.FromMilliseconds(Global.AnnotationSettings.HideFadeOutMs);
            if (!hiddenAnnotations.Hide(target, hideFor, fadeOut))
                return;

            CloseEyeOf(target, fadeOut);

            Trace.WriteLine($"Hid {TemporarilyHiddenAnnotations.KeyOf(target)} for {Global.AnnotationSettings.HideAnnotationSeconds} s");
            ScheduleHiddenAnnotationRedraw();
            _Parent.Invalidate();
        }

        /// <summary>Insert: brings back the hidden annotation under the mouse before its time runs out.</summary>
        private void RestoreAnnotationUnderMouse()
        {
            if (!IsCommandDefault())
                return;

            if (autoPolygonizeController?.TryRestoreProposalAt(GetMouseWorldPosition()) == true)
            {
                ScheduleHiddenAnnotationRedraw();
                return;
            }

            if (!TryGetAnnotationsUnderMouse(out SectionAnnotationsView locView, out List<HitTestResult> hits, out Geometry.Vector2 mouse))
                return;

            // A hidden marker outside its polygon's outline leaves the polygon unhit, so also take locations by bounding box
            IEnumerable<IOverlappedLinkHost> markerHosts = locView.GetAnnotations(new Geometry.Rectangle(mouse, 0)).Select(h => h.obj).OfType<IOverlappedLinkHost>();
            object target = hiddenAnnotations.PickToRestore(hits, mouse, markerHosts);
            if (target is null || !hiddenAnnotations.Restore(target))
                return;

            Trace.WriteLine($"Restored {TemporarilyHiddenAnnotations.KeyOf(target)}");
            ScheduleHiddenAnnotationRedraw();
            _Parent.Invalidate();
        }

        /// <summary>Every annotation hit at the mouse on the current section, including hidden ones, and the mouse position used.</summary>
        private bool TryGetAnnotationsUnderMouse(out SectionAnnotationsView locView, out List<HitTestResult> hits, out Geometry.Vector2 mouse)
        {
            hits = null;
            mouse = GetMouseWorldPosition();
            locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView is null)
                return false;

            hits = locView.GetAnnotations(mouse);
            return true;
        }

        /// <summary>The mouse position in volume (world) coordinates, for menus built where the user clicked.</summary>
        internal Geometry.Vector2 MouseWorldPosition => GetMouseWorldPosition();

        /// <summary>The mouse position in volume (world) coordinates.</summary>
        private Geometry.Vector2 GetMouseWorldPosition()
        {
            System.Drawing.Point clientPoint = _Parent.PointToClient(System.Windows.Forms.Control.MousePosition);
            return _Parent.ScreenToWorld(clientPoint.X, clientPoint.Y);
        }

        /// <summary>Redraws the viewer as a hidden annotation starts and finishes fading back in, so it reappears without a mouse move.</summary>
        private void ScheduleHiddenAnnotationRedraw()
        {
            int generation = Interlocked.Increment(ref hiddenAnnotationRedrawGeneration);
            TimeSpan? wait = hiddenAnnotations.TimeUntilNextRedraw();
            if (wait is null)
                return;

            Task.Delay(wait.Value).ContinueWith(_ =>
            {
                if (_isShutdown || generation != Volatile.Read(ref hiddenAnnotationRedrawGeneration))
                    return;

                try
                {
                    _Parent.BeginInvoke(new System.Action(() =>
                    {
                        _Parent.Invalidate();
                        ScheduleHiddenAnnotationRedraw();
                    }));
                }
                catch (InvalidOperationException)
                {
                    //The viewer closed while we waited.
                }
            }, TaskScheduler.Default);
        }

        /// <summary>
        /// Runs the overlay's binding for the key (<see cref="KeyTable"/>); a chord the overlay owns stops there. Otherwise the
        /// user settings hotkeys for the chord run, unless the viewer owns the chord (its help says so, see
        /// <see cref="BuildUserHotkeyHelp"/>).
        /// </summary>
        protected void OnKeyDown(object sender, KeyEventArgs e)
        {
            // Shift and Ctrl alone only change the cursor: modifier tracking, not a key binding.
            if (e.KeyCode is Keys.ShiftKey or Keys.ControlKey)
            {
                //TODO: Track if the last input was from pen or mouse and update accordingly
                if (IsCommandDefault())
                    UpdateMouseCursor();
            }

            // Keys the overlay owns never reach the user settings shortcuts (see OverlayHotkeys).
            if (OverlayHotkeys.ClaimedBy(KeyTable, e.KeyData) is not null)
            {
                Viking.UI.KeyBindings.TryDispatch(KeyTable, e);
                return;
            }

            if (OverlayHotkeys.ClaimedBy(_Parent.KeyTable, e.KeyData) is not null)
                return;

            try
            {
                //Search the list of hotkeys for a match
                if (Global.UserSettings != null)
                {
                    IEnumerable<Hotkey> matchingKeys = Global.UserSettings.Shortcuts.Hotkey.Where(h => h.KeyCode == e.KeyCode &&
                                                                                                       h.Shift == e.Shift &&
                                                                                                       h.Ctrl == e.Control &&
                                                                                                       h.Alt == e.Alt);
                    foreach (Hotkey h in matchingKeys)
                    {
                        //OK, we have a match, invoke the command
                        //Check if there is a non-default command. we don't want to mess with another active command
                        if (!IsCommandDefault())
                        {
                            return;
                        }

                        rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd.Action a = Global.UserSettings.Actions.Action.FirstOrDefault(action => action.Name == h.Action);
                        if (a != null)
                        {

                            a.ExecuteAction(out Type commandType, out object[] parameters);
                            if (commandType != null)
                            {
                                Parent.CommandQueue.EnqueueCommand(commandType, parameters);
                            }

                            return;
                        }

                        CreateStructureCommandAction comAction = Global.UserSettings.Actions.CreateStructureCommandAction.FirstOrDefault(action => action.Name == h.Action);
                        if (comAction != null)
                        {
                            if (!AnnotationExtensions.TryGetLocationType(comAction.AnnotationType, out LocationType placeType)
                                || !HotkeyPlaceableTypes.Contains(placeType))
                            {
                                // A misspelt type used to place a circle, and Polygon/Polyline/Point/Ellipse placed nothing (q000973).
                                string message = $"The shortcut \"{h.Action}\" asks for AnnotationType=\"{comAction.AnnotationType}\", which a shortcut cannot place. " +
                                                 "Use Circle, OpenCurve, ClosedCurve or CurvePolygon in the shortcuts file.";
                                Trace.WriteLine(message);
                                System.Windows.Forms.MessageBox.Show(Parent, message, "Shortcut", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                                return;
                            }

                            OnCreateStructure(System.Convert.ToInt64(comAction.TypeID), comAction.AttributeList, placeType, startedByHotkey: true);

                            return;
                        }

                        ToggleStructureTagCommandAction tagStructureAction = Global.UserSettings.Actions.ToggleStructureTagCommandAction.FirstOrDefault(action => action.Name == h.Action);
                        if (tagStructureAction != null)
                        {
                            string[] cycle = AttributeExtensions.ParseValueList(tagStructureAction.Values);
                            if (cycle.Length > 0)
                            {
                                OnCycleStructureTag(tagStructureAction.Tag, cycle);
                                return;
                            }

                            // SetValueToUsername="1" is the schema's spelling of Value="@Username" (q000973).
                            OnToggleStructureTag(tagStructureAction.Tag, tagStructureAction.SetValueToUsername ? "@Username" : tagStructureAction.Value);

                            return;
                        }

                        ToggleLocationTagCommandAction tagLocationAction = Global.UserSettings.Actions.ToggleLocationTagCommandAction.FirstOrDefault(action => action.Name == h.Action);
                        if (tagLocationAction != null)
                        {
                            string[] cycle = AttributeExtensions.ParseValueList(tagLocationAction.Values);
                            if (cycle.Length > 0)
                            {
                                OnCycleLocationTag(tagLocationAction.Tag, cycle);
                                return;
                            }

                            OnToggleLocationTag(tagLocationAction.Tag, tagLocationAction.Value);

                            return;
                        }

                        ToggleLocationTerminalCommandAction tagToggleTerminalAction = Global.UserSettings.Actions.ToggleLocationTerminalCommandAction.FirstOrDefault(action => action.Name == h.Action);
                        if (tagToggleTerminalAction != null)
                        {
                            OnToggleLocationTerminalTag();

                            return;
                        }

                        ChangeLocationAnnotationTypeAction tagChangeLocationAnnotationTypeAction = Global.UserSettings.Actions.ChangeLocationAnnotationTypeAction.FirstOrDefault(action => action.Name == h.Action);
                        if (tagChangeLocationAnnotationTypeAction != null)
                        {
                            if (!AnnotationExtensions.TryGetLocationType(tagChangeLocationAnnotationTypeAction.AnnotationType, out LocationType newType))
                            {
                                string message = $"The shortcut \"{h.Action}\" asks for AnnotationType=\"{tagChangeLocationAnnotationTypeAction.AnnotationType}\", which Viking does not know.";
                                Trace.WriteLine(message);
                                System.Windows.Forms.MessageBox.Show(Parent, message, "Shortcut", System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Warning);
                                return;
                            }

                            OnChangeLocationAnnotationType(newType);
                            return;
                        }

                        /*
                        System.Type t = System.Type.GetType(Param.Type);
                        if(t == null)
                        {
                            Trace.WriteLine("Could not get type of hotkey command: " + h.Type);
                            return; 
                        }

                        if(t.IsValueType)
                        {
                            //paramaters[iParam] = System.Convert.ChangeType(Param.Value, t);
                        }
                        else
                        {
                           // paramaters[iParam] = Activator.CreateInstance(t, 
                        }
                    

                    //Viking.UI.Commands.Command.EnqueueCommand();
                     */

                    }
                }
            }
            catch (Exception except)
            {
                Trace.WriteLine($"Error with hotkeys: {except}");
                throw;
            }

        }

        private void GoToStructureForm_Closed(object sender, EventArgs e) => WebAnnotation.AnnotationOverlay.GoToStructureForm = null;

        private void GoToLocationForm_Closed(object sender, EventArgs e) => WebAnnotation.AnnotationOverlay.GoToLocationForm = null;

        /// <summary>
        /// Releasing Space (the end of the viewer's "hide annotations while held", documented by its Space binding) reloads the
        /// section's annotations; releasing Shift or Ctrl refreshes the cursor. A key release is state tracking, not a key
        /// binding, so it is not in <see cref="KeyTable"/>.
        /// </summary>
        protected void OnKeyUp(object sender, KeyEventArgs e)
        {
            if (e.KeyCode is Keys.ControlKey or Keys.ShiftKey)
            {
                UpdateMouseCursor();
                return;
            }

            // Releasing Space ends the viewer's hold-Space binding (SectionViewerControl.KeyTable); reload what was hidden.
            if (Viking.UI.HelpInputKeys.Matches(HelpInput.Space, e.KeyCode))
            {
                RequestCurrentSectionAnnotationsLoad();
                InvalidateParent();
            }
        }



        /// <summary>
        /// Tab starts <see cref="SegmentationPaintCommand"/> so the user paints the object for a new structure.
        /// Called from <see cref="OnKeyDown"/> when the default command is active.
        /// The saved type is the structure selected in the list, or cell type 1.
        /// Accepting the mask saves through <see cref="SegmentationCommand.CreateAnnotationFromPolygon"/>.
        /// </summary>
        private void StartNewStructureSegmentation()
        {
            if (!IsCommandDefault())
                return;

            if (!Global.IsSegmentationServiceAvailable)
            {
                MessageBox.Show(Parent, "No segmentation service is selected.", "Segmentation", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            long structureTypeId = Viking.UI.State.SelectedObject is StructureType selected
                ? selected.ID
                : Store.StructureTypes[1].ID;

            // The point placing SegmentationCommand is retired and no longer started from anywhere; Tab and the context menus paint a mask.
            // TODO: restore `new SegmentationCommand(..., structureTypeId: structureTypeId)` here only if the paintbrush is withdrawn;
            // the paintbrush passes no structure type, so it adds no background prompts from other structures.
            Parent.CurrentCommand = new SegmentationPaintCommand(
                Parent,
                outputPolygon => SegmentationCommand.CreateAnnotationFromPolygon(Parent, null, outputPolygon));
        }

        /// <summary>
        /// Queues a new structure and its placement command. Hotkey callers pass
        /// <paramref name="startedByHotkey"/> so Pen Mode uses click-to-place instead of a stroke.
        /// </summary>
        /// <param name="startedByHotkey">
        /// True when a shortcut started this command. The mouse then uses click-to-place
        /// even if Pen Mode is on. Canvas mouse-as-pen is unchanged.
        /// </param>
        /// <summary>The annotation types <see cref="OnCreateStructure"/> has a placement command for.</summary>
        internal static readonly IReadOnlyCollection<LocationType> HotkeyPlaceableTypes =
            [LocationType.CIRCLE, LocationType.OPENCURVE, LocationType.CLOSEDCURVE, LocationType.CURVEPOLYGON];

        protected void OnCreateStructure(long TypeID, IEnumerable<string> attributes, LocationType AnnotationType, bool startedByHotkey = false)
        {
            StructureTypeObj typeObj = Store.StructureTypes.GetObjectByID(TypeID);
            if (typeObj is { Obsolete: true })
            {
                // Obsolete types stay on existing structures but are not used for new ones (review q002050).
                string message = $"The structure type {typeObj.Name} is obsolete, so new structures cannot use it. Choose another type; " +
                                 "a hotkey can be pointed at another type in Annotation > Edit Hotkeys.";
                Trace.WriteLine(message);
                System.Windows.Forms.MessageBox.Show(Parent, message, "Obsolete structure type", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (typeObj != null)
            {
                StructureType type = new(typeObj);
                bool StructureNeedsParent = type.ParentID.HasValue;
                System.Drawing.Point ClientPoint = _Parent.PointToClient(System.Windows.Forms.Control.MousePosition);
                Geometry.Vector2 WorldPos = _Parent.ScreenToWorld(ClientPoint.X, ClientPoint.Y);
                bool success = Viking.VolumeModel.LocationVolumeGeometry.TryMapPointsToMosaic([WorldPos], Parent.Section.ActiveSectionToVolumeTransform, out Geometry.Vector2[] mosaicClick, out _);
                Debug.Assert(success);
                if (!success)
                {
                    return;
                }

                Geometry.Vector2 SectionPos = mosaicClick[0];

                StructureObj newStruct = new(type.modelObj);
                LocationObj newLocation = new(newStruct,
                                                Parent.Section.Number,
                                                AnnotationType);


                if (attributes != null)
                {
                    foreach (string attrib in attributes)
                    {
                        newStruct.ToggleAttribute(attrib);
                    }
                }

                switch (AnnotationType)
                {
                    case LocationType.CIRCLE:
                        QueuePlacementCommandForCircleStructure(Parent, newLocation, WorldPos, SectionPos, type.Color.SetAlpha(0.5f), false);
                        break;
                    case LocationType.OPENCURVE:
                        newLocation.Width = 8.0;
                        QueuePlacementCommandForOpenCurveStructure(Parent, newLocation, WorldPos, type.Color.SetAlpha(0.5f), LocationType.OPENCURVE, false, startedByHotkey);
                        break;
                    case LocationType.CLOSEDCURVE:
                        newLocation.Width = 8.0;
                        QueuePlacementCommandForClosedCurveStructure(Parent, newLocation, WorldPos, type.Color.SetAlpha(0.5f), AnnotationType, false, startedByHotkey);
                        break;
                    case LocationType.CURVEPOLYGON:
                        QueuePlacementCommandForPolygonStructure(Parent, newLocation, WorldPos, type.Color.SetAlpha(0.5f), AnnotationType, false, startedByHotkey);
                        break;
                    default:
                        Trace.WriteLine("Could not find commands for annotation type: " + AnnotationType.ToString());
                        return;
                }

                if (StructureNeedsParent)
                {
                    //Enqueue extra command to select a parent
                    Parent.CommandQueue.EnqueueCommand(typeof(LinkStructureToParentCommand), new object[] { Parent, newStruct, newLocation });
                }

                Parent.CommandQueue.EnqueueCommand(typeof(CreateNewStructureCommand), new object[] { Parent, newStruct, newLocation });
            }
            else
            {
                Trace.WriteLine("Could not find hotkey ID for type: " + TypeID.ToString());
            }
        }

        /// <summary>
        /// Stroke placement when Pen Mode is on, unless a hotkey started the placement command.
        /// Called by the structure placement queues.
        /// </summary>
        internal static bool UsePenStrokePlacement(bool startedByHotkey = false)
            => PlacementInput.UsePenStroke(Global.PenMode, startedByHotkey);

        public static void QueuePlacementCommandForCircleStructure(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, Geometry.Vector2 worldPos, Geometry.Vector2 sectionPos, System.Drawing.Color typecolor, bool SaveToStore)
        {
            Parent.CommandQueue.EnqueueCommand(typeof(ResizeCircleCommand), new object[] { Parent,
                    typecolor,
                    worldPos,
                    new ResizeCircleCommand.OnCommandSuccess((double radius) => {

                                    if (SaveToStore)
                                    {
                                        // An existing location reshaped by the circle key: one undoable edit.
                                        SaveReshape(Parent, newLocation, LocationType.CIRCLE, Parent.Volume.GetSectionToVolumeTransform(Parent.Section.Number), transform =>
                                        {
                                            if (!LocationActions.UpdateCircleLocationNoSaveCallback(newLocation, transform, worldPos, radius, out string failure))
                                                return failure ?? "The circle could not be mapped into the section.";
                                            newLocation.Width = null;
                                            return null;
                                        });
                                        return;
                                    }

                                    newLocation.TypeCode = LocationType.CIRCLE;
                                    // The user sized the circle in volume space; the mosaic circle is mapped from it.
                                    LocationActions.UpdateCircleLocationCallback(Parent, newLocation,
                                        Parent.Volume.GetSectionToVolumeTransform(Parent.Section.Number), worldPos, radius);
                                    newLocation.Width = null; })});
        }

        /// <summary>
        /// Queues open-curve placement. Stroke if Pen Mode is on, unless a hotkey started the command.
        /// </summary>
        /// <param name="startedByHotkey">
        /// When true, Pen Mode uses click-to-place instead of a stroke. Only the hotkey
        /// structure-placement path sets this.
        /// </param>
        public static void QueuePlacementCommandForOpenCurveStructure(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, Geometry.Vector2 origin, System.Drawing.Color typecolor, LocationType typecode, bool SaveToStore, bool startedByHotkey = false)
        {
            double LineWidth = 16.0;
            if (UsePenStrokePlacement(startedByHotkey))
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceOpenCurveWithPenCommand), new object[] { Parent, typecolor, origin,  LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceOpenCurveWithPenCommand cmd = (PlaceOpenCurveWithPenCommand)sender;
                                                                    PlaceFromVolume(Parent, newLocation, typecode, cmd.PenInput.SimplifiedPath, LineWidth, SaveToStore); }) });
            }
            else
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceOpenCurveCommand), new object[] { Parent, typecolor, origin,  LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceFromVolume(Parent, newLocation, typecode, points, LineWidth, SaveToStore); }) });
            }
        }

        /// <summary>
        /// Queues closed-curve placement. Stroke if Pen Mode is on, unless a hotkey started the command.
        /// </summary>
        /// <param name="startedByHotkey">
        /// When true, Pen Mode uses click-to-place instead of a stroke. Only the hotkey
        /// structure-placement path sets this.
        /// </param>
        public static void QueuePlacementCommandForClosedCurveStructure(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, Geometry.Vector2 origin, System.Drawing.Color typecolor, LocationType typecode, bool SaveToStore, bool startedByHotkey = false)
        {
            double LineWidth = 16.0;
            if (UsePenStrokePlacement(startedByHotkey))
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveWithPenCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceFromVolume(Parent, newLocation, typecode, points, LineWidth, SaveToStore); }) });
            }
            else
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceFromVolume(Parent, newLocation, typecode, points, LineWidth, SaveToStore); }) });
            }

        }

        /// <summary>
        /// Queues polygon placement. Stroke if Pen Mode is on, unless a hotkey started the command.
        /// </summary>
        /// <param name="startedByHotkey">
        /// When true, Pen Mode uses click-to-place instead of a stroke. Only the hotkey
        /// structure-placement path sets this.
        /// </param>
        public static void QueuePlacementCommandForPolygonStructure(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, Geometry.Vector2 origin, System.Drawing.Color typecolor, LocationType typecode, bool SaveToStore, bool startedByHotkey = false)
        {
            double LineWidth = 16.0;
            if (UsePenStrokePlacement(startedByHotkey))
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveWithPenCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceFromVolume(Parent, newLocation, typecode, points, null, SaveToStore); }) });
            }
            else
            {


                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    PlaceFromVolume(Parent, newLocation, typecode, points, null, SaveToStore); }) });
            }
        }

        /// <summary>
        /// Gives a location being placed the control points (and line width) the user drew in volume space, mapped back to
        /// mosaic by the inverse owner (<see cref="Viking.VolumeModel.LocationObjExtensions.SetShapeFromPointsInVolume"/>),
        /// and saves when <paramref name="saveToStore"/>. When a point cannot be mapped the user is told why, nothing is saved
        /// and the rest of the placement (structure creation, linking) is dropped from the command queue.
        /// </summary>
        /// <param name="volumeWidth">The width the placement command drew, in volume units; null for shapes without one.</param>
        /// <param name="saveToStore">True when an existing location is reshaped (the shape keys): see <see cref="SaveReshape"/>.</param>
        private static void PlaceFromVolume(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, LocationType typecode, Geometry.Vector2[] points, double? volumeWidth, bool saveToStore)
        {
            if (saveToStore)
            {
                SaveReshape(Parent, newLocation, typecode, Parent.Section.ActiveSectionToVolumeTransform, transform =>
                {
                    try
                    {
                        newLocation.SetShapeFromPointsInVolume(transform, points, null, volumeWidth);
                        return null;
                    }
                    catch (ArgumentException e)
                    {
                        return e.Message;
                    }
                });
                return;
            }

            newLocation.TypeCode = typecode;
            try
            {
                newLocation.SetShapeFromPointsInVolume(Parent.Section.ActiveSectionToVolumeTransform, points, null, volumeWidth);
            }
            catch (ArgumentException e)
            {
                Parent.CommandQueue.ClearQueue();
                LocationActions.ShowUnmappedEdit(Parent, e.Message, "Could not place annotation");
                return;
            }
        }

        /// <summary>
        /// Reshapes a saved location into <paramref name="newType"/> (the shape keys) as one undoable edit: <paramref name="apply"/>
        /// sets the new shape and returns null, or returns why it could not (the location then keeps its type and shape and the user
        /// is told). An outline is clipped against other cells (<see cref="OutlineOverlapClip.ClipBeforeSave"/>) and merged into
        /// overlapping outlines of its own structure, as Segment to Polygon is; a failed save puts the old shape back.
        /// </summary>
        internal static void SaveReshape(Viking.UI.Controls.SectionViewerControl Parent, LocationObj location, LocationType newType,
            Viking.VolumeModel.IVolumeToSectionTransform transform, Func<Viking.VolumeModel.IVolumeToSectionTransform, string?> apply)
        {
            Microsoft.SqlServer.Types.SqlGeometry oldShape = location.MosaicShape;
            LocationType oldType = location.TypeCode;
            // The width goes with the type (chk_Location_Width: lines and curves have one, other shapes none), so a failed
            // save and Ctrl+Z put it back with the old shape.
            double? oldWidth = location.StoredWidth;
            location.TypeCode = newType;
            string? failure = apply(transform);
            if (failure is not null)
            {
                location.TypeCode = oldType;
                location.Width = oldWidth;
                LocationActions.ShowUnmappedEdit(Parent, failure, "Could not change shape");
                return;
            }

            if (!newType.HasWidth())
                location.Width = null;

            if (!WebAnnotation.UI.AutoPolygonize.OutlineOverlapClip.ClipBeforeSave(location, transform, oldShape, oldType, Parent))
            {
                location.Width = oldWidth;
                return;
            }

            if (!SaveLocationsWithMessageBoxOnError())
            {
                location.TypeCode = oldType;
                location.Width = oldWidth;
                if (oldShape is not null)
                    location.SetShapeFromGeometryInSection(transform, oldShape);
                return;
            }

            if (oldShape is not null)
                UndoManager.PushLocationShape("Change Shape", location, transform, oldShape, oldType, oldWidth);

            if (newType is LocationType.POLYGON or LocationType.CURVEPOLYGON)
                WebAnnotation.UI.AutoPolygonize.SameStructureMerge.MergeOverlappingSiblings(location, Parent);
        }


        protected void OnToggleStructureTag(string tag, string value)
        {
            if (LastMouseOverObject == null)
            {
                Trace.WriteLine("No mouse over object to toggle tag");
                return;
            }

            LocationCanvasView? loc = LastMouseOverObject as LocationCanvasView;
            if (loc == null)
            {
                Trace.WriteLine("No mouse over location to toggle tag");
                return;
            }

            //Convert special tag values

            Parent.CommandQueue.EnqueueCommand(typeof(ToggleStructureTag), new object[] { Parent, Store.Structures[loc.ParentID.Value], tag, TryConvertTagValue(value, out bool _) });
            return;
        }

        protected void OnToggleLocationTag(string tag, string value)
        {
            if (LastMouseOverObject == null)
            {
                Trace.WriteLine("No mouse over object to toggle tag");
                return;
            }

            LocationCanvasView? loc = LastMouseOverObject as LocationCanvasView;
            if (loc == null)
            {
                Trace.WriteLine("No mouse over location to toggle tag");
                return;
            }

            Parent.CommandQueue.EnqueueCommand(typeof(ToggleLocationTag), new object[] { Parent, Store.Locations[loc.ID], tag, TryConvertTagValue(value, out bool _) });
            return;
        }

        /// <summary>A structure tag hotkey with <c>Values</c>: the structure under the mouse moves one value along.</summary>
        protected void OnCycleStructureTag(string tag, IReadOnlyList<string> values)
        {
            if (LastMouseOverObject is not LocationCanvasView loc || loc.ParentID is null)
            {
                Trace.WriteLine("No mouse over location to cycle tag");
                return;
            }

            Parent.CommandQueue.EnqueueCommand(typeof(CycleStructureTag), new object[] { Parent, Store.Structures[loc.ParentID.Value], tag, values, State.UserCredentials.UserName });
        }

        /// <summary>A location tag hotkey with <c>Values</c>: the location under the mouse moves one value along.</summary>
        protected void OnCycleLocationTag(string tag, IReadOnlyList<string> values)
        {
            if (LastMouseOverObject is not LocationCanvasView loc)
            {
                Trace.WriteLine("No mouse over location to cycle tag");
                return;
            }

            Parent.CommandQueue.EnqueueCommand(typeof(CycleLocationTag), new object[] { Parent, Store.Locations[loc.ID], tag, values, State.UserCredentials.UserName });
        }

        protected string TryConvertTagValue(string input, out bool conversionFound)
        {
            conversionFound = false;
            if (string.IsNullOrWhiteSpace(input))
            {
                return input;
            }

            if (input[0] == '@')
            {
                conversionFound = true;
                string specialValueMapKey = input.Substring(1);
                switch (specialValueMapKey.ToLower())
                {
                    case "username":
                        return State.UserCredentials.UserName;
                    default:
                        conversionFound = false;
                        throw new ArgumentException(
                            $"Unknown custom value mapping {input} found in server's webannotationsettings.xml.  Please contact an admin to update the hotkey mapping on the server.");
                }
            }

            return input;
        }

        protected void OnToggleLocationTerminalTag()
        {
            if (LastMouseOverObject == null)
            {
                Trace.WriteLine("No mouse over object to toggle terminal");
                return;
            }

            LocationCanvasView? loc = LastMouseOverObject as LocationCanvasView; // GetNearestLocation(WorldPosition, out distance);
            if (loc == null)
            {
                Trace.WriteLine("No mouse over location to toggle terminal");
                return;
            }

            //ToggleLocationIsTerminalCommand command = new ToggleLocationIsTerminalCommand(this.Parent, loc.modelObj);

            Parent.CommandQueue.EnqueueCommand(typeof(ToggleLocationIsTerminalCommand), new object[] { Parent, Store.Locations[loc.ID] });

            return;
        }

        protected void OnChangeLocationAnnotationType(LocationType newLocType)
        {
            if (LastMouseOverObject == null)
            {
                Trace.WriteLine("No mouse over object to change location annotation type");
                return;
            }

            LocationCanvasView? loc = LastMouseOverObject as LocationCanvasView; // GetNearestLocation(WorldPosition, out distance);
            if (loc == null)
            {
                Trace.WriteLine("No mouse over object to change location annotation type");
                return;
            }

            if (loc.Z != CurrentSectionNumber)
            {
                Trace.WriteLine("Mouse over object on incorrect section to convert type");
                return;
            }

            bool success = Viking.VolumeModel.LocationVolumeGeometry.TryMapPointsToMosaic([LastMouseMoveVolumeCoords], Parent.Section.ActiveSectionToVolumeTransform, out Geometry.Vector2[] mosaicPoint, out _);
            Debug.Assert(success);
            if (!success)
            {
                return;
            }

            Geometry.Vector2 SectionPos = mosaicPoint[0];

            switch (newLocType)
            {
                case LocationType.CIRCLE:
                    QueuePlacementCommandForCircleStructure(Parent, Store.Locations[loc.ID], LastMouseMoveVolumeCoords, SectionPos, loc.Parent.Type.Color, true);
                    break;
                case LocationType.OPENCURVE:
                    QueuePlacementCommandForOpenCurveStructure(Parent, Store.Locations[loc.ID], LastMouseMoveVolumeCoords, loc.Parent.Type.Color, newLocType, true);
                    break;
                case LocationType.CLOSEDCURVE:
                    QueuePlacementCommandForClosedCurveStructure(Parent, Store.Locations[loc.ID], LastMouseMoveVolumeCoords, loc.Parent.Type.Color, LocationType.CLOSEDCURVE, true);
                    break;
                case LocationType.CURVEPOLYGON:
                    //TODO: Update the hotkeys at publish so we don't hardcode CURVEPOLYGON
                    QueuePlacementCommandForPolygonStructure(Parent, Store.Locations[loc.ID], LastMouseMoveVolumeCoords, loc.Parent.Type.Color, LocationType.CURVEPOLYGON, true);
                    break;
            }
        }



        protected bool CanContinueLastTrace => Global.CanContinueLastTrace(CurrentSectionNumber);

        /// <summary>
        /// Starts a linked-location command at the cursor for <see cref="Global.LastEditedAnnotationID"/>.
        /// Called from left-click, F3, and Enter. The id stays set until the new location is saved, so a failed place (bad section between the discs, cancelled drag) can be retried.
        /// </summary>
        protected void OnContinueLastTrace()
        {
            System.Drawing.Point ClientPoint = _Parent.PointToClient(System.Windows.Forms.Control.MousePosition);
            Geometry.Vector2 WorldPos = _Parent.ScreenToWorld(ClientPoint.X, ClientPoint.Y);
            OnContinueLastTrace(WorldPos);
        }

        /// <summary>
        /// Starts a linked-location command at <paramref name="WorldPos"/>.
        /// Loads the last location from the server when it is no longer in the section cache.
        /// </summary>
        protected void OnContinueLastTrace(Geometry.Vector2 WorldPos)
        {
            if (!Global.LastEditedAnnotationID.HasValue)
            {
                return;
            }

            LocationObj lastLoc = Store.Locations.GetObjectByID(Global.LastEditedAnnotationID.Value, true);
            // Deleted locations stay in LastEditedAnnotationID until this load misses.
            if (lastLoc == null)
            {
                Global.LastEditedAnnotationID = null;
                return;
            }

            if (lastLoc.Z != CurrentSectionNumber && IsCommandDefault())
            {
                Viking.UI.Commands.Command command = LocationAction.CREATELINKEDLOCATION.CreateCommand(Parent, lastLoc, WorldPos);
                if (command != null)
                {
                    _Parent.CurrentCommand = command;
                    Viking.UI.State.SelectedObject = null;
                }
            }
        }

        /// <summary>
        /// This occurs when a new section is loaded and we need to fetch all locations from scratch
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        protected async Task OnSectionChanged(object sender, SectionChangedEventArgs e, CancellationToken token)
        {
            if (token.IsCancellationRequested)
                return;

            // The entry token check alone cannot stop a worker that is already past it when Shutdown runs; re-check under the lock
            // Shutdown takes so the subscription is either tracked (and removed by Shutdown) or never made.
            // The parent cancels but never awaits the previous worker, so workers can reach this block out of order. Sync to the
            // parent's current section rather than e.Old/NewSection: the newest worker starts after the last Section write and
            // always gets here, and any later stale worker sees the same section, so exactly that section stays subscribed.
            // The section number and keep window below use the same current section: a stale worker trusting e.NewSection would
            // overwrite _currentSectionNumber and cancel the newest section's loads as outside its old window, leaving the
            // displayed section empty until the next camera or transform event.
            SectionViewModel? current;
            lock (_transformSubscriptionLock)
            {
                current = _Parent.Section;
                if (!_isShutdown && _transformSubscribedSection != current)
                {
                    if (_transformSubscribedSection is not null)
                        _transformSubscribedSection.TransformChanged -= OnSectionTransformChanged;
                    if (current is not null)
                        current.TransformChanged += OnSectionTransformChanged;
                    _transformSubscribedSection = current;
                }
            }

            int B = current?.Number ?? 0;
            _currentSectionNumber = B;
            autoPolygonizeController?.OnSectionChanged();
            if (B > 0)
                CellPrefetch.Shared.OnSectionChanged(B);

            if (!_Parent.ShowOverlays || B <= 0)
                return;

            int radius = (Global.NumSectionsInMemory - 1) / 2;
            List<int> keepSet = new();
            for (int i = B - radius; i <= B + radius; i++)
                keepSet.Add(i);

            lock (_sectionAnnotationLoadLock)
            {
                List<int> toRemove = new();
                foreach (int s in _sectionAnnotationLoadBySection.Keys)
                {
                    if (!keepSet.Contains(s))
                        toRemove.Add(s);
                }
                foreach (int s in toRemove)
                {
                    _requestedSectionNumbers.Remove(s);
                    _loadingSectionNumbers.Remove(s);
                    if (_sectionAnnotationLoadBySection.TryGetValue(s, out var cts))
                    {
                        cts.Cancel();
                        cts.Dispose();
                        _sectionAnnotationLoadBySection.Remove(s);
                    }
                }
            }
            foreach (int s in keepSet)
            {
                if (s > 0)
                    RequestSectionAnnotationsLoad(s);
            }

            ScheduleSectionLoadCheck(B);
            await Task.CompletedTask;
        }

        private CancellationTokenSource? _sectionLoadCheckCts;
        private int _loadCheckPreviousSection;
        private int _loadCheckDirection;
        private int _loadCheckRun;

        /// <summary>
        /// Runs <see cref="CheckSectionLoaded"/> once, <see cref="SectionLoadCheck.Delay"/> after a section change. A newer
        /// section change replaces the pending check, so only the section a run of steps ends on is checked.
        /// </summary>
        private void ScheduleSectionLoadCheck(int section)
        {
            SectionLoadCheck.UpdateRun(_loadCheckPreviousSection, section, _loadCheckDirection, _loadCheckRun, out int direction, out int run);
            _loadCheckPreviousSection = section;
            _loadCheckDirection = direction;
            _loadCheckRun = run;

            CancellationTokenSource next = CancellationTokenSource.CreateLinkedTokenSource(_annotationLoadWorkerCts.Token);
            CancellationTokenSource? previous = Interlocked.Exchange(ref _sectionLoadCheckCts, next);
            if (previous is not null)
            {
                previous.Cancel();
                previous.Dispose();
            }

            CancellationToken token = next.Token;
            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(SectionLoadCheck.Delay, token).ConfigureAwait(false);
                    Parent?.BeginInvoke(new System.Action(() => CheckSectionLoaded(section, direction, run, token)));
                }
                catch (Exception ex) when (ex is OperationCanceledException or ObjectDisposedException or InvalidOperationException)
                {
                    // Superseded by a newer section change, or the view is closing.
                }
            });
        }

        /// <summary>
        /// UI thread. If the section is still current and its region cells never finished a server query while no load is
        /// queued or running, queue the load again; when the queries did finish, queue it again anyway (warm cells are
        /// answered from the local cache without a server request) and repaint, which covers a reply that was cached
        /// without a redraw. Every check is logged by <see cref="SectionLoadCheck"/>.
        /// </summary>
        private void CheckSectionLoaded(int section, int direction, int run, CancellationToken token)
        {
            if (token.IsCancellationRequested || section != _currentSectionNumber || Parent?.Scene is null || !_Parent.ShowOverlays)
                return;

            SectionAnnotationsView sectionView = GetOrCreateAnnotationsForSection(section);
            if (sectionView is null)
                return;

            Geometry.Rectangle? mosaicBounds = Parent.Scene.VisibleWorldBounds.ApproximateVisibleMosaicBounds(sectionView.mapper);
            bool complete = Store.LocationsByRegion.AreRegionQueriesComplete(mosaicBounds, Parent.Scene.ScreenPixelSizeInVolume, section);

            bool queuedOrRunning;
            lock (_sectionAnnotationLoadLock)
            {
                queuedOrRunning = _requestedSectionNumbers.Contains(section) || _loadingSectionNumbers.Contains(section);
            }

            SectionLoadCheckOutcome outcome = SectionLoadCheck.Classify(complete, queuedOrRunning);
            bool again = SectionLoadCheck.ShouldRequestAgain(outcome);
            SectionLoadCheck.Append(SectionLoadCheck.FormatLine(section, Parent.Camera.Downsample, direction, run, outcome, again));

            if (again)
            {
                RequestSectionAnnotationsLoad(section);
                InvalidateParent();
            }
        }

        /// <summary>
        /// Section views that have had a region load since <see cref="IsCurrentViewLoaded"/> first saw them. A view rebuilt
        /// after the cache dropped it starts empty while the store's region cells are already queried, so "queries
        /// complete" alone would pass it with nothing to draw.
        /// </summary>
        private readonly System.Runtime.CompilerServices.ConditionalWeakTable<SectionAnnotationsView, object> _readinessLoadedViews = new();

        /// <summary>
        /// <see cref="Viking.UI.ViewReadiness"/> check (UI thread): the annotations in view have arrived for the current
        /// section and for the adjacent sections drawn with it (its view's <c>SectionAbove</c> and <c>SectionBelow</c>, which
        /// the current section's load fills). False while that load is queued or running, until one has run for the current
        /// view, or while any of the three sections' region queries for the scene are unfinished (then a load is requested).
        /// True when overlays are hidden or there is no view to load for.
        /// </summary>
        private bool IsCurrentViewLoaded()
        {
            if (_Parent == null || _Parent.IsDisposed || !_Parent.ShowOverlays || Parent?.Scene is null || _Parent.Section is null)
                return true;

            int section = _Parent.Section.Number;
            if (GetOrCreateAnnotationsForSection(section) is not SectionAnnotationsView sectionView)
                return true;

            lock (_sectionAnnotationLoadLock)
            {
                if (_requestedSectionNumbers.Contains(section) || _loadingSectionNumbers.Contains(section))
                    return false;
            }

            if (!_readinessLoadedViews.TryGetValue(sectionView, out _))
            {
                _readinessLoadedViews.Add(sectionView, null);
                RequestSectionAnnotationsLoad(section);
                return false;
            }

            if (AreRegionQueriesComplete(sectionView)
                && (sectionView.SectionAbove is null || AreRegionQueriesComplete(sectionView.SectionAbove))
                && (sectionView.SectionBelow is null || AreRegionQueriesComplete(sectionView.SectionBelow)))
            {
                // Every section's locations are in the store now; join links whose ends arrived on different threads.
                int joined = sectionView.AddMissingLocationLinks();
                if (joined > 0)
                {
                    Trace.WriteLine($"[ViewReadiness] Joined {joined} missed location links on section {section}");
                    WebAnnotation.View.AnnotationActivity.Touch();
                    return false;
                }

                // Replies are applied to the views on worker threads after the region counts as answered.
                return WebAnnotation.View.AnnotationActivity.QuietFor(ReadinessQuietSpell);
            }

            // Nothing queued but a region is not complete: ask for it, as the post-section-change check does.
            RequestSectionAnnotationsLoad(section);
            return false;
        }

        /// <summary>How long no annotation may arrive or change before <see cref="IsCurrentViewLoaded"/> calls the view loaded.</summary>
        private static readonly TimeSpan ReadinessQuietSpell = TimeSpan.FromMilliseconds(500);

        /// <summary>Whether every region cell <paramref name="view"/>'s section needs for the scene has been answered.</summary>
        private bool AreRegionQueriesComplete(SectionAnnotationsViewBase view)
        {
            Geometry.Rectangle? mosaicBounds = Parent.Scene.VisibleWorldBounds.ApproximateVisibleMosaicBounds(view.mapper);
            return Store.LocationsByRegion.AreRegionQueriesComplete(mosaicBounds, Parent.Scene.ScreenPixelSizeInVolume, view.SectionNumber);
        }

        protected void OnAnnotationChanged(object sender, EventArgs e) =>
            //Trigger redraw of screen
            InvalidateParent();

        private static SortedSet<int> ChangedSectionsInLocationCollection(NotifyCollectionChangedEventArgs e)
        {
            SortedSet<int> changedSections = new();

            if (e.NewItems != null)
            {
                changedSections = GetDistinctLocationSections(e.NewItems);
            }

            if (e.OldItems != null)
            {
                if (changedSections == null)
                {
                    changedSections = GetDistinctLocationSections(e.OldItems);
                }
                else
                {
                    changedSections = new SortedSet<int>(changedSections.Union(GetDistinctLocationSections(e.OldItems)));
                }
            }

            return changedSections;
        }

        /// <summary>
        /// Return the distinct set of sections the locationObjs exist on
        /// </summary>
        /// <returns></returns>
        private static SortedSet<int> GetDistinctLocationSections(System.Collections.IList listLocations)
        {
            SortedSet<int> changedSections = new();

            if (listLocations != null)
            {
                for (int iObj = 0; iObj < listLocations.Count; iObj++)
                {
                    LocationObj locNewObj = listLocations[iObj] as LocationObj;
                    if (!changedSections.Contains(locNewObj.Section))
                    {
                        changedSections.Add(locNewObj.Section);
                    }
                }
            }

            return changedSections;
        }

        private static SortedSet<int> ChangedSectionsInLocationLinkCollection(NotifyCollectionChangedEventArgs e)
        {
            SortedSet<int> changedSections = new();

            if (e.NewItems != null)
            {
                changedSections = GetDistinctLocationLinkSections(e.NewItems);
            }

            if (e.OldItems != null)
            {
                if (changedSections == null)
                {
                    changedSections = GetDistinctLocationLinkSections(e.OldItems);
                }
                else
                {
                    changedSections = new SortedSet<int>(changedSections.Union(GetDistinctLocationLinkSections(e.OldItems)));
                }
            }

            return changedSections;
        }

        /// <summary>
        /// Return the distinct set of sections the locationObjs exist on
        /// </summary>
        /// <returns></returns>
        private static SortedSet<int> GetDistinctLocationLinkSections(System.Collections.IList listObjs)
        {
            SortedSet<int> changedSections = new();

            if (listObjs != null)
            {
                for (int iObj = 0; iObj < listObjs.Count; iObj++)
                {
                    LocationLinkObj locLink = listObjs[iObj] as LocationLinkObj;
                    LocationObj locA = Store.Locations.GetObjectByID(locLink.A, false);
                    LocationObj locB = Store.Locations.GetObjectByID(locLink.B, false);

                    if (locA != null && !changedSections.Contains(locA.Section))
                    {
                        changedSections.Add(locA.Section);
                    }

                    if (locB != null && !changedSections.Contains(locB.Section))
                    {
                        changedSections.Add(locB.Section);
                    }
                }
            }

            return changedSections;
        }

        /// <summary>
        /// Organize the changes so we only call the SectionAnnotationViewModel objects that we have to.
        /// Can be called from any thread
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        protected void OnLocationCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            WebAnnotation.View.AnnotationActivity.Touch();
            PushReviewFeedDeletes(e);
            PushReviewFeedLocalUpserts(e);

            SortedSet<int> changedSections = ChangedSectionsInLocationCollection(e);

            SortedSet<int> AdjacentSections = new();
            foreach (SectionViewModel svm in Viking.UI.State.volume.SectionViewModels.Values)
            {
                if (svm.ReferenceSectionAbove != null)
                {
                    if (changedSections.Contains(svm.ReferenceSectionAbove.Number))
                    {
                        AdjacentSections.Add(svm.Number);
                    }
                }

                if (svm.ReferenceSectionBelow != null)
                {
                    if (changedSections.Contains(svm.ReferenceSectionBelow.Number))
                    {
                        AdjacentSections.Add(svm.Number);
                    }
                }
            }

            foreach (int section in changedSections)
            {
                SectionAnnotationsView SLVModel = GetOrCreateAnnotationsForSection(section);
                SLVModel?.OnLocationsStoreChanged(sender, e);
            }

            foreach (int section in AdjacentSections)
            {
                if (!changedSections.Contains(section))
                {
                    SectionAnnotationsView SLVModel = GetOrCreateAnnotationsForSection(section);
                    SLVModel?.OnLocationsStoreChanged(sender, e);
                }
            }

            //Invalidate can always be called from any thread
            InvalidateParent();
        }

        /// <summary>
        /// Organize the changes so we only call the SectionAnnotationViewModel objects that we have to.
        /// Can be called from any thread
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        protected void OnLocationLinksCollectionChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            WebAnnotation.View.AnnotationActivity.Touch();
            InvalidateParent();
            SortedSet<int> changedSections = ChangedSectionsInLocationLinkCollection(e);
            foreach (int section in changedSections)
            {
                SectionAnnotationsView SLVModel = GetOrCreateAnnotationsForSection(section);
                SLVModel?.OnLocationLinksStoreChanged(sender, e);
            }
        }

        /// <summary>
        /// When this occurs we need to update the reference locations
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void OnReferenceSectionChanged(object sender, ReferenceSectionChangedEventArgs e)
        {
            ///This could be optimized, but it should be a rare event
            cacheSectionAnnotations.RemoveEntry(e.ChangedSection.Number);

            if (e.ChangedSection.Number == CurrentSectionNumber)
                RequestCurrentSectionAnnotationsLoad();
        }

        /// <summary>
        /// When this occurs we should update the positions we draw the locations at. 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void OnSectionTransformChanged(object sender, TransformChangedEventArgs e)
        {
            ResetAnnotations();
        }

        /// <summary>
        /// When this occurs we should update the positions we draw the locations at. 
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void OnVolumeTransformChanged(object sender, TransformChangedEventArgs e)
        {
            ResetAnnotations();
        }

        /// <summary>
        /// Forwards section-view eviction to auto-polygonize so that Z's proposals and cache entries are dropped.
        /// </summary>
        private void OnSectionAnnotationsViewEvicted(int sectionNumber)
        {
            autoPolygonizeController?.ClearSection(sectionNumber);
        }

        private void ResetAnnotations()
        {
            cacheSectionAnnotations.Clear();
            RequestCurrentSectionAnnotationsLoad();
        }

        private Geometry.Rectangle LastVisibleWorldBounds;
        private double LastCameraDownsample;

        /// <summary>
        /// Visible world bounds and downsample the last time annotations were loaded.
        /// Used to avoid reloading on every zoom/pan; we only reload when visible area changes or magnification changes by a factor of 2.
        /// </summary>
        private Geometry.Rectangle? LastLoadVisibleWorldBounds;
        private double LastLoadDownsample;

        /// <summary>
        /// Return true if annotations should be loaded: never loaded yet, visible area changed, or magnification changed by a factor of 2 or more.
        /// </summary>
        private bool ShouldLoadAnnotationsForCameraChange()
        {
            if (Parent.Scene is null)
                return false;
            if (LastLoadDownsample == 0)
                return true;
            Geometry.Rectangle bounds = Parent.Scene.VisibleWorldBounds;
            double downsample = Parent.Camera.Downsample;
            if (bounds != LastLoadVisibleWorldBounds)
                return true;
            if (downsample >= 2 * LastLoadDownsample || downsample <= LastLoadDownsample / 2)
                return true;
            return false;
        }

        /// <summary>
        /// Record the last scene we rendered so we know if we've moved the camera and need to load new annotations
        /// </summary>
        private void UpdateSceneHistory(VikingXNA.Scene scene)
        {
            LastCameraDownsample = scene.Camera.Downsample;
            LastVisibleWorldBounds = scene.VisibleWorldBounds;
        }

        /// <summary>
        /// Load annotations for a single section (primary + SectionAbove + SectionBelow). Only update last-load state when sectionNumber is the current section.
        /// </summary>
        protected Task LoadSectionAnnotationsForSection(int sectionNumber, CancellationToken token)
        {
            if (Parent?.Scene is null)
                return Task.CompletedTask;
            SectionAnnotationsView sectionAnnotations = GetOrCreateAnnotationsForSection(sectionNumber);
            if (sectionAnnotations is null)
                return Task.CompletedTask;
            try
            {
                sectionAnnotations.LoadAnnotationsInRegion(Parent.Scene, token);
            }
            catch (OperationCanceledException)
            {
                return Task.CompletedTask;
            }

            // Update last-load state only when the loaded section is the current section
            if (!token.IsCancellationRequested && sectionNumber == _currentSectionNumber && Parent?.Scene != null)
            {
                Parent.BeginInvoke(new System.Action(() =>
                {
                    if (Parent?.Scene != null && sectionNumber == _currentSectionNumber)
                    {
                        LastLoadVisibleWorldBounds = Parent.Scene.VisibleWorldBounds;
                        LastLoadDownsample = Parent.Camera.Downsample;
                    }
                }));
            }
            return Task.CompletedTask;
        }

        /// <summary>
        /// Add a section to the requested set and signal the worker. Worker picks by min distance from current Z.
        /// </summary>
        private void RequestSectionAnnotationsLoad(int sectionNumber)
        {
            if (Parent?.Scene is null || sectionNumber <= 0)
                return;
            lock (_sectionAnnotationLoadLock)
            {
                if (!_sectionAnnotationLoadBySection.TryGetValue(sectionNumber, out var cts) || cts.IsCancellationRequested)
                {
                    cts?.Dispose();
                    cts = new CancellationTokenSource();
                    _sectionAnnotationLoadBySection[sectionNumber] = cts;
                }
                if (_requestedSectionNumbers.Add(sectionNumber))
                    _annotationLoadWorkerSignal.Release();
            }
        }

        /// <summary>
        /// Single worker: pick next section by min distance from Z, run LoadSectionAnnotationsForSection, then loop.
        /// </summary>
        private async Task RunAnnotationLoadWorkerAsync()
        {
            var token = _annotationLoadWorkerCts.Token;
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await _annotationLoadWorkerSignal.WaitAsync(token);
                }
                catch (OperationCanceledException)
                {
                    break;
                }

                int sectionToLoad;
                CancellationToken sectionToken;
                lock (_sectionAnnotationLoadLock)
                {
                    // Drain cancelled sections upfront so we don't waste cycles iterating over them
                    _requestedSectionNumbers.RemoveWhere(s =>
                        !_sectionAnnotationLoadBySection.TryGetValue(s, out var cts) || cts.IsCancellationRequested);

                    int z = _currentSectionNumber;
                    int best = -1;
                    int bestDist = int.MaxValue;
                    foreach (int s in _requestedSectionNumbers)
                    {
                        int dist = Math.Abs(s - z);
                        if (dist < bestDist)
                        {
                            bestDist = dist;
                            best = s;
                        }
                    }
                    if (best < 0)
                        continue;
                    _requestedSectionNumbers.Remove(best);
                    _loadingSectionNumbers.Add(best);
                    sectionToken = _sectionAnnotationLoadBySection[best].Token;
                    sectionToLoad = best;
                }

                try
                {
                    await LoadSectionAnnotationsForSection(sectionToLoad, sectionToken);

                    if (sectionToLoad == _currentSectionNumber && !sectionToken.IsCancellationRequested)
                    {
                        try
                        {
                            int[] onScreen = [.. GetVisibleSectionNumbersForLocationPoll()];
                            _ = Task.Factory.StartNew(() => Store.Locations.FreeExcessSections(Global.NumSectionsInMemory, Global.NumSectionsLoading, onScreen), sectionToken);
                        }
                        catch (OperationCanceledException) { }
                    }
                }
                catch (OperationCanceledException)
                {
                    // Section load was cancelled (e.g. section left keep set); continue to next requested section.
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"{nameof(AnnotationOverlay)}.{nameof(RunAnnotationLoadWorkerAsync)}: unexpected exception loading section {sectionToLoad}: {ex.Message}");
                }
                finally
                {
                    lock (_sectionAnnotationLoadLock)
                    {
                        _loadingSectionNumbers.Remove(sectionToLoad);
                    }
                }
            }
        }

        /// <summary>
        /// Request load for the current section only (used by camera/transform/reference events). Adds current section to requested and signals worker.
        /// </summary>
        protected void RequestCurrentSectionAnnotationsLoad()
        {
            if (_Parent?.Section?.Number is int current)
                RequestSectionAnnotationsLoad(current);
        }

        private static BasicEffect basicEffect = null;
        private static BlendState defaultBlendState = null;

        public void Draw(Microsoft.Xna.Framework.Graphics.GraphicsDevice graphicsDevice,
                         VikingXNA.Scene scene,
                         Microsoft.Xna.Framework.Graphics.Texture BackgroundLuma,
                         Microsoft.Xna.Framework.Graphics.Texture BackgroundColors,
                        ref int nextStencilValue)
        {
            /// <summary>
            /// Steps:
            ///     Find all the locations for a section.  This could be optimized to return only visible sections immediately with a better data structure
            ///     Filter out invisible locations
            ///     Draw the backgrounds
            ///     Draw the overlapping linked locations over the backgrounds
            ///     Draw the location links
            ///     Draw the structure links 
            ///     Draw the labels
            /// </summary>
            /// <param name="graphicsDevice"></param>
            /// <param name="scene"></param>
            /// <param name="BackgroundLuma"></param>
            /// <param name="BackgroundColors"></param>
            /// <param name="nextStencilValue"></param>

            if (_Parent.Section == null)
            {
                return;
            }

            if (_Parent.spriteBatch.GraphicsDevice.IsDisposed)
            {
                return;
            }

            BlendState originalBlendState = graphicsDevice.BlendState;

            UpdateSceneHistory(Parent.Scene);

            Matrix ViewProjMatrix = scene.Camera.View * scene.Projection;

            Geometry.Rectangle Bounds = scene.VisibleWorldBounds;

            DeviceStateManager.SetDepthStencilValue(graphicsDevice, nextStencilValue);

            int StartingStencilValue = nextStencilValue;

            if (basicEffect == null || basicEffect.IsDisposed)
            {
                basicEffect = new BasicEffect(graphicsDevice);
            }

            basicEffect.SetScene(scene);

            VikingXNAGraphics.OverlayShaderEffect overlayEffect = Parent.AnnotationOverlayEffect;

            basicEffect.Alpha = 1;

            RasterizerState OriginalRasterState = graphicsDevice.RasterizerState;
            SectionAnnotationsView currentSectionAnnotations = GetOrCreateAnnotationsForSection(_Parent.Section.Number);
            Debug.Assert(currentSectionAnnotations != null);

            int SectionNumber = _Parent.Section.Number;

            float Time = (float)TimeSpan.FromTicks(DateTime.Now.Ticks - DateTime.Today.Ticks).TotalSeconds;
            //            Debug.WriteLine("Time: " + Time.ToString()); 

            DeviceStateManager.SetDepthStencilValue(graphicsDevice, StartingStencilValue);

            // While a pen stroke retraces a cell its child structures are hidden so they do not obscure the contour.
            ISet<long>? hiddenStructures = (_Parent.CurrentCommand as AnnotationOverlayPenFreeDrawCommandV2)?.HiddenStructureIDs;

            ICollection<LocationCanvasView> Locations = currentSectionAnnotations.GetLocations(scene.VisibleWorldBounds);
            List<LocationCanvasView> locationsInScene = [.. HiddenStructureTypes.ExcludeLocations(HiddenStructures.ExcludeLocations(FindVisibleLocations(Locations, scene), hiddenStructures))];
            List<LocationCanvasView> listLocationsToDraw = hiddenAnnotations.VisibleToDraw(locationsInScene);
            ICollection<LocationCanvasView> RefLocations = currentSectionAnnotations.AdjacentLocationsNotOverlappedInRegion(Bounds);
            UpdateRevealHiddenButton(RefLocations);
            List<LocationCanvasView> listVisibleNonOverlappingLocationsOnAdjacentSections = hiddenAnnotations.VisibleToDraw(HiddenStructureTypes.ExcludeLocations(HiddenStructures.ExcludeLocations(FindVisibleLocations(RefLocations, scene), hiddenStructures))); //Find the locations on the adjacent sections

            //Draw all of the locations on the current section
            //An annotation Del hid fades back in over the end of its hide time; scale its alpha for this draw only.
            using (hiddenAnnotations.ApplyFade(listLocationsToDraw))
            {
                WebAnnotation.LocationObjRenderer.DrawBackgrounds(listLocationsToDraw, graphicsDevice, basicEffect, overlayEffect, Parent.LumaOverlayLineManager, Parent.LumaOverlayCurveManager, scene, SectionNumber);
            }

            nextStencilValue = DeviceStateManager.GetDepthStencilValue(graphicsDevice) + 1; //Record the next open stencil value for later draw calls that can overwrite the backgrounds
            DeviceStateManager.SetDepthStencilValue(graphicsDevice, nextStencilValue);

            using (hiddenAnnotations.ApplyFade(listVisibleNonOverlappingLocationsOnAdjacentSections))
            {
                WebAnnotation.LocationObjRenderer.DrawBackgrounds(listVisibleNonOverlappingLocationsOnAdjacentSections, graphicsDevice, basicEffect, overlayEffect, Parent.LumaOverlayLineManager, Parent.LumaOverlayCurveManager, scene, SectionNumber);
            }

            //Draw the LocationLinks, but use the starting stencil value so we don't overwrite any backgrounds
            nextStencilValue = DeviceStateManager.GetDepthStencilValue(graphicsDevice) + 1; //Record the next open stencil value for later draw calls that can overwrite the backgrounds
            DeviceStateManager.SetDepthStencilValue(graphicsDevice, StartingStencilValue);

            //Get all the lines to draw first so the text and geometric shapes are over top of them
            // A pen stroke and its choice buttons draw no location links or link labels; the markers check the same predicate.
            List<LocationLinkView> linksToDraw = PenLocationLinks.HidesLocationLinks(_Parent.CurrentCommand) ? [] : hiddenAnnotations.VisibleToDraw(HiddenStructureTypes.ExcludeLocationLinks(HiddenStructures.ExcludeLocationLinks(
                currentSectionAnnotations.NonOverlappedLocationLinksInRegion(scene.VisibleWorldBounds),
                hiddenStructures,
                locationId => Store.Locations.GetObjectByID(locationId, false)?.ParentID),
                locationId => Store.Locations.GetObjectByID(locationId, false)?.Parent?.TypeID));
            using (hiddenAnnotations.ApplyFade(linksToDraw))
            {
                LocationLinkView.Draw(graphicsDevice, scene, Parent.LumaOverlayLineManager, basicEffect, overlayEffect, linksToDraw);
            }

            graphicsDevice.Clear(ClearOptions.DepthBuffer, Color.Black, 1, 0);

            if (defaultBlendState == null || defaultBlendState.IsDisposed)
            {
                defaultBlendState = new BlendState
                {
                    AlphaBlendFunction = BlendFunction.Add,
                    AlphaSourceBlend = Blend.SourceAlpha,
                    AlphaDestinationBlend = Blend.DestinationAlpha,
                    ColorSourceBlend = Blend.SourceColor,
                    ColorDestinationBlend = Blend.DestinationColor,
                    ColorBlendFunction = BlendFunction.Add
                };
            }

            graphicsDevice.BlendState = defaultBlendState;

            DeviceStateManager.SetRasterizerStateForShapes(graphicsDevice);
            DeviceStateManager.SetRenderStateForShapes(graphicsDevice); //TODO: Why am I clobbering the defaultBlendState I just set...

            //Draw structure links over any annotations
            DeviceStateManager.SetDepthStencilValue(graphicsDevice, nextStencilValue);

            List<StructureLinkViewModelBase> VisibleStructureLinks = hiddenAnnotations.VisibleToDraw(HiddenStructureTypes.ExcludeStructureLinks(
                HiddenStructures.ExcludeStructureLinks(currentSectionAnnotations.VisibleStructureLinks(scene), hiddenStructures),
                structureId => Store.Structures.GetObjectByID(structureId, false)?.TypeID));
            using (hiddenAnnotations.ApplyFade(VisibleStructureLinks))
            {
                StructureLinkCirclesView.Draw(graphicsDevice, scene, Parent.LumaOverlayLineManager, [.. VisibleStructureLinks.OfType<StructureLinkCirclesView>()]);
                StructureLinkCurvesView.Draw(graphicsDevice, scene, Parent.LumaOverlayLineManager, [.. VisibleStructureLinks.OfType<StructureLinkCurvesView>()]);
            }

            graphicsDevice.BlendState = defaultBlendState;

            //Draw text
            if (Global.AnnotationSettings.LocationLinkLabels)
            {
                using (hiddenAnnotations.ApplyFade(linksToDraw))
                {
                    DrawLocationLinkLabels(linksToDraw, scene);
                }
            }

            // A link fading between its hovered and resting looks needs the following frames too.
            if (linksToDraw.Any(l => l.IsHoverFading))
                VikingXNAGraphics.FrameRequests.Request("link hover fade");

            DrawLocationLabels(listLocationsToDraw, scene);

            DrawLocationLabels(listVisibleNonOverlappingLocationsOnAdjacentSections, scene);

            // A label easing to a new placement needs the following frames until it lands; then the viewer goes idle.
            if (StructureLabelsBase.TakeAnimatingFrame())
                VikingXNAGraphics.FrameRequests.Request("label easing");

            // Where two cells' outlines overlap (they should not), checkered in both cells' colors.
            cellOverlap ??= new WebAnnotation.UI.CellOverlap.CellOverlapOverlay();
            cellOverlap.Update(
                listLocationsToDraw.Select(view => Store.Locations.GetObjectByID(view.ID, false)).Where(location => location is not null),
                _Parent.Section.ActiveSectionToVolumeTransform);
            cellOverlap.Draw(graphicsDevice, scene);
            UI.AutoPolygonize.OverlapResolution.OverlapResolutionQueue.DrawPending(graphicsDevice, scene, CurrentSectionNumber);

            DrawPenHideButtons(graphicsDevice, scene, listLocationsToDraw);
            DrawRevealHiddenButton(graphicsDevice, scene);
            autoPolygonizeController?.Draw(graphicsDevice, scene);

            // Time-based like the shimmer: ask for the next frame until the animation ends.
            if (flagFeedback.Draw(_Parent.spriteBatch, scene))
                VikingXNAGraphics.FrameRequests.Request("flag feedback");

            if (OriginalRasterState != null && !OriginalRasterState.IsDisposed)
            {
                graphicsDevice.RasterizerState = OriginalRasterState;
            }

            if (originalBlendState != null)
            {
                graphicsDevice.BlendState = originalBlendState;
            }
            //Make sure we update the nextStencilValue for the calling function ref parameter
            nextStencilValue++;// DeviceStateManager.GetDepthStencilValue(graphicsDevice) + 1;
        }

        /// <summary>Labels the ends of the location links drawn this frame; see <see cref="LocationLinkView.DrawLabels"/>.</summary>
        private void DrawLocationLinkLabels(ICollection<LocationLinkView> links, VikingXNA.Scene scene)
        {
            if (links.Count == 0)
                return;

            DeviceStateManager.SaveDeviceState(_Parent.Device);
            bool batchBegun = false;
            try
            {
                _Parent.spriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                batchBegun = true;
                LocationLinkView.DrawLabels(_Parent.spriteBatch, _Parent.fontArial, scene, links);
            }
            finally
            {
                if (batchBegun)
                    _Parent.spriteBatch.End();

                DeviceStateManager.RestoreDeviceState(_Parent.Device);
            }
        }

        private void DrawLocationLabels(ICollection<LocationCanvasView> locations, VikingXNA.Scene scene)
        {
            IEnumerable<ILabelView> listLocationsWithVisibleLabels = locations.Where(l =>
            {
                if (l is ILabelView iView)
                {
                    return iView.IsLabelVisible(scene);
                }
                return false;
            }).Cast<ILabelView>();

            DeviceStateManager.SaveDeviceState(_Parent.Device);
            bool batchBegun = false;
            try
            {
                _Parent.spriteBatch.Begin(SpriteSortMode.Immediate, BlendState.AlphaBlend);
                batchBegun = true;

                foreach (ILabelView loc in listLocationsWithVisibleLabels)
                {
                    loc.DrawLabel(_Parent.spriteBatch,
                                  _Parent.fontArial,
                                  scene);
                }
            }
            finally
            {
                if (batchBegun)
                    _Parent.spriteBatch.End();
            }

            IEnumerable<IRenderedLabelView> listLocationsWithVisibleRenderedLabels = locations.Where(l =>
            {
                if (l is IRenderedLabelView iView)
                {
                    return iView.IsLabelVisible(scene);
                }
                return false;
            }).Cast<IRenderedLabelView>();

            foreach (IRenderedLabelView loc in listLocationsWithVisibleRenderedLabels)
            {
                loc.DrawLabel(Parent.Device,
                              _Parent.spriteBatch,
                              _Parent.fontArial,
                              scene);
            }

            DeviceStateManager.RestoreDeviceState(_Parent.Device);
        }

        /// <summary>
        /// Returns the subset of <paramref name="locations"/> that are ready to draw: not null, their parent structure
        /// and structure type are loaded, and <see cref="LocationCanvasView.IsVisible"/> reports them in the scene.
        /// Used for both the current section and adjacent-section locations.
        /// </summary>
        internal static List<LocationCanvasView> FindVisibleLocations(IEnumerable<LocationCanvasView> locations, VikingXNA.Scene scene) => [.. locations.Where(l => l != null && l.Parent != null && l.Parent.Type != null && l.IsVisible(scene))];
        /// <summary>
        /// 
        /// </summary>
        /// <param name="StructureTypeColor"></param>
        /// <param name="section_span_distance">Number of sections the location link crosses</param>
        /// <param name="direction">Direction the link is in from the current section</param>
        /// <returns></returns>
        private Microsoft.Xna.Framework.Color GetLocationLinkColor(System.Drawing.Color structure_type_color, int section_span_distance, double direction, bool IsMouseOver)
        {
            int red = (int)((float)(structure_type_color.R * .5) + (128 * direction));
            red = 255 - (red / section_span_distance);
            red = red > 255 ? 255 : red;
            red = red < 0 ? 0 : red;
            int blue = (int)((float)(structure_type_color.B * .5) + (128 * -direction));
            blue = 255 - (blue / section_span_distance);
            blue = blue > 255 ? 255 : blue;
            blue = blue < 0 ? 0 : blue;
            int green = (int)((float)structure_type_color.G);
            green = 255 - (green / section_span_distance);
            green = green < 0 ? 0 : green;

            int alpha = 64;
            if (IsMouseOver)
            {
                alpha = 128;
            }

            //If you don't cast to byte the wrong constructor is used and the alpha value is wrong
            return new Microsoft.Xna.Framework.Color((byte)(red),
                (byte)(green),
                (byte)(blue),
                (byte)(alpha));
        }

        #endregion

    }
}
