using Geometry;
using Hamr.Core;
using Rectangle = Geometry.Rectangle;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VikingXNAGraphics;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace Hamr
{
    /// <summary>
    /// Base of the views that draw a <see cref="MeshAssemblyPlanner"/> while it assembles.  The planner itself lives
    /// in Hamr.Core; these views are the XNA side.
    /// </summary>
    abstract class MeshAssemblyPlannerViewBase
    {
        protected readonly MeshAssemblyPlanner Plan;

        public abstract void OnNodeCompleted(IAssemblyPlannerNode node, bool success, MeshManifoldReport? report);

        public MeshAssemblyPlannerViewBase(MeshAssemblyPlanner plan)
        {
            Plan = plan;
            Plan.OnNodeCompleted += this.OnNodeCompleted;
        }
    }


    /// <summary>
    /// Visualize the completed slices of a mesh assembly plan
    /// </summary>
    /// <remarks>
    /// 
    /// </remarks>
    /// <param name="plan"></param>
    /// <param name="position">Where in volume space the world matrix should position the model by default</param>
    class MeshAssemblyPlannerCompletedView(MeshAssemblyPlanner plan) : MeshAssemblyPlannerViewBase(plan), IColorView
    {
        /// <summary>
        /// A mapping of all nodes with completed models we can show as part of an incremental view
        /// </summary>
        public readonly SortedList<ulong, SliceGraphMeshModel> ReadyModels = [];

        private readonly ReaderWriterLockSlim ReadyModelLock = new();

        private MeshModel<VertexPositionNormalColor>[] _MeshModels = null;
        public MeshModel<VertexPositionNormalColor>[] MeshModels
        {
            get
            {
                try
                {
                    ReadyModelLock.EnterReadLock();

                    _MeshModels ??= [.. ReadyModels.Values.Select(rm => rm.model)];

                    return _MeshModels;
                }
                finally
                {
                    ReadyModelLock.ExitReadLock();
                }
            }
        }

        public Color Color { get; set; } = Color.CornflowerBlue;
        public float Alpha
        {
            get => Color.GetAlpha();
            set => Color = Color.SetAlpha(value);
        }

        public override void OnNodeCompleted(IAssemblyPlannerNode node, bool success, MeshManifoldReport? report)
        {
            try
            {
                ReadyModelLock.EnterWriteLock();
                if (node.MeshModel is SliceGraphMeshModel meshModel)
                {
                    //Color is baked at leaf creation; force a publish so Vertices are visible to Draw.
                    meshModel.PublishNow();
                    if (meshModel.model?.Vertices is { Length: > 0 })
                        ReadyModels.Add(node.Key, meshModel);
                }

                if (node.IsLeaf == false)
                {
                    if (node is IAssemblyPlannerBranch branch)
                    {
                        ReadyModels.Remove(branch.Left.Key);
                        ReadyModels.Remove(branch.Right.Key);
                    }
                }

                _MeshModels = null;
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }
        }
    }

    /// <summary>
    /// Severity of a failed leaf mesh used to color and filter assembly bounding boxes.
    /// </summary>
    enum AssemblyBoxFailureSeverity
    {
        /// <summary>No mesh or non-manifold edges — drawn red.</summary>
        Critical,
        /// <summary>Holes or inconsistent winding — drawn orange.</summary>
        Warning,
        /// <summary>Softer issues such as isolated edges — drawn yellow.</summary>
        Minor,
        /// <summary>Linked annotations with no spanning face — per-shape magenta contours.</summary>
        UntiledLinked,
    }

    /// <summary>
    /// Visualize the incomplete nodes of a mesh assembly plan
    /// </summary>
    class MeshAssemblyPlannerIncompleteView : MeshAssemblyPlannerViewBase
    {
        /// <summary>
        /// A mapping of all nodes that are incomplete to a boundingbox
        /// </summary>
        public SortedList<ulong, MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor>> BoundingBoxModels = [];

        /// <summary>
        /// A mapping of all nodes to their bounding box
        /// </summary>
        public Dictionary<ulong, Box> NodeBoundingBox = [];

        private readonly ReaderWriterLockSlim ReadyModelLock = new();
        private readonly SortedSet<ulong> NodesThatFailedMeshing = [];
        private readonly Dictionary<ulong, MeshManifoldReport> NodeFailureReports = [];
        private readonly Dictionary<ulong, AssemblyBoxFailureSeverity> NodeFailureSeverity = [];
        /// <summary>Shape indices to magenta-tint per failed leaf; only those contours, not the whole slice.</summary>
        private readonly Dictionary<ulong, int[]> NodeUntiledLinkedShapes = [];
        /// <summary>Location IDs of the shapes in <see cref="NodeUntiledLinkedShapes"/>.</summary>
        private readonly Dictionary<ulong, ulong[]> NodeUntiledLinkedLocations = [];

        /// <summary>Locations drawn in magenta: linked to a neighbour, with no surface built between them.</summary>
        public HashSet<ulong> UntiledLinkedLocations
        {
            get
            {
                ReadyModelLock.EnterReadLock();
                try
                {
                    return [.. NodeUntiledLinkedLocations.Values.SelectMany(ids => ids)];
                }
                finally
                {
                    ReadyModelLock.ExitReadLock();
                }
            }
        }

        /// <summary>Magenta used for contours that are LocationLinked but have no spanning face.</summary>
        internal static readonly Color UntiledLinkedContourColor = Color.Magenta.SetAlpha(0.9f);

        /// <summary>Normal in-progress contour color.</summary>
        internal static readonly Color DefaultLeafContourColor = Color.LightGray.SetAlpha(0.75f);

        /// <summary>
        /// When false, hides red (critical / non-manifold) error overlays. Prefer the View menu Slice Status
        /// flags for finer control.
        /// </summary>
        public bool ShowRedErrorBoxes
        {
            get => ShowCriticalSliceStatus;
            set => ShowCriticalSliceStatus = value;
        }

        private bool _showInProgressSliceStatus = true;
        private bool _showSectionReadySliceStatus = true;
#if DEBUG
        private bool _showMinorIssueSliceStatus = true;
        private bool _showWarningSliceStatus = true;
        private bool _showCriticalSliceStatus = true;
        private bool _showUntiledLinkedPairStatus = true;
#else
        private bool _showMinorIssueSliceStatus = false;
        private bool _showWarningSliceStatus = false;
        private bool _showCriticalSliceStatus = false;
        private bool _showUntiledLinkedPairStatus = true;
#endif

        /// <summary>In-progress leaf contour overlays (gray).</summary>
        public bool ShowInProgressSliceStatus
        {
            get => _showInProgressSliceStatus;
            set
            {
                if (_showInProgressSliceStatus == value)
                    return;
                _showInProgressSliceStatus = value;
                RequestVisibleListRebuild();
            }
        }

        /// <summary>Blue branch / section-ready AABB overlays.</summary>
        public bool ShowSectionReadySliceStatus
        {
            get => _showSectionReadySliceStatus;
            set
            {
                if (_showSectionReadySliceStatus == value)
                    return;
                _showSectionReadySliceStatus = value;
                RequestVisibleListRebuild();
            }
        }

        /// <summary>Yellow minor-failure overlays.</summary>
        public bool ShowMinorIssueSliceStatus
        {
            get => _showMinorIssueSliceStatus;
            set
            {
                if (_showMinorIssueSliceStatus == value)
                    return;
                _showMinorIssueSliceStatus = value;
                RequestVisibleListRebuild();
            }
        }

        /// <summary>Orange warning (holes / winding) overlays.</summary>
        public bool ShowWarningSliceStatus
        {
            get => _showWarningSliceStatus;
            set
            {
                if (_showWarningSliceStatus == value)
                    return;
                _showWarningSliceStatus = value;
                RequestVisibleListRebuild();
            }
        }

        /// <summary>Red critical (non-manifold) overlays.</summary>
        public bool ShowCriticalSliceStatus
        {
            get => _showCriticalSliceStatus;
            set
            {
                if (_showCriticalSliceStatus == value)
                    return;
                _showCriticalSliceStatus = value;
                RequestVisibleListRebuild();
            }
        }

        /// <summary>
        /// Magenta tint on contours that are LocationLinked but have no spanning face.  When off, those
        /// shapes draw LightGray again; other failure overlays are unchanged.
        /// </summary>
        public bool ShowUntiledLinkedPairStatus
        {
            get => _showUntiledLinkedPairStatus;
            set
            {
                if (_showUntiledLinkedPairStatus == value)
                    return;
                _showUntiledLinkedPairStatus = value;
                RefreshUntiledLinkedContourColors();
                RequestVisibleListRebuild();
            }
        }

        /// <summary>Backward-compatible alias for <see cref="ShowCriticalSliceStatus"/>. </summary>
        public bool ShowFailedBoundingBoxes
        {
            get => ShowCriticalSliceStatus;
            set => ShowCriticalSliceStatus = value;
        }

        /// <summary>
        /// Local transform for each overlay model before world placement. Branch AABB models carry scale and
        /// centre here (unit box); leaf contour models use identity because vertices are already in slice space.
        /// </summary>
        private readonly Dictionary<ulong, Matrix> BoxLocalTransform = [];

        /// <summary>Source of leaf contour geometry for in-progress overlays.</summary>
        private readonly SliceGraph _sliceGraph;

        /// <summary>
        /// Slices that SliceGraph could not report a valid topology for. They get no box at all, so a run that
        /// silently visualizes fewer slices than it has is visible in the log rather than just looking sparse.
        /// Guarded by <see cref="ReadyModelLock"/>.
        /// </summary>
        private readonly HashSet<ulong> _leavesWithoutTopology = [];

        /// <summary>
        /// Placement last applied by <see cref="ApplyPlacement"/>.  Overlays are inserted while meshing runs, after
        /// the view was already placed, so each insert composes this rather than waiting for the next placement pass.
        /// Guarded by <see cref="ReadyModelLock"/>.
        /// </summary>
        private Matrix _placement = Matrix.Identity;

        /// <summary>Last published snapshot for Draw. Never rebuilt on the draw thread.</summary>
        private MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor>[] _MeshModels =
            Array.Empty<MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor>>();

        /// <summary>1 while a rebuild task owns the single-flight slot.</summary>
        private int _rebuildRunning;

        /// <summary>1 if a rebuild was requested while a rebuild was running (or before one started).</summary>
        private int _rebuildRequested;

        /// <summary>1 after <see cref="CancelRebuild"/>; rebuild loop exits and ignores further requests.</summary>
        private int _rebuildCancelled;

        /// <summary>
        /// Published visible-box list. Draw only reads this snapshot; rebuilds run off the draw thread.
        /// </summary>
        public MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor>[] MeshModels
        {
            get
            {
                try
                {
                    ReadyModelLock.EnterReadLock();
                    return _MeshModels;
                }
                finally
                {
                    ReadyModelLock.ExitReadLock();
                }
            }
        }

        /// <summary>
        /// Mark the visible list dirty and ensure exactly one rebuild task is running.
        /// If a rebuild is already in flight, it will notice <see cref="_rebuildRequested"/> when it finishes
        /// and run another pass.
        /// </summary>
        public void RequestVisibleListRebuild()
        {
            if (Volatile.Read(ref _rebuildCancelled) != 0)
                return;

            Volatile.Write(ref _rebuildRequested, 1);

            if (Interlocked.CompareExchange(ref _rebuildRunning, 1, 0) != 0)
                return;

            Task.Run(RebuildVisibleListLoop);
        }

        /// <summary>
        /// Stop scheduling rebuilds (e.g. when this view is replaced by a new mesh generation).
        /// </summary>
        public void CancelRebuild()
        {
            Volatile.Write(ref _rebuildCancelled, 1);
            Volatile.Write(ref _rebuildRequested, 0);
        }

        void RebuildVisibleListLoop()
        {
            try
            {
                while (Volatile.Read(ref _rebuildCancelled) == 0)
                {
                    //Clear the request flag at the start of this pass so completions during the pass set it again.
                    Interlocked.Exchange(ref _rebuildRequested, 0);

                    MeshModel<VertexPositionColor>[] models;
                    try
                    {
                        ReadyModelLock.EnterReadLock();
                        models = [.. GetVisibleBoundingBoxModels()];
                    }
                    finally
                    {
                        ReadyModelLock.ExitReadLock();
                    }

                    if (Volatile.Read(ref _rebuildCancelled) != 0)
                        return;

                    try
                    {
                        ReadyModelLock.EnterWriteLock();
                        _MeshModels = models;
                    }
                    finally
                    {
                        ReadyModelLock.ExitWriteLock();
                    }

                    //Another request arrived while we were building — run again; otherwise leave the single-flight slot.
                    if (Volatile.Read(ref _rebuildRequested) == 0)
                        return;
                }
            }
            finally
            {
                Interlocked.Exchange(ref _rebuildRunning, 0);

                //Request landed after the last requested-check but before we cleared running — start again.
                if (Volatile.Read(ref _rebuildCancelled) == 0
                    && Volatile.Read(ref _rebuildRequested) != 0)
                {
                    RequestVisibleListRebuild();
                }
            }
        }

        /// <summary>
        /// Show bounding box models whose siblings have meshes or no siblings
        /// Branches decide for their children whether to add the children or themselves
        /// </summary>
        private List<MeshModel<VertexPositionColor>> GetVisibleBoundingBoxModels()
        {
            List<MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor>> listModels = new(BoundingBoxModels.Count);
            foreach (var item in BoundingBoxModels)
            {
                if (NodesThatFailedMeshing.Contains(item.Key))
                {
                    AssemblyBoxFailureSeverity severity = NodeFailureSeverity.TryGetValue(item.Key, out AssemblyBoxFailureSeverity s)
                        ? s
                        : AssemblyBoxFailureSeverity.Critical;

                    bool show = severity switch
                    {
                        AssemblyBoxFailureSeverity.Critical => ShowCriticalSliceStatus,
                        AssemblyBoxFailureSeverity.Warning => ShowWarningSliceStatus,
                        AssemblyBoxFailureSeverity.UntiledLinked => true, // tint toggles magenta vs gray; overlay stays
                        _ => ShowMinorIssueSliceStatus
                    };
                    if (!show)
                        continue;

                    listModels.Add(item.Value);
                }
                else if (CanShowBoundingBoxModel(this.Plan[item.Key]))
                {
                    IAssemblyPlannerNode node = this.Plan[item.Key];
                    if (node.IsLeaf)
                    {
                        if (!ShowInProgressSliceStatus)
                            continue;
                    }
                    else if (!ShowSectionReadySliceStatus)
                    {
                        continue;
                    }

                    listModels.Add(item.Value);
                }
            }

            return listModels;
        }

        /// <summary>
        /// True until this node has a mesh of its own. Called from the visible-list rebuild and from
        /// <c>MonogameTestbedTests</c>; leaf vs branch overlay filtering is the Show*SliceStatus flags, not this.
        /// </summary>
        internal static bool CanShowBoundingBoxModel(IAssemblyPlannerNode node) => !node.MeshComplete;

        internal static AssemblyBoxFailureSeverity SeverityForFailure(MeshManifoldReport? report)
        {
            if (report is null || report.Value.NonManifoldEdges > 0)
                return AssemblyBoxFailureSeverity.Critical;

            MeshManifoldReport r = report.Value;
            if (r.UnexpectedBoundaryEdges > 0 || r.InconsistentManifoldEdges > 0)
                return AssemblyBoxFailureSeverity.Warning;

            return AssemblyBoxFailureSeverity.Minor;
        }

        internal static Color ColorForFailure(MeshManifoldReport? report) => ColorForFailure(SeverityForFailure(report));

        internal static Color ColorForFailure(AssemblyBoxFailureSeverity severity) => severity switch
        {
            AssemblyBoxFailureSeverity.Critical => Color.Red.SetAlpha(0.5f),
            AssemblyBoxFailureSeverity.Warning => Color.Orange.SetAlpha(0.5f),
            _ => Color.Yellow.SetAlpha(0.5f)
        };


        /// <summary>
        /// Build every overlay now.  Requires <paramref name="sliceGraph"/> to have finished topology initialization.
        /// Leaves are published as they are built so the first contours draw before the last one exists.
        /// </summary>
        public MeshAssemblyPlannerIncompleteView(MeshAssemblyPlanner plan, SliceGraph sliceGraph)
            : this(plan, sliceGraph, deferLeafContours: false)
        {
        }

        /// <summary>
        /// With <paramref name="deferLeafContours"/> the view starts empty and the caller feeds
        /// <see cref="PublishLeafContour"/> from <see cref="SliceGraph.InitializeTopologyAsync"/> as each slice
        /// topology completes, then calls <see cref="CompleteBranchOverlays"/> once every topology exists.  That lets
        /// a large structure show its contours while its topologies are still being computed.
        /// </summary>
        public MeshAssemblyPlannerIncompleteView(MeshAssemblyPlanner plan, SliceGraph sliceGraph, bool deferLeafContours) : base(plan)
        {
            _sliceGraph = sliceGraph ?? throw new ArgumentNullException(nameof(sliceGraph));

            if (!deferLeafContours)
                CompleteBranchOverlays();
        }

        /// <summary>
        /// Add the in-progress contour overlay for one slice.  Safe to call from the topology worker threads; the
        /// line list is built outside the lock and only the dictionary inserts are serialized.  An invalid
        /// topology records the leaf as having no overlay so <see cref="CompleteBranchOverlays"/> does not try again.
        /// </summary>
        public void PublishLeafContour(ulong sliceKey, SliceTopology topology)
        {
            using var _phase = MeshPhaseTimings.Measure(MeshPhase.IncompleteViewContours);

            if (!topology.IsValid || topology.Shapes is null || topology.Shapes.Length == 0)
            {
                try
                {
                    ReadyModelLock.EnterWriteLock();
                    _leavesWithoutTopology.Add(sliceKey);
                }
                finally
                {
                    ReadyModelLock.ExitWriteLock();
                }

                return;
            }

            //Left in the slice graph's centered frame, the same space the mesh verticies use.  These models
            //are given the view's placement ModelMatrix alongside the mesh models, so translating to volume
            //XY here would apply that offset a second time and draw every box away from its own geometry.
            Rectangle boundingRect = topology.Shapes.BoundingBox();
            Box bbox = new(boundingRect, topology.ShapeZ.Min(), topology.ShapeZ.Max());

            //Leaf fallback when contour build failed.
            MeshModel<VertexPositionColor> model = GenerateLeafContourMesh(topology)
                ?? bbox.ToMeshModelEdgesOnly(Color.LightGray.SetAlpha(0.5f));

            try
            {
                ReadyModelLock.EnterWriteLock();
                NodeBoundingBox[sliceKey] = bbox;

                //Branch overlays are completed while faces are already generating; a leaf that meshed in the
                //meantime has nothing in progress to show and OnNodeCompleted has already run for it.
                if (!Plan[sliceKey].MeshComplete)
                    InsertOverlayModelUnlocked(sliceKey, model);
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }

            RequestVisibleListRebuild();
        }

        /// <summary>
        /// Publish any leaf that has not been fed through <see cref="PublishLeafContour"/>, then build the branch
        /// AABB overlays from the leaf boxes.  Every slice topology must exist by now; a leaf that is still missing
        /// is read from the slice graph's cache.  Branch boxes only draw once all their leaves have meshed, so
        /// deferring them until here costs nothing visible.
        /// </summary>
        public void CompleteBranchOverlays()
        {
            using var _phase = MeshPhaseTimings.Measure(MeshPhase.IncompleteViewContours, Plan.Slices.Count);

            foreach (ulong sliceKey in Plan.Slices.Keys)
            {
                bool havePublished;
                try
                {
                    ReadyModelLock.EnterReadLock();
                    havePublished = NodeBoundingBox.ContainsKey(sliceKey) || _leavesWithoutTopology.Contains(sliceKey);
                }
                finally
                {
                    ReadyModelLock.ExitReadLock();
                }

                if (!havePublished)
                    PublishLeafContour(sliceKey, _sliceGraph.GetTopology(sliceKey));
            }

            Dictionary<ulong, Box> leafBoxes;
            int leavesWithoutTopology;
            try
            {
                ReadyModelLock.EnterReadLock();
                leafBoxes = new Dictionary<ulong, Box>(NodeBoundingBox);
                leavesWithoutTopology = _leavesWithoutTopology.Count;
            }
            finally
            {
                ReadyModelLock.ExitReadLock();
            }

            Dictionary<ulong, Box> branchBoxes = [];
            CalculateBranchBoundingBox(Plan.Root, leafBoxes, branchBoxes);

            List<KeyValuePair<ulong, MeshModel<VertexPositionColor>>> branchModels = new(branchBoxes.Count);
            foreach (KeyValuePair<ulong, Box> item in branchBoxes)
                branchModels.Add(new(item.Key, GenerateBranchBoxMesh(item.Value)));

            try
            {
                ReadyModelLock.EnterWriteLock();
                foreach (KeyValuePair<ulong, Box> item in branchBoxes)
                    NodeBoundingBox[item.Key] = item.Value;

                foreach (KeyValuePair<ulong, MeshModel<VertexPositionColor>> item in branchModels)
                {
                    //Faces are generating while this runs; a branch that already merged owes no overlay.
                    if (!Plan[item.Key].MeshComplete)
                        InsertOverlayModelUnlocked(item.Key, item.Value);
                }
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }

            if (leavesWithoutTopology > 0)
                Trace.WriteLine($"MeshAssemblyPlannerIncompleteView: {leavesWithoutTopology} slices reported invalid topology and have no bounding box. {BoundingBoxModels.Count} boxes generated.");

            RequestVisibleListRebuild();
        }

        /// <summary>
        /// Record the model's own transform and stamp the current placement on it, so a model added after
        /// <see cref="ApplyPlacement"/> ran does not sit in slice-local space until the placement changes again.
        /// Caller holds the write lock.
        /// </summary>
        private void InsertOverlayModelUnlocked(ulong key, MeshModel<VertexPositionColor> model)
        {
            Matrix local = model.ModelMatrix;
            BoxLocalTransform[key] = local;
            model.ModelMatrix = local * _placement;
            BoundingBoxModels[key] = model;
        }

        public override void OnNodeCompleted(IAssemblyPlannerNode node, bool success, MeshManifoldReport? report)
        {
            try
            {
                ReadyModelLock.EnterWriteLock();

                if (success)
                {
                    BoundingBoxModels.Remove(node.Key);
                    NodesThatFailedMeshing.Remove(node.Key);
                    NodeFailureReports.Remove(node.Key);
                    NodeFailureSeverity.Remove(node.Key);
                    NodeUntiledLinkedShapes.Remove(node.Key);
                    NodeUntiledLinkedLocations.Remove(node.Key);
                }
                else if (NodeUntiledLinkedShapes.ContainsKey(node.Key))
                {
                    //ApplyUntiledLinkedOverlay already rebuilt per-shape magenta; do not blanket SetColor.
                    NodesThatFailedMeshing.Add(node.Key);
                    NodeFailureSeverity[node.Key] = AssemblyBoxFailureSeverity.UntiledLinked;
                    if (report.HasValue)
                        NodeFailureReports[node.Key] = report.Value;
                }
                else if (BoundingBoxModels.TryGetValue(node.Key, out MeshModel<Microsoft.Xna.Framework.Graphics.VertexPositionColor> model))
                {
                    AssemblyBoxFailureSeverity severity = SeverityForFailure(report);
                    NodesThatFailedMeshing.Add(node.Key);
                    NodeFailureSeverity[node.Key] = severity;
                    if (report.HasValue)
                        NodeFailureReports[node.Key] = report.Value;
                    model.SetColor(ColorForFailure(severity));
                }
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }

            //Keep the last published snapshot for Draw; rebuild coalesces on a background task.
            RequestVisibleListRebuild();
        }

        /// <summary>
        /// Rebuild the leaf contour overlay so only shapes in untiled linked pairs are magenta; other
        /// annotations on the slice stay LightGray.
        /// </summary>
        public void ApplyUntiledLinkedOverlay(ulong sliceKey, BajajGeneratorMesh mesh)
        {
            if (mesh?.Topology is null || mesh.UntiledLinkedShapeIndices is null || mesh.UntiledLinkedShapeIndices.Count == 0)
                return;

            int[] shapes = [.. mesh.UntiledLinkedShapeIndices];
            MeshModel<VertexPositionColor> model = GenerateLeafContourMesh(
                mesh.Topology,
                i => shapes.Contains(i) && ShowUntiledLinkedPairStatus
                    ? UntiledLinkedContourColor
                    : DefaultLeafContourColor);
            if (model is null)
                return;

            try
            {
                ReadyModelLock.EnterWriteLock();
                NodeUntiledLinkedShapes[sliceKey] = shapes;
                NodeUntiledLinkedLocations[sliceKey] = [.. shapes.Select(i => mesh.Topology.ShapeIndexToMorphNodeIndex[i])];
                NodesThatFailedMeshing.Add(sliceKey);
                NodeFailureSeverity[sliceKey] = AssemblyBoxFailureSeverity.UntiledLinked;
                InsertOverlayModelUnlocked(sliceKey, model);
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }

            RequestVisibleListRebuild();
        }

        /// <summary>Rebuild magenta vs gray for every leaf that recorded untiled linked shapes.</summary>
        private void RefreshUntiledLinkedContourColors()
        {
            KeyValuePair<ulong, int[]>[] entries;
            try
            {
                ReadyModelLock.EnterReadLock();
                entries = [.. NodeUntiledLinkedShapes];
            }
            finally
            {
                ReadyModelLock.ExitReadLock();
            }

            if (entries.Length == 0)
                return;

            foreach (KeyValuePair<ulong, int[]> entry in entries)
            {
                SliceTopology topology;
                try
                {
                    topology = _sliceGraph.GetTopology(entry.Key);
                }
                catch
                {
                    continue;
                }

                int[] shapes = entry.Value;
                MeshModel<VertexPositionColor> model = GenerateLeafContourMesh(
                    topology,
                    i => shapes.Contains(i) && ShowUntiledLinkedPairStatus
                        ? UntiledLinkedContourColor
                        : DefaultLeafContourColor);
                if (model is null)
                    continue;

                try
                {
                    ReadyModelLock.EnterWriteLock();
                    InsertOverlayModelUnlocked(entry.Key, model);
                }
                finally
                {
                    ReadyModelLock.ExitWriteLock();
                }
            }
        }

        /// <summary>
        /// Position the boxes in the world without discarding the transform that gives them their size.
        /// The placement is remembered so overlays published later are stamped on insert.
        /// </summary>
        public void ApplyPlacement(Matrix placement)
        {
            try
            {
                ReadyModelLock.EnterWriteLock();
                _placement = placement;

                foreach (var item in BoundingBoxModels)
                {
                    if (BoxLocalTransform.TryGetValue(item.Key, out Matrix local))
                        item.Value.ModelMatrix = local * placement;
                }
            }
            finally
            {
                ReadyModelLock.ExitWriteLock();
            }
        }

        /// <summary>
        /// Branch overlay: AABB wireframe scaled slightly so it does not overdraw the leaf geometry it encloses.
        /// </summary>
        private static MeshModel<VertexPositionColor> GenerateBranchBoxMesh(Box bbox)
        {
            Box scaled = bbox.Scale(new Geometry.Vector3(1.02, 1.02, 1));
            return scaled.ToMeshModelEdgesOnly(Color.DarkBlue.SetAlpha(0.5f));
        }

        /// <summary>
        /// Line segments along each contour vertex ring (and polyline edges) in the slice's centered XY frame.
        /// </summary>
        private static MeshModel<VertexPositionColor> GenerateLeafContourMesh(SliceTopology topology)
            => GenerateLeafContourMesh(topology, _ => DefaultLeafContourColor);

        /// <summary>
        /// Same as <see cref="GenerateLeafContourMesh(SliceTopology)"/> with a per-shape color (used to magenta-tint
        /// only untiled linked annotations).
        /// </summary>
        private static MeshModel<VertexPositionColor> GenerateLeafContourMesh(
            SliceTopology topology,
            Func<int, Color> colorForShape)
        {
            if (!topology.IsValid || topology.Shapes is null || topology.Shapes.Length == 0)
                return null;

            List<VertexPositionColor> verts = new(256);
            List<int> edges = new(512);

            for (int i = 0; i < topology.Shapes.Length; i++)
            {
                double z = topology.ShapeZ[i];
                AppendShapeContour(topology.Shapes[i], z, colorForShape(i), verts, edges);
            }

            if (edges.Count == 0)
                return null;

            return new MeshModel<VertexPositionColor>
            {
                Vertices = [.. verts],
                Edges = [.. edges],
                Primitive = PrimitiveType.LineList,
                ModelMatrix = Matrix.Identity
            };
        }

        private static void AppendShapeContour(
            IShape2D shape,
            double z,
            Color color,
            List<VertexPositionColor> verts,
            List<int> edges)
        {
            switch (shape)
            {
                case Polygon poly:
                    AppendClosedRing(poly.ExteriorRing, z, color, verts, edges);
                    foreach (Geometry.Vector2[] hole in poly.InteriorRings)
                        AppendClosedRing(hole, z, color, verts, edges);
                    break;

                case Polyline line:
                    AppendOpenPolyline(line.Points, z, color, verts, edges);
                    break;

                case Circle circle:
                    AppendClosedRing(TessellateCircle(circle, segments: 32), z, color, verts, edges);
                    break;
            }
        }

        private static void AppendClosedRing(
            Geometry.Vector2[] ring,
            double z,
            Color color,
            List<VertexPositionColor> verts,
            List<int> edges)
        {
            if (ring is null || ring.Length < 2)
                return;

            //Closed rings store first == last; drop the duplicate for the vertex buffer.
            int count = ring.Length > 1 && ring[0] == ring[ring.Length - 1]
                ? ring.Length - 1
                : ring.Length;
            if (count < 2)
                return;

            int baseIdx = verts.Count;
            for (int i = 0; i < count; i++)
                verts.Add(new VertexPositionColor(ring[i].ToXNAVector3(z), color));

            for (int i = 0; i < count; i++)
            {
                edges.Add(baseIdx + i);
                edges.Add(baseIdx + ((i + 1) % count));
            }
        }

        private static void AppendOpenPolyline(
            IReadOnlyList<IPoint2D> points,
            double z,
            Color color,
            List<VertexPositionColor> verts,
            List<int> edges)
        {
            if (points is null || points.Count < 2)
                return;

            int baseIdx = verts.Count;
            for (int i = 0; i < points.Count; i++)
            {
                IPoint2D p = points[i];
                verts.Add(new VertexPositionColor(new Vector3((float)p.X, (float)p.Y, (float)z), color));
            }

            for (int i = 0; i < points.Count - 1; i++)
            {
                edges.Add(baseIdx + i);
                edges.Add(baseIdx + i + 1);
            }
        }

        private static Geometry.Vector2[] TessellateCircle(Circle circle, int segments)
        {
            Geometry.Vector2[] ring = new Geometry.Vector2[segments + 1];
            for (int i = 0; i < segments; i++)
            {
                double angle = 2.0 * Math.PI * i / segments;
                ring[i] = new Geometry.Vector2(
                    circle.Center.X + circle.Radius * Math.Cos(angle),
                    circle.Center.Y + circle.Radius * Math.Sin(angle));
            }

            ring[segments] = ring[0];
            return ring;
        }

        /// <summary>
        /// Union the leaf boxes up the merge tree.  Leaves come from <paramref name="leafBoxes"/> (a snapshot taken
        /// under the lock); branch results go to <paramref name="branchBoxes"/> for the caller to insert.
        /// A leaf with no box (invalid topology) contributes nothing.
        /// </summary>
        private static Box? CalculateBranchBoundingBox(IAssemblyPlannerNode node, IReadOnlyDictionary<ulong, Box> leafBoxes, Dictionary<ulong, Box> branchBoxes)
        {
            if (node is null)
                return null;

            if (node is not IAssemblyPlannerBranch branch)
                return leafBoxes.TryGetValue(node.Key, out Box leafBox) ? leafBox : null;

            Box? lbox = CalculateBranchBoundingBox(branch.Left, leafBoxes, branchBoxes);
            Box? rbox = CalculateBranchBoundingBox(branch.Right, leafBoxes, branchBoxes);

            Box result;
            if (lbox.HasValue && rbox.HasValue)
                result = lbox.Value.Union(rbox.Value, out _);
            else if (lbox.HasValue)
                result = lbox.Value;
            else if (rbox.HasValue)
                result = rbox.Value;
            else
                return null;

            branchBoxes[branch.Key] = result;
            return result;
        }
    }
}
