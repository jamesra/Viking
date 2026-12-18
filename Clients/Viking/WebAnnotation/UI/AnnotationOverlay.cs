using rogue1.codepharm.net.XSD.WebAnnotationUserSettings.xsd;
using Geometry;
using Rectangle = Geometry.Rectangle;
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
using WebAnnotationModel.Objects;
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

    /// <summary>
    /// WinForms annotation overlay. Views report LocationAction; this class creates commands.
    /// GetAnnotations filters to LocationCanvasView; ObjectAtPosition also walks links and ICanvasViewContainer children.
    /// Hit-test positions are volume/world, not screen. IsCommandDefault false means a command owns input — skip overlay handlers.
    /// </summary>
    [Viking.Common.SectionOverlay("Annotation")]
    internal class AnnotationOverlay : Viking.Common.ISectionOverlayExtension, Viking.Common.IHelpStrings, Viking.Common.IHandleOverlayMouseDoubleClick, ICanvasViewHitTesting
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

        /// <summary>Live hover target used for cursors and click actions.</summary>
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
        /// Per-section cancellation for annotation loads. When section changes we only cancel loads for sections outside the keep set (current ± radius from Global.NumSectionsInMemory).
        /// </summary>
        private readonly Dictionary<int, CancellationTokenSource> _sectionAnnotationLoadBySection = new();
        /// <summary>
        /// World bounds and downsample last requested or in-flight per section. Equivalent requests are ignored.
        /// </summary>
        private readonly Dictionary<int, (Rectangle Bounds, double Downsample)> _sectionLoadTarget = new();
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
            Viking.UI.State.GoToAnnotationLocation = async locId =>
            {
                LocationObj loc;
                Exception fetchError = null;
                try
                {
                    loc = await Store.Locations.GetObjectByID(locId);
                    if (loc is null)
                        fetchError = Store.Locations.LastServerFetchError;
                }
                catch (Exception ex)
                {
                    loc = null;
                    fetchError = ex;
                }

                if (loc is null)
                {
                    ShowLocationLookupFailure(locId, fetchError);
                    return;
                }

                GoToLocation(loc);
            };
            Viking.UI.State.ProposeAnnotationLocation = locId => CurrentOverlay?.ProposeLocation(locId);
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
            Viking.UI.State.GoToLocationIdHandler = locationId => GoToLocation(locationId);

            // Every save writes the stored volume cache under the open volume's default transform, whatever is on screen.
            Viking.VolumeModel.VolumeCache.DefaultTransforms = LocationVolumeGeometryExtensions.DefaultBasisProvider;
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
        private async void TryApplyStartupLocation()
        {
            string locStr = Viking.UI.State.StartupArguments?["Location"];
            if (string.IsNullOrWhiteSpace(locStr))
                return;

            if (!long.TryParse(locStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out long locID))
                return;

            if (Viking.UI.State.ViewerForm is null || !Store.IsInitialized)
            {
                ScheduleStartupLocationRetry();
                return;
            }

            LocationObj loc;
            Exception fetchError = null;
            try
            {
                loc = await Store.Locations.GetObjectByID(locID);
                // The store logs a failed fetch and returns null; its last fetch error says whether access was denied.
                if (loc is null)
                    fetchError = Store.Locations.LastServerFetchError;
            }
            catch (Exception ex)
            {
                loc = null;
                fetchError = ex;
            }

            if (loc is null)
            {
                if (IsAnnotationAccessDenied(fetchError))
                {
                    Viking.UI.State.StartupArguments.Remove("Location");
                    StopStartupLocationRetry();
                    ShowLocationLookupFailure(locID, fetchError);
                    return;
                }

                if (_startupLocationAttempts < MaxStartupLocationAttempts)
                {
                    ScheduleStartupLocationRetry();
                    return;
                }

                Viking.UI.State.StartupArguments.Remove("Location");
                ShowLocationLookupFailure(locID, fetchError);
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
        /// <param name="locId">Location ID that did not load.</param>
        /// <param name="fetchError">The failure from the lookup, when one reached the caller; null for a plain miss.</param>
        private static void ShowLocationLookupFailure(long locId, Exception fetchError = null)
        {
            string volumeLabel = Viking.UI.State.IdentityVolumeName
                ?? Viking.UI.State.volume?.Name
                ?? "(unknown volume)";
            if (IsAnnotationAccessDenied(fetchError))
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
        /// True when a store fetch failed because the annotation service denied access (gRPC PermissionDenied or
        /// Unauthenticated), including wrapped inner exceptions.
        /// </summary>
        private static bool IsAnnotationAccessDenied(Exception error)
        {
            for (Exception current = error; current != null; current = current.InnerException)
            {
                if (current is Grpc.Core.RpcException rpc &&
                    (rpc.StatusCode == Grpc.Core.StatusCode.PermissionDenied || rpc.StatusCode == Grpc.Core.StatusCode.Unauthenticated))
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
            if (MarshalToViewer(() => ShowFaultExceptionMsgBox(e)))
                return;

            MessageBox.Show(
                $"Server did not send proper response to save request.  The change was probably not saved.\nException:\n{e}", "Client <-> Server Error", MessageBoxButtons.OK);
        }

        /// <param name="fault">The store's <c>LastSaveFault</c>, shown so the user can see why; null when it gave none.</param>
        public static void ShowSaveFailedMsgBox(Exception fault = null)
        {
            if (MarshalToViewer(() => ShowSaveFailedMsgBox(fault)))
                return;

            MessageBox.Show(
                "Server did not confirm the save. The change was probably not saved." +
                (fault is null ? "" : Environment.NewLine + Environment.NewLine + fault.Message),
                "Client <-> Server Error",
                MessageBoxButtons.OK);
        }

        /// <summary>
        /// Updates the maximum cache size for section annotations
        /// </summary>
        /// <param name="maxSize">The new maximum cache size</param>
        public static void UpdateCacheSize(int maxSize) => cacheSectionAnnotations.MaxCacheSize = maxSize;

        public static async Task<bool> SaveLocationsWithMessageBoxOnError() =>
            await SaveWithMessageBoxOnError(() => Store.Locations.Save(), () => Store.Locations.LastSaveFault);

        public static async Task<bool> SaveStructuresWithMessageBoxOnError() =>
            await SaveWithMessageBoxOnError(() => Store.Structures.Save(), () => Store.Structures.LastSaveFault);

        public static async Task<bool> SaveLocationLinksWithMessageBoxOnError() =>
            await SaveWithMessageBoxOnError(() => Store.LocationLinks.Save(), () => Store.LocationLinks.LastSaveFault);

        public static async Task<bool> SaveStructureLinksWithMessageBoxOnError() =>
            await SaveWithMessageBoxOnError(() => Store.StructureLinks.Save(), () => Store.StructureLinks.LastSaveFault);

        /// <summary>
        /// Runs <paramref name="save"/>; on failure (false or an exception) shows the cause and returns false. The stores
        /// report a failed update by returning false, so a caller that ignores Save's result loses the failure (Docs RC,
        /// 2026-12-07): every annotation save goes through here.
        /// </summary>
        public static async Task<bool> SaveWithMessageBoxOnError(Func<Task<bool>> save, Func<Exception> lastFault)
        {
            using (WebAnnotation.View.PolygonViewTimingLog.Measure("save"))
            {
                return await WebAnnotation.ViewModel.UnsavedChanges.SaveOrShow(save, lastFault, failure =>
                {
                    Trace.WriteLine("Save failed: " + failure, "WebAnnotation");
                    ShowFaultExceptionMsgBox(failure);
                });
            }
        }

        /// <summary>
        /// Runs <paramref name="show"/> on the viewer's UI thread when called from another thread (a save continuation)
        /// and returns true; returns false when the caller is on the UI thread already or there is no viewer.
        /// </summary>
        private static bool MarshalToViewer(System.Action show)
        {
            Form viewer = Viking.UI.State.ViewerForm;
            if (viewer is null || viewer.IsDisposed || !viewer.InvokeRequired)
                return false;

            viewer.BeginInvoke(show);
            return true;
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
        /// Closing the viewer with unconfirmed changes: tries one save of every store (off the UI thread, bounded), then asks
        /// whether to close and lose what is still not saved (No keeps Viking open).
        /// </summary>
        private void OnViewerFormClosing(object sender, FormClosingEventArgs e)
        {
            if (e.Cancel)
                return;

            e.Cancel = !WebAnnotation.ViewModel.UnsavedChanges.MayClose(PendingChangeCounts, () =>
                Task.Run(async () =>
                {
                    await Store.Locations.Save();
                    await Store.Structures.Save();
                    await Store.LocationLinks.Save();
                    await Store.StructureLinks.Save();
                }).Wait(TimeSpan.FromSeconds(30)),
                question => MessageBox.Show(sender as System.Windows.Forms.IWin32Window, question, "Unsaved changes",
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

        public void InvalidateParent()
        {
            //Invalidate can always be called from any thread
            if (Parent.IsHandleCreated)
            {
                Parent.BeginInvoke(new System.Action(() => Parent.Invalidate()));
            }
        }

        string Viking.Common.ISectionOverlayExtension.Name() => Global.EndpointName;

        int Viking.Common.ISectionOverlayExtension.DrawOrder() => 10;

        public static async Task GoToStructure(long locID)
        {
            StructureObj s = await Store.Structures.GetObjectByID(locID);
            if (s is null)
            {
                return;
            }

            await GoToStructure(s);
        }

        public static async Task GoToStructure(StructureObj s)
        {
            if (s is null)
            {
                return;
            }

            ICollection<LocationObj> locations = await Store.Locations.GetStructureLocations(s.ID, QueryTargets.Server);
            if (!locations.Any())
            {
                return;
            }

            {
                Geometry.Vector2 lastObjCenter = WebAnnotation.AnnotationOverlay.CurrentOverlay.LastMouseDownCoords;
                Geometry.Vector3 origin = new(lastObjCenter.X * Global.Scale.X, lastObjCenter.Y * Global.Scale.Y, WebAnnotation.AnnotationOverlay.CurrentOverlay.Parent.Section.Number * Global.Scale.Z);

                List<LocationObj> nearest = [.. locations.OrderBy(l => l.DistanceToPoint3D(origin))];

                GoToLocation(nearest.First());
            }
        }

        public static Task GoToLocation(long locID) => GoToLocation(locID, keepLastEdited: false);

        /// <param name="keepLastEdited">True for Backspace (return to the last edited location), so Enter still carries on
        /// from it; every other jump forgets it.</param>
        public static async Task GoToLocation(long locID, bool keepLastEdited)
        {
            LocationObj loc = await Store.Locations.GetObjectByID(locID);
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

            if (GoToLocationHandler != null)
            {
                GoToLocationHandler(loc);
                return;
            }

            //Adjust downsample so the location fits nicely in the view. The viewer shows volume space, so the size is the volume width.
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
        public static SectionAnnotationsView GetAnnotationsForSection(int SectionNumber) =>
            SectionViewLookup?.Invoke(SectionNumber) ?? cacheSectionAnnotations.Fetch(SectionNumber);

        /// <summary>
        /// Set by a host without a WinForms overlay (Jotunn's <see cref="AnnotationScene"/>) so shared actions and views
        /// find that host's section views. Viking leaves it null and uses the overlay's cache.
        /// </summary>
        public static Func<int, SectionAnnotationsView> SectionViewLookup { get; set; }

        /// <summary>
        /// Set by a host without Viking's viewer form (Jotunn) so shared views that jump to a location (review feed cards,
        /// the structure property sheet's location list) move that host's view. Viking leaves it null.
        /// </summary>
        public static Action<LocationObj> GoToLocationHandler { get; set; }

        /// <summary>
        /// Section-to-volume transform of the section being edited: the Viking viewer's when this overlay is shown,
        /// otherwise the scene host's section (Jotunn) through <see cref="TileLoadEnvironment"/>.
        /// </summary>
        public static IVolumeToSectionTransform ActiveSectionToVolumeTransform
        {
            get
            {
                IVolumeToSectionTransform viewer = _CurrentOverlay?.Parent?.Section?.ActiveSectionToVolumeTransform;
                if (viewer != null)
                    return viewer;

                int sectionNumber = Viking.TileLoadEnvironment.GetSectionNumber?.Invoke() ?? 0;
                if (AnnotationBootstrap.Transforms != null)
                    return AnnotationBootstrap.Transforms.GetSectionToVolumeTransform(sectionNumber);

                throw new InvalidOperationException("No viewer or annotation scene is showing a section.");
            }
        }

        /// <summary>Downsample of the viewer or scene the user is editing in; 1 when neither reports one.</summary>
        public static double ActiveDownsample =>
            _CurrentOverlay?.Parent?.Downsample ?? Viking.TileLoadEnvironment.GetDownsample?.Invoke() ?? 1;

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

        public string[] HelpStrings
        {
            get
            {
                List<string> helpstrings = new();
                if (IsCommandDefault())
                {
                    helpstrings.AddRange(BuildHotkeyHelpStrings());
                }

                helpstrings.AddRange(DefaultKeyHelpStrings());

                if (autoPolygonizeController?.IsEnabled == true)
                {
                    helpstrings.Add("Double-click result polyline: Accept auto polygonalization");
                    helpstrings.Add("Double right-click result polyline: Accept / Reject menu");
                }

                helpstrings.Add("Checkbox \"Auto polygonize circles in view\" turns idle segmentation off");

                return [.. helpstrings];
            }
        }

        protected string[] LastMouseOverHelpStrings = new string[] { };

        public static void GotoLastModifiedLocation()
        {
            Debug.Print("Open Last Modified Location");

            Task task = new(async () =>
            {
                WebAnnotationModel.Objects.LocationObj lastLocation;
                try
                {
                    lastLocation = await WebAnnotationModel.Store.Locations.GetLastModifiedLocation();
                }
                catch (Exception e)
                {
                    // A network or service fault used to die unobserved in this task.
                    Trace.WriteLine("Open Last Modified Location failed: " + e, "WebAnnotation");
                    Viking.UI.State.MainThreadDispatcher.Invoke(() => MessageBox.Show(
                        $"Could not ask the server for your last edited location.\n\nDetails:\n{e.Message}",
                        "Open Last Modified Location", MessageBoxButtons.OK, MessageBoxIcon.Warning));
                    return;
                }

                if (lastLocation is null)
                {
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
        /// LocationCanvasView hits only (no links). Position is volume/world. Null if the section view is not cached yet.
        /// </summary>
        public static List<HitTestResult> GetAnnotations(int sectionNumber, Geometry.Vector2 position)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(sectionNumber);
            if (locView == null)
            {
                _ = GetOrCreateAnnotationsForSectionAsync(sectionNumber);
                return null;
            }

            //Get the overlapping locations, filter out non-location annotations
            return [.. HiddenStructureTypes.ExcludeHits(locView.GetAnnotations(position)).Where(hr => hr.obj is LocationCanvasView)];
        }

        /// <summary>
        /// LocationCanvasView hits on the current section. Use ObjectAtPosition when links or nested overlap views must win.
        /// </summary>
        public List<HitTestResult> GetAnnotations(Geometry.Vector2 position)
        {
            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                _ = GetOrCreateAnnotationsForSectionAsync(CurrentSectionNumber);
                return null;
            }

            //Get the overlapping locations, filter out non-location annotations, the ones Del hid and those of types hidden with the eye
            return [.. HiddenStructureTypes.ExcludeHits(hiddenAnnotations.Exclude(locView.GetAnnotations(position))).Where(hr => hr.obj is LocationCanvasView)];
        }

        /// <summary>
        /// Nearest annotation at the point for hover, cursor, and single-click edit, including links and
        /// ICanvasViewContainer children. Position is volume/world, not screen pixels.
        /// Auto-polygonize rings are returned only when no annotation is hit so hollow
        /// proposals do not block translate/scale on the circle underneath. Double-click
        /// accept/dismiss uses <see cref="IHandleOverlayMouseDoubleClick"/> instead.
        /// </summary>
        public object ObjectAtPosition(Geometry.Vector2 position, out double distance)
        {
            distance = double.MaxValue;

            SectionAnnotationsView locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView == null)
            {
                _ = GetOrCreateAnnotationsForSectionAsync(CurrentSectionNumber);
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

            // A right double-click on a shaded overlap gives the area to one of the two cells; Shift opens the cell's own menu instead.
            if ((button == MouseButtons.Right || button == MouseButtons.Middle) &&
                (Control.ModifierKeys & Keys.Shift) == 0 &&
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
        public List<HitTestResult> GetAnnotations(Rectangle rect)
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
            _Parent.MouseUp += new MouseEventHandler(OnMouseUp);
            _Parent.KeyDown += new KeyEventHandler(OnKeyDown);
            _Parent.KeyUp += new KeyEventHandler(OnKeyUp);

            _Parent.OnPenMove += new Viking.UI.PenEventHandler(OnPenMove);
            _Parent.OnPenEnterRange += new Viking.UI.PenEventHandler(OnPenEnterRange);
            _Parent.OnPenContact += new Viking.UI.PenEventHandler(OnPenContact);
            _Parent.OnPenLeaveContact += new Viking.UI.PenEventHandler(OnPenLeaveContact);
            _Parent.OnPenLeaveRange += new Viking.UI.PenEventHandler(OnPenLeaveRange);
            PenSetupDiscovery.Attach(_Parent);


            _Parent.Camera.PropertyChanged += new System.ComponentModel.PropertyChangedEventHandler(OnCameraPropertyChanged);

            autoPolygonizeController = new AutoCirclePolygonizeController(_Parent, RequestCurrentSectionAnnotationsLoad, hiddenAnnotations);
            cacheSectionAnnotations.EntryEvicted -= OnSectionAnnotationsViewEvicted;
            cacheSectionAnnotations.EntryEvicted += OnSectionAnnotationsViewEvicted;
            if (Global.AnnotationSettings.AutoPolygonizeCircles)
                autoPolygonizeController.SetEnabled(true);

            AnnotationStatusChips.Attach(_Parent);

            // A failed section or region load would otherwise only leave the view empty.
            WebAnnotationModel.gRPC.ServerLoadErrors.Failed -= OnServerLoadFailed;
            WebAnnotationModel.gRPC.ServerLoadErrors.Failed += OnServerLoadFailed;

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
            WebAnnotationModel.gRPC.ServerLoadErrors.Failed -= OnServerLoadFailed;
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
        /// Incremental <see cref="ILocationStore.RefreshSectionLocationsAsync"/> for the current section and loaded adjacent sections.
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

            // Only poll sections already in the annotation cache; region load seeds the watermark first.
            SectionAnnotationsView view = GetAnnotationsForSection(sectionNumber);
            if (view is null)
                return;

            _ = Store.Locations.RefreshSectionLocationsAsync(sectionNumber, locations =>
            {
                if (locations is null || locations.Count == 0)
                    return;
                // Objects already in the store do not raise CollectionChanged; AddLocations is how they enter the canvas.
                view.AddLocations(locations);
                // Poll returns the whole incremental section set; only rows newer than the Review seed floor
                // (or lookback) enter the change feed so a section dump cannot bury the newest-N list.
                ReviewChangeFeedIngress.PushUpsertsFromPoll(locations);
            });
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
                Control.ModifierKeys,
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
                Control.ModifierKeys,
                penContact: true);
            _Parent.Cursor = action.GetCursor();
        }

        /// <summary>False when a non-default command owns input — overlay must not start a competing command.</summary>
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
                    Control.ModifierKeys,
                    penContact,
                    out LocationAction action,
                    out long locationId))
            {
                return false;
            }

            if (!Store.Locations.TryGetObjectByID(locationId, out LocationObj loc) || loc is null)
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

                if (CanContinueLastTrace)
                {
                    OnContinueLastTrace(LastMouseDownCoords);
                }
            }
        }

        protected void OnPenEnterRange(object sender, Viking.UI.PenEventArgs e)
        {
        }

        protected void OnPenLeaveRange(object sender, Viking.UI.PenEventArgs e)
        {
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

        protected void OnPenLeaveContact(object sender, Viking.UI.PenEventArgs e)
        {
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

            PenStrokeActions.AddLoopActions(sender_cmd.Path, CurrentSectionNumber, actions);

            //Offer to create a new structure of each favorite type from the stroke
            PenStrokeActions.AddCreateStructureActions(sender_cmd.Path, CurrentSectionNumber,
                Global.UserFavoriteStructureTypes.Select(id => System.Convert.ToInt64(id)), actions);

            //ActionConfirmationCommand confirm_command = new ActionConfirmationCommand(this.Parent, actions, path.BoundingBox(), () => { return; });
            ActionSelectionCanvasControl confirm_command = ActionSelectionCanvasControl.CreateViews(Parent, [.. actions]);
            _Parent.CurrentCommand = confirm_command;



            /*
            Rectangle bounding_rect = path.BoundingBox();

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

        protected void OnMouseUp(object sender, MouseEventArgs e)
        {
        }

        protected void OnPenPathChanged(object sender, NotifyCollectionChangedEventArgs e)
        {

        }

        protected void OnPenPathCompleted(object sender, Geometry.Vector2[] Path) =>
            /*
* TODO: If the path is a valid shape for the last editted annotation we should continue the last trace. 
if(CanContinueLastTrace)
{
LocationObj lastLoc = Store.Locations.GetCachedObject(Global.LastEditedAnnotationID.Value);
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

        private static string[] DefaultKeyHelpStrings()
        {
            return new string[]
            {
                "F3, Enter or left click on empty tissue: Place a location linked to the last placed one (when that one is on another section)",
                "Tab: Place a new structure with segmentation",
                "F5 Key: Reload section annotations",
                "Back Key: Return to the last placed location",
                "F12: Open Go to Location ID",
                "F11: Open Go to Structure ID",
                "SHIFT + F8: Send the circles in view to auto-polygonize again",
                "Numpad * or SHIFT + 8: Toggle Pen Mode",
                "DEL: Hide the auto-segmentation ring, annotation or link under the mouse for a while (time is in Annotation Preferences) to reach one beneath it; it fades back in",
                "INSERT: Bring back the hidden ring, annotation or link under the mouse now"
            };
        }

        private string[] BuildHotkeyHelpStrings()
        {
            if (Global.UserSettings is null)
                return Array.Empty<string>();

            List<string> hotkeyStrings = new(Global.UserSettings.Shortcuts.Hotkey.Count);
            foreach (Hotkey hkey in Global.UserSettings.Shortcuts.Hotkey)
            {
                string keystr = hkey.BuildModifierString() + hkey.KeyName + ": " + hkey.Action;
                hotkeyStrings.Add(keystr);
            }

            return [.. hotkeyStrings];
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
                    IsValidInput = async (ID, token) => await Store.Structures.GetObjectByID(ID, token) != null,
                    OnGo = id => _ = GoToStructure(id)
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
                    OnFindStructure = async (structureId) =>
                    {
                        var structure = await Store.Structures.GetObjectByID(structureId);
                        if (structure is null)
                        {
                            System.Windows.MessageBox.Show("No structure found with that ID", "Error", System.Windows.MessageBoxButton.OK);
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
                    IsValidInput = async (ID, token) => await Store.Locations.GetObjectByID(ID, token) != null,
                    OnGo = id => _ = GoToLocation(id)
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
        /// Runs the overlay's own action for a key that <see cref="OverlayHotkeys.IsReserved"/> accepted.
        /// Called only from <see cref="OnKeyDown"/>, which skips the user settings shortcuts afterwards.
        /// </summary>
        private void OnReservedKeyDown(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Tab:
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    StartNewStructureSegmentation();
                    return;
                //Refresh the annotations on F5
                case Keys.F5:
                    ResetAnnotations();
                    return;
                case Keys.F3:
                case Keys.Enter:
                    OnContinueLastTrace();
                    return;
                case Keys.F6:
                    UI.Forms.SelectStructureTypeForm StructureIDChoiceForm = new();
                    Annotation.ViewModels.FavoriteStructureIDsViewModel favorite_view_model = new(Global.UserFavoriteStructureTypes);
                    StructureIDChoiceForm.DataContext = favorite_view_model;
                    System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(StructureIDChoiceForm);
                    StructureIDChoiceForm.Show();
                    return;
                // Shift+F8: send every circle in view to auto-segmentation again, discarding what is shown for this section.
                case Keys.F8:
                    autoPolygonizeController?.ResubmitVisible();
                    return;
                case Keys.F7:
                    WPF.Forms.StructureTypeManagementForm StructureTypeManagementForm = new()
                    {
                        DataContext = Store.StructureTypes
                    };
                    System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(StructureTypeManagementForm);
                    StructureTypeManagementForm.Show();
                    return;
                case Keys.Delete:
                    e.Handled = true;
                    HideAnnotationUnderMouse();
                    return;
                case Keys.Insert:
                    e.Handled = true;
                    RestoreAnnotationUnderMouse();
                    return;
                case Keys.Back:
                    if (Global.LastEditedAnnotationID.HasValue)
                        _ = GoToLocation(Global.LastEditedAnnotationID.Value, keepLastEdited: true);
                    else
                        GotoLastModifiedLocation();
                    return;
                // Ctrl+Z: undo the last recorded annotation edit, unless another command (drag, pen stroke) is active.
                case Keys.Z:
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    if (IsCommandDefault())
                        UndoManager.UndoLast();
                    return;
                // Pen Mode toggle: main-keyboard * (Shift+8) and numpad *.
                case Keys.Multiply:
                case Keys.D8:
                    e.Handled = true;
                    e.SuppressKeyPress = true;
                    AnnotationMenu.OnPenMode(sender, EventArgs.Empty);
                    return;
            }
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

            // An auto-segmentation ring is drawn over the annotations, so a ring under the mouse goes first.
            TimeSpan hideFor = TimeSpan.FromSeconds(Global.AnnotationSettings.HideAnnotationSeconds);
            if (autoPolygonizeController?.TryHideProposalAt(MouseWorldPosition, hideFor) == true)
            {
                ScheduleHiddenAnnotationRedraw();
                return;
            }

            if (!TryGetAnnotationsUnderMouse(out SectionAnnotationsView _, out List<HitTestResult> hits, out Geometry.Vector2 mouse))
                return;

            object target = hiddenAnnotations.PickToHide(hits, CurrentSectionNumber, mouse);
            if (target is null || !hiddenAnnotations.Hide(target, hideFor))
                return;

            Trace.WriteLine($"Hid {TemporarilyHiddenAnnotations.KeyOf(target)} for {Global.AnnotationSettings.HideAnnotationSeconds} s");
            ScheduleHiddenAnnotationRedraw();
            _Parent.Invalidate();
        }

        /// <summary>Insert: brings back the hidden annotation under the mouse before its time runs out.</summary>
        private void RestoreAnnotationUnderMouse()
        {
            if (!IsCommandDefault())
                return;

            if (autoPolygonizeController?.TryRestoreProposalAt(MouseWorldPosition) == true)
            {
                ScheduleHiddenAnnotationRedraw();
                return;
            }

            if (!TryGetAnnotationsUnderMouse(out SectionAnnotationsView locView, out List<HitTestResult> hits, out Geometry.Vector2 mouse))
                return;

            // A hidden marker outside its polygon's outline leaves the polygon unhit, so also take locations by bounding box
            IEnumerable<IOverlappedLinkHost> markerHosts = locView.GetAnnotations(new Rectangle(mouse, 0)).Select(h => h.obj).OfType<IOverlappedLinkHost>();
            object target = hiddenAnnotations.PickToRestore(hits, mouse, markerHosts);
            if (target is null || !hiddenAnnotations.Restore(target))
                return;

            Trace.WriteLine($"Restored {TemporarilyHiddenAnnotations.KeyOf(target)}");
            ScheduleHiddenAnnotationRedraw();
            _Parent.Invalidate();
        }

        /// <summary>
        /// Every annotation hit at the mouse on the current section, including hidden ones, and the mouse position (volume
        /// space) used. False while the section's annotations are still loading.
        /// </summary>
        private bool TryGetAnnotationsUnderMouse(out SectionAnnotationsView locView, out List<HitTestResult> hits, out Geometry.Vector2 mouse)
        {
            hits = null;
            mouse = MouseWorldPosition;
            locView = GetAnnotationsForSection(CurrentSectionNumber);
            if (locView is null)
                return false;

            hits = locView.GetAnnotations(mouse);
            return true;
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

        protected void OnKeyDown(object sender, KeyEventArgs e)
        {
            // Keys the overlay owns never reach the user settings shortcuts (see OverlayHotkeys).
            if (OverlayHotkeys.IsReserved(e.KeyData))
            {
                OnReservedKeyDown(sender, e);
                return;
            }

            switch (e.KeyCode)
            {
                case Keys.ShiftKey:
                case Keys.ControlKey:
                    //TODO: Track if the last input was from pen or mouse and update accordingly
                    if(IsCommandDefault())
                        UpdateMouseCursor();
                    break;
                case Keys.F12:
                    OpenGotoLocationForm();
                    break;
                case Keys.F11:
                    OpenGotoStructureForm();
                    break;
            }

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
                            // SetValueToUsername="1" is the schema's spelling of Value="@Username" (q000973).
                            OnToggleStructureTag(tagStructureAction.Tag, tagStructureAction.SetValueToUsername ? "@Username" : tagStructureAction.Value);

                            return;
                        }

                        ToggleLocationTagCommandAction tagLocationAction = Global.UserSettings.Actions.ToggleLocationTagCommandAction.FirstOrDefault(action => action.Name == h.Action);
                        if (tagLocationAction != null)
                        {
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

        protected void OnKeyUp(object sender, KeyEventArgs e)
        {
            switch (e.KeyCode)
            {
                case Keys.Space:
                    RequestCurrentSectionAnnotationsLoad();
                    InvalidateParent();

                    break;
                case Keys.ControlKey:
                    UpdateMouseCursor();
                    break;
                case Keys.ShiftKey:
                    UpdateMouseCursor();
                    break;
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

        protected void OnCreateStructure(long TypeID, IEnumerable<string> attributes, LocationType AnnotationType, bool startedByHotkey = false) =>
            _ = OnCreateStructureAsync(TypeID, attributes, AnnotationType, startedByHotkey);

        protected async Task OnCreateStructureAsync(long TypeID, IEnumerable<string> attributes, LocationType AnnotationType, bool startedByHotkey = false)
        {
            if (!Store.StructureTypes.TryGetObjectByID(TypeID, out StructureTypeObj typeObj) || typeObj == null)
            {
                Trace.WriteLine("Could not find hotkey ID for type: " + TypeID.ToString());
                return;
            }

            if (typeObj.Obsolete)
            {
                // Obsolete types stay on existing structures but are not used for new ones (review q002050).
                string message = $"The structure type {typeObj.Name} is obsolete, so new structures cannot use it. Choose another type.";
                Trace.WriteLine(message);
                System.Windows.Forms.MessageBox.Show(Parent, message, "Obsolete structure type", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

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
                        await newStruct.ToggleAttribute(attrib);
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

                                    newLocation.TypeCode = LocationType.CIRCLE;
                                    // The user sized the circle in volume space; the mosaic circle is mapped from it.
                                    LocationActions.UpdateCircleLocationCallback(Parent, newLocation,
                                        Parent.Volume.GetSectionToVolumeTransform(Parent.Section.Number), worldPos, radius);
                                    newLocation.Width = null;

                                    if(SaveToStore) { _ = SaveLocationsWithMessageBoxOnError(); } })});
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
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, cmd.PenInput.SimplifiedPath, LineWidth, SaveToStore); }) });
            }
            else
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceOpenCurveCommand), new object[] { Parent, typecolor, origin,  LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, points, LineWidth, SaveToStore); }) });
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
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, points, LineWidth, SaveToStore); }) });
            }
            else
            {
                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, points, LineWidth, SaveToStore); }) });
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
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, points, null, SaveToStore); }) });
            }
            else
            {


                Parent.CommandQueue.EnqueueCommand(typeof(PlaceClosedCurveCommand), new object[] { Parent, typecolor, origin, LineWidth,
                                                            new ControlPointCommandBase.OnCommandSuccess((object sender, Geometry.Vector2[] points) => {
                                                                    newLocation.TypeCode = typecode;
                                                                    PlaceFromVolume(Parent, newLocation, points, null, SaveToStore); }) });
            }
        }

        /// <summary>
        /// Gives a location being placed the control points (and line width) the user drew in volume space, mapped back to
        /// mosaic by the inverse owner (<see cref="Viking.VolumeModel.LocationObjExtensions.SetShapeFromPointsInVolume"/>),
        /// and saves when <paramref name="saveToStore"/>. When a point cannot be mapped the user is told why, nothing is saved
        /// and the rest of the placement (structure creation, linking) is dropped from the command queue.
        /// </summary>
        /// <param name="volumeWidth">The width the placement command drew, in volume units; null for shapes without one.</param>
        private static void PlaceFromVolume(Viking.UI.Controls.SectionViewerControl Parent, LocationObj newLocation, Geometry.Vector2[] points, double? volumeWidth, bool saveToStore)
        {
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

            if (saveToStore)
                _ = SaveLocationsWithMessageBoxOnError();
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
            _ = ContinueLastTraceAsync(WorldPos);
        }

        private async Task ContinueLastTraceAsync(Geometry.Vector2 WorldPos)
        {
            if (!Global.LastEditedAnnotationID.HasValue)
            {
                return;
            }

            LocationObj lastLoc = await Store.Locations.GetObjectByID(Global.LastEditedAnnotationID.Value);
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
                    bool stillQueued = _requestedSectionNumbers.Remove(s);
                    _loadingSectionNumbers.Remove(s);
                    _sectionLoadTarget.Remove(s);
                    if (_sectionAnnotationLoadBySection.TryGetValue(s, out var cts))
                    {
                        cts.Cancel();
                        _sectionAnnotationLoadBySection.Remove(s);
                        if (stillQueued)
                            cts.Dispose();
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

            // A section whose view does not exist yet has nothing drawn to check; start building it and stop here.
            SectionAnnotationsView sectionView = cacheSectionAnnotations.Fetch(section);
            if (sectionView is null)
            {
                _ = GetOrCreateAnnotationsForSectionAsync(section);
                return;
            }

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
                    if (!changedSections.Contains((int)locNewObj.Section))
                    {
                        changedSections.Add((int)locNewObj.Section);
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
                    Store.Locations.TryGetObjectByID(locLink.A, out LocationObj locA);
                    Store.Locations.TryGetObjectByID(locLink.B, out LocationObj locB);

                    if (locA != null && !changedSections.Contains((int)locA.Section))
                    {
                        changedSections.Add((int)locA.Section);
                    }

                    if (locB != null && !changedSections.Contains((int)locB.Section))
                    {
                        changedSections.Add((int)locB.Section);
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
            ReviewChangeFeedIngress.PushLocationStoreChange(e);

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
                SectionAnnotationsView SLVModel = GetAnnotationsForSection(section);
                SLVModel?.OnLocationsStoreChanged(sender, e);
            }

            foreach (int section in AdjacentSections)
            {
                if (!changedSections.Contains(section))
                {
                    SectionAnnotationsView SLVModel = GetAnnotationsForSection(section);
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
            SortedSet<int> changedSections = ChangedSectionsInLocationLinkCollection(e);
            if (LocationLinkCollectionHasUnresolvedEndpoint(e))
                AddVisibleSectionsForUnresolvedLinks(changedSections);

            foreach (int section in changedSections)
            {
                SectionAnnotationsView SLVModel = GetAnnotationsForSection(section);
                SLVModel?.OnLocationLinksStoreChanged(sender, e);
            }
        }

        /// <summary>
        /// True when a link arrived before one or both endpoints are in the location store.
        /// Those links cannot be routed by section Z until the locations exist.
        /// </summary>
        private static bool LocationLinkCollectionHasUnresolvedEndpoint(NotifyCollectionChangedEventArgs e)
        {
            return LinkListHasUnresolvedEndpoint(e.NewItems) || LinkListHasUnresolvedEndpoint(e.OldItems);
        }

        private static bool LinkListHasUnresolvedEndpoint(System.Collections.IList listObjs)
        {
            if (listObjs == null)
                return false;

            for (int iObj = 0; iObj < listObjs.Count; iObj++)
            {
                if (listObjs[iObj] is not LocationLinkObj locLink)
                    continue;

                Store.Locations.TryGetObjectByID(locLink.A, out LocationObj locA);
                Store.Locations.TryGetObjectByID(locLink.B, out LocationObj locB);
                if (locA == null || locB == null)
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Deliver unresolved links to the section on screen (and its references) so they can be held.
        /// </summary>
        private void AddVisibleSectionsForUnresolvedLinks(SortedSet<int> changedSections)
        {
            if (_Parent?.Section == null)
                return;

            changedSections.Add(_Parent.Section.Number);
            Viking.VolumeModel.Section above = _Parent.Section.ReferenceSectionAbove;
            Viking.VolumeModel.Section below = _Parent.Section.ReferenceSectionBelow;
            if (above != null)
                changedSections.Add(above.Number);
            if (below != null)
                changedSections.Add(below.Number);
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

        private Rectangle LastVisibleWorldBounds;
        private double LastCameraDownsample;

        /// <summary>
        /// Visible world bounds and downsample the last time annotations were loaded.
        /// Used to avoid reloading on every zoom/pan; we only reload when visible area changes or magnification changes by a factor of 2.
        /// </summary>
        private Rectangle? LastLoadVisibleWorldBounds;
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
            Rectangle bounds = Parent.Scene.VisibleWorldBounds;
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
        protected async Task LoadSectionAnnotationsForSection(int sectionNumber, CancellationToken token)
        {
            if (Parent?.Scene is null)
                return;
            SectionAnnotationsView sectionAnnotations = await GetOrCreateAnnotationsForSectionAsync(sectionNumber).ConfigureAwait(false);
            if (sectionAnnotations is null)
                return;
            try
            {
                await sectionAnnotations.LoadAnnotationsInRegion(Parent.Scene, token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }

            if (!token.IsCancellationRequested && sectionNumber == _currentSectionNumber && Parent?.Scene != null)
            {
                Rectangle bounds = Parent.Scene.VisibleWorldBounds;
                double downsample = Parent.Camera.Downsample;
                Parent.BeginInvoke(new System.Action(() =>
                {
                    if (Parent?.Scene != null && sectionNumber == _currentSectionNumber)
                    {
                        LastLoadVisibleWorldBounds = bounds;
                        LastLoadDownsample = downsample;
                    }
                }));
            }
        }

        /// <summary>
        /// Add a section to the requested set and signal the worker. Worker picks by min distance from current Z.
        /// Re-request of an equivalent in-flight or queued load is a no-op. A changed camera replaces the CTS so the in-flight region RPC cancels.
        /// </summary>
        private void RequestSectionAnnotationsLoad(int sectionNumber)
        {
            if (Parent?.Scene is null || sectionNumber <= 0)
                return;
            Rectangle bounds = Parent.Scene.VisibleWorldBounds;
            double downsample = Parent.Camera.Downsample;
            lock (_sectionAnnotationLoadLock)
            {
                bool queued = _requestedSectionNumbers.Contains(sectionNumber);
                bool hasLiveCts = _sectionAnnotationLoadBySection.TryGetValue(sectionNumber, out var cts)
                    && cts != null
                    && !cts.IsCancellationRequested;

                if (hasLiveCts
                    && _sectionLoadTarget.TryGetValue(sectionNumber, out var previous)
                    && previous.Bounds == bounds
                    && previous.Downsample == downsample)
                {
                    return;
                }

                _sectionLoadTarget[sectionNumber] = (bounds, downsample);

                if (queued)
                    return;

                if (hasLiveCts)
                    cts.Cancel();

                cts = new CancellationTokenSource();
                _sectionAnnotationLoadBySection[sectionNumber] = cts;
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
                CancellationTokenSource sectionCts;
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
                    sectionCts = _sectionAnnotationLoadBySection[best];
                    sectionToken = sectionCts.Token;
                    sectionToLoad = best;
                }

                try
                {
                    await LoadSectionAnnotationsForSection(sectionToLoad, sectionToken);

                    if (sectionToLoad == _currentSectionNumber && !sectionToken.IsCancellationRequested)
                    {
                        try
                        {
                            _ = Task.Factory.StartNew(() => Store.Locations.FreeExcessSections(Global.NumSectionsInMemory, Global.NumSectionsLoading), sectionToken);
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
                        if (!_sectionAnnotationLoadBySection.TryGetValue(sectionToLoad, out var live) || !ReferenceEquals(live, sectionCts))
                            sectionCts.Dispose();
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

            Rectangle Bounds = scene.VisibleWorldBounds;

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
            SectionAnnotationsView currentSectionAnnotations = GetAnnotationsForSection(_Parent.Section.Number);
            if (currentSectionAnnotations is null)
            {
                _ = GetOrCreateAnnotationsForSectionAsync(_Parent.Section.Number);
                return;
            }

            int SectionNumber = _Parent.Section.Number;

            float Time = (float)TimeSpan.FromTicks(DateTime.Now.Ticks - DateTime.Today.Ticks).TotalSeconds;
            //            Debug.WriteLine("Time: " + Time.ToString()); 

            DeviceStateManager.SetDepthStencilValue(graphicsDevice, StartingStencilValue);

            // While a pen stroke retraces a cell its child structures are hidden so they do not obscure the contour.
            ISet<long>? hiddenStructures = (_Parent.CurrentCommand as AnnotationOverlayPenFreeDrawCommandV2)?.HiddenStructureIDs;

            ICollection<LocationCanvasView> Locations = currentSectionAnnotations.GetLocations(scene.VisibleWorldBounds);
            List<LocationCanvasView> listLocationsToDraw = hiddenAnnotations.VisibleToDraw(HiddenStructureTypes.ExcludeLocations(HiddenStructures.ExcludeLocations(FindVisibleLocations(Locations, scene), hiddenStructures)));
            ICollection<LocationCanvasView> RefLocations = currentSectionAnnotations.AdjacentLocationsNotOverlappedInRegion(Bounds);
            List<LocationCanvasView> listVisibleNonOverlappingLocationsOnAdjacentSections = hiddenAnnotations.VisibleToDraw(HiddenStructureTypes.ExcludeLocations(HiddenStructures.ExcludeLocations(FindVisibleAdjacentLocations(RefLocations, scene), hiddenStructures))); //Find the locations on the adjacent sections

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
                locationId => Store.Locations.TryGetObjectByID(locationId, out LocationObj linkEnd) ? linkEnd?.ParentID : null),
                locationId => Store.Locations.TryGetObjectByID(locationId, out LocationObj linkEnd) ? linkEnd?.Parent?.TypeID : null));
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
                structureId => Store.Structures.TryGetObjectByID(structureId, out StructureObj structure) ? structure?.TypeID : null));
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
                _Parent.Invalidate();

            DrawLocationLabels(listLocationsToDraw, scene);

            DrawLocationLabels(listVisibleNonOverlappingLocationsOnAdjacentSections, scene);

            // A label easing to a new placement needs the following frames until it lands; then the viewer goes idle.
            if (StructureLabelsBase.TakeAnimatingFrame())
                _Parent.Invalidate();

            // Where two cells' outlines overlap (they should not), checkered in both cells' colors.
            cellOverlap ??= new WebAnnotation.UI.CellOverlap.CellOverlapOverlay();
            cellOverlap.Update(
                listLocationsToDraw.Select(view => Store.Locations.TryGetObjectByID(view.ID, out LocationObj location) ? location : null).Where(location => location is not null),
                _Parent.Section.ActiveSectionToVolumeTransform);
            cellOverlap.Draw(graphicsDevice, scene);

            autoPolygonizeController?.Draw(graphicsDevice, scene);

            // Time-based like the shimmer: ask for the next frame until the animation ends.
            if (flagFeedback.Draw(_Parent.spriteBatch, scene))
                _Parent.Invalidate();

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

        /// <summary>The mouse position in volume (world) coordinates, for menus built where the user clicked.</summary>
        internal Geometry.Vector2 MouseWorldPosition
        {
            get
            {
                System.Drawing.Point clientPoint = _Parent.PointToClient(System.Windows.Forms.Control.MousePosition);
                return _Parent.ScreenToWorld(clientPoint.X, clientPoint.Y);
            }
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

        private static List<LocationCanvasView> FindVisibleLocations(IEnumerable<LocationCanvasView> locations, VikingXNA.Scene scene) => [.. locations.Where(l => l != null && l.Parent != null && l.Parent.Type != null && l.IsVisible(scene))];

        private static List<LocationCanvasView> FindVisibleAdjacentLocations(IEnumerable<LocationCanvasView> locations, VikingXNA.Scene scene) => [.. locations.Where(l => l != null && l.Parent != null && l.Parent.Type != null && l.IsVisible(scene))];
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
