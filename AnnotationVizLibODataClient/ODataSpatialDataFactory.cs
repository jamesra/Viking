using ODataClient.ConnectomeDataModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AnnotationVizLib.OData
{
    /// <summary>
    /// Adds the structures' cached spatial measurements (StructureSpatialCaches) to a neuron graph built by
    /// <see cref="ODataNeuronFactory"/>: Area, Volume, MaxDimension, MinZ and MaxZ on each node, and the summed
    /// areas and Z range of the linked child structures on each edge.
    /// </summary>
    /// <remarks>
    /// A value the cache cannot supply is left unset, never filled with a placeholder: a node with no cache row
    /// gets no spatial attributes, and an edge side with any linked child missing from the cache gets no total for
    /// that side, because a partial sum would look like a measurement. The views print unset values as null or
    /// leave them out.
    /// </remarks>
    public static class ODataSpatialDataFactory
    {
        /// <summary>The StructureSpatialCache columns the graph uses; the geometry columns are large and unused.</summary>
        internal const string SelectedColumns = "ID,Area,Volume,MaxDimension,MinZ,MaxZ";

        /// <summary>
        /// Reads the spatial cache of the network's cells and of their linked children, one OData function call each
        /// (NetworkSpatialData and NetworkEdgeSpatialData with the same IDs and hops that built the graph), following
        /// every page, and adds the values to <paramref name="graph"/>.
        /// </summary>
        /// <param name="graph">A graph built by <see cref="ODataNeuronFactory"/> from the same IDs and hops.</param>
        /// <param name="Endpoint">The volume's OData service root.</param>
        /// <param name="IDs">The structure IDs the graph was built from.</param>
        /// <param name="Hops">The hops the graph was built with.</param>
        /// <param name="cancellationToken">Stops the waits for the pages of both requests.</param>
        /// <exception cref="InvalidOperationException">An OData request failed.</exception>
        public static async Task AppendSpatialDataFromODataAsync(
            NeuronGraph graph,
            Uri Endpoint,
            ICollection<long> IDs,
            uint Hops,
            CancellationToken cancellationToken = default)
        {
            if (graph.Nodes.Count == 0)
                return;

            Container container = new(Endpoint)
            {
                MergeOption = Microsoft.OData.Client.MergeOption.NoTracking
            };

            Task<List<StructureSpatialCache>> cells = ReadAllAsync(container.NetworkSpatialData(IDs, (int)Hops), "cell", cancellationToken);
            Task<List<StructureSpatialCache>> children = ReadAllAsync(container.NetworkEdgeSpatialData(IDs, (int)Hops), "edge", cancellationToken);
            await Task.WhenAll(cells, children);

            AppendSpatialData(graph, await cells, await children);
        }

        /// <summary>
        /// Adds cached spatial measurements to the graph's nodes and edges.
        /// </summary>
        /// <param name="graph">The graph to annotate.</param>
        /// <param name="cellCaches">Cache rows of the cells (graph nodes); rows for structures not in the graph are ignored.</param>
        /// <param name="childCaches">Cache rows of the linked child structures that define the edges.</param>
        /// <remarks>
        /// An edge's TotalSourceArea sums the area of each distinct child on the edge's source cell once, even when
        /// that child takes part in several links of the edge; TotalTargetArea does the same for the children on the
        /// target cell. MinZ and MaxZ span the source cell's children. The cell is read from
        /// <see cref="NeuronGraph.ChildParentIDs"/>, so a non-directional edge's links drawn from the target cell
        /// count on the right side; a loop, or a child the map lacks, falls back to the link's direction. A side with
        /// any child missing from <paramref name="childCaches"/> gets no value.
        /// </remarks>
        public static void AppendSpatialData(
            NeuronGraph graph,
            IEnumerable<StructureSpatialCache> cellCaches,
            IEnumerable<StructureSpatialCache> childCaches)
        {
            foreach (StructureSpatialCache cache in cellCaches)
            {
                if (graph.Nodes.TryGetValue(cache.ID, out NeuronNode node))
                {
                    node.Attributes["Area"] = cache.Area;
                    node.Attributes["Volume"] = cache.Volume;
                    node.Attributes["MaxDimension"] = cache.MaxDimension;
                    node.Attributes["MinZ"] = cache.MinZ;
                    node.Attributes["MaxZ"] = cache.MaxZ;
                }
            }

            Dictionary<ulong, StructureSpatialCache> childByID = [];
            foreach (StructureSpatialCache cache in childCaches)
                childByID[(ulong)cache.ID] = cache;

            foreach (NeuronEdge edge in graph.Edges.Values)
            {
                (List<ulong> sourceCellIDs, List<ulong> targetCellIDs) = ChildIDsByCell(edge, graph.ChildParentIDs);

                StructureSpatialCache[] sources = CachesForAll(sourceCellIDs, childByID);
                if (sources is not null)
                {
                    edge.TotalSourceArea = sources.Sum(c => c.Area);
                    edge.MinZ = sources.Min(c => c.MinZ);
                    edge.MaxZ = sources.Max(c => c.MaxZ);
                }

                StructureSpatialCache[] targets = CachesForAll(targetCellIDs, childByID);
                if (targets is not null)
                    edge.TotalTargetArea = targets.Sum(c => c.Area);
            }
        }

        /// <summary>
        /// Splits the children of the edge's links by the cell they lie on: the edge's SourceNodeKey cell or its
        /// TargetNodeKey cell. A link whose source child lies on the target cell (a non-directional link drawn the
        /// other way) is swapped; a loop, or a link whose source child has no recorded cell, keeps its direction.
        /// </summary>
        private static (List<ulong> SourceCell, List<ulong> TargetCell) ChildIDsByCell(NeuronEdge edge, IReadOnlyDictionary<ulong, long> childParentIDs)
        {
            List<ulong> sourceCell = [];
            List<ulong> targetCell = [];
            foreach (var link in edge.Links)
            {
                bool drawnFromTargetCell = !edge.IsLoop &&
                                           childParentIDs.TryGetValue(link.SourceID, out long parent) &&
                                           parent == edge.TargetNodeKey;
                sourceCell.Add(drawnFromTargetCell ? link.TargetID : link.SourceID);
                targetCell.Add(drawnFromTargetCell ? link.SourceID : link.TargetID);
            }

            return (sourceCell, targetCell);
        }

        /// <summary>
        /// The cache rows of the distinct <paramref name="ids"/>, or null when there are none or any is missing.
        /// </summary>
        private static StructureSpatialCache[] CachesForAll(IEnumerable<ulong> ids, Dictionary<ulong, StructureSpatialCache> childByID)
        {
            List<StructureSpatialCache> found = [];
            foreach (ulong id in ids.Distinct())
            {
                if (!childByID.TryGetValue(id, out StructureSpatialCache cache))
                    return null;
                found.Add(cache);
            }

            return found.Count == 0 ? null : [.. found];
        }

        private static async Task<List<StructureSpatialCache>> ReadAllAsync(
            Microsoft.OData.Client.DataServiceQuery<StructureSpatialCache> query,
            string what,
            CancellationToken cancellationToken)
        {
            try
            {
                return await query.AddQueryOption("$select", SelectedColumns).GetAllPagesToListAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Failed to read {what} spatial data: {ex.Message}", ex);
            }
        }
    }
}
