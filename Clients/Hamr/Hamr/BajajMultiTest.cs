using AnnotationVizLib;
using AnnotationVizLib.OData;

using ColladaIO;
using Geometry;
using Geometry.Meshing;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MorphologyMesh;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using VikingXNA;
using VikingXNAGraphics;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;
using MonogameTestbed;


namespace Hamr
{
    class BajajMultiOTVAssignmentView
    {
        public readonly Polygon[] Polygons = null;
        public readonly double[] PolyZ = null;
        //public PointSetViewView[] PolyPointsView = null;
        public PointSetView IncompletedVertexView = null;

        //Top-level cell shells are translucent with backface culling so nested children remain visible inside.
        //Depth write stays on so only the nearest shell surface wins; far walls of the same body do not blend through.
        //Store CullClockwiseFace: with --invert-z, CullModeForView flips winding-sensitive cull modes so the
        //outward (front) faces remain. CullCounterClockwiseFace + InvertZ culls the exterior instead.
        //Child sheets stay opaque and double-sided (CullMode.None) - a flat wall between sections has one winding.
        public CullMode CullMode;

        /// <summary>
        /// True when this structure is not nested under another real structure (factory root StructureID 0 does not count).
        /// </summary>
        internal bool IsTopLevelStructure => IsTopLevelMorphologyGraph(Graph);

        /// <summary>
        /// Factory roots use StructureID 0; real parentless cells and cells whose only parent is that root are top-level.
        /// </summary>
        internal static bool IsTopLevelMorphologyGraph(MorphologyGraph graph) => MeshBatch.IsTopLevel(graph);

        /// <summary>
        /// Top-level meshes draw at half opacity so children inside the shell remain visible.
        /// </summary>
        internal const float TopLevelMeshOpacity = 0.5f;

        public int? iShownLineView = null;
        public List<LineSetView> listLineViews = [];
        public bool ShowLines => iShownLineView.HasValue;

        //private LineSetView lineViews = new LineSetView();
        //private LineSetView unfiltered_lineViews = new LineSetView();
        //List<LineView> polyRingViews = null;
        public PointSetView MeshVertsView = null;

        /// <summary>
        /// The position of this mesh in volume space. 
        /// </summary>
        public Geometry.Vector2 Position => Graph.NodesBoundingBox.CenterPoint.XY();

        readonly PolygonSetView PolyViews;
        readonly List<LineView> OTVTableView = null;

        //BajajGeneratorMesh FirstPassTriangulation = null;

        public List<RegionView> RegionViews = [];

        public int? iShownMesh = null;
        public List<MeshView<VertexPositionColor>> MeshViews = [];
        public bool ShowMesh => iShownMesh.HasValue;


        //MeshModel<VertexPositionColor> meshViewModel = null;


        MeshView<VertexPositionColor> SliceMeshView = null;
        MeshView<VertexPositionNormalColor> CompositeMeshView = null;

        //public SliceGraphMeshModel CompositeMeshModel = null;

        public MeshAssemblyPlanner meshAssemblyPlan = null;
        public MeshAssemblyPlannerCompletedView meshCompletedView = null;

        /// <summary>
        /// Run-wide failed-slice log shared by every structure in the test; each new plan reports into it.
        /// </summary>
        public FailedSliceReport FailedSliceLog { get; set; }

        /// <summary>
        /// GPU mesh built from the assembled composite (same geometry as DAE export).
        /// </summary>
        MeshModel<VertexPositionNormalColor> _assembledDisplayModel = null;
        public MeshAssemblyPlannerIncompleteView meshIncompleteView = null;

        //LineView[] lineViews = null;

        public int? iShownRegion = null;
        readonly List<LineSetView> RegionPolygonViews;
        readonly List<LabelView> RegionLabelViews;

        public bool ShowFaces = false;
        public bool ShowPolygons = true;
        public bool ShowRegionPolygons => iShownRegion.HasValue;

        public bool ShowCompletedVerticies = true;
        public bool ShowAllEdges = false;


        /// <summary>
        /// True if we show composite mesh, false if we show the slice mesh
        /// </summary>
        public bool ShowCompositeMesh = true;

        /// <summary>
        /// Assembly debug overlay: wireframe bounding boxes for incomplete/failed nodes. Boxes vanish as slices
        /// merge, so the overlay thins out on its own and leaves the solid mesh visible once assembly finishes.
        /// Toggle with the right stick or B.
        /// </summary>
        public bool ShowAssemblyBoundingBoxes = true;

        /// <summary>
        /// When false, hides only red (critical / non-manifold) error overlays. Toggle with R or View menu.
        /// Requires <see cref="ShowAssemblyBoundingBoxes"/>. Off by default in non-DEBUG builds.
        /// </summary>
        public bool ShowRedErrorBoxes
        {
            get => ShowCriticalSliceStatus;
            set => ShowCriticalSliceStatus = value;
        }

        bool _showInProgressSliceStatus = true;
        bool _showSectionReadySliceStatus = true;
#if DEBUG
        bool _showMinorIssueSliceStatus = true;
        bool _showWarningSliceStatus = true;
        bool _showCriticalSliceStatus = true;
        bool _showUntiledLinkedPairStatus = true;
#else
        bool _showMinorIssueSliceStatus = false;
        bool _showWarningSliceStatus = false;
        bool _showCriticalSliceStatus = false;
        bool _showUntiledLinkedPairStatus = true;
#endif

        public bool ShowInProgressSliceStatus
        {
            get => meshIncompleteView?.ShowInProgressSliceStatus ?? _showInProgressSliceStatus;
            set
            {
                _showInProgressSliceStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowInProgressSliceStatus = value;
            }
        }

        public bool ShowSectionReadySliceStatus
        {
            get => meshIncompleteView?.ShowSectionReadySliceStatus ?? _showSectionReadySliceStatus;
            set
            {
                _showSectionReadySliceStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowSectionReadySliceStatus = value;
            }
        }

        public bool ShowMinorIssueSliceStatus
        {
            get => meshIncompleteView?.ShowMinorIssueSliceStatus ?? _showMinorIssueSliceStatus;
            set
            {
                _showMinorIssueSliceStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowMinorIssueSliceStatus = value;
            }
        }

        public bool ShowWarningSliceStatus
        {
            get => meshIncompleteView?.ShowWarningSliceStatus ?? _showWarningSliceStatus;
            set
            {
                _showWarningSliceStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowWarningSliceStatus = value;
            }
        }

        public bool ShowCriticalSliceStatus
        {
            get => meshIncompleteView?.ShowCriticalSliceStatus ?? _showCriticalSliceStatus;
            set
            {
                _showCriticalSliceStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowCriticalSliceStatus = value;
            }
        }

        public bool ShowUntiledLinkedPairStatus
        {
            get => meshIncompleteView?.ShowUntiledLinkedPairStatus ?? _showUntiledLinkedPairStatus;
            set
            {
                _showUntiledLinkedPairStatus = value;
                if (meshIncompleteView != null)
                    meshIncompleteView.ShowUntiledLinkedPairStatus = value;
            }
        }

        /// <summary>Alias for <see cref="ShowCriticalSliceStatus"/>.</summary>
        public bool ShowFailedBoundingBoxes
        {
            get => ShowCriticalSliceStatus;
            set => ShowCriticalSliceStatus = value;
        }

        void ApplySliceStatusFiltersToIncompleteView()
        {
            if (meshIncompleteView is null)
                return;
            meshIncompleteView.ShowInProgressSliceStatus = _showInProgressSliceStatus;
            meshIncompleteView.ShowSectionReadySliceStatus = _showSectionReadySliceStatus;
            meshIncompleteView.ShowMinorIssueSliceStatus = _showMinorIssueSliceStatus;
            meshIncompleteView.ShowWarningSliceStatus = _showWarningSliceStatus;
            meshIncompleteView.ShowCriticalSliceStatus = _showCriticalSliceStatus;
            meshIncompleteView.ShowUntiledLinkedPairStatus = _showUntiledLinkedPairStatus;
        }

        public IndexLabelType VertexLabelType
        {
            get => PolyViews is null ? IndexLabelType.NONE : PolyViews.PointLabelType;
            set
            {
                if (PolyViews is not null)
                    PolyViews.PointLabelType = value;
            }
        }

        public bool ShowPolyIndexLabels => PolyViews?.LabelPolygonIndex ?? false;

        public bool ShowMeshIndexLabels => PolyViews?.LabelIndex ?? false;


        public bool ShowPolyPositionLabels => PolyViews?.LabelPosition ?? false;

        public readonly MorphologyGraph Graph;

        /// <summary>
        /// Volume XY SliceGraph subtracts from this structure. Shared with the parent cell so synapses mesh in the cell's frame.
        /// </summary>
        internal readonly Geometry.Vector2 SliceOrigin;

        Vector3? _placementOffset;

        /// <summary>
        /// World translation that puts this mesh back in volume XY. Always the slice-graph frame origin
        /// (parent cell center for synapses), so live placement stays registered for the whole run.
        /// </summary>
        internal Vector3 SliceGraphToVolumeOffset =>
            _placementOffset ?? new Vector3((float)SliceOrigin.X, (float)SliceOrigin.Y, 0f);

        /// <summary>
        /// Color from the structure type recorded on the morphology graph. Shared by the mesh and the BajajMultiTest legend.
        /// Top-level structures use <see cref="TopLevelMeshOpacity"/> so nested children show through the shell.
        /// </summary>
        internal static Color ColorForGraph(MorphologyGraph graph)
        {
            uint argb = graph?.structure?.Type?.Color ?? 0xFF808080u;
            Color color = argb.ToXNAColor();
            if (IsTopLevelMorphologyGraph(graph))
                return color.SetAlpha(TopLevelMeshOpacity);

            if (color.A == 0)
                color.A = 255;
            return color;
        }

        /// <summary>
        /// Used to lock the mesh views for individual slices
        /// </summary>
        private readonly SemaphoreSlim drawlock = new(1);
        private int _meshGeneration;
        private int _generateRunning;

        /// <summary>True while ConvertToMesh is in flight for this view.</summary>
        internal bool IsGeneratingMesh => Volatile.Read(ref _generateRunning) != 0;

        private SliceGraph _sliceGraph;

        /// <summary>Cached volume-space AABB for pick/framing; invalidated when mesh or placement changes.</summary>
        private bool _renderedBoundsValid;
        private Vector3 _renderedBoundsMin;
        private Vector3 _renderedBoundsMax;

        /// <summary>Last translation applied in <see cref="ApplySliceGraphPlacement"/>; skip redundant ModelMatrix writes.</summary>
        private Vector3 _lastAppliedPlacementOffset = new(float.NaN);

        /// <summary>
        /// Incomplete overlays are allocated after the first placement pass; remember which instance we stamped
        /// so a replaced view cannot sit forever in slice-local space under an offset-equality early-out.
        /// </summary>
        private MeshAssemblyPlannerIncompleteView _lastPlacedIncompleteView;

        /// <summary>
        /// Slices that produced no geometry because their topology could not be built.  Surfaced so a run that
        /// quietly dropped part of a cell is not mistaken for a complete one.
        /// </summary>
        internal IReadOnlyDictionary<ulong, string> FailedTopologySlices =>
            _sliceGraph?.FailedTopologySlices ?? EmptyFailedTopology;

        static readonly IReadOnlyDictionary<ulong, string> EmptyFailedTopology =
            new Dictionary<ulong, string>();

        /// <summary>Reusable single-element array for solid-mesh draws (avoids per-frame collection alloc).</summary>
        readonly MeshModel<VertexPositionNormalColor>[] _solidDrawModels = new MeshModel<VertexPositionNormalColor>[1];

        static readonly DepthStencilState OpaqueDepthState = new()
        {
            DepthBufferEnable = true,
            StencilEnable = false,
            DepthBufferWriteEnable = true,
            DepthBufferFunction = CompareFunction.LessEqual
        };

        /// <summary>
        /// Translucent top-level shells: test and write depth so only the nearest fragment along a ray
        /// updates color. Farther shell surfaces (e.g. the far wall of a closed cell) fail the depth test
        /// instead of alpha-blending through. Opaque children are drawn first, so their pixels remain
        /// under the blended shell.
        /// </summary>
        static readonly DepthStencilState TranslucentDepthState = new()
        {
            DepthBufferEnable = true,
            StencilEnable = false,
            DepthBufferWriteEnable = true,
            DepthBufferFunction = CompareFunction.LessEqual
        };

        /// <summary>
        /// Depth-only: write Z without touching color so back faces can occlude exterior children
        /// behind the cell before the translucent front pass runs.
        /// </summary>
        static readonly BlendState DepthOnlyBlendState = new()
        {
            ColorWriteChannels = ColorWriteChannels.None
        };

        /// <summary>Opposite winding cull so a front-face-culled mesh draws its back faces.</summary>
        internal static CullMode FlipCullMode(CullMode mode) => mode switch
        {
            CullMode.CullClockwiseFace => CullMode.CullCounterClockwiseFace,
            CullMode.CullCounterClockwiseFace => CullMode.CullClockwiseFace,
            _ => mode
        };

        public BajajMultiOTVAssignmentView(MorphologyGraph graph, Geometry.Vector2? sliceOrigin = null)
        {
            ///Takes a set of polygons and Z values and generates a meshView
            Graph = graph;
            SliceOrigin = sliceOrigin ?? graph.NodesBoundingBox.CenterPoint.XY();
            CullMode = IsTopLevelStructure
                ? CullMode.CullClockwiseFace
                : CullMode.None;
            //Same origin SliceGraph subtracts; apply immediately so incomplete overlays are correct
            //before GenerateMesh finishes (children must not wait on parent assembly).
            _placementOffset = new Vector3((float)SliceOrigin.X, (float)SliceOrigin.Y, 0f);

            /*
            Trace.WriteLine("Begin Slice graph construction");
            sliceGraph = SliceGraph.Create(graph, 2.0);
            Trace.WriteLine("End Slice graph construction");
            */

            ResetMesh();
        }


