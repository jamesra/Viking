using AnnotationVizLib;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.Common;

namespace Hamr.Core
{
    /// <summary>
    /// Structures loaded from OData for one mesh run: the requested structures (with their children unless
    /// excluded) and, when -b gave boundary type IDs, the boundary surfaces.
    /// </summary>
    public sealed class LoadedStructures(MorphologyGraph graph, List<BoundarySurfaceViewModel> boundaries, string notFoundNotice = null)
    {
        /// <summary>
        /// Plain-words note about requested structures the volume did not return, or null when all came back.  Only set
        /// when at least one structure was found; when none was, loading throws <see cref="StructuresNotFoundException"/>.
        /// </summary>
        public string NotFoundNotice { get; } = notFoundNotice;

        /// <summary>Root graph; each requested structure is a subgraph.</summary>
        public MorphologyGraph Graph { get; } = graph;

        /// <summary>One surface per boundary structure type; empty when none were requested.</summary>
        public List<BoundarySurfaceViewModel> Boundaries { get; } = boundaries ?? [];
    }

    /// <summary>
    /// Loads the structures named in <see cref="MeshingOptions"/> from OData.
    /// </summary>
    public static class StructureLoader
    {
        /// <summary>
        /// Structure loaded when no -s/-e was given.  Endpoint.TEST (webdev.codepharm.net) has no DNS address record
        /// any more, so the previous default of structure 476 there could not load at all. Structure 180 on RC1 is
        /// the whole-cell case this mode is usually exercised against, and it is reachable.
        /// </summary>
        public const long DefaultStructureID = 180;

        /// <summary>
        /// Fetch the structures and the boundary surfaces, overlapping the two requests when both are wanted.
        /// </summary>
        /// <param name="options">What to load.</param>
        /// <param name="progress">Told how far the structures have come; null when nobody watches.</param>
        /// <param name="volumeLabel">The volume's name in messages; the endpoint's name when null.</param>
        /// <param name="cancellationToken">Sends no more requests; the ones already sent are left to finish.</param>
        /// <exception cref="StructuresNotFoundException">None of the requested structures was found.</exception>
        public static async Task<LoadedStructures> LoadAsync(MeshingOptions options, AnnotationVizLib.OData.MorphologyLoadProgress progress = null, string volumeLabel = null,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(options);

            Task<MorphologyGraph> boundary_graph_task = null;
            Task<MorphologyGraph> structure_graph_task = null;
            List<BoundarySurfaceViewModel> boundaries = [];
            MorphologyGraph graph;

            using (MeshPhaseTimings.Measure(MeshPhase.ODataFetch))
            {
                if ((options.BoundaryIDs ?? []).Any() && options.EndpointUri != null)
                {
                    Uri endpoint = options.EndpointUri;
                    boundary_graph_task = AnnotationVizLib.OData.ODataMorphologyFactory.FromODataByTypeIDsAsync(
                        [.. options.BoundaryIDs.Select(id => (long)id)], endpoint, false, cancellationToken);
                }

                if (options.StructureIDs.Any() && options.EndpointUri != null)
                {
                    Console.WriteLine(" From command line parameters");

                    Uri endpoint = options.EndpointUri;
                    structure_graph_task = Task.Run(() => AnnotationVizLib.OData.ODataMorphologyFactory.FromODataAsync(
                        [.. options.StructureIDs.Select(id => (long)id)], options.IncludeChildren, endpoint, cancellationToken, progress));
                }
                else
                {
                    Console.WriteLine("From hard coded test case (no command line paramters)");

                    structure_graph_task = Task.Run(() => AnnotationVizLib.OData.ODataMorphologyFactory.FromODataAsync(
                        [DefaultStructureID], options.IncludeChildren, DataSource.EndpointMap[Endpoint.RC1], cancellationToken, progress));
                }

                //Overlap boundary and structure fetches when both are requested.
                if (boundary_graph_task is not null)
                {
                    await Task.WhenAll(boundary_graph_task, structure_graph_task);
                    MorphologyGraph boundary_graph = await boundary_graph_task;
                    boundaries = BoundarySurfaceViewModel.CreateBoundarySurfaces(boundary_graph);
                    Console.WriteLine(" Boundary view created");
                    graph = await structure_graph_task;
                }
                else
                {
                    graph = await structure_graph_task;
                }

                Console.WriteLine("End OData fetch");
            }

            string notice = null;
            if (options.StructureIDs.Any() && options.EndpointUri != null)
            {
                List<ulong> missing = [.. StructureLookup.Missing(options.StructureIDs, StructureLookup.AllIDs(graph))];
                if (missing.Count > 0)
                {
                    volumeLabel ??= MorphologyRegistration.VolumeNameHint(options) ?? options.EndpointParam;
                    bool anyFound = !graph.Subgraphs.IsEmpty;
                    notice = StructureLookup.NotFoundMessage(missing, volumeLabel, anyFound);
                    if (!anyFound)
                        throw new StructuresNotFoundException(notice);
                }
            }

            return new LoadedStructures(graph, boundaries, notice);
        }
    }
}
