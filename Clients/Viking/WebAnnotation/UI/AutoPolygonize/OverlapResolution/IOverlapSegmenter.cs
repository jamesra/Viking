#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Geometry;
using Viking.VolumeModel;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotationModel;
using SegmentationServiceTypes = Viking.gRPC.SegmentationServiceTypes.V1;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// One of a settle's two runs: the foreground core (sent as softened polygon shapes), the other cell's core as a
    /// background shape, and the cells to name. Never the full outline of either cell (plan "Two runs").
    /// </summary>
    /// <param name="Foreground">The core of the cell this run is for, traced to volume polygons.</param>
    /// <param name="ForegroundInterior">A point inside each foreground polygon, in the same order.</param>
    /// <param name="Background">The other cell's core polygons.</param>
    /// <param name="Tiles">The grid cells under the chosen window (or the crop) at a tile downsample.</param>
    /// <param name="ExcludeStructureIds">A's and B's structures: neither, nor a descendant of either, is a third-party background shape.</param>
    /// <param name="RequestId">A fresh id per run, for the logs.</param>
    internal sealed record OverlapRun(
        IReadOnlyList<Polygon> Foreground,
        IReadOnlyList<Vector2> ForegroundInterior,
        IReadOnlyList<Polygon> Background,
        Func<int, IReadOnlyList<TileCell>> Tiles,
        IReadOnlyCollection<long> ExcludeStructureIds,
        ulong RequestId);

    /// <summary>What a run returned: the islands' raw logits at <see cref="Downsample"/>, or why there are none.</summary>
    internal sealed record OverlapRunResult(IReadOnlyList<SegmentLogits> Islands, int Downsample, string? Failure)
    {
        public static OverlapRunResult Failed(string reason) => new([], 0, reason);
    }

    /// <summary>
    /// Runs one prompt of an overlap settle on the segmentation server. The real one is <see cref="SessionOverlapSegmenter"/>;
    /// tests use a fake. Called off the UI thread; the two runs of a pair are in flight together.
    /// </summary>
    internal interface IOverlapSegmenter
    {
        /// <summary>The run's logits, or a result with <see cref="OverlapRunResult.Failure"/> set. Honours <paramref name="cancellationToken"/>.</summary>
        Task<OverlapRunResult> SegmentAsync(OverlapRun run, CancellationToken cancellationToken);
    }

    /// <summary>The prompt a run sends, built from an <see cref="OverlapRun"/> and the annotations around it. Pure.</summary>
    internal static class OverlapPrompt
    {
        /// <summary>
        /// The foreground seeds (the run's core polygons, softened by the server) and the background shapes: the other core,
        /// then every other structure's annotation among <paramref name="nearby"/> that is not A's or B's structure or a
        /// structure related to either (<see cref="CircleSegmentationPrompts.CreateOtherStructureBackgroundShapes"/>).
        /// </summary>
        public static (List<SegmentationSeed> Seeds, SegmentationBackgroundShapes Background) Build(OverlapRun run, IEnumerable<LocationObj> nearby,
            IVolumeToSectionTransform transform, Func<long, long?>? structureParentLookup = null)
        {
            List<SegmentationSeed> seeds = [.. run.Foreground.Select((polygon, i) => SegmentationSeed.FromPolygon(polygon, run.ForegroundInterior[i]))];
            List<LocationObj> thirdParties = [.. nearby.Where(location => location is not null && location.ParentID is long structure &&
                !run.ExcludeStructureIds.Any(excluded => AutoPolygonizeSelection.IsRelatedStructure(structure, excluded, structureParentLookup)))];
            SegmentationBackgroundShapes background = CircleSegmentationPrompts.CreateOtherStructureBackgroundShapes(
                thirdParties, transform, excludeLocationIds: null, excludeStructureId: null, structureParentLookup);
            SegmentationBackgroundShapes shapes = new();
            foreach (Polygon core in run.Background)
                shapes.AddPolygon([core.ExteriorRing, .. core.InteriorRings]);
            shapes.Append(background);
            return (seeds, shapes);
        }
    }

    /// <summary>
    /// Runs a settle's prompts on a dedicated <see cref="SegmentationViewportSession"/> of the viewer, as a normal tile request:
    /// the named cells, the session's tile cache and the server's. <c>locations</c> stays empty, so the server caches no
    /// answer. The server answers once the mask is grown; results do not stream per cell, so a run is not cut short when the
    /// crop's logits have arrived and the extra growth costs GPU time.
    /// </summary>
    internal sealed class SessionOverlapSegmenter(SegmentationViewportSession session, IVolumeToSectionTransform transform,
        IReadOnlyList<LocationObj> nearby, Func<long, long?>? structureParentLookup = null) : IOverlapSegmenter
    {
        public async Task<OverlapRunResult> SegmentAsync(OverlapRun run, CancellationToken cancellationToken)
        {
            (List<SegmentationSeed> seeds, SegmentationBackgroundShapes background) = OverlapPrompt.Build(run, nearby, transform, structureParentLookup);
            SegmentationServiceTypes.SegmentationResponse? response = await session.SegmentAsync(
                [], [], cancellationToken, seeds, run.RequestId, background, backgroundBitmap: null, cellsForDownsample: run.Tiles).ConfigureAwait(false);
            if (response is null)
            {
                SegmentationSkipKind kind = session.ConsumeLastSkip(out string? detail);
                return OverlapRunResult.Failed(kind switch
                {
                    SegmentationSkipKind.NoClient => "no segmentation server is set",
                    SegmentationSkipKind.Cancelled => "cancelled",
                    _ => string.IsNullOrEmpty(detail) ? "the segmentation server did not answer" : detail!,
                });
            }

            List<SegmentLogits> islands = [.. response.Segments.Select(SegmentationLogitField.DecodeLogits).Where(island => island is not null)!];
            if (islands.Count == 0)
                return OverlapRunResult.Failed("the segmentation server returned no mask");

            return new OverlapRunResult(islands, session.DownsampleFor(response), null);
        }
    }
}