        /// <summary>
        /// Called when the test window is closed
        /// </summary>
        public void OnUnloadContent()
        {
        }

        /// <summary>
        /// GPU model of the root composite: the planner's leaves are built by this view's
        /// <see cref="MeshAssemblyPlanner.ModelFactory"/>, so they are <see cref="SliceGraphMeshModel"/>s.
        /// </summary>
        internal SliceGraphMeshModel RootDisplayModel => meshAssemblyPlan?.Root?.MeshModel as SliceGraphMeshModel;

        /// <summary>
        /// Called before GenerateMesh to reset the class views.
        /// </summary>
        internal void ResetMesh()
        {
            InvalidateRenderedBoundsCache();
            _lastAppliedPlacementOffset = new Vector3(float.NaN);
            _lastPlacedIncompleteView = null;
            //Keep the live view in the slice-graph frame even across ResetMesh; children share the
            //parent SliceOrigin and must not fall back to a transient null offset mid-regeneration.
            _placementOffset = new Vector3((float)SliceOrigin.X, (float)SliceOrigin.Y, 0f);
            SliceMeshView = new MeshView<VertexPositionColor>
            {
                Name = "Slice Mesh"
            };

            this.RegionViews.Clear();
            this.listLineViews.Clear();

            try
            {
                drawlock.Wait();
                this.MeshViews.Clear();
                MeshViews.Add(SliceMeshView);
            }
            finally
            {
                drawlock.Release();
            }

            CompositeMeshView = new MeshView<VertexPositionNormalColor>
            {
                Name = "Composite Mesh"
            };
            _assembledDisplayModel = null;
        }

        /// <summary>
        /// Rebuilds the slice graph and Bajaj mesh. Overlapping Start clicks are ignored until the current run finishes
        /// so completed slices cannot land on a planner that was replaced mid-run.
        /// </summary>
        /// <param name="prepThrottle">
        /// When set, limits how many structure pipelines run concurrently (prep through assembly wait). Face
        /// generation remains capped by <see cref="MeshParallelism.FaceSlots"/> inside each pipeline.
        /// </param>
        /// <param name="cancellationToken">Ends the run without an error; a structure that was not finished stays so.</param>
        internal async Task GenerateMesh(SemaphoreSlim prepThrottle = null, CancellationToken cancellationToken = default)
        {
            if (Interlocked.CompareExchange(ref _generateRunning, 1, 0) != 0)
                return;

            int generation = Interlocked.Increment(ref _meshGeneration);
            bool IsCurrent() => generation == Volatile.Read(ref _meshGeneration);
            bool holdsPrep = false;

            try
            {
                if (prepThrottle is not null)
                {
                    await prepThrottle.WaitAsync(cancellationToken).ConfigureAwait(false);
                    holdsPrep = true;
                }

            if (MeshViews.Count > 0)
                ResetMesh();

                //The pipeline itself is Hamr.Core's; this view only supplies the overlays it draws while it runs.
                //The handlers capture this generation's view rather than the field so a restart mid-topology
                //cannot feed a replaced view's contours into the new one.
                MeshAssemblyPlannerIncompleteView incompleteView = null;
                Color meshColor = ColorForGraph(Graph);
                StructureMeshHooks hooks = new()
                {
                    IsCurrent = IsCurrent,
                    PlanCreated = (plan, sliceGraph) =>
                    {
                        plan.ModelFactory = () => new SliceGraphMeshModel(meshColor);
                        meshAssemblyPlan = plan;
                        _sliceGraph = sliceGraph;
                        meshIncompleteView?.CancelRebuild();
                        //Quiet/headless runs never draw the in-progress overlay; skip its rebuild traffic.
                        bool buildIncompleteOverlay = Program.options?.Quiet != true;
                        incompleteView = buildIncompleteOverlay
                            ? new(plan, sliceGraph, deferLeafContours: true)
                            : null;
                        meshIncompleteView = incompleteView;
                        if (incompleteView is not null)
                        {
                            ApplySliceStatusFiltersToIncompleteView();
                            plan.UntiledLinkedOverlay += incompleteView.ApplyUntiledLinkedOverlay;
                        }
                        meshCompletedView = new MeshAssemblyPlannerCompletedView(meshAssemblyPlan)
                        {
                            Color = meshColor
                        };
                        //Overlays and completed models are created after the first Draw may already have cached
                        //placement as "applied". Force the next ApplySliceGraphPlacement to stamp ModelMatrix.
                        _lastAppliedPlacementOffset = new Vector3(float.NaN);
                    },
                    TopologyReady = (slice, topology) => incompleteView?.PublishLeafContour(slice.Key, topology),
                    //Branch AABBs only draw once their leaves have meshed, so they need not delay the first faces.
                    AfterTopology = () => incompleteView is null
                        ? Task.CompletedTask
                        : Task.Run(() =>
                        {
                            if (IsCurrent())
                                incompleteView.CompleteBranchOverlays();
                        })
                };

                MeshAssemblyPlanner finished = await StructureMesher.MeshAsync(
                    Graph, SliceOrigin, Program.options?.ContourSimplify ?? ContourSimplifyOptions.Default, FailedSliceLog, hooks, cancellationToken).ConfigureAwait(false);

                if (finished is null || !IsCurrent())
                    return;

                ViewIndex.ClampOrClear(ref iShownRegion, RegionViews.Count);
                iShownLineView ??= ViewIndex.LastOrNull(listLineViews.Count);
                ViewIndex.ClampOrClear(ref iShownLineView, listLineViews.Count);

            if (iShownMesh is null)
            {
                try
                {
                    await drawlock.WaitAsync();
                        iShownMesh = ViewIndex.LastOrNull(MeshViews.Count);
                }
                finally
                {
                    drawlock.Release();
                }
            }
                else
                {
                    ViewIndex.ClampOrClear(ref iShownMesh, MeshViews.Count);
                }

            if (meshAssemblyPlan.MeshAssembledEvent.IsSet
                && meshAssemblyPlan.Root?.MeshModel?.composite is { } composite
                && composite.Faces.Count > 0)
            {
                    if (RootDisplayModel is { } rootDisplayModel)
                        rootDisplayModel.Color = meshColor;
                    _assembledDisplayModel = BuildDisplayModelFromComposite(composite, meshColor);
                    InvalidateRenderedBoundsCache();
                    //New model has Identity ModelMatrix; force placement to re-apply next Draw.
                    _lastAppliedPlacementOffset = new Vector3(float.NaN);
                }
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Mesh generation failed for structure {Graph.StructureID}: {ex}");
            }
            finally
            {
                if (holdsPrep)
                    prepThrottle.Release();

                RefreshPlacementOffset();
                Interlocked.Exchange(ref _generateRunning, 0);
            }
        }

        private static MeshModel<VertexPositionNormalColor> BuildDisplayModelFromComposite(
            Mesh3D<MorphMeshVertex> composite, Color color)
        {
            var model = new MeshModel<VertexPositionNormalColor>();
            model.Vertices = [.. composite.Vertices.Select(v => new VertexPositionNormalColor(
                v.Position.ToXNAVector3(), v.Normal.ToXNAVector3(), color))];
            model.Edges = [.. composite.Faces.SelectMany(f => f.iVerts)];
            return model;
        }


        public void Draw(IMeshDrawHost window, Scene scene)
        {
            //window.GraphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil | ClearOptions.Target, Color.DarkGray, 1.0f, 0);
            StringBuilder ViewLabels = new();

            if (RegionViews != null && ViewIndex.InRange(iShownRegion, RegionViews.Count))
            {
                RegionViews[iShownRegion.Value].Draw(window, scene);
                ViewLabels.AppendLine("Region Pass #" + iShownRegion.Value);
            }


            /*lock (drawlock)
            {
            */
            if (ShowCompositeMesh == false)
            {
                if (MeshViews != null && ViewIndex.InRange(iShownMesh, MeshViews.Count))
                {
                    try
                    {
                        drawlock.Wait();
                        MeshViews[iShownMesh.Value].Draw(window.GraphicsDevice, window.Scene, BajajMultiAssignmentTest.CullModeForView(CullMode));
                        ViewLabels.AppendLine(MeshViews[iShownMesh.Value].Name);
                    }
                    finally
                    {
                        drawlock.Release();
                    }
                }
            }
            else
            {
                if (CompositeMeshView != null)
                {
                    CompositeMeshView.Draw(window.GraphicsDevice, window.Scene, BajajMultiAssignmentTest.CullModeForView(CullMode));
                    ViewLabels.AppendLine(CompositeMeshView.Name);
                }
            }
            //}


            if (listLineViews != null && ViewIndex.InRange(iShownLineView, listLineViews.Count))
            {
                int iShownLine = iShownLineView.Value;
                LineSetView lineView = listLineViews[iShownLine];

                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, 0);
                LineView.Draw(window.GraphicsDevice, window.Scene, window.lineManager, [.. lineView.LineViews]);
                window.GraphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1.0f, 0);
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 10);
                //CurveLabel.Draw(window.GraphicsDevice, window.Scene, window.spriteBatch, window.fontArial, window.curveManager, lineView.LineLables.ToArray());
                foreach (var labelsByFont in lineView.LineLabels.GroupBy(l => l.font))
                {
                    LabelView.Draw(window.spriteBatch, labelsByFont.Key, window.Scene, [.. labelsByFont]);
                }

