using Geometry;
using Geometry.Meshing;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using VikingXNA;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace VikingXNAGraphics
{
    public class SolidPolygonView : IColorView, IRenderable, IScale
    {
        PositionColorMeshModel _meshModel = null;
        Task<PositionColorMeshModel> _modelTask = null;
        /// <summary>
        /// Set when triangulation fails. A faulted task is IsCompleted, and reading Result throws on every paint.
        /// That exception leaves the pen command on screen, so later strokes never start.
        /// </summary>
        bool _modelFailed;

        /// <summary>
        /// The mesh once it has been built, or null while it is building or if building failed.
        /// </summary>
        /// <remarks>
        /// Callable from any thread. Once the mesh exists it is returned without taking <see cref="ModelRWLock"/>;
        /// the lock only guards the transition from the background build task to <c>_meshModel</c>.
        /// </remarks>
        PositionColorMeshModel meshModel
        {
            get
            {
                PositionColorMeshModel built = Volatile.Read(ref _meshModel);
                if (built is not null)
                    return built;

                try
                {
                    ModelRWLock.EnterUpgradeableReadLock();

                    if (_modelFailed)
                        return null;

                    if (_meshModel is null)
                    {
                        if (_modelTask is null)
                        {
                            _modelTask = StartModelBuild();
                        }
                        else if (_modelTask.IsFaulted || _modelTask.IsCanceled)
                        {
                            Trace.WriteLine($"Could not generate view for polygon {InputPolygon}: {_modelTask.Exception?.GetBaseException().Message}");
                            _modelFailed = true;
                            _modelTask = null;
                            return null;
                        }
                        else if (_modelTask.IsCompleted)
                        {
                            try
                            {
                                ModelRWLock.EnterWriteLock();
                                Volatile.Write(ref _meshModel, _modelTask.Result);
                            }
                            finally
                            {
                                ModelRWLock.ExitWriteLock();
                            }

                            _modelTask = null;
                            if (_meshModel is null)
                                _modelFailed = true;
                            return _meshModel;
                        }

                        //Task is still running.  Return null for now.
                        return null;
                    }

                    return _meshModel;
                }
                finally
                {
                    ModelRWLock.ExitUpgradeableReadLock();
                }
            }
        }

        /*
        MeshView<VertexPositionColor> _modelView = null;

        Task<MeshView<VertexPositionColor>> _modelViewTask = null;
        MeshView<VertexPositionColor> modelView
        {
            get
            {
                try
                {
                    ModelRWLock.EnterUpgradeableReadLock();

                    if (_modelView is null)
                    {
                        if(_modelViewTask is null)
                        {
                            _modelViewTask = Task<MeshView<VertexPositionColor>>.Run(() => InitializeModelView(InputPolygon, InputColor) );
                        }
                        else
                        {
                            if (_modelViewTask.IsCompleted)
                            {
                                try
                                {
                                    ModelRWLock.EnterWriteLock();
                                    _modelView = _modelViewTask.Result;
                                }
                                finally
                                {
                                    ModelRWLock.ExitWriteLock();
                                }

                                _modelViewTask = null;
                                return null;
                            }
                            else if (_modelViewTask.IsFaulted)
                            {
                                Trace.WriteLine(string.Format("Could not generate view for polygon {0}", InputPolygon));
                                _modelViewTask = null;
                                return null;
                            }
                            else if (_modelViewTask.IsCanceled)
                            {
                                Trace.WriteLine(string.Format("Could not generate view for polygon {0}", InputPolygon));
                                _modelViewTask = null;
                                return null;
                            }

                            //Task is still running.  Return null for now.
                            return null;
                        }
                    }

                    return _modelView;
                }
                finally
                {
                    ModelRWLock.ExitUpgradeableReadLock();
                }
            }
        }
        */

        /// <summary>
        /// Centroid of the polygon
        /// </summary>
        Geometry.Vector2 _Position;

        float _Scale = 1.0f;

        /// <summary>
        /// The polygon being displayed
        /// </summary>
        public readonly Polygon InputPolygon;

        /// <summary>
        /// Color passed to the constructor.  Used to create the first mesh.
        /// </summary>
        private Color InputColor;

        readonly System.Threading.ReaderWriterLockSlim ModelRWLock = new();

        readonly Task<PolygonCutFill> _sharedTriangulation;

        /// <summary>
        /// 
        /// </summary>
        /// <param name="poly"></param>
        /// <param name="color"></param>
        /// <param name="LazyInit">If Lazy init is set to true, we do not start a task to triangulate the polygon until Draw is called.  At that point triangulation is performed in parallel. </param>
        /// <param name="sharedTriangulation">
        /// A triangulation of <paramref name="poly"/> that another consumer is already building. The lazy mesh build
        /// waits for it and converts it, instead of triangulating the same ring again. If it faults, the view
        /// triangulates by itself, including the simplify fallback. Ignored when <paramref name="LazyInit"/> is false.
        /// </param>
        public SolidPolygonView(Polygon poly, Color color, bool LazyInit = true, Task<PolygonCutFill> sharedTriangulation = null)
        {
            //Debug.Assert(poly.TotalUniqueVertices < 1000, "This is a huge polygon, why?");

            InputPolygon = poly;
            InputColor = color;
            _sharedTriangulation = sharedTriangulation;

            if (LazyInit == false)
            {
                _meshModel = InitializeModel(InputPolygon, InputColor);
                _modelFailed = _meshModel is null;
            }
        }

        /// <summary>
        /// Raised once from the background build thread when the lazy triangulation finishes or fails.
        /// The arguments are the time spent in <see cref="InitializeModel"/> (centering, Delaunay triangulation,
        /// and conversion to a vertex mesh) and whether a mesh was produced. Set it before the first draw,
        /// because the build starts when the mesh is first requested. Not raised when the view is built with
        /// <c>LazyInit: false</c>.
        /// </summary>
        public Action<TimeSpan, bool> MeshBuildCompleted { get; set; }

        /// <summary>
        /// Raised from the background build thread just before triangulation begins, with the polygon being
        /// triangulated. Pair with <see cref="MeshBuildCompleted"/> to detect a build that never finishes.
        /// </summary>
        public Action<Polygon> MeshBuildStarted { get; set; }

        /// <summary>
        /// Background build entry point: runs <see cref="InitializeModel"/> and reports its duration to
        /// <see cref="MeshBuildCompleted"/> even when triangulation throws.
        /// </summary>
        private Task<PositionColorMeshModel> StartModelBuild()
        {
            Task<PolygonCutFill> shared = _sharedTriangulation;
            if (shared is null)
                return Task<PositionColorMeshModel>.Run(() => InitializeTimedModel(null, Stopwatch.GetTimestamp()));

            // Continue rather than block, so waiting for the shared triangulation does not hold a pool thread.
            long waitStart = Stopwatch.GetTimestamp();
            return shared.ContinueWith(done => InitializeTimedModel(done, waitStart), TaskScheduler.Default);
        }

        private PositionColorMeshModel InitializeTimedModel(Task<PolygonCutFill> shared, long waitStart)
        {
            long start = Stopwatch.GetTimestamp();
            PositionColorMeshModel model = null;
            try
            {
                try
                {
                    MeshBuildStarted?.Invoke(InputPolygon);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"SolidPolygonView.MeshBuildStarted handler failed: {ex.Message}");
                }

                // The time spent waiting on the shared triangulation is the triangulation time for this view.
                start = shared is null ? Stopwatch.GetTimestamp() : waitStart;
                model = shared is not null && shared.Status == TaskStatus.RanToCompletion
                    ? ModelFromTriangulation(shared.Result, InputColor)
                    : InitializeModel(InputPolygon, InputColor);
                return model;
            }
            finally
            {
                TimeSpan elapsed = TimeSpan.FromSeconds((Stopwatch.GetTimestamp() - start) / (double)Stopwatch.Frequency);
                try
                {
                    MeshBuildCompleted?.Invoke(elapsed, model is not null);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"SolidPolygonView.MeshBuildCompleted handler failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Vertex model for a finished triangulation: positions are centered on the polygon's centroid in double
        /// precision and the centroid goes in the model matrix, the same layout <see cref="InitializeModel"/> builds.
        /// </summary>
        private static PositionColorMeshModel ModelFromTriangulation(PolygonCutFill fill, Color InputColor)
        {
            Geometry.Vector2 centroid = fill.Centroid;
            IReadOnlyList<Geometry.Vector2> positions = fill.Positions;
            VertexPositionColor[] vertices = new VertexPositionColor[positions.Count];
            for (int i = 0; i < vertices.Length; i++)
            {
                vertices[i] = new VertexPositionColor((positions[i] - centroid).ToXNAVector3(0), InputColor);
            }

            PositionColorMeshModel model = new()
            {
                Verticies = vertices,
                Edges = [.. fill.TriangleIndices]
            };
            model.ModelMatrix = Matrix.CreateTranslation((float)centroid.X, (float)centroid.Y, 0);
            return model;
        }

        private static PositionColorMeshModel InitializeModel(Polygon InputPolygon, Color InputColor)
        {
            Geometry.Vector2 _Position;
            Polygon centered_poly;
            try
            {
                _Position = InputPolygon.Centroid;
                //Center the polygon to reduce rounding error and because we'll position the polygon with the matrix.
                //Translate rebuilds the ring and rejects a stroke that is not a closed polygon.
                centered_poly = InputPolygon.Translate(-_Position);
            }
            catch (ArgumentException ex)
            {
                Trace.WriteLine($"Could not center polygon for display: {ex.Message}");
                return null;
            }
            TriangulationMesh<IVertex2D<PolygonIndex>> Mesh;
            try
            {
                Mesh = centered_poly.Triangulate();
            }
            catch (EdgesIntersectTriangulationException)
            {
                Mesh = TrySimplifyPolygon(centered_poly) ?? TryMergeNearDuplicateVertices(centered_poly);
                if (Mesh is null)
                    throw;
            }
            catch (NonconformingTriangulationException)
            {
                Mesh = TrySimplifyPolygon(centered_poly) ?? TryMergeNearDuplicateVertices(centered_poly);
                if (Mesh is null)
                    throw;
            }
            catch (ArgumentException)
            {
                // The triangulator's edge flip also rejects a ring whose smoothed edges nearly touch (RC1 c8892 z312).
                Mesh = TrySimplifyPolygon(centered_poly) ?? TryMergeNearDuplicateVertices(centered_poly);
                if (Mesh is null)
                    throw;
            }

            var mesh_model = Mesh.ToVertexPositionColorMeshModel(InputColor);
            mesh_model.ModelMatrix = Matrix.CreateTranslation((float)_Position.X, (float)_Position.Y, 0);
            return mesh_model;
        }

        /// <summary>
        /// Meshes that are ready to draw. In-progress and failed polygons are omitted so paint does not throw.
        /// </summary>
        private static PositionColorMeshModel[] ReadyMeshes(IEnumerable<SolidPolygonView> items)
        {
            List<PositionColorMeshModel> meshes = [];
            foreach (SolidPolygonView item in items)
            {
                PositionColorMeshModel mesh = item.meshModel;
                if (mesh != null)
                    meshes.Add(mesh);
            }

            return [.. meshes];
        }

        private static TriangulationMesh<IVertex2D<PolygonIndex>> TrySimplifyPolygon(Polygon centered_poly)
        {
            Trace.WriteLine(string.Format("Could not triangulate polygon {0}.  Atttempting to simplify", centered_poly));
            Polygon simpler_centered_poly = centered_poly.Simplify(1.0, NumInterpolations: 6);
            if (simpler_centered_poly.TotalUniqueVertices == centered_poly.TotalUniqueVertices)
            {
                return null;
            }

            try
            {
                return simpler_centered_poly.Triangulate();
            }
            catch (Exception ex) when (ex is EdgesIntersectTriangulationException or NonconformingTriangulationException or ArgumentException)
            {
                Trace.WriteLine($"Simplification failed using {simpler_centered_poly}.");
                return null;
            }
        }

        /// <summary>
        /// Merge distances, in volume px, tried in order by <see cref="TryMergeNearDuplicateVertices"/>.
        /// Pen edits can leave a fold a few px across (RC1 c8892 z313: smoothed edges crossing 1 to 3 px apart), so the
        /// list goes up to 8 px; at that size the fill differs from the drawn outline by less than its line width at
        /// annotation zoom levels.
        /// </summary>
        internal static readonly double[] NearDuplicateTolerances = [0.05, 0.1, 0.25, 0.5, 1.0, 2.0, 4.0, 8.0];

        /// <summary>
        /// Last fill fallback, for display only (hit tests keep the full ring). An outline can hold two vertices a few
        /// hundredths of a px apart (seen after overlap trims: RC1 c8892, Becca 2026-12-16). Smoothing turns them into a
        /// squiggle whose edges come within 0.004 px of each other. The triangulator rejects that as crossing edges, and
        /// Catmull-Rom simplify keeps it, so the cell was drawn with no fill until its outline was edited again. Merging
        /// vertices closer than the smallest tolerance that triangulates removes the squiggle.
        /// </summary>
        private static TriangulationMesh<IVertex2D<PolygonIndex>> TryMergeNearDuplicateVertices(Polygon centered_poly)
        {
            foreach (double tolerance in NearDuplicateTolerances)
            {
                try
                {
                    Polygon merged = new(MergeNearDuplicates(centered_poly.ExteriorRing, tolerance),
                        centered_poly.InteriorRings.Select(ring => MergeNearDuplicates(ring, tolerance)));
                    return merged.Triangulate();
                }
                catch (Exception ex) when (ex is EdgesIntersectTriangulationException or NonconformingTriangulationException or ArgumentException)
                {
                }
            }

            Trace.WriteLine($"Could not triangulate polygon {centered_poly} after merging vertices up to {NearDuplicateTolerances[NearDuplicateTolerances.Length - 1]} px apart.");
            return null;
        }

        /// <summary>
        /// The closed <paramref name="ring"/> without vertices within <paramref name="tolerance"/> of the last vertex kept
        /// (the closing vertex included).
        /// </summary>
        public static Geometry.Vector2[] MergeNearDuplicates(Geometry.Vector2[] ring, double tolerance)
        {
            List<Geometry.Vector2> kept = new(ring.Length);
            for (int i = 0; i < ring.Length - 1; i++)
            {
                if (kept.Count == 0 || Geometry.Vector2.Distance(kept[kept.Count - 1], ring[i]) > tolerance)
                    kept.Add(ring[i]);
            }

            while (kept.Count > 3 && Geometry.Vector2.Distance(kept[kept.Count - 1], kept[0]) <= tolerance)
                kept.RemoveAt(kept.Count - 1);

            kept.Add(kept[0]);
            return [.. kept];
        }

        private static MeshView<VertexPositionColor> InitializeModelView(Polygon InputPolygon, Color InputColor)
        {
            var model = InitializeModel(InputPolygon, InputColor);

            MeshView<VertexPositionColor> meshView = new();
            meshView.models.Add(model);
            return meshView;
        }

        public Color Color
        {
            get => _meshModel != null ? _meshModel.Color : InputColor;
            set
            {
                if (_meshModel != null)
                    _meshModel.Color = value;
                else
                    InputColor = value;
            }
        }

        public float Alpha
        {
            get => _meshModel != null ? _meshModel.Alpha : InputColor.GetAlpha();
            set
            {
                if (_meshModel != null)
                    _meshModel.Alpha = value;
                else
                    InputColor.SetAlpha(value);
            }
        }

        public float Scale
        {
            get => _Scale;
            set
            {
                _Scale = value;
                UpdateModelMatrix();
            }
        }

        public Geometry.Vector2 Position
        {
            get => _Position;

            set
            {
                _Position = value;
                UpdateModelMatrix();
            }
        }

        private void UpdateModelMatrix()
        {
            PositionColorMeshModel mesh = meshModel;
            if (mesh is null)
                return;

            mesh.ModelMatrix = Matrix.CreateScale(_Scale, _Scale, _Scale) * Matrix.CreateTranslation((float)_Position.X, (float)_Position.Y, 0);
        }

        public void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay) => Draw(device, scene, Overlay, new SolidPolygonView[] { this });

        public static void Draw(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IEnumerable<SolidPolygonView> items)
        {
            PositionColorMeshModel[] meshes = ReadyMeshes(items);
            if (meshes.Length == 0)
                return;

            switch (Overlay)
            {
                case OverlayStyle.Alpha:
                    MeshView<VertexPositionColor>.Draw(device,
                        scene,
                        effect: CircleView.GetOrCreateBasicEffect(device),
                        cullmode: CullMode.CullClockwiseFace,
                        fillMode: FillMode.Solid,
                        meshmodels: meshes);
                    break;
                case OverlayStyle.Luma:
                    PolygonOverlayEffect effect = DeviceEffectsStore<PolygonOverlayEffect>.TryGet(device);
                    MeshView<VertexPositionColor>.Draw(device,
                        scene,
                        effect,
                        CullMode.CullClockwiseFace,
                        FillMode.Solid,
                        meshmodels: meshes);
                    break;
                default:
                    throw new NotImplementedException();
            }
        }

        public void DrawBatch(GraphicsDevice device, IScene scene, OverlayStyle Overlay, IRenderable[] items) => SolidPolygonView.Draw(device, scene, Overlay, [.. items.Select(item => item as SolidPolygonView).Where(item => item != null)]);

        public bool Contains(Geometry.Vector2 Position) => this.InputPolygon.Covers(Position);
    }
}
