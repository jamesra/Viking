using Geometry;
using Geometry.Meshing;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace Hamr.Core
{
    /// <summary>
    /// Builds a single merged mesh from the completed slices of a slice graph: slice meshes are appended with their
    /// annotation vertices shared by MorphologyNode, sibling composites are merged up the assembly plan, and the root
    /// is reoriented, renormalized and (when logging) checked for manifold edges.
    /// </summary>
    /// <remarks>
    /// The composite holds no render state.  A UI subclass overrides <see cref="OnGeometryAppended"/> and
    /// <see cref="OnCompositeFinalized"/> to keep its GPU buffers in step.
    /// </remarks>
    public class CompositeMeshModel
    {
        /// <summary>
        /// The composite mesh. Not thread safe.
        /// </summary>
        public Mesh3D<MorphMeshVertex> composite = new();

        private readonly Dictionary<IShapeIndex, int> ShapeIndexToVertex = [];

        readonly List<WindingInteriorSeed> _windingInteriorSeeds = [];
        readonly HashSet<int> _outwardMorphShapeIndices = [];

        /// <summary>
        /// The manifold state of the merged composite, measured after the winding pass. A correct reconstruction
        /// is closed: every slice seam is shared by two faces once its neighbor has been merged in.
        /// </summary>
        public MeshManifoldReport CompositeManifoldReport { get; private set; }

        /// <summary>
        /// Called after a slice or a sibling composite was appended.
        /// </summary>
        /// <param name="newVertices">Composite vertices created by this append, in the order they were added
        /// (their indices continue from the previous vertex count).</param>
        /// <param name="newFaceVertexIndices">Composite vertex indices of the appended faces, three per triangle.  A face
        /// appended earlier can have been cancelled by this append; the arrays are rebuilt without it when the composite is finalized.</param>
        /// <param name="meshToGlobal">Appended mesh vertex index to composite vertex index; their normals changed.</param>
        protected virtual void OnGeometryAppended(IReadOnlyList<MorphMeshVertex> newVertices, int[] newFaceVertexIndices, int[] meshToGlobal)
        {
        }

        /// <summary>
        /// Called once the root composite has been reoriented and its normals recalculated.
        /// </summary>
        protected virtual void OnCompositeFinalized()
        {
        }

        /// <summary>
        /// Append one slice mesh.  Annotation vertices are reindexed to their MorphologyNode, so a contour shared with
        /// the neighbouring slice becomes one composite vertex once both are merged.
        /// </summary>
        public void AddSlice(BajajGeneratorMesh mesh)
        {
            using var _phase = MeshPhaseTimings.Measure(MeshPhase.MergeAddSlice, mesh.Vertices.Count);

            AccumulateSliceTopology(mesh.Topology);
            AccumulateWindingSeeds(mesh);

            int[] mesh_to_global = new int[mesh.Vertices.Count];

            List<MorphMeshVertex> newVerts = new(mesh.Vertices.Count);

            for (int iVert = 0; iVert < mesh.Vertices.Count; iVert++)
            {
                MorphMeshVertex vertex = mesh[iVert];

                if (vertex.ShapeIndex is null)
                {
                    MorphMeshVertex composite_vertex = MorphMeshVertex.Duplicate(vertex);
                    int iNewVert = composite.AddVertex(composite_vertex);

                    newVerts.Add(composite_vertex);

                    mesh_to_global[iVert] = iNewVert;
                }
                else
                {
                    ulong iShape = mesh.Topology.ShapeIndexToMorphNodeIndex[vertex.ShapeIndex.ShapeIndex];
                    MorphMeshVertex composite_vertex = MorphMeshVertex.Reindex(vertex, (int)iShape);

                    if (false == ShapeIndexToVertex.TryGetValue(composite_vertex.ShapeIndex, out int iGlobalVert))
                    {
                        iGlobalVert = composite.AddVertex(composite_vertex);
                        ShapeIndexToVertex.Add(composite_vertex.ShapeIndex, iGlobalVert);

                        newVerts.Add(composite_vertex);
                    }

                    mesh_to_global[iVert] = iGlobalVert;
                }
            }

            AddEdgesToComposite(mesh.Edges.Keys, mesh_to_global);

            int[] NewModelEdges = AddFacesToComposite(mesh.Faces, mesh_to_global);

            using (MeshPhaseTimings.Measure(MeshPhase.MergeNormals, composite.Vertices.Count))
                composite.RecalculateNormals(mesh_to_global);

            OnGeometryAppended(newVerts, NewModelEdges, mesh_to_global);
        }

        private Geometry.Meshing.Edge[] AddEdgesToComposite(IEnumerable<IEdgeKey> edges, int[] mesh_to_global)
        {
            Edge[] newEdges = [.. edges.Select(k => new Edge(mesh_to_global[k.A], mesh_to_global[k.B]))];
            foreach (Edge composite_edge in newEdges)
            {
                composite.AddEdge(composite_edge);
            }

            return newEdges;
        }

        private int[] AddFacesToComposite(SortedSet<IFace> faces, int[] mesh_to_global)
        {
            List<Face> composite_faces = new(faces.Count);
            List<int> NewModelEdges = new(faces.Count * 3);

            foreach (Face f in faces.Cast<Face>())
            {
                int[] iMapped = new int[f.iVerts.Length];
                for (int i = 0; i < f.iVerts.Length; i++)
                    iMapped[i] = mesh_to_global[f.iVerts[i]];

                Face composite_face = new(iMapped);
                //Slices above and below an outline can both cut the same corner off it, each with a triangle flat in its plane.
                //The two lie back to back with nothing between them, so neither is part of the surface.
                if (composite.Contains(composite_face))
                {
                    composite.RemoveFace(composite_face);
                    continue;
                }

                composite_faces.Add(composite_face);
                NewModelEdges.AddRange(iMapped);
            }

            composite.AddFaces([.. composite_faces]);

            return [.. NewModelEdges];
        }

        private void AccumulateSliceTopology(SliceTopology topology)
        {
            for (int i = 0; i < topology.Shapes.Length; i++)
            {
                int morphShape = (int)topology.ShapeIndexToMorphNodeIndex[i];
                if (topology.Shapes[i] is Geometry.Polygon)
                    _outwardMorphShapeIndices.Add(morphShape);
            }
        }

        private void AccumulateWindingSeeds(BajajGeneratorMesh mesh)
        {
            foreach (WindingInteriorSeed seed in mesh.WindingInteriorSeeds)
            {
                int morphShape = (int)mesh.Topology.ShapeIndexToMorphNodeIndex[seed.ShapeIndex];
                _windingInteriorSeeds.Add(seed with { ShapeIndex = morphShape });
            }
        }

        private void MergeAccumulatedSliceTopology(CompositeMeshModel other)
        {
            _windingInteriorSeeds.AddRange(other._windingInteriorSeeds);
            _outwardMorphShapeIndices.UnionWith(other._outwardMorphShapeIndices);
        }

        /// <summary>
        /// Reorient the merged composite so adjacent faces agree across slice boundaries, then refresh normals.
        /// Per-slice meshes are oriented locally; merging can leave thousands of inconsistent shared edges.
        /// The ray-seeded walk is the only orientation pass; conflicting BFS assignments fail instead of a
        /// later greedy repair.
        /// </summary>
        public void EnsureCompositeWinding()
        {
            if (composite.Faces.Count == 0)
                return;

            using var _phase = MeshPhaseTimings.Measure(MeshPhase.RootFinalize, composite.Vertices.Count);

            var options = new MeshWindingReorientation.Options
            {
                RespectAnchorFaces = false,
                RunRepairPass = false,
                SeedByInteriorRay = _outwardMorphShapeIndices.Count > 0,
                InteriorSeeds = _windingInteriorSeeds,
                OutwardShapeIndices = _outwardMorphShapeIndices,
                SkipFailedPatches = true,
                FailureContext = $"composite with {composite.Vertices.Count} vertices"
            };

            var result = MeshWindingReorientation.Reorient(composite, options);
            if (result.PatchFailures is not null)
            {
                foreach (string failure in result.PatchFailures)
                    Trace.WriteLine($"Composite winding skipped a patch: {failure}");
            }

            composite.RecalculateNormals();

            OnCompositeFinalized();

            CompositeManifoldReport = default;
            if (BajajMeshGenerator.VerboseLogging || MeshPhaseTimings.Enabled)
            {
                using (MeshPhaseTimings.Measure(MeshPhase.ManifoldValidate, composite.Faces.Count))
                    CompositeManifoldReport = MeshManifoldValidator.Validate(composite);

                int awayFromNonManifold = MeshWindingDiagnostics.CountInconsistentAwayFromNonManifold(composite);
                System.Diagnostics.Trace.WriteLine(
                    $"Composite winding: {result.BeforeInconsistent} -> {result.AfterInconsistent} inconsistent edges, " +
                    $"awayFromNonManifold={awayFromNonManifold} (after Reorient {result.AfterInconsistentAwayFromNonManifold}), " +
                    $"{result.TotalReversals} reversals.  " +
                    $"Composite {CompositeManifoldReport}");
            }
            else
            {
                System.Diagnostics.Trace.WriteLine(
                    $"Composite winding: {result.BeforeInconsistent} -> {result.AfterInconsistent} inconsistent edges, " +
                    $"{result.TotalReversals} reversals.");
            }
        }

        /// <summary>
        /// Append a sibling composite.  Its annotation vertices are already reindexed, so they join this composite's
        /// vertices for the same MorphologyNode.
        /// </summary>
        public void Merge(CompositeMeshModel other)
        {
            Mesh3D<MorphMeshVertex> mesh = other.composite;

            using var _phase = MeshPhaseTimings.Measure(MeshPhase.MergeCombine, mesh.Vertices.Count);

            MergeAccumulatedSliceTopology(other);

            int[] mesh_to_global = new int[mesh.Vertices.Count];

            List<MorphMeshVertex> newVerts = new(mesh.Vertices.Count);

            for (int iVert = 0; iVert < mesh.Vertices.Count; iVert++)
            {
                MorphMeshVertex vertex = mesh[iVert];
                MorphMeshVertex composite_vertex = MorphMeshVertex.Duplicate(vertex);

                if (vertex.ShapeIndex is null)
                {
                    int iNewVert = composite.AddVertex(composite_vertex);

                    newVerts.Add(composite_vertex);

                    mesh_to_global[iVert] = iNewVert;
                }
                else
                {
                    if (false == ShapeIndexToVertex.TryGetValue(composite_vertex.ShapeIndex, out int iGlobalVert))
                    {
                        iGlobalVert = composite.AddVertex(composite_vertex);
                        ShapeIndexToVertex.Add(composite_vertex.ShapeIndex, iGlobalVert);

                        newVerts.Add(composite_vertex);
                    }

                    mesh_to_global[iVert] = iGlobalVert;
                }
            }

            AddEdgesToComposite(mesh.Edges.Keys, mesh_to_global);

            int[] NewModelEdges = AddFacesToComposite(mesh.Faces, mesh_to_global);

            using (MeshPhaseTimings.Measure(MeshPhase.MergeNormals, composite.Vertices.Count))
                composite.RecalculateNormals(mesh_to_global);

            OnGeometryAppended(newVerts, NewModelEdges, mesh_to_global);
        }
    }
}
