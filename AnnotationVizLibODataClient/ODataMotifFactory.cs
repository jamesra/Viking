using Microsoft.OData.Client;
using ODataClient.ConnectomeDataModel;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AnnotationVizLib.OData
{
    public static class ODataMotifFactory
    {
        /// <summary>
        /// Structure IDs per OData request (<c>$filter=ID in (...)</c>). At about ten URL-encoded characters an ID the
        /// filter stays well under IIS's default 2,048-byte query string, and under the Structures page size
        /// (2,048), so one batch is one page.
        /// </summary>
        public const int StructureIdBatchSize = 100;

        /// <summary>Structure batch requests one export keeps in flight at once.</summary>
        public const int MaxConcurrentStructureRequests = 4;

        /// <summary>
        /// Synchronously builds a motif graph from OData service
        /// </summary>
        public static MotifGraph FromOData(Uri endpoint) => FromODataAsync(endpoint).GetAwaiter().GetResult();

        /// <summary>
        /// Asynchronously builds a motif graph from OData service
        /// </summary>
        public static async Task<MotifGraph> FromODataAsync(
            Uri endpoint,
            CancellationToken cancellationToken = default)
        {
            Container container = new(endpoint)
            {
                MergeOption = Microsoft.OData.Client.MergeOption.NoTracking
            };

            MotifGraph graph = new();

            // Get structure types
            var structureTypesTask = container.StructureTypes.GetAllPagesToListAsync(cancellationToken);

            // Get all structure links
            var structureLinksTask = GetAllStructureLinksAsync(container, cancellationToken);

            await Task.WhenAll(structureTypesTask, structureLinksTask);

            var structureTypes = await structureTypesTask;
            var structureLinks = await structureLinksTask;

            SortedDictionary<long, StructureType> typeIdToType = [];
            foreach (var type in structureTypes)
            {
                if (!typeIdToType.ContainsKey(type.ID))
                {
                    typeIdToType.Add(type.ID, type);
                }
            }

            if (structureLinks.Count == 0)
            {
                return graph;
            }

            // Get unique structure IDs involved in links
            HashSet<long> structureIds = [];
            foreach (var link in structureLinks)
            {
                structureIds.Add(link.SourceID);
                structureIds.Add(link.TargetID);
            }

            // Load structures
            var linkedStructures = await LoadStructuresByIDsAsync(container, [.. structureIds], cancellationToken);

            // Build structure dictionaries
            SortedDictionary<long, Structure> idToStructure = [];
            SortedDictionary<long, Structure> childIdToParent = [];
            List<long> parentIds = [];

            // Find parent IDs
            foreach (var structure in linkedStructures)
            {
                if (structure.ParentID.HasValue)
                {
                    idToStructure.Add(structure.ID, structure);
                    if (!parentIds.Contains(structure.ParentID.Value))
                    {
                        parentIds.Add(structure.ParentID.Value);
                    }
                }
            }

            if (parentIds.Count == 0)
            {
                return graph;
            }

            // Load parent structures
            var parentStructures = await LoadStructuresByIDsAsync(container, [.. parentIds], cancellationToken);

            foreach (var parentStructure in parentStructures)
            {
                if (!idToStructure.ContainsKey(parentStructure.ID))
                {
                    idToStructure.Add(parentStructure.ID, parentStructure);
                }
            }

            // Build child to parent mapping
            foreach (var structure in linkedStructures)
            {
                if (structure.ParentID.HasValue && idToStructure.TryGetValue(structure.ParentID.Value, out var parent))
                {
                    childIdToParent[structure.ID] = parent;
                }
            }

            // Group parent structures by label to create nodes
            SortedList<string, List<Structure>> labelToStructures = [];
            foreach (var parentStructure in parentStructures)
            {
                string label = GetBaseLabel(parentStructure.Label);
                if (!labelToStructures.ContainsKey(label))
                {
                    labelToStructures.Add(label, []);
                }
                labelToStructures[label].Add(parentStructure);
            }

            // Create motif nodes
            foreach (var kvp in labelToStructures)
            {
                MotifNode node = new(kvp.Key, kvp.Value.ConvertAll(s => new ODataStructureAdapter(s)));
                graph.AddNode(node);
            }

            // Build motif edges
            SortedDictionary<MotifEdge, MotifEdge> dictEdges = [];

            foreach (var link in structureLinks)
            {
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    if (!idToStructure.TryGetValue(link.SourceID, out var sourceStructure))
                        continue;

                    if (!typeIdToType.TryGetValue(sourceStructure.TypeID, out var type))
                        continue;

                    string connectionLabel = type.Name;

                    if (!childIdToParent.TryGetValue(link.SourceID, out var parentOfSource))
                        continue;

                    if (!childIdToParent.TryGetValue(link.TargetID, out var parentOfTarget))
                        continue;

                    string sourceLabel = GetBaseLabel(parentOfSource.Label);
                    string targetLabel = GetBaseLabel(parentOfTarget.Label);

                    MotifEdge edge = new(sourceLabel, targetLabel, connectionLabel);

                    if (dictEdges.TryGetValue(edge, out var existingEdge))
                    {
                        edge = existingEdge;
                    }
                    else
                    {
                        dictEdges.Add(edge, edge);
                    }

                    edge.AddEdgeInstance(parentOfSource.ID, link.SourceID, parentOfTarget.ID, link.TargetID);
                }
                catch (KeyNotFoundException)
                {
                    // Skip links with missing data
                }
            }

            // Add edges to graph
            foreach (var edge in dictEdges.Values)
            {
                graph.AddEdge(edge);
            }

            return graph;
        }

        /// <summary>
        /// Asynchronously loads all structure links from the OData service
        /// </summary>
        private static async Task<List<StructureLink>> GetAllStructureLinksAsync(
            Container container,
            CancellationToken cancellationToken = default)
        {
            try
            {
                return await container.StructureLinks.GetAllPagesToListAsync(cancellationToken);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Failed to retrieve structure links: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Loads structures by ID, <see cref="StructureIdBatchSize"/> IDs per request and at most
        /// <see cref="MaxConcurrentStructureRequests"/> requests in flight, without blocking a thread while waiting.
        /// </summary>
        /// <remarks>
        /// This used to start one <see cref="Task.Run(Action)"/> per ID, each blocking a pool thread on a synchronous
        /// request. A whole-volume export links tens of thousands of structures, so one request flooded the thread
        /// pool and every other request in the process waited behind it (RC1 Export hung for about 15 minutes on
        /// 2026-12-05). A missing ID is skipped, as before.
        /// </remarks>
        private static async Task<List<Structure>> LoadStructuresByIDsAsync(
            Container container,
            long[] structureIds,
            CancellationToken cancellationToken = default)
        {
            if (structureIds is null || structureIds.Length == 0)
            {
                return [];
            }

            using SemaphoreSlim throttle = new(MaxConcurrentStructureRequests);
            try
            {
                var tasks = structureIds.Chunk(StructureIdBatchSize).Select(async batch =>
                {
                    await throttle.WaitAsync(cancellationToken);
                    try
                    {
                        // Enumerable.Contains spelled out: C# 14 binds batch.Contains to the span overload, which the
                        // OData query translator rejects.
                        var query = (DataServiceQuery<Structure>)container.Structures.Where(s => Enumerable.Contains(batch, s.ID));
                        return await ExecuteAllPagesAsync(container, query, cancellationToken);
                    }
                    finally
                    {
                        throttle.Release();
                    }
                }).ToArray();

                var results = await Task.WhenAll(tasks);
                return [.. results.SelectMany(r => r)];
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                throw new InvalidOperationException($"Failed to load structures: {ex.Message}", ex);
            }
        }

        /// <summary>
        /// Runs <paramref name="query"/> asynchronously and returns every entity, following the nextLink until the
        /// service stops issuing one.
        /// </summary>
        /// <remarks>
        /// The OData client checks the token only before it sends, so <c>WaitAsync</c> stops the wait on a request that
        /// never answers; the abandoned request holds no thread and ends at the HTTP client's own timeout.
        /// </remarks>
        private static async Task<List<T>> ExecuteAllPagesAsync<T>(
            Container container,
            DataServiceQuery<T> query,
            CancellationToken cancellationToken)
        {
            List<T> all = [];
            var response = (QueryOperationResponse<T>)await query.ExecuteAsync(cancellationToken).WaitAsync(cancellationToken);
            while (true)
            {
                all.AddRange(response);
                DataServiceQueryContinuation<T> next = response.GetContinuation();
                if (next is null)
                    return all;
                response = (QueryOperationResponse<T>)await container.ExecuteAsync(next, cancellationToken).WaitAsync(cancellationToken);
            }
        }

        /// <summary>
        /// Extracts the base label from a structure label (removes cell/structure number suffix)
        /// </summary>
        private static string GetBaseLabel(string label)
        {
            if (string.IsNullOrEmpty(label))
            {
                return string.Empty;
            }

            // Remove trailing numbers and spaces (e.g., "BC 123" -> "BC")
            int lastSpace = label.LastIndexOf(' ');
            if (lastSpace > 0)
            {
                string suffix = label.Substring(lastSpace + 1);
                if (long.TryParse(suffix, out _))
                {
                    return label.Substring(0, lastSpace).Trim();
                }
            }

            return label.Trim();
        }
    }
}