                ViewLabels.AppendLine(lineView.Name);
            }
            /*
            if (lineViews != null && ShowPolygons && !ShowRegionPolygons)
            {
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, 0);
                LineView.Draw(window.GraphicsDevice, window.Scene, window.lineManager, lineViews.LineViews.ToArray());
                window.GraphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil, Color.Black, 1.0f, 0);
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 10);
                CurveLabel.Draw(window.GraphicsDevice, window.Scene, window.spriteBatch, window.fontArial, window.curveManager, lineViews.LineLables.ToArray());
                ViewLabels.AppendLine("Chords");
            }

            if (unfiltered_lineViews != null && ShowAllEdges)
            {
                LineView.Draw(window.GraphicsDevice, window.Scene, window.lineManager, unfiltered_lineViews.LineViews.ToArray());
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                CurveLabel.Draw(window.GraphicsDevice, window.Scene, window.spriteBatch, window.fontArial, window.curveManager, unfiltered_lineViews.LineLables.ToArray());
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                ViewLabels.AppendLine("Triangulation");
            }*/

            if (IncompletedVertexView != null && ShowCompletedVerticies)
            {
                IncompletedVertexView.Draw(window.GraphicsDevice, scene, OverlayStyle.Alpha);
                ViewLabels.AppendLine("Incomplete Vertices");
            }

            if (MeshVertsView != null && (this.VertexLabelType & IndexLabelType.MESH) > 0)
            {
                MeshVertsView.Draw(window.GraphicsDevice, scene, OverlayStyle.Alpha);
                ViewLabels.AppendLine("Mesh verticies");
            }

            if (RegionPolygonViews != null && ShowRegionPolygons)
            {

                LineView.Draw(window.GraphicsDevice, window.Scene, window.lineManager, [.. RegionPolygonViews.SelectMany(rpv => rpv.LineViews)]);
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                LabelView.Draw(window.spriteBatch, window.fontArial, scene, RegionLabelViews);
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                ViewLabels.AppendLine("Region Polygon Views");
            }

            if (OTVTableView != null)
            {
                LineView.Draw(window.GraphicsDevice, window.Scene, window.lineManager, [.. OTVTableView]);
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                ViewLabels.AppendLine("OTV Table");
            }

            if (this.PolyViews != null && !ShowRegionPolygons && ((this.VertexLabelType & IndexLabelType.MESH) == 0))
            {
                DeviceStateManager.SetDepthStencilValue(window.GraphicsDevice, window.GraphicsDevice.DepthStencilState.ReferenceStencil + 1);
                PolyViews.Draw(window, scene);
                ViewLabels.AppendLine("Poly Views");
            }

            LabelView label = new(ViewLabels.ToString(), scene.VisibleWorldBounds.UpperLeft, anchor: Anchor.BottomLeft, scaleFontWithScene: false);
            LabelView.Draw(window.spriteBatch, window.fontArial, scene, new LabelView[] { label });
        }

        public void Draw3D(IMeshDrawHost window, Scene3D scene)
        {
            ApplySliceGraphPlacement();
            scene.Viewport = window.GraphicsDevice.Viewport;

            bool translucent = IsTopLevelStructure;
            window.GraphicsDevice.BlendState = translucent ? BlendState.AlphaBlend : BlendState.Opaque;
            window.GraphicsDevice.DepthStencilState = translucent ? TranslucentDepthState : OpaqueDepthState;
            CullMode cull = BajajMultiAssignmentTest.CullModeForView(CullMode);

            if (ShowCompositeMesh == false)
            {
                MeshView<VertexPositionColor> sliceView = null;
                try
                {
                    drawlock.Wait();
                    if (ViewIndex.InRange(iShownMesh, MeshViews.Count))
                        sliceView = MeshViews[iShownMesh.Value];
                }
                finally
                {
                    drawlock.Release();
                }

                sliceView?.Draw(window.GraphicsDevice, scene, cull);
                return;
            }

            if (CompositeMeshView is null)
                return;

            if (ShowAssemblyBoundingBoxes && meshIncompleteView != null)
            {
                var incompleteModels = meshIncompleteView.MeshModels;
                if (incompleteModels.Length > 0)
                    MeshView<VertexPositionColor>.Draw(window.GraphicsDevice, scene, window.basicEffect,
                        cull, FillMode.WireFrame, incompleteModels);
            }

            DrawSolidCompositeMesh(window, scene, cull);
        }

        /// <summary>
        /// Depth-only back faces of a top-level shell. Run before opaque children so geometry behind the
        /// cell fails the depth test; interior children (in front of that far wall) still draw and remain
        /// visible under the later translucent front pass.
        /// Skipped when cull is <see cref="CullMode.None"/> (both faces already drawn in the color pass).
        /// </summary>
        public void Draw3DShellDepthOccluder(IMeshDrawHost window, Scene3D scene)
        {
            if (!IsTopLevelStructure || !ShowCompositeMesh || CompositeMeshView is null)
                return;

            CullMode frontCull = BajajMultiAssignmentTest.CullModeForView(CullMode);
            if (frontCull == CullMode.None)
                return;

            ApplySliceGraphPlacement();
            scene.Viewport = window.GraphicsDevice.Viewport;

            var device = window.GraphicsDevice;
            BlendState previousBlend = device.BlendState;
            DepthStencilState previousDepth = device.DepthStencilState;
            try
            {
                device.BlendState = DepthOnlyBlendState;
                device.DepthStencilState = OpaqueDepthState;
                DrawSolidCompositeMesh(window, scene, FlipCullMode(frontCull));
            }
            finally
            {
                device.BlendState = previousBlend;
                device.DepthStencilState = previousDepth;
            }
        }

        void DrawSolidCompositeMesh(IMeshDrawHost window, Scene3D scene, CullMode cull)
        {
                            bool drewSolidMesh = false;
                            var rootMeshModel = RootDisplayModel;
            if (rootMeshModel?.model?.Vertices?.Length > 0)
                            {
                _solidDrawModels[0] = rootMeshModel.model;
                                    MeshView<VertexPositionNormalColor>.Draw(window.GraphicsDevice, scene,
                    window.basicEffect, cull, FillMode.Solid, _solidDrawModels);
                                    drewSolidMesh = true;
                            }

                            if (!drewSolidMesh && _assembledDisplayModel != null)
                            {
                _solidDrawModels[0] = _assembledDisplayModel;
                                MeshView<VertexPositionNormalColor>.Draw(window.GraphicsDevice, scene,
                    window.basicEffect, cull, FillMode.Solid, _solidDrawModels);
                            }
                            else if (!drewSolidMesh && meshCompletedView != null)
            {
                                MeshView<VertexPositionNormalColor>.Draw(window.GraphicsDevice, scene,
                    window.basicEffect, cull, FillMode.Solid, meshCompletedView.MeshModels);
            }
        }

        /// <summary>
        /// Put this mesh at volume XY. SliceGraph subtracted <see cref="SliceOrigin"/> (the parent cell's location center).
        /// </summary>
        private void ApplySliceGraphPlacement()
        {
            Vector3 offset = SliceGraphToVolumeOffset;
            Matrix m = Matrix.CreateTranslation(offset);

            bool offsetChanged = offset != _lastAppliedPlacementOffset;
            bool incompleteChanged = !ReferenceEquals(_lastPlacedIncompleteView, meshIncompleteView);
            if (offsetChanged || incompleteChanged)
            {
                //Bounding boxes keep their size in their own ModelMatrix, so they compose placement.
                meshIncompleteView?.ApplyPlacement(m);
                _lastPlacedIncompleteView = meshIncompleteView;
            }

            //Mesh models are born with Identity ModelMatrix as slices merge. A pure offset-equality early-out
            //left those new models in slice-local space while the camera framed volume bounds (children that
            //had already been stamped looked correct; parent progress sat in a cloud offset by SliceOrigin).
            var root = RootDisplayModel?.model;
            if (root != null && root.ModelMatrix.Translation != offset)
                root.ModelMatrix = m;
            if (_assembledDisplayModel != null && _assembledDisplayModel.ModelMatrix.Translation != offset)
                _assembledDisplayModel.ModelMatrix = m;
            if (meshCompletedView?.MeshModels != null)
            {
                foreach (var model in meshCompletedView.MeshModels)
                {
                    if (model != null && model.ModelMatrix.Translation != offset)
                        model.ModelMatrix = m;
                }
            }

            _lastAppliedPlacementOffset = offset;
        }

        /// <summary>
        /// Live-view translation is always the inverse of the slice-graph XY origin.
        ///
        /// Children are meshed in the parent cell's frame (<see cref="SliceOrigin"/> = parent center), so
        /// translating by that same origin keeps synapses registered to the cell for the whole run. Remapping
        /// via mesh AABB after assembly made children jump whenever the mesh center disagreed with the
        /// annotation-relative center, and left them misaligned with a parent still using <see cref="SliceOrigin"/>
        /// mid-assembly.
        ///
        /// Collada export still uses <see cref="MeshedStructure.VolumePlacementCenter"/> (annotation AABB), which is independent
        /// of this live-view offset.
        /// </summary>
        void RefreshPlacementOffset()
        {
            _placementOffset = new Vector3((float)SliceOrigin.X, (float)SliceOrigin.Y, 0f);
            InvalidateRenderedBoundsCache();
            _lastAppliedPlacementOffset = new Vector3(float.NaN);
            _lastPlacedIncompleteView = null;
        }

        /// <summary>This structure as the exporter sees it.</summary>
        internal MeshedStructure ToMeshedStructure() => new(Graph, meshAssemblyPlan, SliceOrigin);

        bool TryGetLocalMeshBounds(out Vector3 min, out Vector3 max)
        {
            Vector3 boundsMin = new(float.MaxValue);
            Vector3 boundsMax = new(float.MinValue);
            bool any = false;

            void Include(Vector3 p)
            {
                boundsMin = Vector3.Min(boundsMin, p);
                boundsMax = Vector3.Max(boundsMax, p);
                any = true;
            }

            //Prefer the composite AABB when assembly is finished — O(1) vs scanning every vertex.
            var composite = meshAssemblyPlan?.Root?.MeshModel?.composite;
            if (meshAssemblyPlan?.MeshAssembledEvent.IsSet == true
                && composite is not null
                && composite.Vertices.Count > 0)
            {
                Geometry.Box box = composite.BoundingBox;
                if (box != default)
                {
                    min = box.MinCorner.ToXNAVector3();
                    max = box.MaxCorner.ToXNAVector3();
                    return true;
                }
            }

            if (_assembledDisplayModel?.Vertices != null)
            {
                foreach (var v in _assembledDisplayModel.Vertices)
                    Include(v.Position);
            }

            var rootModel = RootDisplayModel?.model;
            if (rootModel?.Vertices != null)
            {
                foreach (var v in rootModel.Vertices)
                    Include(v.Position);
            }

            if (meshCompletedView?.MeshModels != null)
            {
                foreach (var model in meshCompletedView.MeshModels)
                {
                    if (model?.Vertices == null)
                        continue;
                    foreach (var v in model.Vertices)
                        Include(v.Position);
                }
            }

            if (composite?.Vertices != null)
            {
                foreach (var v in composite.Vertices)
                    Include(v.Position.ToXNAVector3());
            }

            min = boundsMin;
            max = boundsMax;
            return any;
        }

        void InvalidateRenderedBoundsCache() => _renderedBoundsValid = false;

        /// <summary>
        /// Give <paramref name="add"/> every vertex drawn for this structure, in volume space.  Only a finished
        /// assembly is read vertex by vertex: until <c>MeshAssembledEvent</c> is set, merge threads still add to the
        /// composite.  A structure still assembling gives the eight corners of its bounds instead.
        /// </summary>
        /// <returns>False when the structure has no geometry yet.</returns>
        internal bool TryAddRenderedVertices(Action<Vector3> add)
        {
            var composite = meshAssemblyPlan?.Root?.MeshModel?.composite;
            if (meshAssemblyPlan?.MeshAssembledEvent.IsSet == true && composite is not null && composite.Vertices.Count > 0)
            {
                Vector3 offset = SliceGraphToVolumeOffset;
                foreach (var v in composite.Vertices)
                    add(v.Position.ToXNAVector3() + offset);
                return true;
            }

            if (!TryGetRenderedMeshBounds(out Vector3 min, out Vector3 max))
                return false;

            CameraFit.ForEachCorner(min, max, add);
            return true;
        }

        /// <summary>
        /// Axis-aligned bounds of mesh geometry actually drawn in 3D (volume XY, slice-graph Z).
        /// </summary>
        public bool TryGetRenderedMeshBounds(out Vector3 min, out Vector3 max)
        {
            if (_renderedBoundsValid)
            {
                min = _renderedBoundsMin;
                max = _renderedBoundsMax;
                return true;
            }

            if (!TryGetLocalMeshBounds(out min, out max))
                return false;

            Vector3 offset = SliceGraphToVolumeOffset;
            min += offset;
            max += offset;
            _renderedBoundsMin = min;
            _renderedBoundsMax = max;
            _renderedBoundsValid = true;
            return true;
        }

        /// <summary>
        /// Nearest composite face struck by <paramref name="volumeRay"/>.  The ray must be expressed in the
        /// same space <see cref="TryGetRenderedMeshBounds"/> reports: model placement applied, the scene
        /// Z-flip not.
        ///
        /// Returns false until this structure's assembly has finished, because the composite is still being
        /// mutated by merge threads before that point.
        /// </summary>
        /// <param name="iVerts">Composite vertex indices of the struck triangle.</param>
        /// <param name="distance">Distance from the ray origin to the hit, in volume units.</param>
        /// <param name="boxEntryDistance">
        /// Ray parameter where the volume AABB is entered. Callers use this to skip structures whose box
        /// is farther than an already-found face hit.
        /// </param>
        public bool TryPickCompositeFace(in Geometry.Ray3D volumeRay, out int[] iVerts, out double distance, out double boxEntryDistance)
        {
            iVerts = null;
            distance = double.MaxValue;
            boxEntryDistance = double.MaxValue;

            //Background merges add faces and vertices to the root composite, so enumerating it mid-assembly threw
            //"Collection was modified after the enumerator was instantiated" on the draw thread.  MeshAssembledEvent
            //is set only after FinalizeRootComposite, so the composite is immutable once it is signalled.
            if (meshAssemblyPlan?.MeshAssembledEvent.IsSet != true)
                return false;

            var composite = meshAssemblyPlan.Root?.MeshModel?.composite;
            if (composite is null || composite.Faces.Count == 0)
                return false;

            if (!TryGetRenderedMeshBounds(out Vector3 boundsMin, out Vector3 boundsMax))
                return false;

            Geometry.Vector3 min = new(boundsMin.X, boundsMin.Y, boundsMin.Z);
            Geometry.Vector3 max = new(boundsMax.X, boundsMax.Y, boundsMax.Z);
            if (!Geometry.RayIntersection.TryIntersectBox(volumeRay, min, max, out boxEntryDistance))
                return false;

            //ApplySliceGraphPlacement is a pure translation, so undoing it leaves the direction unit length
            //and keeps hit distances comparable between structure views.
            Vector3 offset = SliceGraphToVolumeOffset;
            Geometry.Ray3D localRay = new(
                volumeRay.Origin - new Geometry.Vector3(offset.X, offset.Y, offset.Z),
                volumeRay.Direction);

            foreach (IFace face in composite.Faces)
            {
                var verts = face.iVerts;
                if (verts.Length < 3)
                    continue;

                Geometry.Vector3 a = composite[verts[0]].Position;

                //Faces are normally triangles; fan-triangulate the rare quad rather than skipping it.
                for (int i = 1; i + 1 < verts.Length; i++)
                {
                    Geometry.Vector3 b = composite[verts[i]].Position;
                    Geometry.Vector3 c = composite[verts[i + 1]].Position;

                    //Composite winding is not reliable enough to cull back faces during picking.
                    if (!Geometry.RayIntersection.TryIntersectTriangle(localRay, a, b, c, out double hitDistance))
                        continue;

                    if (hitDistance >= distance)
                        continue;

                    distance = hitDistance;
                    iVerts = [verts[0], verts[i], verts[i + 1]];
                }
            }

            return iVerts is not null;
        }

        /// <summary>
        /// The nearest outline under the ray that is linked to a neighbour without a surface between them (drawn in
        /// magenta), if it is nearer than <paramref name="distance"/>.  An outline counts as its bounding rectangle.
        /// </summary>
        public MorphologyNode UntiledOutlineAt(in Geometry.Ray3D volumeRay, ref double distance)
        {
            if (!ShowUntiledLinkedPairStatus || meshIncompleteView is null || volumeRay.Direction.Z == 0)
                return null;

            MorphologyNode nearest = null;
            foreach (ulong id in meshIncompleteView.UntiledLinkedLocations)
            {
                if (!Graph.Nodes.TryGetValue(id, out MorphologyNode node))
                    continue;

                double along = (node.Z - volumeRay.Origin.Z) / volumeRay.Direction.Z;
                if (along <= 0 || along >= distance)
                    continue;

                Geometry.Vector3 at = volumeRay.PointAt(along);
                Geometry.Box box = node.BoundingBox;
                if (at.X < box.MinVals[0] || at.X > box.MaxVals[0] || at.Y < box.MinVals[1] || at.Y > box.MaxVals[1])
                    continue;

                nearest = node;
                distance = along;
            }

            return nearest;
        }

        /// <summary>
        /// Looks for a vertex ahead of the ray's origin that is closer to the ray, seen from there, than
        /// <paramref name="smallestAngle"/> (a squared tangent), and gives how far along the ray it lies.
        /// </summary>
        public void FindVertexNearestRay(in Geometry.Ray3D volumeRay, ref double smallestAngle, ref double? distance)
        {
            //As in TryPickCompositeFace: the composite is only safe to read once it is assembled.
            if (meshAssemblyPlan?.MeshAssembledEvent.IsSet != true || meshAssemblyPlan.Root?.MeshModel?.composite is not { } composite)
                return;

            Vector3 offset = SliceGraphToVolumeOffset;
            Geometry.Vector3 origin = volumeRay.Origin - new Geometry.Vector3(offset.X, offset.Y, offset.Z);
            for (int i = 0; i < composite.Vertices.Count; i++)
            {
                Geometry.Vector3 toVertex = composite[i].Position - origin;
                double along = Geometry.Vector3.Dot(toVertex, volumeRay.Direction);
                if (along <= 0)
                    continue;

                double angle = (Geometry.Vector3.Dot(toVertex, toVertex) / (along * along)) - 1;
                if (angle >= smallestAngle)
                    continue;

                smallestAngle = angle;
                distance = along;
            }
        }

        /// <inheritdoc cref="TryPickCompositeFace(in Geometry.Ray3D, out int[], out double, out double)"/>
        public bool TryPickCompositeFace(in Geometry.Ray3D volumeRay, out int[] iVerts, out double distance) =>
            TryPickCompositeFace(volumeRay, out iVerts, out distance, out _);

        /// <summary>
        /// Annotation provenance of a composite vertex.  Cap and medial-axis vertices carry no
        /// <see cref="Geometry.IShapeIndex"/> and therefore no annotation, which the caller must report
        /// rather than hide.
        /// </summary>
        public bool TryGetVertexLocationID(int iVert, out ulong locationID)
        {
            locationID = 0;
            var composite = meshAssemblyPlan?.Root?.MeshModel?.composite;
            if (composite is null || iVert < 0 || iVert >= composite.Vertices.Count)
                return false;

            //SliceGraphMeshModel reindexes every composite vertex to its MorphologyNode key, and
            //MorphologyNode.ID is the annotation Location.ID.
            var shapeIndex = composite[iVert].ShapeIndex;
            if (shapeIndex is null)
                return false;

            locationID = (ulong)shapeIndex.ShapeIndex;
            return true;
        }

        /// <summary>
        /// The locations a composite face joins and their sections, nearest corner to <paramref name="hit"/> first.  Empty for
        /// a face made only of vertices the mesher added.
        /// </summary>
        public List<(ulong ID, int Section)> LocationsByDistance(int[] iVerts, Geometry.Vector3 hit)
        {
            Vector3 offset = SliceGraphToVolumeOffset;
            Geometry.Vector3 local = hit - new Geometry.Vector3(offset.X, offset.Y, offset.Z);
            var composite = meshAssemblyPlan.Root.MeshModel.composite;
            List<(ulong, int)> locations = [];
            foreach (int iVert in iVerts.OrderBy(i => Geometry.Vector3.Distance(composite[i].Position, local)))
            {
                if (TryGetVertexLocationID(iVert, out ulong id) && Graph.Nodes.TryGetValue(id, out MorphologyNode node)
                    && !locations.Contains((id, (int)node.UnscaledZ)))
                    locations.Add((id, (int)node.UnscaledZ));
            }

            return locations;
        }

        /// <summary>
        /// GPU mesh currently drawn for picking highlight. Prefer the live root model; fall back to the
        /// post-assembly display copy.  When <paramref name="modelLock"/> is non-null, callers must take a
        /// write lock around vertex color mutations.
        /// </summary>
        public bool TryGetSelectableDisplayModel(
            out MeshModel<VertexPositionNormalColor> model,
            out ReaderWriterLockSlim modelLock)
        {
            model = null;
            modelLock = null;

            var rootMeshModel = RootDisplayModel;
            if (rootMeshModel?.model?.Vertices?.Length > 0)
            {
                model = rootMeshModel.model;
                modelLock = rootMeshModel.ModelLock;
                return true;
            }

            if (_assembledDisplayModel?.Vertices?.Length > 0)
            {
                model = _assembledDisplayModel;
                return true;
            }

            return false;
        }
    }

