using AnnotationVizLib;
using Geometry;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Hamr.Core
{
    /// <summary>
    /// Optional callbacks into <see cref="StructureMesher.MeshAsync"/> for a UI that draws a structure while it meshes.
    /// Every callback runs on a worker thread.
    /// </summary>
    public sealed class StructureMeshHooks
    {
        /// <summary>
        /// False once the run has been superseded (the UI restarted meshing this structure).  The mesher stops at
        /// the next check and ignores late slices.  Null means always current.
        /// </summary>
        public Func<bool> IsCurrent { get; set; }

        /// <summary>
        /// The assembly plan exists and no slice has meshed yet: set <see cref="MeshAssemblyPlanner.ModelFactory"/>,
        /// subscribe to its events and build in-progress overlays here.
        /// </summary>
        public Action<MeshAssemblyPlanner, SliceGraph> PlanCreated { get; set; }

        /// <summary>One slice's topology is ready (feeds in-progress contour overlays).</summary>
        public Action<Slice, SliceTopology> TopologyReady { get; set; }

        /// <summary>
        /// Started once every topology exists, alongside face generation; awaited before assembly is awaited.
        /// </summary>
        public Func<Task> AfterTopology { get; set; }
    }

    /// <summary>
    /// The per-structure pipeline: slice graph, topology, Bajaj face generation per slice, and assembly of the
    /// slice meshes into one composite.  No mesh logic of its own; it sequences the MorphologyMesh stages.
    /// </summary>
    public static class StructureMesher
    {
        /// <summary>
        /// Mesh one structure.  Returns the finished plan (its <see cref="MeshAssemblyPlanner.Root"/> holds the
        /// composite), or null when the structure had no slices or the run was superseded.
        /// </summary>
        /// <param name="graph">The structure; its node positions are in volume nm.</param>
        /// <param name="sliceOrigin">Volume XY the slice graph subtracts.  A child shares its parent cell's origin.</param>
        /// <param name="simplify">Closed-contour simplification for SliceGraph.</param>
        /// <param name="failedSlices">Run-wide failed-slice log; may be null.</param>
        /// <param name="hooks">UI callbacks; may be null.</param>
        /// <param name="cancellationToken">
        /// Ends the run like <see cref="StructureMeshHooks.IsCurrent"/> does, and starts no more slices.
        /// </param>
        public static async Task<MeshAssemblyPlanner> MeshAsync(
            MorphologyGraph graph,
            Geometry.Vector2 sliceOrigin,
            ContourSimplifyOptions simplify,
            FailedSliceReport failedSlices = null,
            StructureMeshHooks hooks = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(graph);
            bool isCurrent() => !cancellationToken.IsCancellationRequested && hooks?.IsCurrent?.Invoke() != false;

            Trace.WriteLine("Begin Slice graph construction");
            //Two-step creation: the plan and the in-progress overlay exist before any topology does, and the
            //topology initializer feeds contours into the overlay as each slice finishes.  A large cell used to
            //show nothing until every topology was done and then every contour at once.
            SliceGraph sliceGraph = await SliceGraph.CreateWithoutTopology(graph, simplify, sliceOrigin);

            if (!isCurrent())
                return null;

            if (!sliceGraph.Nodes.Any())
            {
                Trace.WriteLine($"No nodes in Slice graph {sliceGraph}");
                return null;
            }

            var plan = MeshAssemblyPlanner.Create(sliceGraph);
            if (!isCurrent())
                return null;

            if (failedSlices is not null)
                plan.FailedSliceRecorded += failedSlices.Record;

            hooks?.PlanCreated?.Invoke(plan, sliceGraph);

            //The handler checks this run is still current so a restart mid-topology cannot feed a replaced view.
            Action<Slice, SliceTopology> topologyReady = hooks?.TopologyReady;
            await sliceGraph.InitializeTopologyAsync((slice, topology) =>
            {
                if (!isCurrent() || topologyReady is null)
                    return;
                topologyReady(slice, topology);
            }, cancellationToken).ConfigureAwait(false);
            Trace.WriteLine("End Slice graph construction");

            if (!isCurrent())
                return null;

            Task afterTopology = hooks?.AfterTopology?.Invoke() ?? Task.CompletedTask;

            await BajajMeshGenerator.ConvertToMesh(sliceGraph, (slice, mesh, success) =>
            {
                if (!isCurrent())
                    return;
                plan.OnMeshCompleted(slice, mesh, success);
            }, retainMeshes: false, cancellationToken).ConfigureAwait(false);

            await afterTopology.ConfigureAwait(false);

            if (!isCurrent())
            {
                plan.Abandon();
                return null;
            }

            //Merges run on the completing workers; wait until the root composite is final.
            await plan.AssembledTask.ConfigureAwait(false);

            return plan;
        }
    }

    /// <summary>
    /// How a whole run is split into per-structure pipelines.
    /// </summary>
    public static class MeshBatch
    {
        /// <summary>
        /// A whole cell can contain thousands of children, and each pipeline is itself internally parallel: it fans
        /// slice topology and Bajaj generation out over the thread pool. Cap concurrent pipelines so the shared
        /// <see cref="MeshParallelism.DegreeOfParallelism"/> budget is not multiplied by every child structure.
        /// Releasing the throttle before face generation (WS2) was measured slower on RC1 410 — keep the full hold.
        /// </summary>
        public static int MaxConcurrentMeshPipelines => Math.Max(1, MeshParallelism.DegreeOfParallelism);

        /// <summary>
        /// Factory roots use StructureID 0; real parentless cells and cells whose only parent is that root are top-level.
        /// </summary>
        public static bool IsTopLevel(MorphologyGraph graph) =>
            graph?.Parent is null || graph.Parent.StructureID == 0;

        /// <summary>
        /// Every structure with locations under <paramref name="root"/>, largest first (by location count) so the
        /// cell claims a pipeline before a flood of tiny children.  Children share the parent cell's XY origin so
        /// their meshes sit on the cell instead of being recentered on each synapse bbox.  Equal counts go by ID, so
        /// the same cell always lists its structures in the same order in an exported scene.
        /// </summary>
        public static List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> CollectStructures(MorphologyGraph root, Geometry.Vector2? familyOrigin = null)
        {
            List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> work = [];
            CollectMeshGraphs(root, familyOrigin, work);
            return [.. work.OrderByDescending(w => w.Graph.Nodes.Count).ThenBy(w => w.Graph.StructureID)];
        }

        private static void CollectMeshGraphs(MorphologyGraph parent, Geometry.Vector2? familyOrigin, List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> work)
        {
            foreach (var subgraph in parent.Subgraphs.Values)
            {
                Geometry.Vector2? origin = familyOrigin;
                if (origin is null && subgraph.Nodes.Count > 0)
                    origin = subgraph.NodesBoundingBox.CenterPoint.XY();

                if (subgraph.Nodes.Count > 0)
                    work.Add((subgraph, origin));

                CollectMeshGraphs(subgraph, origin, work);
            }
        }

        /// <summary>
        /// Children (opaque) first, then top-level structures, each group in its original order.  The order views
        /// are drawn in, and the order structures are added to a COLLADA scene.
        /// </summary>
        public static T[] ChildrenFirst<T>(IReadOnlyList<T> items, Func<T, MorphologyGraph> graphOf)
        {
            T[] ordered = new T[items.Count];
            int write = 0;
            foreach (T item in items)
            {
                if (!IsTopLevel(graphOf(item)))
                    ordered[write++] = item;
            }

            foreach (T item in items)
            {
                if (IsTopLevel(graphOf(item)))
                    ordered[write++] = item;
            }

            return ordered;
        }

        /// <summary>
        /// Header comments for <see cref="FailedSliceReport"/>: what was meshed and how, so two report files can be
        /// compared knowing whether the inputs were the same.
        /// </summary>
        public static IEnumerable<string> DescribeRunForReport(MorphologyGraph graph, MeshingOptions options)
        {
            yield return $"Command line: {string.Join(' ', Environment.GetCommandLineArgs().Skip(1))}";
            yield return $"Endpoint: {options?.EndpointUri?.ToString() ?? "(hard coded test case)"}";

            ulong[] roots = [.. graph.Subgraphs.Keys.OrderBy(id => id)];
            yield return $"Structures: {string.Join(' ', roots)}" + (options?.IncludeChildren == false ? " (children excluded)" : " (with children)");

            int structureCount = CountStructures(graph);
            yield return $"Structure count incl. children: {structureCount}";
            ContourSimplifyOptions simplify = options?.ContourSimplify ?? ContourSimplifyOptions.Default;
            yield return $"Contour simplify: 1 vertex per {simplify.MinNmPerVertex} nm gate, tolerance {simplify.ToleranceNm} nm";
        }

        static int CountStructures(MorphologyGraph graph) =>
            graph.Subgraphs.Values.Sum(sub => 1 + CountStructures(sub));
    }
}
