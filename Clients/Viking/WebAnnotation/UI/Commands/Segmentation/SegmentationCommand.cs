using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Configuration;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.Common;
using Viking.UI;
using Viking.UI.Controls;
using Viking.VolumeModel;
using VikingXNA;
using VikingXNAGraphics;
using VikingXNAWinForms;
using WebAnnotation;
using WebAnnotation.UI;
using WebAnnotationModel;
using WebAnnotation.ViewModel;
using SegmentationServiceTypes = Viking.gRPC.SegmentationServiceTypes.V1;
using Viking.Services.Grpc;
using WebAnnotation.UI.AutoPolygonize;

using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// RETIRED: replaced by <see cref="SegmentationPaintCommand"/>, which no caller starts any more. Kept for now because
    /// <see cref="SegmentationPaintCommand"/> derives from it and shares its request, polygonizing and accept code.
    /// Interactive segmentation command that uses AI (SAM2) to segment images based on user-placed points.
    /// Users place foreground (blue) and background (red) points, and the system generates a segmentation mask
    /// via gRPC, which can then be converted to a polygon annotation.
    /// </summary>
    internal class SegmentationCommand : AnnotationCommandBase, IHelp, IObservableHelp
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Segment";

        #region Constants
        /// <summary>
        /// Colour of foreground prompts (points, and the paint brush's paint and ring). Blue, not green: green and the red
        /// background prompts look alike under deuteranopia and protanopia, and green paint vanished on an orange proposal.
        /// </summary>
        internal static readonly Color ForegroundPromptColor = Color.DodgerBlue;

        private const int DEFAULT_DEBOUNCE_MS = 500;

        /// <summary>
        /// Screen-pixel width of the resegment preview outline. World width is this times
        /// <c>Parent.Downsample</c> so a rebuilt ring stays the same size on screen.
        /// Four times the previous two-pixel stroke, which was too thin to see.
        /// </summary>
        private const double PreviewRingWidthPixels = 8.0;
        #endregion

        #region Fields
        // Point collections
        private readonly List<Geometry.Vector2> foregroundPoints = [];

        /// <summary>
        /// The box the command was started with (the square inscribed in a circle), sent with every request
        /// for the life of the command. Clicks the user adds or removes change the points but not the box:
        /// the circle it was drawn from has not changed.
        /// </summary>
        private IReadOnlyList<SegmentationSeed> startingBoxes = [];
        private readonly List<Geometry.Vector2> backgroundPoints = [];

        /// <summary>
        /// The other structures' circles, polygons and lines derived for the current view, sent as background
        /// shapes with every request. Replaced whenever the view changes. Neighbours reach the server only this way:
        /// every entry in <see cref="backgroundPoints"/> is a click the user placed.
        /// </summary>
        private SegmentationBackgroundShapes? derivedBackgroundShapes;

        /// <summary>
        /// Which annotations (id and last change) <see cref="derivedBackgroundShapes"/> was built from, folded into the
        /// prompt signature so a settled pan that brings a neighbour into or out of view resubmits.
        /// </summary>
        private string derivedBackgroundShapesKey = string.Empty;

        /// <summary>
        /// The painted background a subclass supplies through <see cref="SetPromptMasks"/>, sent as BACKGROUND mask tiles with
        /// every request; null when nothing is painted as background.
        /// </summary>
        private SegmentationMaskUnion? paintedBackgroundMask;

        // Monographics views for rendering
        private PointSetView foregroundPointsView;
        private PointSetView backgroundPointsView;
        private TextureOverlayView maskOverlayView;
        private readonly List<SolidPolygonView> segmentPolygonViews = [];
        private readonly List<CurveView> segmentPolygonRingViews = [];
        private SolidPolygonView hoveredPolygonView;

        private readonly SegmentationViewportSession viewportSession;

        // Segmentation state
        private byte[] currentMaskData;
        private Texture2D maskTexture;
        private int maskWidth;
        private int maskHeight;
        private Polygon selectedPolygon; // Track the polygon clicked for finalization
        private SegmentationServiceTypes.SegmentationResponse lastSegmentationResponse;

        /// <summary>
        /// Prompt snapshots that produced <see cref="lastSegmentationResponse"/>. A settings-driven
        /// repolygonize must restrict the mask to the same clicked blobs and keep the same holes,
        /// even if the live lists changed since. UI thread only.
        /// </summary>
        private IReadOnlyList<Geometry.Vector2> lastSegmentationForeground = [];
        private IReadOnlyList<Geometry.Vector2> lastSegmentationBackground = [];
        private readonly SegmentationRequestCoalescer requestCoalescer = new();
        private CancellationTokenSource processResponseCts;

        // Pan/zoom tracking
        private Geometry.Rectangle lastViewBounds;
        private PanZoomDebouncer panZoomDebouncer;

        /// <summary>
        /// <see cref="SegmentationCameraPolicy.PromptSignature"/> of the prompts in the newest request, or null
        /// when that request returned nothing. Lets a settled pan skip a resubmit whose answer cannot change.
        /// </summary>
        private string? lastSentPrompts;

        // Rendering
        private readonly Color maskColor = new(255, 128, 0, 128); // Orange with transparency

        // Configuration 
        private readonly int debounceMs;

        // Structure type for created annotations
        //private readonly StructureTypeObj structureType;

        /// <summary>
        /// When set, OnActivate and pan/zoom fill avoid marks from other structures in view
        /// (any type except this location, this structure, and this structure's child structures
        /// at any depth). The numeric type id is only a
        /// flag that auto-background is wanted; it is not used as a type filter.
        /// </summary>
        private readonly long? structureTypeIdForBackgroundPoints;

        /// <summary>
        /// Location being converted must not receive an avoid (background) mark; those marks are for other annotations in view.
        /// </summary>
        private readonly long? locationIdToExcludeFromBackgroundPoints;

        /// <summary>
        /// Adjacent-section members of the same structure sit on the selected circle's center.
        /// They must not get an avoid mark or SAM2 sees a red+blue stack at the same pixel.
        /// </summary>
        private readonly long? structureIdToExcludeFromBackgroundPoints;

        /// <summary>
        /// Volume polygon to save when Escape is pressed before a mask arrives.
        /// Null for resegment and circle-to-polygon, which still cancel without saving.
        /// </summary>
        private readonly Polygon? placementFallback;

        /// <summary>True after a mask click or Escape placement so a late mask cannot save again.</summary>
        private bool placementFinished;

        /// <summary>Cancels the in-flight SegmentImage so Escape can place the fallback before a late mask arrives.</summary>
        private CancellationTokenSource segmentRequestCts = new();

        private SegmentationPenButtons? penButtons;
        private PenCancelButton? cancelButton;

        /// <summary>
        /// True shows accept, skip and cancel buttons down the right edge for pen use. Skip appears only when the
        /// command was given a <c>placementFallback</c> to place. Set before the command is queued; used by the linked
        /// annotation drag, where the user can step past segmentation and keep the polygon as dragged.
        /// </summary>
        public bool ShowPenButtons { get; set; }

        private bool PenButtonsIncludeSkip => placementFallback is not null;

        /// <summary>
        /// False hides the red X, the pen buttons and the brush outline, so only the prompt and the result are drawn. The clip
        /// recorder's <c>segment</c> step sets it (<see cref="SegmentationDemo"/>).
        /// </summary>
        internal bool ShowControls { get; set; } = true;

        /// <summary>Raised with <see cref="OnRequestSettled"/>'s argument, after it, on the UI thread.</summary>
        internal event Action<bool>? RequestSettled;

        /// <summary>True for a command that offers the resubmit and clear-mask pen buttons (the paint command).</summary>
        protected virtual bool PenButtonsIncludePaintActions => false;

        /// <summary>
        /// When true, new prompts given while a request is running cancel it and are sent at once, instead of waiting for its
        /// answer: the answer would be for prompts that no longer stand. The paint command sets it, since one stale request on a
        /// large object can run for minutes while the user goes on painting.
        /// </summary>
        protected virtual bool NewPromptsSupersedeRequest => false;

        /// <summary>The session that captures and uploads this command's tiles, so a subclass can prefetch through it.</summary>
        protected SegmentationViewportSession ViewportSession => viewportSession;

        /// <summary>
        /// Set to the segmented polygon if the command completes successfully
        /// </summary>
        public Polygon Output
        {
            get;
            private set;
        }
        #endregion

        #region Help Strings
        /// <summary>The prompt gestures: points, finalizing and deleting points.</summary>
        public static readonly HelpEntry[] MouseHelp =
        [
            HelpEntry.For(HelpInput.LeftClick, "Add foreground point (blue)"),
            HelpEntry.For(HelpInput.LeftDoubleClick, "Finalize and create annotation", where: "on a blue point"),
            HelpEntry.For(HelpInput.MiddleClick, "Remove nearest point"),
            HelpEntry.For(HelpInput.RightClick, "Add background point (red)"),
            HelpEntry.For(HelpInput.LeftClick, "Delete foreground point", HelpModifiers.Ctrl),
            HelpEntry.For(HelpInput.RightClick, "Delete background point", HelpModifiers.Ctrl),
            HelpEntry.For(HelpInput.LeftDrag, "Delete foreground points under cursor", HelpModifiers.Ctrl),
            HelpEntry.For(HelpInput.RightDrag, "Delete background points under cursor", HelpModifiers.Ctrl),
        ];

        public HelpEntry[] Help => [.. MouseHelp, .. PenHelp, .. KeyHelp];

        public ObservableCollection<HelpEntry> ObservableHelp => new(Help);

        /// <summary>True when Escape places the dragged polygon (<see cref="placementFallback"/>) instead of cancelling.</summary>
        protected bool HasPlacementFallback => placementFallback is not null;

        private KeyBinding[]? _segmentationKeyTable;

        /// <summary>
        /// Escape places <see cref="placementFallback"/> and leaves the command queue intact; callers that passed no fallback
        /// keep the default cancel, which clears the queue. Debug builds also request a segmentation on Enter.
        /// </summary>
        protected override IReadOnlyList<KeyBinding> KeyTable => _segmentationKeyTable ??=
        [
            KeyBinding.Do(HelpEntry.For(HelpInput.Escape, "Place the dragged polygon without waiting"), _ => AcceptPlacementFallback(),
                when: () => HasPlacementFallback),
#if DEBUG
            KeyBinding.Do(HelpEntry.For(HelpInput.Enter, "Request a segmentation (debug build)"), e => _ = RequestSegmentation()),
#endif
            .. DefaultKeyTable,
        ];


        /// <summary>
        /// Return the approved polygon
        /// </summary>
        /// <param name="output"></param>
        public delegate void OnCommandSuccess(Polygon output);
        private readonly OnCommandSuccess success_callback;

        /// <summary>
        /// Invoked from <see cref="OnDeactivate"/> when the command ends without a successful
        /// accept (Escape / queue clear). Not called after <see cref="Execute"/> or
        /// <see cref="AcceptPlacementFallback"/>, which set <see cref="placementFinished"/> first.
        /// </summary>
        private readonly Action? onAbandoned;

        #endregion

        /// <summary>
        /// True while upload or a coalesced SegmentImage attempt is in flight.
        /// Status chips use this for Seg Busy.
        /// </summary>
        internal bool IsBusy => requestCoalescer.IsBusy || viewportSession.IsUploading;

        /// <summary>
        /// Count of server responses being decoded and polygonized. Separate from <see cref="IsBusy"/>
        /// because the coalescer is released as soon as the RPC returns, while polygonizing a large mask
        /// can take seconds more; without this the status chip reads ready before any outline exists.
        /// </summary>
        private int processingResponses;

        /// <summary>
        /// True while a segmentation response is being converted into outlines. Status chips show Seg Processing.
        /// </summary>
        internal bool IsProcessingResults => Volatile.Read(ref processingResponses) > 0;

        /// <summary>
        /// Called on the UI thread when a request has an outcome the user sees: <paramref name="answered"/> true once the answer's
        /// outlines are shown, false once a failure (an error, a timeout, an empty mask, no service) has been reported on the status
        /// bar. Not called for a request superseded or cancelled by newer prompts, nor after the command ended. Resegment's paint
        /// command uses it to remove the pending mask (<see cref="ResegmentPendingView"/>). Does nothing here.
        /// </summary>
        protected virtual void OnRequestSettled(bool answered)
        {
        }

        /// <summary>
        /// Reports a failed or empty request on the status bar (<see cref="SegmentationUserFeedback.NotifySkip"/>), then posts
        /// <see cref="OnRequestSettled"/>(false) to the UI thread. Safe from any thread.
        /// </summary>
        private void NotifyRequestFailed(SegmentationSkipKind kind, string? detail = null)
        {
            SegmentationUserFeedback.NotifySkip(Parent, kind, detail);
            Viking.UI.State.MainThreadDispatcher?.BeginInvoke(new Action(() =>
            {
                if (!IsFinished)
                {
                    OnRequestSettled(false);
                    RequestSettled?.Invoke(false);
                }
            }));
        }

        #region Constructor
        public SegmentationCommand(SectionViewerControl parent,
            OnCommandSuccess? success_callback = null,
            IGrpcChannelManager? grpcChannelManager = null,
            long? structureTypeId = null,
            long? excludeLocationId = null,
            long? excludeStructureId = null,
            Polygon? placementFallback = null,
            Action? onAbandoned = null) : base(parent)
        {
            this.success_callback = success_callback;
            this.placementFallback = placementFallback;
            this.onAbandoned = onAbandoned;

            // Load configuration from AppSettings
            debounceMs = int.TryParse(ConfigurationManager.AppSettings["SegmentationDebounceMs"], out var ms) ? ms : DEFAULT_DEBOUNCE_MS;

            Parent.Cursor = Cursors.Cross;

            viewportSession = new SegmentationViewportSession(parent, grpcChannelManager);

            structureTypeIdForBackgroundPoints = structureTypeId;
            locationIdToExcludeFromBackgroundPoints = excludeLocationId;
            structureIdToExcludeFromBackgroundPoints = excludeStructureId;
        }

        /// <summary>
        /// Constructor that accepts initial foreground and background points for automated segmentation.
        /// <paramref name="placementFallback"/> is the dragged volume polygon Escape saves when the mask has not arrived.
        /// <paramref name="startingBoxes"/> are volume-space boxes sent as the foreground Feature's mask (<c>foreground_feature.mask</c>) with every request,
        /// for example a circle's disc (see <see cref="CircleSegmentationPrompts.TryCreateStartingPrompt"/>).
        /// <paramref name="onAbandoned"/> runs when the command deactivates without accepting a mask.
        /// </summary>
        public SegmentationCommand(SectionViewerControl parent,
            IEnumerable<Geometry.Vector2> initialForegroundPoints,
            IEnumerable<Geometry.Vector2> initialBackgroundPoints,
            OnCommandSuccess? success_callback = null,
            IGrpcChannelManager? grpcChannelManager = null,
            long? structureTypeId = null,
            long? excludeLocationId = null,
            long? excludeStructureId = null,
            Polygon? placementFallback = null,
            IReadOnlyList<SegmentationSeed>? startingBoxes = null,
            Action? onAbandoned = null) : this(parent, success_callback, grpcChannelManager, structureTypeId, excludeLocationId, excludeStructureId, placementFallback, onAbandoned)
        {
            this.startingBoxes = startingBoxes ?? [];
            // Populate initial points
            if (initialForegroundPoints != null)
            {
                foregroundPoints.AddRange(initialForegroundPoints);
            }
            if (initialBackgroundPoints != null)
            {
                backgroundPoints.AddRange(initialBackgroundPoints);
            }
        }

        /// <summary>
        /// Background shapes for every visible annotation that is not this location or this structure (nor a child
        /// structure of it). Called from OnActivate and after the view settles. Same filter as auto-polygonize. No
        /// background clicks are derived from them.
        /// </summary>
        private void AddBackgroundShapesFromOtherStructures(VikingXNA.Scene scene)
        {
            var sectionAnnotations = AnnotationOverlay.GetOrCreateAnnotationsForSection(Parent.Section.Number);
            if (sectionAnnotations is null)
                return;

            List<LocationObj> visible = [.. sectionAnnotations.GetLocations(scene.VisibleWorldBounds)
                .Where(loc => loc is not null && loc.IsVisible(scene))
                .Select(loc => Store.Locations.GetObjectByID(loc.ID, false))
                .OfType<LocationObj>()];

            IReadOnlyCollection<long> excludeIds = locationIdToExcludeFromBackgroundPoints is long id
                ? [id]
                : [];
            derivedBackgroundShapes = CircleSegmentationPrompts.CreateOtherStructureBackgroundShapes(
                visible,
                Parent.Section.ActiveSectionToVolumeTransform,
                excludeIds,
                structureIdToExcludeFromBackgroundPoints);
            derivedBackgroundShapesKey = string.Join(";", CircleSegmentationPrompts
                .OtherStructureAnnotations(visible, excludeIds, structureIdToExcludeFromBackgroundPoints)
                .OrderBy(loc => loc.ID)
                .Select(loc => $"{loc.ID}@{loc.LastModified.Ticks}"));
            SegmentationDiag.Log(CircleSegmentationPrompts.DescribePrompts(
                "context-menu", excludeIds, structureIdToExcludeFromBackgroundPoints, visible, foregroundPoints,
                backgroundPoints, derivedBackgroundShapes));
        }

        /// <summary>
        /// Drops the background shapes derived for the old view. Red points the user placed are untouched. Callers then
        /// re-derive for the new view.
        /// </summary>
        private void RemoveDerivedBackgroundShapes()
        {
            derivedBackgroundShapes = null;
            derivedBackgroundShapesKey = string.Empty;
        }

        /// <summary>
        /// <see cref="SegmentationCameraPolicy.PromptSignature"/> of the clicks plus the annotations the background
        /// shapes came from.
        /// </summary>
        private string PromptSignature(IReadOnlyList<Geometry.Vector2> foreground, IReadOnlyList<Geometry.Vector2> background) =>
            SegmentationCameraPolicy.PromptSignature(foreground, background) + "|" + derivedBackgroundShapesKey;
        #endregion

        #region Members for subclasses that supply their own prompts
        /// <summary>
        /// True (the default) when clicks place foreground and background points. A subclass that supplies its own prompts
        /// through <see cref="SetPromptMasks"/> returns false so this class's mouse handlers leave input to it.
        /// </summary>
        protected virtual bool PlacesPoints => true;

        /// <summary>
        /// Replaces the mask prompts sent with every request: <paramref name="foreground"/> is the object, <paramref name="background"/>
        /// is what it must not include. Either may be null. Call <see cref="RequestSegmentationFromPrompts"/> afterwards. UI thread only.
        /// </summary>
        protected void SetPromptMasks(SegmentationSeed? foreground, SegmentationMaskUnion? background, IReadOnlyList<Geometry.Vector2>? foregroundClicks = null)
        {
            startingBoxes = foreground is SegmentationSeed seed ? [seed] : [];
            paintedBackgroundMask = background;

            // SegmentAsync refuses a request with no click, and the result is trimmed to the pieces holding a foreground point, so
            // each separate piece of the object needs a click inside it (the seed's own interior point when none are given).
            foregroundPoints.Clear();
            backgroundPoints.Clear();
            if (foregroundClicks is { Count: > 0 })
                foregroundPoints.AddRange(foregroundClicks);
            else if (foreground is SegmentationSeed clickSeed)
                foregroundPoints.Add(clickSeed.Center);
        }

        /// <summary>
        /// Requests segmentation of the prompts last given to <see cref="SetPromptMasks"/>. While a request is running this records a
        /// follow-up, so the newest prompts are always the last ones answered.
        /// </summary>
        protected void RequestSegmentationFromPrompts()
        {
            if (startingBoxes.Count == 0)
                ClearPromptResults();
            else
                _ = RequestSegmentation();
        }

        /// <summary>Drops the shown segmentation and ignores any answer still in flight.</summary>
        protected void ClearPromptResults()
        {
            requestCoalescer.Invalidate();
            CancelProcessSegmentationResponse();
            ClearSegmentationResults();
        }

        /// <summary>
        /// Last step on an answer's polygons before they are shown. Returns them unchanged here; the paintbrush merges overlapping
        /// ones. May run on a worker thread, so it must use only its arguments.
        /// </summary>
        /// <param name="polygons">The answer's polygons, volume space.</param>
        /// <param name="foreground">The foreground clicks the answer was made from.</param>
        protected virtual IReadOnlyList<Polygon> MergeResultPolygons(IReadOnlyList<Polygon> polygons, IReadOnlyList<Geometry.Vector2> foreground) => polygons;

        /// <summary>The polygons of the segmentation shown now, largest first. UI thread only.</summary>
        protected IReadOnlyList<Polygon> ResultPolygons =>
            [.. segmentPolygonViews.Select(view => view?.InputPolygon).OfType<Polygon>().OrderByDescending(polygon => polygon.Area)];

        /// <summary>The filled view shown for <paramref name="polygon"/>, one of <see cref="ResultPolygons"/>, or null. UI thread only.</summary>
        protected SolidPolygonView ResultViewFor(Polygon polygon) =>
            segmentPolygonViews.FirstOrDefault(view => ReferenceEquals(view?.InputPolygon, polygon));

        /// <summary>Accepts <paramref name="polygon"/> as the result: the success callback runs and the command ends.</summary>
        protected void AcceptPolygon(Polygon polygon)
        {
            selectedPolygon = polygon;
            Execute();
        }

        /// <summary>True once the command has delivered its result or been abandoned.</summary>
        protected bool IsFinished => placementFinished || Deactivated;
        #endregion

        #region Lifecycle Methods
        public override void OnActivate()
        {
            base.OnActivate();

            if (structureTypeIdForBackgroundPoints.HasValue && Parent.Scene != null)
            {
                AddBackgroundShapesFromOtherStructures(Parent.Scene);
            }

            if (!viewportSession.TryInitializeClient())
            {
                SegmentationDiag.Log("SegmentationCommand.OnActivate: TryInitializeClient failed");
                Debug.WriteLine("Failed to initialize segmentation gRPC client");
            }
            else
                SegmentationDiag.Log("SegmentationCommand.OnActivate: client ready");

            // Check if we have initial points from constructor
            bool hasInitialPoints = foregroundPoints.Count > 0 || backgroundPoints.Count > 0;

            // Clear any existing state (only if no initial points were provided)
            if (!hasInitialPoints)
            {
                foregroundPoints.Clear();
                backgroundPoints.Clear();
            }

            // Initialize point views to empty if they don't exist
            if (foregroundPointsView == null)
            {
                foregroundPointsView = new PointSetView(ForegroundPromptColor, WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius * Parent.Downsample)
                {
                    Points = [],
                    PointGlyph = "+" // shape as well as colour (Docs RC colour-blind check)
                };
            }
            if (backgroundPointsView == null)
            {
                backgroundPointsView = new PointSetView(Color.Red, WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius * Parent.Downsample)
                {
                    Points = [],
                    PointGlyph = "-" // ASCII: the sprite font may not hold U+2212
                };
            }

            lastViewBounds = viewportSession.GetCurrentViewportBounds();
            viewportSession.ViewportBounds = lastViewBounds;
            UpdatePointViews();

            // Initialize pan/zoom debounce timer
            panZoomDebouncer = new PanZoomDebouncer(debounceMs, SettlePromptsOnUiThread, PostToUi);

            // If we have initial points, segment immediately; SegmentAsync uploads tiles first.
            if (hasInitialPoints)
            {
                Debug.WriteLine($"SegmentationCommand activated with {foregroundPoints.Count} foreground and {backgroundPoints.Count} background points");
                _ = RequestSegmentation();
            }
        }

        protected override void OnDeactivate()
        {
            bool abandoned = !placementFinished;

            viewportSession.CancelPendingWork();
            CancelSegmentRequest();
            viewportSession.ClearUploadedView();

            CleanupCommand();

            panZoomDebouncer?.Dispose();
            panZoomDebouncer = null;

            Parent.Cursor = Cursors.Default;
            if (abandoned)
                onAbandoned?.Invoke();
            base.OnDeactivate();
        }
        #endregion

        #region Mouse Input Handling
        /// <summary>
        /// The red X, then the pen buttons (accept, skip, resubmit, clear) while placing. The viewer's button layer presses
        /// them before <see cref="OnMouseDown"/>, and swallows the rest of a fast double-click, so a button that ends the
        /// command never lets the second click reach the annotation under it, and a double-click on a button over a result
        /// does not also accept that result.
        /// </summary>
        public override CanvasButton? ButtonAt(int x, int y)
        {
            if (placementFinished)
                return null;

            if ((cancelButton ??= new PenCancelButton(Parent)).ButtonAt(x, y, CancelCommand) is CanvasButton cancel)
                return cancel;

            if (ShowPenButtons &&
                SegmentationPenButtons.HitTest(
                    PenButtonsIncludeSkip, Parent.ClientSize.Width, x, y, Parent.DockedChromeInsets, PenButtonsIncludePaintActions)
                    is SegmentationPenButton pressed)
            {
                return PrimaryButton(() => HandlePenButton(pressed), SegmentationPenButtons.HoverKeyOf(pressed));
            }

            return null;
        }

        /// <summary>A canvas button that runs <paramref name="action"/> on a left click or pen tap and ignores other presses.</summary>
        protected static CanvasButton PrimaryButton(Action action, object? hoverKey = null) => new(press =>
        {
            if (press.IsPrimary)
                action();
        })
        { HoverKey = hoverKey };

        protected override void OnMouseDown(object sender, MouseEventArgs e)
        {
            if (!PlacesPoints)
            {
                base.OnMouseDown(sender, e);
                return;
            }

            Geometry.Vector2 worldPos = Parent.ScreenToWorld(e.X, e.Y);
            bool ctrlHeld = Viking.UI.InputModifiers.Current.HasFlag(Keys.Control);

            if (e.Button.Left())
            {
                if (ctrlHeld)
                {
                    HandlePointDeletion(foregroundPoints, worldPos);
                }
                else
                {
                    HandleForegroundPointAddition(worldPos);
                }
            }
            else if (e.Button.Right())
            {
                if (ctrlHeld)
                    HandlePointDeletion(backgroundPoints, worldPos);
                else
                    HandleBackgroundPointAddition(worldPos);
            }
            else if (e.Button == MouseButtons.Middle)
            {
                RemoveNearestPoint(worldPos);
                UpdatePointViews();
                RequestSegmentationOrClear();
            }

            base.OnMouseDown(sender, e);
        }

        /// <summary>
        /// Runs the action behind a pen button. Accept saves the segmented polygon, skip places the dragged polygon
        /// without segmentation (see <see cref="AcceptPlacementFallback"/>); resubmit and clear go to
        /// <see cref="OnResubmitButton"/> and <see cref="OnClearMaskButton"/>. Cancel is the shared
        /// <see cref="PenCancelButton"/>, handled in <see cref="ButtonAt"/>.
        /// </summary>
        protected void HandlePenButton(SegmentationPenButton button)
        {
            switch (button)
            {
                case SegmentationPenButton.Accept:
                    AcceptBestPolygon();
                    break;
                case SegmentationPenButton.Skip:
                    AcceptPlacementFallback();
                    break;
                case SegmentationPenButton.Resubmit:
                    OnResubmitButton();
                    break;
                case SegmentationPenButton.ClearMask:
                    OnClearMaskButton();
                    break;
            }
        }

        /// <summary>The resubmit pen button: sends the current prompts again, cancelling a request still running.</summary>
        protected virtual void OnResubmitButton() => _ = RequestSegmentation(supersede: true);

        /// <summary>The clear-mask pen button. Only commands that show it (<see cref="PenButtonsIncludePaintActions"/>) act on it.</summary>
        protected virtual void OnClearMaskButton()
        {
        }

        /// <summary>Cancels the request running now, if any; its answer, if one still comes, is ignored.</summary>
        protected void CancelRequestInFlight()
        {
            requestCoalescer.Invalidate();
            CancelSegmentRequest();
        }

        /// <summary>
        /// Accepts the segmented polygon a pen user most likely means: among the polygons holding a foreground point,
        /// the largest; if none holds one, the largest of all. Does nothing while no polygon exists yet.
        /// </summary>
        protected virtual void AcceptBestPolygon()
        {
            List<Polygon> candidates = [.. segmentPolygonViews.Select(view => view?.InputPolygon).OfType<Polygon>()];
            if (candidates.Count == 0)
                return;

            List<Polygon> withPoint = [.. candidates.Where(polygon => foregroundPoints.Any(point => polygon.Covers(point)))];
            selectedPolygon = (withPoint.Count > 0 ? withPoint : candidates).OrderByDescending(polygon => polygon.Area).First();
            Execute();
        }

        private void HandlePointDeletion(List<Geometry.Vector2> pointList, Geometry.Vector2 worldPos)
        {
            Geometry.Vector2? pointToRemove = FindPointWithinRadius(pointList, worldPos, WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius);
            if (pointToRemove.HasValue)
            {
                pointList.Remove(pointToRemove.Value);
                UpdatePointViews();
                RequestSegmentationOrClear();
            }
        }

        /// <summary>
        /// Removes all points in the list that are within the given radius of worldPos (same screen-space logic as FindPointWithinRadius).
        /// Returns true if any points were removed.
        /// </summary>
        private bool RemovePointsWithinRadius(List<Geometry.Vector2> pointList, Geometry.Vector2 worldPos, double radiusInScreenUnits)
        {
            Geometry.Vector2 screenPos = WorldToScreen(worldPos);
            double radiusSquared = radiusInScreenUnits * radiusInScreenUnits;
            bool anyRemoved = false;
            for (int i = pointList.Count - 1; i >= 0; i--)
            {
                Geometry.Vector2 ptScreen = WorldToScreen(pointList[i]);
                if (Geometry.Vector2.DistanceSquared(ptScreen, screenPos) <= radiusSquared)
                {
                    pointList.RemoveAt(i);
                    anyRemoved = true;
                }
            }
            return anyRemoved;
        }

        /// <summary>
        /// Left double-click finalizes: the click must land on a blue point and inside a segmented polygon.
        /// A single click on a blue point only repeats the overlap check in <see cref="HandlePointAddition"/>
        /// and changes nothing, so the first click of a double-click never adds a stray point.
        /// </summary>
        protected override void OnMouseDoubleClick(object sender, MouseEventArgs e)
        {
            if (PlacesPoints && !placementFinished && e.Button.Left() && !Viking.UI.InputModifiers.Current.HasFlag(Keys.Control))
            {
                Geometry.Vector2 worldPos = Parent.ScreenToWorld(e.X, e.Y);
                Polygon clickedPolygon = ForegroundPointsContain(worldPos)
                    ? FindPolygonViewContainingPoint(worldPos)?.InputPolygon
                    : null;
                if (clickedPolygon is not null)
                {
                    selectedPolygon = clickedPolygon;
                    Execute();
                    return;
                }
            }

            base.OnMouseDoubleClick(sender, e);
        }

        #region Pen
        /// <summary>
        /// Pen help, next to the handlers (user, 2026-12-04: the prompts had no pen path at all). Buttons take their taps
        /// through <see cref="ButtonAt"/>; the eraser end keeps its usual job of moving the view.
        /// </summary>
        public static readonly HelpEntry[] PenHelp =
        [
            HelpEntry.For(HelpInput.PenContact, "Tap to add a foreground point (blue); hold the barrel button for a background point (red)"),
            HelpEntry.For(HelpInput.PenContact, "Accept that result", where: "on a blue point inside a result"),
            HelpEntry.For(HelpInput.PenContact, "Remove the point", where: "on any other point"),
        ];

        /// <summary>
        /// A pen tap: on a blue point inside a result it accepts that result (the mouse's double-click), on any other point
        /// it removes the point, elsewhere it adds a foreground point, or a background point with the barrel button held. The
        /// first tap also shows the pen buttons (accept, skip), as the paint command does.
        /// </summary>
        protected override void OnPenContact(object sender, PenEventArgs e)
        {
            if (!PlacesPoints || placementFinished || e.Erase)
            {
                base.OnPenContact(sender, e);
                return;
            }

            if (!ShowPenButtons)
            {
                ShowPenButtons = true;
                Parent.Invalidate();
            }

            Geometry.Vector2 worldPos = Parent.ScreenToWorld(e.X, e.Y);
            double radius = WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius;
            if (ForegroundPointsContain(worldPos) && FindPolygonViewContainingPoint(worldPos)?.InputPolygon is Polygon result)
            {
                selectedPolygon = result;
                Execute();
                return;
            }

            if (RemovePointsWithinRadius(foregroundPoints, worldPos, radius) | RemovePointsWithinRadius(backgroundPoints, worldPos, radius))
            {
                UpdatePointViews();
                RequestSegmentationOrClear();
                return;
            }

            if (e.Barrel)
                HandleBackgroundPointAddition(worldPos);
            else
                HandleForegroundPointAddition(worldPos);
        }

        /// <summary>
        /// A hovering pen gets the mouse's hover: the result under a blue point lights up. The base command's cancel on a
        /// barrel press is not wanted while placing points: the barrel picks a background point (the red X cancels).
        /// </summary>
        protected override void OnPenMove(object sender, PenEventArgs e)
        {
            if (!PlacesPoints || e.Erase)
            {
                base.OnPenMove(sender, e);
                return;
            }

            Geometry.Vector2 worldPos = Parent.ScreenToWorld(e.X, e.Y);
            Parent.StatusPosition = worldPos;
            SaveAsOldPenPosition(e);
            SetHoveredPolygon(!e.InContact && ForegroundPointsContain(worldPos) ? FindPolygonViewContainingPoint(worldPos) : null);
            CheckForViewportChange();
        }

        /// <summary>The pen left the screen's range: nothing is under it any more.</summary>
        protected override void OnPenLeaveRange(object sender, PenEventArgs e)
        {
            SetHoveredPolygon(null);
            base.OnPenLeaveRange(sender, e);
        }

        private void SetHoveredPolygon(SolidPolygonView view)
        {
            if (ReferenceEquals(hoveredPolygonView, view))
                return;

            hoveredPolygonView = view;
            Parent.Invalidate();
        }
        #endregion

        private void HandleForegroundPointAddition(Geometry.Vector2 worldPos)
        {
            HandlePointAddition(foregroundPoints, worldPos);
        }

        private void HandleBackgroundPointAddition(Geometry.Vector2 worldPos) => HandlePointAddition(backgroundPoints, worldPos);

        private void HandlePointAddition(List<Geometry.Vector2> pointList, Geometry.Vector2 worldPos)
        {
            // Check for overlapping point
            Geometry.Vector2? existingPoint = FindPointWithinRadius(pointList, worldPos, WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius);
            if (!existingPoint.HasValue)
            {
                // Add point only if no overlap
                pointList.Add(worldPos);
                UpdatePointViews();
                UploadImageAndRequestSegmentation();
            }
        }

        /// <summary>
        /// Uploads any missing grid cells and requests segmentation. Matches Viking-Net4.8:
        /// SegmentAsync owns tile upload, so clicks do not wait on a separate UploadImage phase.
        /// </summary>
        private void UploadImageAndRequestSegmentation()
        {
            _ = RequestSegmentation();
        }

        /// <summary>
        /// Clears segmentation if no foreground points remain, otherwise requests new segmentation
        /// </summary>
        private void RequestSegmentationOrClear()
        {
            if (foregroundPoints.Count == 0)
            {
                requestCoalescer.Invalidate();
                CancelProcessSegmentationResponse();
                ClearSegmentationResults();
            }
            else
            {
                _ = RequestSegmentation();
            }
        }

        protected override void OnMouseMove(object sender, MouseEventArgs e)
        {
            if (!PlacesPoints)
            {
                base.OnMouseMove(sender, e);
                CheckForViewportChange();
                return;
            }

            bool ctrlHeld = Viking.UI.InputModifiers.Current.HasFlag(Keys.Control);
            // When Ctrl+RMB is held we delete background points; do not let base command pan the scene
            if (!(ctrlHeld && e.Button.Right()))
                base.OnMouseMove(sender, e);

            // Update cursor based on mouse position over points
            Geometry.Vector2 worldPos = Parent.ScreenToWorld(e.X, e.Y);
            
            // Check if mouse is over a foreground or background point
            // Convert world-space radius to screen-space radius for detection
            double pointRadiusInWorld = WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius;
            double pointRadiusInScreen = pointRadiusInWorld;
            Geometry.Vector2? foregroundPoint = FindPointWithinRadius(foregroundPoints, worldPos, pointRadiusInScreen);
            Geometry.Vector2? backgroundPoint = FindPointWithinRadius(backgroundPoints, worldPos, pointRadiusInScreen);
            hoveredPolygonView = foregroundPoint.HasValue
                ? FindPolygonViewContainingPoint(worldPos)
                : null;
            
            // Ctrl + button held: delete points under cursor (left = foreground, right = background)
            if (ctrlHeld)
            {
                double radius = WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius;
                bool anyRemoved = false;
                if (e.Button.Left())
                    anyRemoved = RemovePointsWithinRadius(foregroundPoints, worldPos, radius);
                else if (e.Button.Right())
                    anyRemoved = RemovePointsWithinRadius(backgroundPoints, worldPos, radius);
                if (anyRemoved)
                {
                    UpdatePointViews();
                    RequestSegmentationOrClear();
                }
            }

            // Update cursor based on detected state
            if (ctrlHeld && (foregroundPoint.HasValue || backgroundPoint.HasValue))
            {
                // Ctrl held over a point indicates deletion intent
                Parent.Cursor = Cursors.No;
            }
            else if (hoveredPolygonView != null)
            {
                Parent.Cursor = Cursors.Hand;
            }
            else if (foregroundPoint.HasValue || backgroundPoint.HasValue)
            {
                // Hovering over a point indicates adjustment intent
                Parent.Cursor = Cursors.Default;
            }
            else
            {
                // Default cursor for placing new points
                Parent.Cursor = Cursors.Cross;
            }

            // Check if viewport has changed (pan/zoom)
            CheckForViewportChange();

            Parent.Invalidate();
        }

        #endregion

        #region Pan/Zoom Handling
        /// <summary>
        /// Restarts the settle timer when the view moves more than 1%. A result on the single-resolution tile grid
        /// does not depend on the camera, so the request in flight is left to finish (<see cref="SegmentationCameraPolicy"/>).
        /// </summary>
        private void CheckForViewportChange()
        {
            Geometry.Rectangle currentBounds = viewportSession.GetCurrentViewportBounds();

            if (!SegmentationViewportSession.AreViewportBoundsSimilar(lastViewBounds, currentBounds))
            {
                lastViewBounds = currentBounds;
                viewportSession.ViewportBounds = currentBounds;

                // Restart debounce timer
                panZoomDebouncer?.Restart();
            }
        }

        /// <summary>Queues an action on the UI dispatcher; dropped when there is no dispatcher.</summary>
        private static void PostToUi(Action action) => Viking.UI.State.MainThreadDispatcher?.BeginInvoke(action);

        /// <summary>
        /// After the view settles, refreshes structure-type background prompts and resubmits when the prompts changed.
        /// Does not re-upload until the next point. Runs on the UI thread through <see cref="PanZoomDebouncer"/>. Skips quietly when the command was deactivated between the
        /// timer firing and this action running, because cleanup disposes the timer but cannot recall a queued action.
        /// </summary>
        private void SettlePromptsOnUiThread()
        {
            if (panZoomDebouncer is null || Deactivated || placementFinished ||
                foregroundPointsView is null || backgroundPointsView is null)
                return;

            // Recompute the other structures' background shapes when the visible set changes (replaces the previous ones)
            if (structureTypeIdForBackgroundPoints.HasValue && Parent.Scene != null)
            {
                RemoveDerivedBackgroundShapes();
                AddBackgroundShapesFromOtherStructures(Parent.Scene);
            }

            if (foregroundPoints.Count == 0 && backgroundPoints.Count == 0 && startingBoxes.Count == 0)
            {
                Debug.WriteLine("Viewport settled, no points present - no upload needed");
                return;
            }

            double pointRadius = WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius * Parent.Downsample;
            backgroundPointsView.PointRadius = pointRadius;
            foregroundPointsView.PointRadius = pointRadius;

            string current = PromptSignature(foregroundPoints, backgroundPoints);
            if (SegmentationCameraPolicy.SettleNeedsResubmit(lastSentPrompts, current))
            {
                Debug.WriteLine("Viewport settled with existing points, re-requesting segmentation");
                _ = RequestSegmentation();
            }
            else
            {
                Debug.WriteLine("Viewport settled, prompts unchanged at the fixed tile level - keeping the result");
            }
        }
        #endregion

        #region Point Management
        private void UpdatePointViews()
        {
            UpdatePointViews(WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius * Parent.Downsample);
        }

        private void UpdatePointViews(double pointRadius)
        {
            foregroundPointsView.PointRadius = pointRadius;
            foregroundPointsView.Points = [.. foregroundPoints];
            foregroundPointsView.UpdateViews();

            backgroundPointsView.PointRadius = pointRadius;
            backgroundPointsView.Points = [.. backgroundPoints];
            backgroundPointsView.UpdateViews();

            Parent.Invalidate();
        }

        private Geometry.Vector2? FindPointWithinRadius(List<Geometry.Vector2> points, Geometry.Vector2 worldPos, double radiusInScreenUnits)
        {
            // Convert world position to screen coordinates
            Geometry.Vector2 screenPos = WorldToScreen(worldPos);
            double radiusSquared = radiusInScreenUnits * radiusInScreenUnits;

            // Search for a point within the radius
            foreach (var pt in points)
            {
                Geometry.Vector2 ptScreen = WorldToScreen(pt);
                double distSq = Geometry.Vector2.DistanceSquared(ptScreen, screenPos);
                if (distSq <= radiusSquared)
                {
                    return pt;
                }
            }

            return null;
        }

        private void RemoveNearestPoint(Geometry.Vector2 worldPos)
        {
            const double searchRadiusSquared = 100.0; // 10 pixel radius squared

            // Find nearest foreground point
            Geometry.Vector2? nearestFg = null;
            double nearestFgDistSq = double.MaxValue;
            foreach (var pt in foregroundPoints)
            {
                double distSq = Geometry.Vector2.DistanceSquared(pt, worldPos);
                if (distSq < nearestFgDistSq && distSq < searchRadiusSquared)
                {
                    nearestFgDistSq = distSq;
                    nearestFg = pt;
                }
            }

            // Find nearest background point
            Geometry.Vector2? nearestBg = null;
            double nearestBgDistSq = double.MaxValue;
            foreach (var pt in backgroundPoints)
            {
                double distSq = Geometry.Vector2.DistanceSquared(pt, worldPos);
                if (distSq < nearestBgDistSq && distSq < searchRadiusSquared)
                {
                    nearestBgDistSq = distSq;
                    nearestBg = pt;
                }
            }

            // Remove the closest point
            if (nearestFg.HasValue && nearestFgDistSq < nearestBgDistSq)
            {
                foregroundPoints.Remove(nearestFg.Value);
            }
            else if (nearestBg.HasValue)
            {
                backgroundPoints.Remove(nearestBg.Value);
            }
        }

        private SolidPolygonView FindPolygonViewContainingPoint(Geometry.Vector2 worldPos) =>
            segmentPolygonViews.FirstOrDefault(polygonView =>
                polygonView?.InputPolygon != null && polygonView.InputPolygon.Covers(worldPos));

        /// <summary>
        /// Returns the point that contains the worldPos parameter.  Otherwise null
        /// </summary>
        /// <param name="worldPos"></param>
        /// <returns></returns>
        private bool ForegroundPointsContain(Geometry.Vector2 worldPos) => foregroundPointsView.Points.Any(p => new Circle(p, foregroundPointsView.PointRadius).Covers(worldPos));
        #endregion

        #region Color Generation
        /// <summary>
        /// Overlay color for one mask polygon. A known cell uses that structure's hue at the overlay alpha. Called from <see cref="ApplyPolygonViews"/>.
        /// </summary>
        private Color ColorForSegment(int index, int total)
        {
            if (structureIdToExcludeFromBackgroundPoints is long structureId)
            {
                StructureObj structure = Store.Structures.GetObjectByID(structureId, false);
                uint packed = structure?.Color ?? StructureObj.ColorForId(structureId);
                return packed.ToXNAColor(0.25f);
            }

            return SegmentationDistinctColors.GenerateDistinctColor(index, total);
        }

        #endregion

        #region Segment request lifetime
        private void CancelSegmentRequest()
        {
            CancellationTokenSource previous = segmentRequestCts;
            segmentRequestCts = new CancellationTokenSource();
            try
            {
                previous.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            previous.Dispose();
        }

        /// <summary>
        /// Cancels upload and SegmentImage, then saves the dragged polygon through the same callback as a finished mask.
        /// Does not call <see cref="Viking.UI.Commands.Command.CancelCommand"/> because that clears the queue.
        /// </summary>
        private void AcceptPlacementFallback()
        {
            if (placementFinished || placementFallback is null)
                return;

            placementFinished = true;
            requestCoalescer.Invalidate();
            CancelSegmentRequest();
            viewportSession.CancelPendingWork();
            CancelProcessSegmentationResponse();
            viewportSession.ClearUploadedView();
            try
            {
                success_callback?.Invoke(placementFallback);
            }
            finally
            {
                Deactivated = true;
            }
        }
        #endregion

        #region gRPC Segmentation
        /// <summary>
        /// Sends one SegmentImage with the current prompt lists. Extra clicks while busy or uploading
        /// set a follow-up so the next attempt uses every point collected so far. With <paramref name="supersede"/> (or
        /// <see cref="NewPromptsSupersedeRequest"/>) a request already running is cancelled, so the follow-up starts as soon
        /// as it stops instead of when it answers.
        /// </summary>
        private async Task RequestSegmentation(bool supersede = false)
        {
            if (placementFinished || Deactivated)
            {
                SegmentationDiag.Log("RequestSegmentation skip: finished/deactivated");
                return;
            }

            if (!viewportSession.HasClient)
            {
                SegmentationDiag.Log("RequestSegmentation skip: no gRPC client");
                NotifyRequestFailed(SegmentationSkipKind.NoClient);
                return;
            }

            if (foregroundPoints.Count == 0 && backgroundPoints.Count == 0 && startingBoxes.Count == 0)
            {
                SegmentationDiag.Log("RequestSegmentation skip: no points");
                return;
            }

            if (viewportSession.IsUploading)
            {
                requestCoalescer.MarkDirty();
                SegmentationDiag.Log("RequestSegmentation defer: upload in progress");
                Debug.WriteLine("Upload in progress, segmentation will be requested after upload completes");
                return;
            }

            if (!requestCoalescer.TryStart(out int generation))
            {
                // TryStart recorded the follow-up. Cancelling the running request makes it end now and start that follow-up.
                if (supersede || NewPromptsSupersedeRequest)
                {
                    SegmentationDiag.Log("RequestSegmentation supersede: cancelling the request in flight for newer prompts");
                    CancelSegmentRequest();
                }
                else
                {
                    SegmentationDiag.Log("RequestSegmentation skip: coalescer busy");
                }

                return;
            }

            AnnotationStatusChips.Refresh();
            // The request awaits tile capture and upload before it reads its prompts, and the polygonize
            // step runs on a worker; both must see the lists as they were when this attempt started.
            Geometry.Vector2[] foregroundSnapshot = [.. foregroundPoints];
            Geometry.Vector2[] backgroundSnapshot = [.. backgroundPoints];
            string sentPrompts = PromptSignature(foregroundSnapshot, backgroundSnapshot);
            lastSentPrompts = sentPrompts;
            bool delivered = false;
            try
            {
                SegmentationDiag.Log(
                    $"RequestSegmentation start gen={generation} fg={foregroundPoints.Count} bg={backgroundPoints.Count} " +
                    $"bgShapes={derivedBackgroundShapes?.Count ?? 0} " +
                    $"fg0={(foregroundPoints.Count > 0 ? $"({foregroundPoints[0].X:F0},{foregroundPoints[0].Y:F0})" : "none")} " +
                    $"loc={locationIdToExcludeFromBackgroundPoints?.ToString() ?? "-"} " +
                    $"structure={structureIdToExcludeFromBackgroundPoints?.ToString() ?? "-"} " +
                    $"tilesReady={viewportSession.HasUploadedTiles}");
                Debug.WriteLine(
                    $"Sending SegmentTiles request: tilesReady={viewportSession.HasUploadedTiles}, " +
                    $"{viewportSession.UploadedImageWidth}x{viewportSession.UploadedImageHeight}, " +
                    $"{foregroundPoints.Count} fg, {backgroundPoints.Count} bg points");
                CancellationToken segmentToken = segmentRequestCts.Token;
                var response = await viewportSession.SegmentAsync(
                    foregroundSnapshot, backgroundSnapshot, segmentToken, startingBoxes,
                    backgroundShapes: derivedBackgroundShapes,
                    backgroundBitmap: paintedBackgroundMask).ConfigureAwait(false);
                SegmentationDiag.Log(
                    $"RequestSegmentation done responseNull={response is null} islands={response?.Segments.Count ?? -1}");
                delivered = response is not null;
                if (!placementFinished && response is not null && requestCoalescer.ShouldApply(generation))
                {
                    // A box's center is inside the object by construction, so it keeps the main piece of the mask
                    // even when every click sits on a fragment near the edge.
                    Geometry.Vector2[] keepSnapshot =
                    [
                        .. foregroundSnapshot,
                        .. startingBoxes.Select(seed => seed.Center),
                    ];
                    StartProcessSegmentationResponse(response, generation, keepSnapshot, backgroundSnapshot);
                }
                else if (response is null && !placementFinished && !Deactivated && !segmentToken.IsCancellationRequested)
                {
                    SegmentationSkipKind kind = SegmentationUserFeedback.KindForMissingResponse(
                        viewportSession.ConsumeLastSkip(out string? detail));
                    NotifyRequestFailed(kind, detail);
                }
            }
            catch (Exception ex)
            {
                SegmentationDiag.Log($"RequestSegmentation error: {ex.Message}");
                Debug.WriteLine($"Segmentation error: {ex.Message}");
                if (!placementFinished && !Deactivated)
                {
                    SegmentationSkipKind kind = viewportSession.ConsumeLastSkip(out string? detail);
                    if (kind == SegmentationSkipKind.None || kind == SegmentationSkipKind.Cancelled)
                        kind = SegmentationSkipKind.Error;
                    NotifyRequestFailed(kind, detail ?? ex.Message);
                }
            }
            finally
            {
                // A request that produced nothing (camera beyond the DS cutoff, cancelled, error) must not
                // make the next settle think these prompts were already answered.
                if (!delivered)
                    Interlocked.CompareExchange(ref lastSentPrompts, null, sentPrompts);

                bool retry = requestCoalescer.OnFinishedShouldRetry();
                AnnotationStatusChips.Refresh();
                if (retry)
                    ScheduleFollowUpSegmentation();
            }
        }

        /// <summary>
        /// Starts the coalesced follow-up on the UI dispatcher so prompt lists are read on that thread.
        /// </summary>
        private void ScheduleFollowUpSegmentation()
        {
            var dispatcher = Viking.UI.State.MainThreadDispatcher;
            if (dispatcher is null)
                return;

            dispatcher.BeginInvoke(new Action(() => _ = RequestSegmentation()));
        }

        /// <summary>
        /// Cancels an in-flight polygonize and starts one for this response on a worker.
        /// A newer result replaces the previous process token so stale marching squares stop applying.
        /// </summary>
        private void StartProcessSegmentationResponse(
            SegmentationServiceTypes.SegmentationResponse response,
            int generation,
            IReadOnlyList<Geometry.Vector2> foreground,
            IReadOnlyList<Geometry.Vector2> background)
        {
            CancellationTokenSource previous = processResponseCts;
            CancellationTokenSource next = new();
            processResponseCts = next;
            try
            {
                previous?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            previous?.Dispose();
            _ = ProcessSegmentationResponseAsync(response, generation, foreground, background, next.Token);
        }

        /// <summary>
        /// Runs <see cref="ProcessSegmentationResponseCoreAsync"/> while keeping the processing count, and the
        /// status chip, accurate on every exit path including cancellation and failure.
        /// </summary>
        private async Task ProcessSegmentationResponseAsync(
            SegmentationServiceTypes.SegmentationResponse response,
            int generation,
            IReadOnlyList<Geometry.Vector2> foreground,
            IReadOnlyList<Geometry.Vector2> background,
            CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref processingResponses);
            AnnotationStatusChips.Refresh();
            try
            {
                await ProcessSegmentationResponseCoreAsync(response, generation, foreground, background, cancellationToken).ConfigureAwait(false);
            }
            finally
            {
                Interlocked.Decrement(ref processingResponses);
                AnnotationStatusChips.Refresh();
            }
        }

        /// <summary>
        /// Polygonizes off the UI thread. Applies views only if this generation still owns the overlay.
        /// </summary>
        private async Task ProcessSegmentationResponseCoreAsync(
            SegmentationServiceTypes.SegmentationResponse response,
            int generation,
            IReadOnlyList<Geometry.Vector2> foreground,
            IReadOnlyList<Geometry.Vector2> background,
            CancellationToken cancellationToken)
        {
            if (response.Segments.Count == 0)
            {
                Debug.WriteLine("No segments returned");
                NotifyRequestFailed(SegmentationSkipKind.EmptyMask);
                return;
            }

            IReadOnlyList<Polygon> polygons;
            try
            {
                polygons = await Task.Run(
                    () => viewportSession.CreatePolygonsFromResponse(
                        response,
                        preserveHolesContainingWorldPoints: background,
                        cancellationToken: cancellationToken,
                        keepComponentsContainingWorldPoints: foreground),
                    cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                Debug.WriteLine($"Segmentation process generation={generation} cancelled");
                return;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Segmentation process generation={generation} failed: {ex}");
                NotifyRequestFailed(SegmentationSkipKind.Error, ex.Message);
                return;
            }

            if (polygons is null || polygons.Count == 0)
            {
                Debug.WriteLine($"Segmentation process generation={generation} produced no polygons");
                NotifyRequestFailed(SegmentationSkipKind.EmptyMask);
                return;
            }

            polygons = MergeResultPolygons(SimplifyPreviewRings(polygons, foreground), foreground);

            if (cancellationToken.IsCancellationRequested || !requestCoalescer.ShouldApply(generation))
                return;

            var dispatcher = Viking.UI.State.MainThreadDispatcher;
            if (dispatcher is null)
                return;

            await dispatcher.InvokeAsync(() =>
            {
                if (!requestCoalescer.TryApply(generation))
                    return;

                lastSegmentationResponse = response;
                lastSegmentationForeground = foreground;
                lastSegmentationBackground = background;
                ApplyPolygonViews(polygons, polygons.Count);
#if DEBUG
                CreateDebugMaskOverlay(response);
#endif
                OnRequestSettled(true);
                RequestSettled?.Invoke(true);
                Parent.Invalidate();
            }).Task.ConfigureAwait(false);
        }

        /// <summary>
        /// Converts protobuf segments to Polygons and creates colored polygon views
        /// </summary>
        public void RefreshPolygonsFromLastMask(double? holeDropFraction = null, int? edgeCleanupRadius = null)
        {
            if (lastSegmentationResponse is null)
                return;

            ConvertSegmentsToPolygonViews(lastSegmentationResponse, holeDropFraction, edgeCleanupRadius);
            Parent.Invalidate();
        }

        /// <summary>
        /// Asks the server again for the prompts already placed after a SAM2 request setting
        /// (mask threshold, mask_input) changed. Does nothing before the first click. UI thread only,
        /// because it reads the prompt lists. When only the threshold changed (<paramref name="thresholdOnly"/>) and the last
        /// answer was grown at or below the new value, it is redrawn instead of asked for again.
        /// </summary>
        public void ResegmentAfterRequestSettingsChange(bool thresholdOnly = false)
        {
            if (thresholdOnly && lastSegmentationResponse.AnswersThreshold(WebAnnotation.Global.AnnotationSettings.SegmentationMaskThreshold))
            {
                // The server grew the last answer at this threshold or a lower one: redraw it from its logits.
                RefreshPolygonsFromLastMask();
                return;
            }

            if (placementFinished || Deactivated || foregroundPoints.Count == 0)
                return;

            Interlocked.Exchange(ref lastSentPrompts, null);
            _ = RequestSegmentation();
        }

        public void RefreshPromptPointViews(double? pointRadiusPixels = null)
        {
            if (foregroundPointsView is null || backgroundPointsView is null)
                return;

            double radius = (pointRadiusPixels ?? WebAnnotation.Global.AnnotationSettings.SegmentationPointRadius) * Parent.Downsample;
            UpdatePointViews(radius);
        }

        private void ConvertSegmentsToPolygonViews(
            SegmentationServiceTypes.SegmentationResponse response,
            double? holeDropFraction = null,
            int? edgeCleanupRadius = null)
        {
            IReadOnlyList<Polygon> polygons = MergeResultPolygons(SimplifyPreviewRings(viewportSession.CreatePolygonsFromResponse(
                response,
                holeDropFraction,
                lastSegmentationBackground,
                edgeCleanupRadius,
                keepComponentsContainingWorldPoints: lastSegmentationForeground), lastSegmentationForeground), lastSegmentationForeground);
            ApplyPolygonViews(polygons, polygons.Count);
#if DEBUG
            CreateDebugMaskOverlay(response, edgeCleanupRadius);
#endif
        }

        /// <summary>
        /// One mask pixel-travel fit (<see cref="AutoPolygonizeSelection.SimplifyForCreatedShape"/>)
        /// before the ring is drawn. Persist fits again in <see cref="LocationShapeUpdate"/>.
        /// </summary>
        private IReadOnlyList<Polygon> SimplifyPreviewRings(
            IReadOnlyList<Polygon> polygons,
            IReadOnlyList<Geometry.Vector2> foreground)
        {
            if (polygons is null || polygons.Count == 0)
                return polygons;

            return [.. polygons.Select(polygon =>
                AutoPolygonizeSelection.SimplifyForCreatedShape(polygon, Parent.Downsample, foreground))];
        }

        /// <summary>
        /// Replaces the live overlay with already-built polygons. Must run on the UI thread.
        /// </summary>
        private void ApplyPolygonViews(IReadOnlyList<Polygon> polygons, int totalPolygons)
        {
            segmentPolygonViews.Clear();
            segmentPolygonRingViews.Clear();
            hoveredPolygonView = null;

            int polygonIndex = 0;
            foreach (Polygon gridPolygon in polygons)
            {
                Color polygonColor = ColorForSegment(polygonIndex, totalPolygons);
                segmentPolygonViews.Add(new SolidPolygonView(gridPolygon, polygonColor));
                segmentPolygonRingViews.Add(CreateRingView(gridPolygon.ExteriorRing, polygonColor));
                segmentPolygonRingViews.AddRange(gridPolygon.InteriorRings.Select(ring => CreateRingView(ring, polygonColor)));
                polygonIndex++;
            }

            Debug.WriteLine($"Created {segmentPolygonViews.Count} polygon views");
        }

        /// <summary>
        /// Closed outline for one mask ring. Called from <see cref="ApplyPolygonViews"/> while resegment is active.
        /// Stroke is <see cref="PreviewRingWidthPixels"/> screen pixels, with a world-unit floor so a zoomed-in ring stays visible.
        /// </summary>
        private CurveView CreateRingView(IEnumerable<Geometry.Vector2> ring, Color color) =>
            new(
                [.. ring],
                color.SetAlpha(0.65f),
                TryToClose: true,
                numInterpolations: 0,
                lineWidth: Math.Max(PreviewRingWidthPixels * 0.5, Parent.Downsample * PreviewRingWidthPixels),
                lineStyle: LineStyle.Tubular,
                ShowControlPoints: false);

#if DEBUG
        /// <summary>
        /// Builds the debug SAM2 texture for the pen command from the stored server mask.
        /// Edge cleanup is applied to the texture only; the response bytes stay original so the
        /// next radius change can retrace. The rectangle is the fused mosaic bounds from
        /// <see cref="SegmentationViewportSession.GetSegmentWorldBounds"/>, the same mapping the
        /// polygon and the prompt clicks use. Camera-rectangle mapping shifts the texture off
        /// the points. <see cref="OnDraw"/> shows it only when the overlay preference is on.
        /// </summary>
        private void CreateDebugMaskOverlay(
            SegmentationServiceTypes.SegmentationResponse response,
            int? edgeCleanupRadius = null)
        {
            // The overlay shows island 1, the main object; every island is outlined by the polygon views.
            var bestSegment = response.GetPrimaryIsland();
            if (bestSegment is null)
            {
                maskOverlayView = null;
                return;
            }

            SegmentField field = viewportSession.DecodeSegmentField(bestSegment);
            byte[]? decodedMaskData = field.Data;
            int decodedWidth = field.Width;
            int decodedHeight = field.Height;
            if (decodedMaskData is null || decodedWidth <= 0 || decodedHeight <= 0)
            {
                maskOverlayView = null;
                return;
            }

            int radius = edgeCleanupRadius ?? WebAnnotation.Global.AnnotationSettings.SegmentationEdgeCleanupRadius;
            if (radius > 0)
            {
                decodedMaskData = SegmentationMaskPolygonizer.ApplyEdgeCleanup(
                    decodedMaskData,
                    decodedWidth,
                    decodedHeight,
                    SegmentationMaskPolygonizer.ScaleCleanupRadius(radius, field.Scale));
            }

            currentMaskData = decodedMaskData;
            maskWidth = decodedWidth;
            maskHeight = decodedHeight;

            maskTexture?.Dispose();
            maskTexture = CreateMaskTexture(currentMaskData, maskWidth, maskHeight);
            if (maskTexture is null)
            {
                maskOverlayView = null;
                return;
            }

            Geometry.Rectangle segmentBounds = viewportSession.GetSegmentWorldBounds(response, field);
            maskOverlayView = new TextureOverlayView(maskTexture, segmentBounds, maskColor);
        }
#endif
        #endregion

        #region Mask Processing
        private Texture2D CreateMaskTexture(byte[] maskData, int width, int height)
        {
            try
            {
                var graphicsDevice = Parent.Device;
                if (graphicsDevice is null || maskData is null || maskData.Length != width * height)
                    return null;

                Texture2D texture = new(graphicsDevice, width, height);
                Color[] pixels = new Color[width * height];

                for (int i = 0; i < maskData.Length; i++)
                {
                    pixels[i] = maskData[i] >= SegmentationMaskPolygonizer.SoftMaskForeground
                        ? maskColor
                        : Color.Transparent;
                }

                texture.SetData(pixels);
                return texture;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating mask texture: {ex.Message}");
                return null;
            }
        }

        #endregion

        #region Coordinate Transforms
        /// <summary>
        /// Coordinate System Notes:
        /// - World: Viking's annotation space coordinates (origin at volume corner)
        /// - Screen: Control's display coordinates (origin at top-left corner)
        /// - Viewport: Captured image pixel coordinates (origin at bottom-left, matches world space orientation)
        /// 
        /// Y-axis conventions:
        /// - Viking world space: Y increases upward (bottom-left origin)
        /// - Segmentation server: Y increases downward (top-left origin)
        /// - Conversions handle Y-axis inversion when communicating with server
        /// </summary>

        /// <summary>
        /// Converts world coordinates to screen pixel coordinates
        /// </summary>
        private Geometry.Vector2 WorldToScreen(Geometry.Vector2 worldPos) => Parent.WorldToScreen(worldPos.X, worldPos.Y);
        #endregion

        #region Rendering
        /// <summary>
        /// Draws what belongs above the proposal's outline and fill but below the prompt points: the paint command's
        /// strokes, so the user can compare what they painted with what came back.
        /// </summary>
        protected virtual void DrawAboveProposal(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
        }

        public override void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
        {
            if(foregroundPoints is null || backgroundPoints is null)
                return;

            // Save current depth buffer state
            var previousDepthStencilState = graphicsDevice.DepthStencilState;

#if DEBUG
            if (Global.AnnotationSettings.AutoPolygonizeOverlayMasks)
                maskOverlayView?.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
#endif

            hoveredPolygonView?.Draw(graphicsDevice, scene, OverlayStyle.Alpha);

            foreach (CurveView ringView in segmentPolygonRingViews)
                ringView.Draw(graphicsDevice, scene, OverlayStyle.Alpha);

            DrawAboveProposal(graphicsDevice, scene);

            // Disable depth testing to ensure points always draw on top of polygons
            graphicsDevice.DepthStencilState = DepthStencilState.None;

            // Animate point opacity with pulsing effect for visibility
            if (backgroundPointsView is not null || foregroundPointsView is not null)
                VikingXNAGraphics.FrameRequests.Request("segmentation prompt pulse");
            const float FLASH_RATE_SECONDS = 3.0f; // Time for one complete pulse cycle
            DateTime now = DateTime.UtcNow;
            float elapsedSeconds = (now.Second * 1000 + now.Millisecond) / 1000f;

            // Calculate pulsing alpha values using sine/cosine for smooth animation
            double phaseAngle = ((elapsedSeconds % FLASH_RATE_SECONDS) / FLASH_RATE_SECONDS) * 2 * Math.PI;
            double foregroundPulse = Math.Sin(phaseAngle);
            double backgroundPulse = Math.Cos(phaseAngle);

            // Draw background points (red circles) with pulsing alpha (opposite phase)
            backgroundPointsView?.Alpha = (float)(0.64 + backgroundPulse * 0.33); // Range: 0.0 to 1.0
            backgroundPointsView?.Draw(graphicsDevice, scene, OverlayStyle.Alpha);

            // Draw foreground points (blue circles) with pulsing alpha
            foregroundPointsView?.Alpha = (float)(0.64 + foregroundPulse * 0.33); // Range: 0.0 to 1.0
            foregroundPointsView?.Draw(graphicsDevice, scene, OverlayStyle.Alpha);

            if (ShowControls && ShowPenButtons && !placementFinished)
            {
                penButtons ??= new SegmentationPenButtons(Parent);
                penButtons.Draw(graphicsDevice, scene, PenButtonsIncludeSkip, PenButtonsIncludePaintActions);
            }

            if (ShowControls && !placementFinished)
            {
                cancelButton ??= new PenCancelButton(Parent);
                cancelButton.Draw(graphicsDevice, scene);
            }

            // Restore previous depth buffer state
            graphicsDevice.DepthStencilState = previousDepthStencilState;
        }
        #endregion

        #region Command Execution
        protected override void Execute()
        {
            if (placementFinished)
                return;

            if (selectedPolygon is null)
            {
                MessageBox.Show("No polygon selected. Please click inside a segmented polygon to finalize.",
                    "No Polygon Selected", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            try
            {
                // Validate polygon
                if (selectedPolygon.ExteriorRing.Length < 3)
                {
                    MessageBox.Show("Invalid polygon (less than 3 points).",
                        "Invalid Polygon", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }

                // Preview rings are already fit for display. LocationShapeUpdate fits once more
                // when persisting so mosaic control points stay CreatedShapeSimplify-sized after
                // any path that handed us a denser ring.
                this.Output = selectedPolygon;
                placementFinished = true;
                this?.success_callback(selectedPolygon);

                // Clean up and deactivate
                CleanupCommand();
                Deactivated = true;
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error executing segmentation command: {ex.Message}");
                MessageBox.Show($"Error creating annotation: {ex.Message}",
                    "Error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }

            base.Execute();
        }

        /// <summary>
        /// Saves <paramref name="polygon"/> as a new polygon location. Called when Tab
        /// segmentation accepts a mask. Fits once and maps control points to mosaic via
        /// <see cref="ViewModel.LocationShapeUpdate.AssignSimplifiedVolumePolygon"/>.
        /// <paramref name="type"/> null uses the structure selected in the list, or cell type 1.
        /// A type that requires a parent enqueues <see cref="LinkStructureToParentCommand"/> before the save.
        /// </summary>
        public static void CreateAnnotationFromPolygon(Viking.UI.Controls.SectionViewerControl Parent, StructureType? type, Polygon polygon)
        {
            StructureTypeObj typeObj = GetDefaultStructureType(type);
            // Create structure
            StructureObj newStruct = new(typeObj);

            // Create location with polygon type
            LocationObj newLocation = new(
                newStruct,
                Parent.Section.Number,
                Viking.AnnotationServiceTypes.Interfaces.LocationType.POLYGON);

            try
            {
                LocationShapeUpdate.AssignSimplifiedVolumePolygon(
                    newLocation,
                    polygon,
                    Parent.Section.ActiveSectionToVolumeTransform,
                    Parent.Downsample);

                if (typeObj.ParentID.HasValue)
                {
                    Parent.CommandQueue.EnqueueCommand(
                        typeof(LinkStructureToParentCommand),
                        [Parent, newStruct, newLocation]);
                }

                Parent.CommandQueue.EnqueueCommand(
                    typeof(CreateNewStructureCommand),
                    [Parent, newStruct, newLocation]);
            }
            catch (ArgumentException e)
            {
                MessageBox.Show($"Could not create polygon: {e.Message}",
                    "Error Creating Annotation", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>
        /// Gets the default structure type to use for new annotations if the provided type is null.
        /// </summary>
        /// <param name="type"></param>
        /// <returns></returns>
        private static StructureTypeObj GetDefaultStructureType(StructureType? type = null)
        {
            if (type is not null)
                return type.modelObj;

            // Try to get from state
            if (Viking.UI.State.SelectedObject is not StructureType result)
            {
                return Store.StructureTypes[1];
            }
            else
            {
                return result.modelObj;
            }
        }
        #endregion

        #region Cleanup
        /// <summary>
        /// Clears segmentation results (mask, polygons) while preserving points.
        /// Used when the last foreground point is removed.
        /// </summary>
        private void ClearSegmentationResults()
        {
            // Clear rendered mesh and polygons
            segmentPolygonViews.Clear();
            segmentPolygonRingViews.Clear();
            hoveredPolygonView = null;
            maskOverlayView = null;
            currentMaskData = null;
            maskTexture?.Dispose();
            maskTexture = null;
            selectedPolygon = null;
            lastSegmentationResponse = null;
            lastSegmentationForeground = [];
            lastSegmentationBackground = [];

            // Trigger redraw to update display
            Parent.Invalidate();

            Debug.WriteLine("Segmentation results cleared (no foreground points remaining)");
        }

        /// <summary>
        /// Aborts decode/polygonize for the last SegmentImage result. Does not cancel the RPC itself.
        /// </summary>
        private void CancelProcessSegmentationResponse()
        {
            try
            {
                processResponseCts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            processResponseCts?.Dispose();
            processResponseCts = null;
        }

        private void CleanupCommand()
        {
            requestCoalescer.Invalidate();
            CancelProcessSegmentationResponse();
            foregroundPoints.Clear();
            backgroundPoints.Clear();
            derivedBackgroundShapes = null;
            derivedBackgroundShapesKey = string.Empty;
            paintedBackgroundMask = null;
            // Clear point views but keep them initialized (never null)
            foregroundPointsView.Points = [];
            backgroundPointsView.Points = [];
            currentMaskData = null;
            maskTexture?.Dispose();
            maskTexture = null;
            maskOverlayView = null;
            segmentPolygonViews.Clear();
            segmentPolygonRingViews.Clear();
            hoveredPolygonView = null;
            selectedPolygon = null;
            lastSegmentationResponse = null;
            lastSegmentationForeground = [];
            lastSegmentationBackground = [];

            viewportSession.CancelPendingWork();
            viewportSession.ClearUploadedView();
        }
        #endregion
    }
}