/// <summary>
/// Generates a single mesh for a cell or a subset of a cell based on a Z range.  Used to debug the generation of whole cells and the merging of multiple slice meshes.
/// </summary>
class BajajMultiAssignmentTest : ITestLegend, ITestHotkeyHelp
{
    public string Title => this.GetType().Name;

    /// <summary>Scene clear colour: dark grey at 64/256 per channel, as in MonogameTestbed.</summary>
    static readonly Color DefaultBackground = new(64f / 256f, 64f / 256f, 64f / 256f);

    static void SyncViewport(Scene scene, GraphicsDevice device)
    {
        if (scene is not null && device is not null && !scene.Viewport.Equals(device.Viewport))
            scene.Viewport = device.Viewport;
    }

    static void SyncViewport(Scene3D scene, GraphicsDevice device)
    {
        if (scene is not null && device is not null && !scene.Viewport.Equals(device.Viewport))
            scene.Viewport = device.Viewport;
    }

    /// <summary>Backface culling on the top-level cell shells (View menu, K).</summary>
    public bool BackfaceCulling
    {
        get => BackfaceCullingEnabled;
        set => SetBackfaceCulling(value);
    }

    /// <summary>Assembly bounding-box overlay on every structure (View menu, B).</summary>
    public bool ShowAssemblyBoundingBoxes
    {
        get => WrapViews.Any(v => v.ShowAssemblyBoundingBoxes);
        set
        {
            foreach (var wrapView in WrapViews)
                wrapView.ShowAssemblyBoundingBoxes = value;
            _hudDirty = true;
        }
    }

    /// <summary>Reflect volume Z in the 3D view (View menu, I); export stays in volume coordinates.</summary>
    public bool InvertZ
    {
        get => Program.options?.InvertZ == true;
        set
        {
            if (Program.options is null || Program.options.InvertZ == value)
                return;
            Program.options.InvertZ = value;
            if (scene3D != null)
                scene3D.World = ViewZAxisWorld;
            if (_window != null)
                FrameCameraOnRenderedMesh(_window);
            _hudDirty = true;
        }
    }

    /// <summary>Aim the camera at the meshes (View menu, F).</summary>
    public void FrameCamera()
    {
        if (_window != null)
            FrameCameraOnRenderedMesh(_window);
    }

    /// <summary>Structures whose meshing has finished, of all queued; after <see cref="Stop"/>, the ones it kept.</summary>
    public (int Done, int Total) StructureProgress => (IsStopped ? WrapViews.Count : Volatile.Read(ref _structuresDone), StructureCount);

    int _structuresDone;

    /// <summary>How many structures this run meshes.</summary>
    internal int StructureCount { get; set; }

    /// <summary>How many structure IDs were entered for this run; the structures it meshes also hold their children.</summary>
    internal int RequestedCount { get; private set; }

    /// <summary>Whether this run loaded the children (synapses and so on) of the IDs entered.</summary>
    internal bool ChildrenIncluded { get; private set; }

    /// <summary>Also the lock that decides whether a stop or the opening of the report came first.</summary>
    readonly CancellationTokenSource _stop = new();

    /// <summary>Cancelled by <see cref="Stop"/>.</summary>
    public CancellationToken StopToken => _stop.Token;

    /// <summary>True once <see cref="Stop"/> ended the run before every structure was meshed.</summary>
    public bool IsStopped => _stop.IsCancellationRequested;

    /// <summary>
    /// End the download, the correction and the meshing.  Finished structures stay and can be saved.  The others leave
    /// the view here, so nothing a worker still delivers is shown or counted.  Call it on the thread that draws.
    /// </summary>
    /// <returns>False when no structure is finished, so there is nothing to show.</returns>
    public bool Stop()
    {
        if (Initialized && Volatile.Read(ref _structuresDone) == StructureCount)
            return true; //Everything is meshed; the run is only writing its files.

        lock (_stop)
            _stop.Cancel();

        HashSet<ulong> kept = Initialized ? KeepFinishedStructures() : [];
        _failedSliceLog?.Stop(kept, StructureCount);
        return kept.Count > 0;
    }

    HashSet<ulong> KeepFinishedStructures()
    {
        _wrapViews.RemoveAll(view =>
        {
            if (view.ToMeshedStructure().IsAssembled)
                return false;
            view.meshIncompleteView?.CancelRebuild();
            return true;
        });
        PublishWrapViewsSnapshot();
        _hudDirty = true;
        return [.. _wrapViews.Select(view => view.Graph.StructureID)];
    }

    /// <summary>Failed slices across every structure so far.</summary>
    public int FailedSliceCount => CountFailedSlices().Total;

    /// <summary>The failed-slice report file of this run; null when none could be written.  It may have been removed since.</summary>
    public string FailedSliceReportPath => _failedSliceLog?.Path;

    /// <summary>Why this run has no report file, in plain words; null when it has one.</summary>
    public string FailedSliceReportProblem => _failedSliceLog?.Problem;

    /// <summary>Asked for by Ctrl+S in the 3D view; the window shows its save dialog.</summary>
    public event Action SaveRequested;

    /// <summary>The files for the -o folder could not all be written: what went wrong, in plain words.</summary>
    public event Action<string> ExportFailed;

    /// <summary>Asked for by the PrintScreen key in the 3D view; the window asks before it writes one file per structure.</summary>
    public event Action SaveEachRequested;

    bool BackfaceCullingEnabled =>
        WrapViews.Any(wrapView => wrapView.IsTopLevelStructure && wrapView.CullMode != CullMode.None);

    void SetBackfaceCulling(bool enabled)
    {
        foreach (var wrapView in WrapViews)
        {
            // Child sheets are intentionally double-sided; culling controls the enclosing cell shells.
            wrapView.CullMode = enabled && wrapView.IsTopLevelStructure
                ? CullMode.CullClockwiseFace
                : CullMode.None;
        }
    }

    readonly HotkeyCommandSet Hotkeys = new();
    bool _hotkeysRegistered;

    public IReadOnlyList<HotkeyBinding> GetHotkeyBindings()
    {
        EnsureHotkeys();
        return Hotkeys.ToHelpBindings();
    }

    void EnsureHotkeys()
    {
        if (_hotkeysRegistered)
            return;
        _hotkeysRegistered = true;

        Hotkeys.Add(
            "B",
            HamrText.Plain(HamrText.ProgressBoxes),
            HotkeyCommandSet.KeyOr(Keys.B, i => i.Gamepad.RightStick_Clicked),
            () =>
            {
                foreach (var wrapView in WrapViews)
                    wrapView.ShowAssemblyBoundingBoxes = !wrapView.ShowAssemblyBoundingBoxes;
                _hudDirty = true;
            });

        Hotkeys.Add(
            "R",
            $"Problem highlighting: {HamrText.BrokenSurface}",
            HotkeyCommandSet.Key(Keys.R),
            () =>
            {
                ShowCriticalSliceStatus = !ShowCriticalSliceStatus;
                _hudDirty = true;
            });

        Hotkeys.Add(
            "K",
            HamrText.Plain(HamrText.HideInnerFaces),
            HotkeyCommandSet.KeyOr(Keys.K, i => i.Gamepad.LeftStick_Clicked),
            () => SetBackfaceCulling(!BackfaceCullingEnabled));

        Hotkeys.AddHelpOnly(
            "Left click",
            "Select the slice under the cursor (click empty space to clear)");

        Hotkeys.Add(
            "F",
            HamrText.Plain(HamrText.ResetCamera),
            HotkeyCommandSet.Key(Keys.F),
            () =>
            {
                if (_window != null)
                    FrameCameraOnRenderedMesh(_window);
            });

        Hotkeys.Add(
            "I",
            HamrText.Plain(HamrText.InvertZAxis),
            HotkeyCommandSet.Key(Keys.I),
            () =>
            {
                if (Program.options is null)
                    return;
                Program.options.InvertZ = !Program.options.InvertZ;
                if (scene3D != null)
                    scene3D.World = ViewZAxisWorld;
                if (_window != null)
                    FrameCameraOnRenderedMesh(_window);
                _hudDirty = true;
            });

        Hotkeys.Add(
            "Ctrl+S",
            HamrText.Plain(HamrText.SaveMesh),
            i => i.Gamepad.Back_Clicked
                || (i.Keyboard.Pressed(Keys.S)
                    && (i.Keyboard.Down(Keys.LeftControl) || i.Keyboard.Down(Keys.RightControl))),
            () => SaveRequested?.Invoke());

        Hotkeys.Add(
            "Print Screen",
            $"{HamrText.Plain(HamrText.SaveEachStructure)} (one file each; it asks first)",
            HotkeyCommandSet.KeyOr(Keys.PrintScreen, i => i.Gamepad.Back_Clicked),
            () => SaveEachRequested?.Invoke());

        Hotkeys.AddHelpOnly(HamrText.Gamepad + "sticks (click), Back", $"Left: {HamrText.Plain(HamrText.HideInnerFaces)}. Right: {HamrText.Plain(HamrText.ProgressBoxes)}. Back: {HamrText.Plain(HamrText.SaveMesh)}");

        Hotkeys.Add(
            HamrText.Gamepad + "left shoulder",
            "Show the joined mesh or the separate slices",
            i => i.Gamepad.LeftShoulder_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                    wrapView.ShowCompositeMesh = !wrapView.ShowCompositeMesh;
            });

        Hotkeys.Add(
            HamrText.Gamepad + "Start",
            "Build the meshes again",
            i => i.Gamepad.Start_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                {
                    if (wrapView.IsGeneratingMesh)
                        continue;
                    if (ReferenceEquals(_selectedView, wrapView))
                        ClearMeshSelection();
                    _ = wrapView.GenerateMesh();
                }
            });

        Hotkeys.Add(
            HamrText.Gamepad + "A, B, Y, X",
            "For checking the mesher: step through its meshes, lines and regions; X shows finished points",
            i => i.Gamepad.A_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                {
                    wrapView.iShownMesh = wrapView.iShownMesh.HasValue ? wrapView.iShownMesh.Value + 1 : 0;
                    if (wrapView.iShownMesh.HasValue && wrapView.iShownMesh.Value >= wrapView.MeshViews.Count)
                        wrapView.iShownMesh = null;
                }
            });

        Hotkeys.Add(
            "B",
            "Cycle line views",
            i => i.Gamepad.B_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                {
                    wrapView.iShownLineView = wrapView.iShownLineView.HasValue ? wrapView.iShownLineView.Value + 1 : 0;
                    if (wrapView.iShownLineView.HasValue && wrapView.iShownLineView.Value >= wrapView.listLineViews.Count)
                        wrapView.iShownLineView = null;
                    Trace.WriteLine(wrapView.iShownLineView.ToString());
                }
            },
            includeInHelp: false);

        Hotkeys.Add(
            "Y",
            "Next region pass",
            i => i.Gamepad.Y_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                {
                    wrapView.iShownRegion = wrapView.iShownRegion.HasValue ? wrapView.iShownRegion.Value + 1 : 0;
                    if (wrapView.iShownRegion.HasValue && wrapView.iShownRegion.Value >= wrapView.RegionViews.Count)
                        wrapView.iShownRegion = null;
                }
            },
            includeInHelp: false);

        Hotkeys.Add(
            "X",
            "Toggle completed vertices",
            i => i.Gamepad.X_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                    wrapView.ShowCompletedVerticies = !wrapView.ShowCompletedVerticies;
            },
            includeInHelp: false);

        Hotkeys.Add(
            HamrText.Gamepad + "right shoulder",
            "For checking the mesher: number the points",
            i => i.Gamepad.RightShoulder_Clicked,
            () =>
            {
                foreach (var wrapView in WrapViews)
                {
                    if ((wrapView.VertexLabelType & (IndexLabelType.MESH | IndexLabelType.POLYGON)) == 0)
                        wrapView.VertexLabelType |= IndexLabelType.MESH;
                    else if ((wrapView.VertexLabelType & IndexLabelType.POLYGON) > 0)
                        wrapView.VertexLabelType = IndexLabelType.NONE;
                    else if ((wrapView.VertexLabelType & IndexLabelType.MESH) == 0)
                    {
                        wrapView.VertexLabelType |= IndexLabelType.MESH;
                        wrapView.VertexLabelType ^= IndexLabelType.POLYGON;
                    }
                    else if ((wrapView.VertexLabelType & IndexLabelType.POLYGON) == 0)
                    {
                        wrapView.VertexLabelType |= IndexLabelType.POLYGON;
                        wrapView.VertexLabelType ^= IndexLabelType.MESH;
                    }
                }
            });
    }

    public string ModeDescription => string.Empty;

    public string ActiveViewDescription => string.Empty;

    IReadOnlyList<LegendEntry> _cachedLegendEntries;
    int _legendCacheWrapCount = -1;

    public IReadOnlyList<LegendEntry> LegendEntries
    {
        get
        {
            IReadOnlyList<BajajMultiOTVAssignmentView> views = WrapViews;
            if (_cachedLegendEntries != null && _legendCacheWrapCount == views.Count)
                return _cachedLegendEntries;

            Dictionary<ulong, LegendEntry> byType = [];
            foreach (var wrapView in views)
            {
                var type = wrapView.Graph?.structure?.Type;
                if (type is null || byType.ContainsKey(type.ID))
                    continue;

                string name = type.Name;
                if (string.IsNullOrWhiteSpace(name))
                    name = type.Code;
                if (string.IsNullOrWhiteSpace(name))
                    name = $"Type {type.ID}";

                byType[type.ID] = new LegendEntry(name, BajajMultiOTVAssignmentView.ColorForGraph(wrapView.Graph));
            }

            List<LegendEntry> entries = [.. byType.Values.OrderBy(e => e.Text, StringComparer.OrdinalIgnoreCase)];
            entries.Add(new LegendEntry("Left click: select the slice under the cursor (click empty space to clear)", Color.Magenta));
            entries.Add(new LegendEntry("F: bring the whole mesh into view", Color.White));

            _legendCacheWrapCount = views.Count;
            _cachedLegendEntries = entries;
            return entries;
        }
    }

    Scene scene;
    Scene3D scene3D;
    IMeshDrawHost _window;
    readonly TestInputContext Input = new();
    /// <summary>
    /// World transform that reflects volume Z through the XY plane when <see cref="Program.CommandLineOptions.InvertZ"/> is set.
    /// Camera3D uses +Z as up; this keeps exported DAE in volume coordinates.
    /// </summary>
    internal static Matrix ViewZAxisWorld =>
        Program.options?.InvertZ == true
            ? Matrix.CreateScale(1f, 1f, -1f)
            : Matrix.Identity;

    /// <summary>
    /// Swap clockwise/counterclockwise culling when the view Z reflection reverses winding.
    /// </summary>
    internal static CullMode CullModeForView(CullMode mode)
    {
        if (Program.options?.InvertZ != true)
            return mode;

        return mode switch
        {
            CullMode.CullClockwiseFace => CullMode.CullCounterClockwiseFace,
            CullMode.CullCounterClockwiseFace => CullMode.CullClockwiseFace,
            _ => mode
        };
    }

    AnnotationVizLib.MorphologyGraph graph;

    //Polygon A;
    //Polygon B;

    readonly MeshCameraControls _cameraControls = new();
    readonly Stopwatch _frameTime = Stopwatch.StartNew();
    bool _middleButtonWasDown;
    readonly List<BajajMultiOTVAssignmentView> _wrapViews = [];

    /// <summary>
    /// Copy-on-write snapshot of <see cref="_wrapViews"/>.  Init reports Initialized as soon as the mesh tasks
    /// start, so the game loop enumerates these views on a different thread than the one that populates them.
    /// Publishing an array keeps that enumeration valid no matter when a view is added.
    /// </summary>
    BajajMultiOTVAssignmentView[] _wrapViewsSnapshot = [];

    internal IReadOnlyList<BajajMultiOTVAssignmentView> WrapViews => Volatile.Read(ref _wrapViewsSnapshot);

    internal void AddWrapView(BajajMultiOTVAssignmentView view)
    {
        view.ShowInProgressSliceStatus = _showInProgressSliceStatus;
        view.ShowSectionReadySliceStatus = _showSectionReadySliceStatus;
        view.ShowMinorIssueSliceStatus = _showMinorIssueSliceStatus;
        view.ShowWarningSliceStatus = _showWarningSliceStatus;
        view.ShowCriticalSliceStatus = _showCriticalSliceStatus;
        view.ShowUntiledLinkedPairStatus = _showUntiledLinkedPairStatus;
        _wrapViews.Add(view);
        _cachedLegendEntries = null;
        _legendCacheWrapCount = -1;
        PublishWrapViewsSnapshot();
    }

    /// <summary>
    /// Opaque (child) structures first, then translucent top-level shells. <see cref="Draw"/> also
    /// inserts a top-level back-face depth occluder pass before children.
    /// </summary>
    void PublishWrapViewsSnapshot()
    {
        BajajMultiOTVAssignmentView[] ordered = MeshBatch.ChildrenFirst(_wrapViews, view => view.Graph);
        Volatile.Write(ref _wrapViewsSnapshot, ordered);
    }

    List<BoundarySurfaceViewModel> boundaryViewModels = [];
    MeshView<VertexPositionNormalColor> boundaryView = null;
    readonly bool Draw3D = true;

    volatile bool _initialized = false;

    /// <summary>True once every structure is known and has its view; set last, because the window then reads them.</summary>
    public bool Initialized { get => _initialized; internal set => _initialized = value; }

    readonly MorphologyLoadProgress _loadProgress = new();
    readonly Stopwatch _loadTime = Stopwatch.StartNew();
    volatile string _loadStep = LoadingStructures;
    const string LoadingStructures = "Loading structures";

    /// <summary>Download progress from 0 to 1 before <see cref="Initialized"/>; null while it cannot be measured.</summary>
    public double? LoadFraction => _loadStep == LoadingStructures ? _loadProgress.Fraction : null;

    /// <summary>What was asked for and is not in the mesh (structures, the correction), in plain words; null when all is there.</summary>
    public string MissingNotice { get; private set; }

    void AddNotice(string sentence) => MissingNotice = sentence is null ? MissingNotice : $"{MissingNotice} {sentence}".Trim();

    /// <summary>What the view is waiting for before <see cref="Initialized"/>, with the time so far.</summary>
    public string LoadText =>
        _loadStep + (LoadFraction is { } done ? $": {done:P0}" : "...") + $"  ({_loadTime.Elapsed.TotalSeconds:F0} s)";

    /// <summary>
    /// Left-button press screen position for click-vs-drag detection. Camera uses left-drag to pan;
    /// a release within <see cref="ClickPickSlopPixels"/> of the press is treated as a mesh pick.
    /// </summary>
    Point? _leftButtonPressScreen;
    bool _leftButtonDragExceededSlop;
    bool _leftButtonWasDown;

    /// <summary>
    /// Right-button press for short-click context menu vs camera orbit drag.
    /// </summary>
    Point? _rightButtonPressScreen;
    bool _rightButtonDragExceededSlop;
    bool _rightButtonWasDown;

    /// <summary>How far, in pixels at 100% display scale, the cursor may move and still click.  Chosen by eye.</summary>
    const int ClickSlop = 5;

    float ClickPickSlopPixels => ClickSlop * DisplayScale;

    /// <summary>Screen pixels per unit at 100%: what is sized in pixels grows by this to keep its size on a scaled display.</summary>
    internal float DisplayScale { get; set; } = 1f;

    readonly SliceContextMenu _sliceContextMenu = new();
    string _contextMenuStatus;
    Geometry.Vector3? _selectedHitVolumePoint;
    int[] _selectedHitVerts;

    bool _showInProgressSliceStatus = true;
    bool _showSectionReadySliceStatus = true;
    bool _showMinorIssueSliceStatus = true;
    bool _showWarningSliceStatus = true;
    bool _showCriticalSliceStatus = true;
    bool _showUntiledLinkedPairStatus = true;

    public bool ShowInProgressSliceStatus
    {
        get => _showInProgressSliceStatus;
        set
        {
            _showInProgressSliceStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowInProgressSliceStatus = value;
        }
    }

    public bool ShowSectionReadySliceStatus
    {
        get => _showSectionReadySliceStatus;
        set
        {
            _showSectionReadySliceStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowSectionReadySliceStatus = value;
        }
    }

    public bool ShowMinorIssueSliceStatus
    {
        get => _showMinorIssueSliceStatus;
        set
        {
            _showMinorIssueSliceStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowMinorIssueSliceStatus = value;
        }
    }

    public bool ShowWarningSliceStatus
    {
        get => _showWarningSliceStatus;
        set
        {
            _showWarningSliceStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowWarningSliceStatus = value;
        }
    }

    public bool ShowCriticalSliceStatus
    {
        get => _showCriticalSliceStatus;
        set
        {
            _showCriticalSliceStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowCriticalSliceStatus = value;
        }
    }

    public bool ShowUntiledLinkedPairStatus
    {
        get => _showUntiledLinkedPairStatus;
        set
        {
            _showUntiledLinkedPairStatus = value;
            foreach (var wrapView in WrapViews)
                wrapView.ShowUntiledLinkedPairStatus = value;
        }
    }

    /// <summary>
    /// HUD text for the last click pick. Cleared when the click misses every mesh.
    /// </summary>
    string _selectionReadout = null;
    double _lastPickMilliseconds;

    BajajMultiOTVAssignmentView _selectedView;
    SliceGraphMeshModel _selectedSliceGraphModel;
    MeshModel<VertexPositionNormalColor> _selectedAssembledModel;
    Color[] _selectedOriginalColors;
    int? _selectedSliceZ;

    /// <summary>
    /// Ray through a screen pixel, expressed in volume space (model placement applied, scene Z-flip
    /// removed) so it can be tested directly against composite geometry.
    /// </summary>
    bool TryBuildVolumeRayAtScreen(float screenX, float screenY, out Geometry.Ray3D ray)
    {
        ray = default;

        Viewport viewport = scene3D.Viewport;
        if (viewport.Width <= 0 || viewport.Height <= 0)
            return false;

        //From the camera's position and angles.  Unprojecting the near and far planes loses about a hundredth of a radian,
        //because they are a millionfold apart and single precision has seven digits: enough to miss a thin process.
        Vector3 origin = scene3D.Camera.Position;
        Vector3 direction = MeshCameraControls.RayThrough(scene3D.Camera, new Point(viewport.Width, viewport.Height),
            (float)Math.Tan(scene3D.FieldOfView / 2), new Vector2(screenX, screenY));

        //Undo the optional Z reflection so the ray lives in the same space as the mesh vertices.  The
        //reflection preserves distance, so hit distances remain meaningful.
        Matrix inverseWorld = Matrix.Invert(scene3D.World);
        origin = Vector3.Transform(origin, inverseWorld);
        direction = Vector3.TransformNormal(direction, inverseWorld);

        ray = new Geometry.Ray3D(
            new Geometry.Vector3(origin.X, origin.Y, origin.Z),
            new Geometry.Vector3(direction.X, direction.Y, direction.Z));
        return true;
    }

    /// <summary>
    /// Restores vertex colors on the previously selected mesh and clears the selection HUD.
    /// </summary>
    void ClearMeshSelection()
    {
        if (_selectedOriginalColors != null)
        {
            if (_selectedSliceGraphModel != null)
            {
                Color[] restore = _selectedOriginalColors;
                _selectedSliceGraphModel.EditWorkingVertexColors(_ => restore);
            }
            else if (_selectedAssembledModel?.Vertices != null)
            {
                int n = Math.Min(_selectedAssembledModel.Vertices.Length, _selectedOriginalColors.Length);
                for (int i = 0; i < n; i++)
                    _selectedAssembledModel.Vertices[i].Color = _selectedOriginalColors[i];
                _selectedAssembledModel.InvalidateBuffers();
            }
        }

        _selectedView = null;
        _selectedSliceGraphModel = null;
        _selectedAssembledModel = null;
        _selectedOriginalColors = null;
        _selectedSliceZ = null;
        _selectionReadout = null;
        _selectedHitVolumePoint = null;
        _selectedHitVerts = null;
    }

    static Color InvertColor(Color color) =>
        new((byte)(255 - color.R), (byte)(255 - color.G), (byte)(255 - color.B), color.A);

    /// <summary>
    /// Dominant discrete Z among the hit triangle's composite vertices. Wall faces that span two
    /// sections still resolve to one slice so only one band is inverted.
    /// </summary>
    static int ResolveSelectedSliceZ(Mesh3D<MorphMeshVertex> composite, int[] iVerts)
    {
        Dictionary<int, int> counts = [];
        foreach (int iVert in iVerts)
        {
            if (iVert < 0 || iVert >= composite.Vertices.Count)
                continue;

            int z = (int)Math.Round(composite[iVert].Position.Z);
            counts[z] = counts.TryGetValue(z, out int c) ? c + 1 : 1;
        }

        int bestZ = 0;
        int bestCount = -1;
        foreach (var pair in counts)
        {
            if (pair.Value <= bestCount)
                continue;
            bestCount = pair.Value;
            bestZ = pair.Key;
        }

        return bestZ;
    }

    /// <summary>
    /// Invert colors for every display vertex whose composite Z matches the selected slice.
    /// </summary>
    void ApplySliceSelectionHighlight(BajajMultiOTVAssignmentView view, int[] iVerts)
    {
        ClearMeshSelection();

        var composite = view.meshAssemblyPlan?.Root?.MeshModel?.composite;
        if (composite is null)
            return;

        int sliceZ = ResolveSelectedSliceZ(composite, iVerts);
        var rootModel = view.RootDisplayModel;

        if (rootModel != null)
        {
            Color[] originals = null;
            bool applied = rootModel.EditWorkingVertexColors(working =>
            {
                originals = new Color[working.Count];
                Color[] next = new Color[working.Count];
                int vertCount = Math.Min(working.Count, composite.Vertices.Count);
                for (int i = 0; i < working.Count; i++)
                    originals[i] = working[i].Color;

                for (int i = 0; i < working.Count; i++)
                    next[i] = working[i].Color;

                for (int i = 0; i < vertCount; i++)
                {
                    if ((int)Math.Round(composite[i].Position.Z) != sliceZ)
                        continue;
                    next[i] = InvertColor(originals[i]);
                }

                return next;
            });

            if (!applied || originals is null)
                return;

            _selectedView = view;
            _selectedSliceGraphModel = rootModel;
            _selectedOriginalColors = originals;
            _selectedSliceZ = sliceZ;
            return;
        }

        if (!view.TryGetSelectableDisplayModel(out var model, out _) || model.Vertices is null)
            return;

        int assembledCount = Math.Min(model.Vertices.Length, composite.Vertices.Count);
        Color[] assembledOriginals = new Color[model.Vertices.Length];
        for (int i = 0; i < model.Vertices.Length; i++)
            assembledOriginals[i] = model.Vertices[i].Color;

        for (int i = 0; i < assembledCount; i++)
        {
            if ((int)Math.Round(composite[i].Position.Z) != sliceZ)
                continue;
            model.Vertices[i].Color = InvertColor(assembledOriginals[i]);
        }

        model.InvalidateBuffers();
        _selectedView = view;
        _selectedAssembledModel = model;
        _selectedOriginalColors = assembledOriginals;
        _selectedSliceZ = sliceZ;
    }

    /// <summary>
    /// Hit-test at a screen pixel. Misses clear the selection display.
    /// Prefers nested (non-top-level) meshes when both a translucent parent shell and a child
    /// intersect the ray, matching what the user sees through the shell.
    /// </summary>
    /// <returns>True when a composite face was selected.</returns>
    bool PickMeshAtScreen(float screenX, float screenY)
    {
        if (!TryBuildVolumeRayAtScreen(screenX, screenY, out Geometry.Ray3D ray))
        {
            ClearMeshSelection();
            return false;
        }

        Stopwatch timer = Stopwatch.StartNew();
        FindNearestFaces(ray, out BajajMultiOTVAssignmentView hitChildView, out int[] hitChildVerts, out double nearestChild,
                              out BajajMultiOTVAssignmentView hitTopView, out int[] hitTopVerts, out double nearestTop);

        BajajMultiOTVAssignmentView hitView = hitChildView ?? hitTopView;
        int[] hitVerts = hitChildView != null ? hitChildVerts : hitTopVerts;
        double hitDistance = hitChildView != null ? nearestChild : nearestTop;

        timer.Stop();
        _lastPickMilliseconds = timer.Elapsed.TotalMilliseconds;

        if (hitView is null || hitVerts is null)
        {
            ClearMeshSelection();
            return false;
        }

        ApplySliceSelectionHighlight(hitView, hitVerts);
        _selectedHitVerts = hitVerts;
        _selectedHitVolumePoint = ray.PointAt(hitDistance);
        _selectionReadout = DescribeHit(hitView, hitVerts);
        return true;
    }

    /// <summary>Nearest face of a nested structure and of a top-level one along <paramref name="ray"/>; a null view is a miss.</summary>
    void FindNearestFaces(in Geometry.Ray3D ray,
        out BajajMultiOTVAssignmentView hitChildView, out int[] hitChildVerts, out double nearestChild,
        out BajajMultiOTVAssignmentView hitTopView, out int[] hitTopVerts, out double nearestTop)
    {
        hitChildView = hitTopView = null;
        hitChildVerts = hitTopVerts = null;
        nearestChild = nearestTop = double.MaxValue;

        foreach (var wrapView in WrapViews)
        {
            if (wrapView is null)
                continue;

            if (!wrapView.TryPickCompositeFace(ray, out int[] iVerts, out double distance))
                continue;

            if (!wrapView.IsTopLevelStructure)
            {
                if (distance >= nearestChild)
                    continue;
                nearestChild = distance;
                hitChildVerts = iVerts;
                hitChildView = wrapView;
            }
            else
            {
                if (distance >= nearestTop)
                    continue;
                nearestTop = distance;
                hitTopVerts = iVerts;
                hitTopView = wrapView;
            }
        }
    }

    /// <summary>
    /// Distance from the camera to the mesh under a pixel.  Beside the mesh, how far away its nearest part on the screen is,
    /// because thin processes are easily missed.  Null when no assembled mesh is ahead.
    /// </summary>
    float? SurfaceDistanceAt(Point pixel)
    {
        if (!TryBuildVolumeRayAtScreen(pixel.X, pixel.Y, out Geometry.Ray3D ray))
            return null;

        FindNearestFaces(ray, out _, out _, out double child, out _, out _, out double top);
        double nearest = Math.Min(child, top);
        if (nearest < double.MaxValue)
            return (float)nearest;

        double? beside = null;
        double smallestAngle = double.MaxValue; //As the squared tangent, which orders the same way.
        foreach (var wrapView in WrapViews)
            wrapView?.FindVertexNearestRay(ray, ref smallestAngle, ref beside);
        return (float?)beside;
    }

    volatile string _hoverText = "";
    Task _hoverTask = Task.CompletedTask;
    (Point Cursor, Vector3 Position, double Yaw, double Pitch, int Done) _hovered;

    /// <summary>The location under the cursor, for the status bar; empty when the cursor is on no mesh.</summary>
    public string HoverText => _hoverText;

    /// <summary>
    /// Look up what is under the cursor when it or the camera moved.  Finding a face takes a while on a large cell, so it
    /// runs on a worker, one at a time, and never holds up the view.
    /// </summary>
    void UpdateHover(MouseState mouse)
    {
        if (!Draw3D || scene3D is null || !AcceptClientMouse(mouse))
        {
            _hoverText = "";
            _hovered = default;
            return;
        }

        var now = (new Point(mouse.X, mouse.Y), scene3D.Camera.Position, scene3D.Camera.Yaw, scene3D.Camera.Pitch, StructureProgress.Done);
        bool dragging = mouse.LeftButton == ButtonState.Pressed || mouse.RightButton == ButtonState.Pressed;
        if (dragging || !_hoverTask.IsCompleted || now == _hovered || !TryBuildVolumeRayAtScreen(mouse.X, mouse.Y, out Geometry.Ray3D ray))
            return;

        _hovered = now;
        _hoverTask = Task.Run(() =>
        {
            try
            {
                _hoverText = DescribeUnder(ray);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Location under the cursor not found: {ex}");
                _hoverText = "";
            }
        });
    }

    /// <summary>The location of the face or the unconnected outline a ray meets, in words; empty when it meets neither.</summary>
    string DescribeUnder(Geometry.Ray3D ray)
    {
        //The same structure a click selects: a child shows through its cell and comes first.
        FindNearestFaces(ray, out BajajMultiOTVAssignmentView child, out int[] childVerts, out double nearestChild,
                              out BajajMultiOTVAssignmentView top, out int[] topVerts, out double nearestTop);
        BajajMultiOTVAssignmentView view = child ?? top;
        int[] verts = child is null ? topVerts : childVerts;
        double distance = child is null ? nearestTop : nearestChild;

        MorphologyNode outline = null;
        BajajMultiOTVAssignmentView outlineView = null;
        foreach (var wrapView in WrapViews)
        {
            if (wrapView?.UntiledOutlineAt(ray, ref distance) is { } node)
                (outline, outlineView) = (node, wrapView);
        }

        if (outline is not null)
            return HamrText.UnconnectedOutline(outline.ID, (int)outline.UnscaledZ, outlineView.Graph.StructureID);

        return view is null ? "" : HamrText.LocationUnderCursor(view.LocationsByDistance(verts, ray.PointAt(distance)), view.Graph.StructureID);
    }

    /// <summary>
    /// MonoGame's <see cref="Mouse.GetState"/> reports global button state. A click that activates another app
    /// still looks like press→release over whatever client pixel the cursor last mapped to, which was clearing or
    /// changing the mesh selection. Only accept gestures while focused and inside the client area.
    /// </summary>
    bool AcceptClientMouse(MouseState mouse)
    {
        if (_window is not null && !_window.IsActive)
            return false;

        if (scene3D is null)
            return mouse.X >= 0 && mouse.Y >= 0;

        return mouse.X >= 0 && mouse.Y >= 0
            && mouse.X < scene3D.Viewport.Width
            && mouse.Y < scene3D.Viewport.Height;
    }

    /// <summary>
    /// Sync press trackers to the current buttons without arming a click, so a focus-stealing press cannot
    /// complete as a pick when the button is later released.
    /// </summary>
    void DiscardPendingClickGestures(MouseState mouse)
    {
        _leftButtonWasDown = mouse.LeftButton == ButtonState.Pressed;
        _leftButtonPressScreen = null;
        _leftButtonDragExceededSlop = false;
        _rightButtonWasDown = mouse.RightButton == ButtonState.Pressed;
        _rightButtonPressScreen = null;
        _rightButtonDragExceededSlop = false;
    }

    /// <summary>
    /// Treat a short left-button press/release as a pick; longer pans still go to the camera only.
    /// </summary>
    void UpdateClickPickInput(MouseState mouse)
    {
        if (!Draw3D || scene3D is null)
            return;

        if (!AcceptClientMouse(mouse))
        {
            DiscardPendingClickGestures(mouse);
            return;
        }

        bool leftDown = mouse.LeftButton == ButtonState.Pressed;

        if (leftDown && !_leftButtonWasDown)
        {
            _leftButtonPressScreen = new Point(mouse.X, mouse.Y);
            _leftButtonDragExceededSlop = false;
        }

        if (leftDown && _leftButtonPressScreen.HasValue)
        {
            int dx = mouse.X - _leftButtonPressScreen.Value.X;
            int dy = mouse.Y - _leftButtonPressScreen.Value.Y;
            if ((dx * dx) + (dy * dy) > ClickPickSlopPixels * ClickPickSlopPixels)
                _leftButtonDragExceededSlop = true;
        }

        if (!leftDown && _leftButtonWasDown && _leftButtonPressScreen.HasValue && !_leftButtonDragExceededSlop)
        {
            //Pick at the press pixel; camera may have nudged during the click frame.
            Point press = _leftButtonPressScreen.Value;
            PickMeshAtScreen(press.X, press.Y);
        }

        if (!leftDown)
        {
            _leftButtonPressScreen = null;
            _leftButtonDragExceededSlop = false;
        }

        _leftButtonWasDown = leftDown;
    }

    /// <summary>
    /// Short right-click opens a HUD context menu on the picked face; drag still orbits the camera.
    /// </summary>
    void UpdateContextMenuInput(MouseState mouse)
    {
        if (!Draw3D || scene3D is null)
            return;

        if (!AcceptClientMouse(mouse))
        {
            DiscardPendingClickGestures(mouse);
            return;
        }

        int vpW = scene3D.Viewport.Width;
        int vpH = scene3D.Viewport.Height;
        if (_sliceContextMenu.Update(mouse, vpW, vpH, DisplayScale))
            return;

        bool rightDown = mouse.RightButton == ButtonState.Pressed;

        if (rightDown && !_rightButtonWasDown)
        {
            _rightButtonPressScreen = new Point(mouse.X, mouse.Y);
            _rightButtonDragExceededSlop = false;
        }

        if (rightDown && _rightButtonPressScreen.HasValue)
        {
            int dx = mouse.X - _rightButtonPressScreen.Value.X;
            int dy = mouse.Y - _rightButtonPressScreen.Value.Y;
            if ((dx * dx) + (dy * dy) > ClickPickSlopPixels * ClickPickSlopPixels)
                _rightButtonDragExceededSlop = true;
        }

        if (!rightDown && _rightButtonWasDown && _rightButtonPressScreen.HasValue && !_rightButtonDragExceededSlop)
        {
            Point press = _rightButtonPressScreen.Value;
            if (PickMeshAtScreen(press.X, press.Y))
                OpenSliceContextMenu(press);
            else
                _sliceContextMenu.Close();
        }

        if (!rightDown)
        {
            _rightButtonPressScreen = null;
            _rightButtonDragExceededSlop = false;
        }

        _rightButtonWasDown = rightDown;
    }

    void OpenSliceContextMenu(Point screenAnchor)
    {
        List<(string Label, Action Action, bool Enabled)> items = [];

        List<ulong> locationIds = CollectHitLocationIds(_selectedView, _selectedHitVerts, _selectedSliceZ);
        //Viking takes a volume name or URL.  The Identity name is exact: a repair copy shares its original's VikingXML.
        string volumeUrl = Program.options?.VolumeName;
        bool haveVolume = volumeUrl is not null
            || VikingDeeplinkLauncher.TryGetVolumeUrlFromODataEndpoint(Program.options?.EndpointUri, out volumeUrl);

        if (locationIds.Count > 0)
        {
            foreach (ulong locationId in locationIds)
            {
                ulong id = locationId;
                items.Add((
                    $"Open in Viking: Location {id}",
                    () => LaunchVikingForLocation(volumeUrl, haveVolume, id),
                    haveVolume));
                items.Add((
                    $"Copy Location ID: {id}",
                    () => CopyLocationIdToClipboard(id),
                    true));
            }
        }
        else if (_selectedHitVolumePoint.HasValue)
        {
            Geometry.Vector3 hit = _selectedHitVolumePoint.Value;
            int z = _selectedSliceZ ?? (int)Math.Round(hit.Z);
            items.Add((
                $"Open in Viking: ({hit.X:F0}, {hit.Y:F0}, {z})",
                () => LaunchVikingForCoordinates(volumeUrl, haveVolume, hit.X, hit.Y, z),
                haveVolume));
        }
        else
        {
            items.Add(("Open in Viking (no location)", () => { }, false));
        }

        if (!haveVolume)
            _contextMenuStatus = HamrText.NoVolumeForViking;

        _sliceContextMenu.Open(screenAnchor, items);
    }

    void LaunchVikingForLocation(string volumeUrl, bool haveVolume, ulong locationId)
    {
        if (!haveVolume)
        {
            _contextMenuStatus = HamrText.NoVolumeForViking;
            return;
        }

        string url = VikingDeeplinkLauncher.BuildOpenLocationUrl(volumeUrl, locationId);
        if (VikingDeeplinkLauncher.TryLaunch(url, out string error))
            _contextMenuStatus = $"Opened Viking at Location {locationId}";
        else
            _contextMenuStatus = error;
    }

    void LaunchVikingForCoordinates(string volumeUrl, bool haveVolume, double x, double y, double z)
    {
        if (!haveVolume)
        {
            _contextMenuStatus = HamrText.NoVolumeForViking;
            return;
        }

        string url = VikingDeeplinkLauncher.BuildOpenCoordinateUrl(volumeUrl, x, y, z);
        if (VikingDeeplinkLauncher.TryLaunch(url, out string error))
            _contextMenuStatus = $"Opened Viking at ({x:F0}, {y:F0}, {z:F0})";
        else
            _contextMenuStatus = error;
    }

    static void CopyLocationIdToClipboard(ulong locationId)
    {
        try
        {
            System.Windows.Clipboard.SetText(locationId.ToString(System.Globalization.CultureInfo.InvariantCulture));
        }
        catch (Exception ex)
        {
            Trace.WriteLine($"[SliceContextMenu] Clipboard failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Location IDs on the hit face. Prefers vertices on the selected slice Z when any are annotated.
    /// </summary>
    static List<ulong> CollectHitLocationIds(BajajMultiOTVAssignmentView view, int[] iVerts, int? preferredSliceZ)
    {
        List<ulong> all = [];
        List<ulong> preferred = [];
        if (view is null || iVerts is null)
            return all;

        var composite = view.meshAssemblyPlan?.Root?.MeshModel?.composite;
        foreach (int iVert in iVerts)
        {
            if (!view.TryGetVertexLocationID(iVert, out ulong locationID))
                continue;

            if (!all.Contains(locationID))
                all.Add(locationID);

            if (preferredSliceZ.HasValue
                && composite is not null
                && iVert >= 0
                && iVert < composite.Vertices.Count
                && (int)Math.Round(composite[iVert].Position.Z) == preferredSliceZ.Value
                && !preferred.Contains(locationID))
            {
                preferred.Add(locationID);
            }
        }

        List<ulong> result = preferred.Count > 0 ? preferred : all;
        result.Sort();
        return result;
    }

    /// <summary>
    /// Human readable provenance of a picked face.  Cap and medial-axis vertices are named explicitly:
    /// they have no annotation, and silently dropping them would make a two-ID wall triangle
    /// indistinguishable from a triangle that touches a cap.
    /// </summary>
    static string DescribeHit(BajajMultiOTVAssignmentView view, int[] iVerts)
    {
        SortedDictionary<ulong, int?> sectionOfLocation = [];
        int unannotated = 0;

        foreach (int iVert in iVerts)
        {
            if (view.TryGetVertexLocationID(iVert, out ulong locationID))
            {
                sectionOfLocation[locationID] = view.Graph != null && view.Graph.Nodes.TryGetValue(locationID, out MorphologyNode node)
                    ? (int)node.UnscaledZ
                    : null;
            }
            else
            {
                unannotated++;
            }
        }

        return HamrText.Selection(view.Graph?.StructureID ?? 0, [.. sectionOfLocation.Select(l => (l.Key, l.Value))], unannotated);
    }

    public async Task Init(IMeshDrawHost window)
    {
        //A stopped run can still be unwinding here when the next one has set its own options.
        HamrOptions options = Program.options;
        MorphologyRegistration registration = Program.Registration;
        DateTime started = DateTime.Now;
        _window = window;
        this.scene = new Scene(window.GraphicsDevice.Viewport, window.Scene.Camera);

        this.scene3D = new Scene3D(window.GraphicsDevice.Viewport, new Camera3D())
        {
            MaxDrawDistance = 1000000,
            MinDrawDistance = 1,
            World = ViewZAxisWorld
        };

        Input.UpdateTrackers();
        Input.Keyboard.Update(Keyboard.GetState());

        Console.Write("Begin OData fetch");

        if (Program.options.Timings)
        {
            MeshPhaseTimings.Reset();
            await MeshPhaseTimings.RecordCpuSnapshotAsync("pre-OData");
        }

        LoadedStructures loaded = await StructureLoader.LoadAsync(options, _loadProgress, options.VolumeName, _stop.Token);
        _stop.Token.ThrowIfCancellationRequested();
        MissingNotice = null;
        AddNotice(loaded.NotFoundNotice);
        _loadStep = "Correcting registration";
        graph = loaded.Graph;
        this.boundaryViewModels = loaded.Boundaries;
        this.boundaryView = CreateViewsForBoundaries(this.boundaryViewModels);

        if (Program.options.Timings)
        {
            await MeshPhaseTimings.RecordCpuSnapshotAsync("post-OData");
            MeshPhaseTimings.StartContinuousSampling();
        }

        string noGroup = await CorrectionGroups.FillInAsync(options);
        _stop.Token.ThrowIfCancellationRequested();
        await registration.ApplyAsync(graph);
        AddNotice(registration.MissingNotice(noGroup));
        _stop.Token.ThrowIfCancellationRequested();

        //graph = graph.Subgraphs.Values.First();


        //AnnotationVizLib.MorphologyGraph graph = AnnotationVizLib.SimpleOData.SimpleODataMorphologyFactory.FromODataLocationIDs(BasicBranchInteriorHole, DataSource.EndpointMap[ENDPOINT.RPC1]);
        //AnnotationVizLib.MorphologyGraph graph = AnnotationVizLib.SimpleOData.SimpleODataMorphologyFactory.FromODataLocationIDs(BasicBranchTroubleIDS, DataSource.EndpointMap[ENDPOINT.RPC1]);

        //AnnotationVizLib.MorphologyGraph graph = AnnotationVizLib.SimpleOData.SimpleODataMorphologyFactory.FromODataLocationIDs(BasicInteriorHoleOverAdjacentExteriorRing, DataSource.EndpointMap[ENDPOINT.RPC1]);
        //AnnotationVizLib.MorphologyGraph graph = AnnotationVizLib.SimpleOData.SimpleODataMorphologyFactory.FromODataLocationIDs(HorseshoeInteriorHoleOverAdjacentExteriorRing, DataSource.EndpointMap[ENDPOINT.RPC1]);

        /////////////
        ///This is the major test of mesh generation that covers as many cases as I could think of
        //AnnotationVizLib.MorphologyGraph graph = AnnotationVizLib.SimpleOData.SimpleODataMorphologyFactory.FromODataLocationIDs(NightmareTroubleIDS, DataSource.EndpointMap[ENDPOINT.TEST]);
        //////////////

        //BajajMeshGenerator.ConvertToMeshGraph(graph);

        /*
        double MaxZ = 750;//graph.Nodes.Values.Max(n => n.Z);
        double MinZ = 500;//graph.Nodes.Values.Min(n => n.Z);

        Debug.Assert(MaxZ > MinZ);

        MaxZ = MaxZ * graph.scale.Z.Value;
        MinZ = MinZ * graph.scale.Z.Value;

        foreach ( var subgraph in graph.Subgraphs.Values)
        {
            foreach (var node in subgraph.Nodes.Values.ToList())
            {
                if (node.Z < MinZ || node.Z > MaxZ)
                {
                    subgraph.RemoveNode(node.ID);
                }
            }
        }
        */

        {
            // 2D overlays use the same centered XY space as SliceGraph mesh geometry.
            window.Scene.Camera.LookAt = Vector2.Zero;

            //Fit both axes.  Scaling to width alone crops a cell taller than the viewport aspect allows.
            var viewport = window.GraphicsDevice.Viewport;
            window.Scene.Camera.Downsample = Math.Max(graph.BoundingBox.Width / Math.Max(1, viewport.Width),
                                                     graph.BoundingBox.Height / Math.Max(1, viewport.Height));
        }

        await MeshStructuresAsync(options, graph, MeshExporter.DefaultOutputPath, started, () => FrameCameraOnRenderedMesh(window));
        AddNotice(MeshRun.NotMeshed(MeshedStructures()));

        if (Program.options.Timings)
        {
            MeshPhaseTimings.StopContinuousSampling();
            await MeshPhaseTimings.RecordCpuSnapshotAsync("mesh complete");
        }

        FrameCameraOnRenderedMesh(window);

        //Save the output in a specific place upon request in the command line parameters
        if (string.IsNullOrWhiteSpace(Program.options.OutputPath) == false)
        {
            using (MeshPhaseTimings.Measure(MeshPhase.Export))
            {
                List<string> failures = MeshExporter.SaveAll(Program.options.OutputPath, Program.options, Program.options.VolumeName, graph, MeshedStructures(), boundaryViewModels, ColladaColorForGraph);
                if (failures.Count > 0)
                    ExportFailed?.Invoke(failures.Count == 1 ? failures[0] : $"{failures.Count} files were not saved. The first one:\n\n{failures[0]}");
            }
        }

        if (Program.options.Timings)
            await MeshPhaseTimings.RecordCpuSnapshotAsync("end");

        Console.WriteLine($"All rendering complete");
        Console.WriteLine(MeshPhaseTimings.Report());
    }

    /// <summary>
    /// Mesh every structure of the loaded graph and write the failed-slice report.  Needs no window, so tests can run it.
    /// </summary>
    /// <param name="saveFolder">Where the report goes when no output folder was given.</param>
    /// <param name="queued">Called once every structure has its view, before the window reads them.</param>
    /// <exception cref="OperationCanceledException"><see cref="Stop"/> ended the run.</exception>
    internal async Task MeshStructuresAsync(HamrOptions options, MorphologyGraph loaded, string saveFolder, DateTime started, Action queued = null)
    {
        List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> work = MeshBatch.CollectStructures(loaded);
        StructureCount = work.Count;
        RequestedCount = options.StructureIDs.Distinct().Count();
        ChildrenIncluded = options.IncludeChildren;
        lock (_stop)
        {
            _stop.Token.ThrowIfCancellationRequested(); //An earlier run's report stays when this one never got here.
            _failedSliceLog = FailedSliceReport.ForWindow(options.OutputPath, saveFolder, MeshFileNames.Label(options, options.VolumeName, loaded),
                Program.RunStamp, Program.Stamp(started), MeshBatch.DescribeRunForReport(loaded, options));
        }

        //Closed by Complete, or by Stop: a stopped run can end here before Stop has written what it kept.
        FailedSliceReport report = _failedSliceLog;
        //Trace reaches the run's log file; without -v it does not reach the console, so say it there too.
        Trace.WriteLine($"Failed slices are appended to {report.Path} as they occur");
        if (options.Verbose != true)
            Console.WriteLine($"Failed slices are appended to {report.Path} as they occur");

        List<Task> meshGenTasks = [];
        QueueMeshViews(work, meshGenTasks);

        //MonoTestbed skips Draw and Update entirely until this flag is set.  Setting it only after meshing
        //finished meant the first frame was drawn once every node was already complete, so the assembly bounding
        //box overlay - which exists to show meshing in progress - had removed every box before it was ever drawn.
        //The annotations are downloaded and the mesh tasks are running by this point, so the views the game loop
        //reads all exist and only their contents change as slices complete.
        queued?.Invoke();
        _initialized = true;

        await Task.WhenAll(meshGenTasks);
        _stop.Token.ThrowIfCancellationRequested();
        report.Complete();
    }

    /// <summary>
    /// Starts Bajaj generation for every structure of <paramref name="work"/> (from <see cref="MeshBatch.CollectStructures"/>:
    /// largest first, children in their parent cell's frame), at most <see cref="MeshBatch.MaxConcurrentMeshPipelines"/> at
    /// once. Pipelines are independent, so the shared semaphore cannot deadlock: nothing a holder waits on is itself
    /// queued behind the semaphore.
    /// </summary>
    private void QueueMeshViews(List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> work, List<Task> meshGenTasks)
    {
        SemaphoreSlim throttle = new(MeshBatch.MaxConcurrentMeshPipelines);

        foreach ((MorphologyGraph graph, Geometry.Vector2? origin) in work)
        {
            BajajMultiOTVAssignmentView wrapView = new(graph, origin) { FailedSliceLog = _failedSliceLog };
            AddWrapView(wrapView);
            meshGenTasks.Add(GenerateMeshThrottled(wrapView, throttle));
        }
    }

    private async Task GenerateMeshThrottled(BajajMultiOTVAssignmentView wrapView, SemaphoreSlim throttle)
    {
        try
        {
            await wrapView.GenerateMesh(throttle, _stop.Token);
        }
        finally
        {
            Interlocked.Increment(ref _structuresDone);
        }
    }

    /// <summary>One frame of input, polled by the host (<see cref="HamrSceneHost"/>).</summary>
    public void Update(KeyboardState keyboardState, MouseState mouseState, GamePadState gamePadState)
    {

        Input.Gamepad.Update(gamePadState);
        Input.Keyboard.Update(keyboardState);

        bool focused = _window is null || _window.IsActive;
        if (!focused)
            DiscardPendingClickGestures(mouseState);

        UpdateContextMenuInput(mouseState);

        if (!Draw3D)
            Input.CameraManipulator.Update(scene.Camera);
        else if (!_sliceContextMenu.IsOpen && focused)
        {
            StandardCameraManipulator.Update(scene3D.Camera);
            _cameraControls.Update(scene3D.Camera, new Point(scene3D.Viewport.Width, scene3D.Viewport.Height), scene3D.FieldOfView,
                HamrSettings.Current.Camera, _frameTime.Elapsed.TotalSeconds, keyboardState, mouseState, SurfaceDistanceAt);

            bool middleDown = mouseState.MiddleButton == ButtonState.Pressed;
            if (middleDown && !_middleButtonWasDown)
                FrameCamera();
            _middleButtonWasDown = middleDown;
        }

        _frameTime.Restart();
        UpdateClickPickInput(mouseState);
        UpdateHover(mouseState);

        EnsureHotkeys();
        Hotkeys.Process(Input);
    }

    public void Draw(IMeshDrawHost window)
    {
        SyncViewport(scene, window.GraphicsDevice);
        SyncViewport(scene3D, window.GraphicsDevice);
        scene3D.World = ViewZAxisWorld;
        window.GraphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil | ClearOptions.Target, DefaultBackground, 1.0f, 0);

        if (Draw3D)
        {
            //1) Top-level back faces write depth only so exterior children behind the cell are occluded.
            //2) Opaque children.
            //3) Translucent top-level front faces (nearest shell surface + alpha over interiors).
            IReadOnlyList<BajajMultiOTVAssignmentView> views = WrapViews;
            foreach (var wrapView in views)
            {
                if (wrapView != null && wrapView.IsTopLevelStructure)
                    wrapView.Draw3DShellDepthOccluder(window, scene3D);
            }

            foreach (var wrapView in views)
            {
                if (wrapView != null && !wrapView.IsTopLevelStructure)
                    wrapView.Draw3D(window, scene3D);
            }

            foreach (var wrapView in views)
            {
                if (wrapView != null && wrapView.IsTopLevelStructure)
                    wrapView.Draw3D(window, scene3D);
            }
            }
            else
            {
            foreach (var wrapView in WrapViews)
                wrapView?.Draw(window, scene);
        }

        if (boundaryView != null)
        {
            MeshView<VertexPositionNormalColor>.Draw(window.GraphicsDevice, scene3D,
                                window.basicEffect, CullMode.None, FillMode.Solid, boundaryView.models);
        }

        if (Draw3D)
        {
            RefreshReadout();
            _sliceContextMenu.Draw(window.spriteBatch, window.fontArial, window.WhitePixel, window.GraphicsDevice.Viewport.Height, DisplayScale);
        }
    }

    string _hudText;
    string _hudSelectionReadout;
    string _hudContextMenuStatus;
    bool _hudInvertZ;
    SliceFailureCounts _hudDropped;
    bool _hudShowBoxes;
    bool _hudDirty = true;

    /// <summary>
    /// Selection and slice failures in words, for the window's side panel; refreshed with each 3D frame.
    /// </summary>
    public string Readout => _hudText ?? "";

    void RefreshReadout()
    {
        var cam = scene3D.Camera;
        bool invertZ = Program.options?.InvertZ == true;
        bool showBoxes = false;
        foreach (var wrapView in WrapViews)
        {
            if (wrapView.ShowAssemblyBoundingBoxes)
            {
                showBoxes = true;
                break;
            }
        }

        SliceFailureCounts dropped = CountFailedSlices();

        bool contentChanged = _hudDirty
            || !ReferenceEquals(_selectionReadout, _hudSelectionReadout)
            || !ReferenceEquals(_contextMenuStatus, _hudContextMenuStatus)
            || invertZ != _hudInvertZ
            || dropped != _hudDropped
            || showBoxes != _hudShowBoxes;

        if (contentChanged || _hudText is null)
        {
            StringBuilder hud = new();
            hud.AppendLine(HamrText.ZAxis(invertZ));
            if (_selectionReadout != null)
                hud.AppendLine(_selectionReadout);

            if (_contextMenuStatus != null)
                hud.AppendLine(_contextMenuStatus);

            if (showBoxes)
                hud.AppendLine(HamrText.SliceColours);

            if (dropped.Total > 0)
                hud.AppendLine(HamrText.FailedSliceWarning(dropped.Total, dropped.ToString()));

            if (Program.Registration is { } registration)
                hud.AppendLine(registration.Summary);

            //What only a developer reads goes to the log.
            float camDistance = (cam.Position - cam.LookAt).Length();
            Trace.WriteLine($"Camera ({cam.Position.X:F0}, {cam.Position.Y:F0}, {cam.Position.Z:F0}) looking at ({cam.LookAt.X:F0}, {cam.LookAt.Y:F0}, {cam.LookAt.Z:F0}), " +
                $"yaw {cam.Yaw * 180 / Math.PI:F1} deg, pitch {cam.Pitch * 180 / Math.PI:F1} deg, distance {camDistance:F0}");
            if (graph?.BoundingBox is { } bbox)
                Trace.WriteLine($"Mesh XY +/-{bbox.Width / 2:F0}, Z {bbox.MinVals[2]:F0}-{bbox.MaxVals[2]:F0}");
            if (_selectionReadout != null)
                Trace.WriteLine($"Pick {_lastPickMilliseconds:F1} ms");

            _hudText = hud.ToString();
            _hudSelectionReadout = _selectionReadout;
            _hudContextMenuStatus = _contextMenuStatus;
            _hudInvertZ = invertZ;
            _hudDropped = dropped;
            _hudShowBoxes = showBoxes;
            _hudDirty = false;
        }

    }

    /// <summary>
    /// Per-kind failed slice counts across every structure.  Before a plan exists only topology failures are known.
    /// </summary>
    readonly record struct SliceFailureCounts(int Topology, int FaceGenerationException, int InvalidSurface, int UntiledLinkedPair)
    {
        public int Total => Topology + FaceGenerationException + InvalidSurface + UntiledLinkedPair;

        public override string ToString()
        {
            return HamrText.FailedSliceKinds(Topology, FaceGenerationException, InvalidSurface, UntiledLinkedPair);
        }
    }

    SliceFailureCounts CountFailedSlices()
    {
        int topology = 0, threw = 0, invalid = 0, untiled = 0;
        foreach (var wrapView in WrapViews)
        {
            var plan = wrapView.meshAssemblyPlan;
            if (plan is null)
            {
                topology += wrapView.FailedTopologySlices.Count;
                continue;
            }

            foreach (FailedSliceReproRecord record in plan.FailedSlicesForRepro.Values)
            {
                switch (record.Kind)
                {
                    case SliceFailureKind.Topology: topology++; break;
                    case SliceFailureKind.FaceGenerationException: threw++; break;
                    case SliceFailureKind.UntiledLinkedPair: untiled++; break;
                    default: invalid++; break;
                }
            }
        }

        return new SliceFailureCounts(topology, threw, invalid, untiled);
    }

    /// <summary>
    /// Failed-slice log for this run; created in <see cref="Init"/> before any mesh task starts so no failure is
    /// missed, and completed after the last structure finishes.
    /// </summary>
    FailedSliceReport _failedSliceLog;

    /// <summary>
    /// Give <paramref name="add"/> the geometry the camera frames, in volume space: every drawn vertex of a finished
    /// structure, and the bounds corners of one still assembling.
    ///
    /// Falls back to the annotation bounds when no mesh exists yet.  The camera is framed as soon as meshing
    /// starts, which is before the first slice completes, and an unframed camera makes an empty view
    /// indistinguishable from geometry that is off screen.
    /// </summary>
    bool TryAddSceneGeometry(Action<Vector3> add)
    {
        bool any = false;
        foreach (var wrapView in WrapViews)
            any |= wrapView.TryAddRenderedVertices(add);

        if (any)
            return true;

        if (graph is null)
            return false;

        var bbox = graph.BoundingBox;
        CameraFit.ForEachCorner(
            new Vector3((float)bbox.MinVals[0], (float)bbox.MinVals[1], (float)bbox.MinVals[2]),
            new Vector3((float)bbox.MaxVals[0], (float)bbox.MaxVals[1], (float)bbox.MaxVals[2]), add);
        return true;
    }

    /// <summary>
    /// Aim the 3D camera along a fixed viewing direction and back it off just far enough that every drawn vertex
    /// is inside the view (<see cref="CameraFit"/>).
    /// </summary>
    void FrameCameraOnRenderedMesh(IMeshDrawHost window)
    {
        SyncViewport(scene3D, window.GraphicsDevice);

        //Same viewing direction as before; the camera sits on this ray at the fitted distance.
        Vector3 direction = Vector3.Normalize(new Vector3(-1f, -0.35f, 0.2f));

        //FieldOfView is vertical; the fit takes each screen axis from the window's aspect ratio.
        float aspect = scene3D.Viewport.Height > 0
            ? scene3D.Viewport.Width / (float)scene3D.Viewport.Height
            : 1f;
        var fit = new CameraFit(direction, scene3D.FieldOfView, aspect);

        Matrix world = ViewZAxisWorld;
        if (!TryAddSceneGeometry(p => fit.Add(Vector3.Transform(p, world))))
            return;

        //Chosen by eye.  A tighter fit puts the camera so close to a deep cell that its near end is drawn far too large.
        const float FrameMargin = 1.05f;
        if (!fit.TrySolve(FrameMargin, MeshCameraControls.MinViewDistance, out Vector3 position, out Vector3 lookAt,
                out float distance, out float farDepth))
            return;

        //Leave the near plane where the scene was configured.  Pulling it out to bracket the geometry buys depth
        //precision but clips away everything in front of the fitted distance, so flying in toward a surface makes
        //it vanish long before the camera reaches it.
        scene3D.MaxDrawDistance = Math.Max(scene3D.MaxDrawDistance, farDepth * 2f);

        scene3D.Camera.Position = position;
        scene3D.Camera.LookAt = lookAt;
        _cameraControls.ViewDistance = distance;
    }

    public void UnloadContent()
    {
        foreach (var wrapView in WrapViews)
        {
            wrapView?.OnUnloadContent();
        }
    }

    /// <summary>Every structure view as the exporter sees it, in draw order (children first).</summary>
    List<MeshedStructure> MeshedStructures() => [.. WrapViews.Select(view => view.ToMeshedStructure())];

    /// <summary>True when at least one structure is finished and can be saved.</summary>
    public bool CanSave => Initialized && MeshedStructures().Any(s => s.IsAssembled);

    /// <summary>Volume and structures of this mesh, e.g. "RC1 180".  Read it while <see cref="Program.options"/> are still this mesh's.</summary>
    public string SaveLabel => MeshFileNames.Label(Program.options, Program.options.VolumeName, graph);

    /// <summary>
    /// Write the finished structures to one file on a worker thread.  The structures are those finished now; the file's
    /// errors come out of the task.
    /// </summary>
    public Task SaveAsync(string path, MeshFileType fileType)
    {
        List<MeshedStructure> structures = [.. MeshedStructures().Where(s => s.IsAssembled)];
        string label = SaveLabel;
        return Task.Run(() => MeshExporter.SaveScene(path, fileType, label, structures, boundaryViewModels, ColladaColorForGraph));
    }

    /// <summary>How many structures are finished and can be saved now.</summary>
    public int SavableCount => MeshedStructures().Count(s => s.IsAssembled);

    /// <summary>
    /// Write one .dae file per finished structure to <paramref name="folder"/> on a worker thread.  Returns how many were
    /// written, and what went wrong with each of the others.
    /// </summary>
    public Task<(int Saved, List<string> Failures)> SaveEachAsync(string folder)
    {
        List<MeshedStructure> structures = [.. MeshedStructures().Where(s => s.IsAssembled)];
        string volume = MeshFileNames.Volume(Program.options, Program.options.VolumeName);
        return Task.Run(() =>
        {
            List<string> failures = [];
            MeshExporter.SaveEachStructure(folder, volume, structures, ColladaColorForGraph, (path, e) => failures.Add(MeshFileNames.FailureMessage(path, e)));
            return (structures.Count - failures.Count, failures);
        });
    }

    /// <summary>Diffuse color matching the live BajajMultiTest view (<see cref="BajajMultiOTVAssignmentView.ColorForGraph"/>).</summary>
    static RgbaColor ColladaColorForGraph(MorphologyGraph structureGraph)
    {
        Color c = BajajMultiOTVAssignmentView.ColorForGraph(structureGraph);
        return RgbaColor.FromArgb(c.A, c.R, c.G, c.B);
    }

    private static MeshView<VertexPositionNormalColor> CreateViewsForBoundaries(List<BoundarySurfaceViewModel> boundary_models)
    {
        MeshView<VertexPositionNormalColor> meshView = new();
        if (!boundary_models.Any())
            return null;

        foreach (var bm in boundary_models)
        {
            meshView.models.Add(CreateMeshModelForBoundary(bm));
        }

        return meshView;
    }

    private static PositionColorNormalMeshModel CreateMeshModelForBoundary(BoundarySurfaceViewModel bm)
    {
        var color = bm.Type.Name.GetHashCode().ToXNAColor(0.1f);
        //var verts = bm.BoundaryMarkers.Select(m => new VertexPositionNormalColor(m.ToXNAVector3(), Vector3.UnitZ, color).ToArray();

        PositionColorNormalMeshModel mesh_model = new()
        {
            ModelMatrix = Matrix.CreateTranslation(bm.Center.ToXNAVector3()),
            Vertices = [.. bm.Mesh.Vertices.Select(v => new VertexPositionNormalColor(v.Position.ToXNAVector3(), v.Normal.ToXNAVector3(), color))],
            Edges = [.. bm.TriangulationMesh.Faces.SelectMany(f => f.iVerts)]
        };
        return mesh_model;
    }
    }
}

