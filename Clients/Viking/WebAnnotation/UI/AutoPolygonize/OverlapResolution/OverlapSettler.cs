#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Geometry;
using Microsoft.SqlServer.Types;
using Viking.VolumeModel;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>A neighbour B as it was when the settle started: its outline in both spaces and the stored shape instance.</summary>
    /// <param name="Volume">The forward owner's control polygon.</param>
    /// <param name="Mosaic">The stored control polygon.</param>
    /// <param name="StartShape">The <c>MosaicShape</c> instance; a different instance when the result arrives means B was edited.</param>
    internal sealed record OverlapNeighbour(long LocationId, long StructureId, Polygon Volume, Polygon Mosaic, SqlGeometry StartShape);

    /// <summary>Everything a settle needs, captured on the UI thread so the work can run off it.</summary>
    /// <param name="DrawnVolume">A's outline as drawn, before the trim (volume control polygon).</param>
    /// <param name="DrawnMosaic">The same in mosaic space.</param>
    /// <param name="Downsample">The tile downsample the runs are expected at.</param>
    /// <param name="Sigma">The smoothing applied to D, as <c>SegmentationSmoothingSigma</c>.</param>
    internal sealed record OverlapSettleInput(
        long LocationId,
        long StructureId,
        Polygon DrawnVolume,
        Polygon DrawnMosaic,
        IReadOnlyList<OverlapNeighbour> Neighbours,
        IVolumeToSectionTransform Transform,
        int Downsample,
        double Sigma);

    /// <summary>
    /// What a settle produced: A's outline after every settled part (null when nothing was settled), each neighbour whose
    /// outline changed, and why any part was left trimmed.
    /// </summary>
    internal sealed record OverlapSettleOutcome(
        SettledOutline? A,
        IReadOnlyList<(OverlapNeighbour Neighbour, SettledOutline Outline)> Settled,
        IReadOnlyList<string> Failures);

    /// <summary>
    /// Settles the overlaps of a drawn outline with its neighbours, off the UI thread (plan overlap-segmentation-resolution,
    /// "Flow" 4). Pairs go in sequence and each part of a pair's overlap on its own; a part that fails stays as the trim left
    /// it. Touches no store and no UI: the queue applies the outcome.
    /// </summary>
    internal static class OverlapSettler
    {
        /// <summary>Largest distance, in grid pixels, between a spliced curve and the new border.</summary>
        public const double SpliceTolerancePixels = 1;

        /// <summary>How far, in grid pixels, the new border is extended past the old outline so the splice crosses it.</summary>
        public const double SpliceExtensionPixels = 4;

        /// <summary>A splice is kept when it differs from the target outline by at most this fraction of the crop's area.</summary>
        public const double SpliceDeviationFraction = 0.02;

        private static long nextRequestId = (long)(DateTime.UtcNow.Ticks & 0x0000FFFFFFFFFFFF);

        /// <summary>Runs the settle; cancellation throws <see cref="OperationCanceledException"/>.</summary>
        public static async Task<OverlapSettleOutcome> RunAsync(OverlapSettleInput input, IOverlapSegmenter segmenter, CancellationToken cancellationToken)
        {
            Polygon aVolume = input.DrawnVolume;
            Polygon? aMosaic = input.DrawnMosaic;
            List<Polygon> aExtras = [];
            List<(OverlapNeighbour, SettledOutline)> settled = [];
            List<string> failures = [];
            double pixel = input.Downsample;

            foreach (OverlapNeighbour neighbour in input.Neighbours)
            {
                Polygon bVolume = neighbour.Volume;
                Polygon? bMosaic = neighbour.Mosaic;
                List<Polygon> bExtras = [];
                bool changed = false;
                foreach (Polygon part in OverlapCrop.Parts(aVolume, bVolume).OrderByDescending(p => p.Area).ToList())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    PartResult result = await SettlePartAsync(input, neighbour, aVolume, bVolume, part, segmenter, cancellationToken).ConfigureAwait(false);
                    if (result.Failure is not null)
                    {
                        failures.Add(result.Failure);
                        continue;
                    }

                    double maxDeviation = SpliceDeviationFraction * result.Crop.Width * result.Crop.Height;
                    SettledOutline? newA = WriteBack(aVolume, aMosaic, result.Shares!.ShareA, result, result.KeepA, input.Transform, pixel, maxDeviation);
                    SettledOutline? newB = WriteBack(bVolume, bMosaic, result.Shares.ShareB, result, result.KeepB, input.Transform, pixel, maxDeviation);
                    if (newA is null || newB is null)
                    {
                        failures.Add("a settled outline was empty");
                        continue;
                    }

                    if (OverlapOutlineSplice.Check(aVolume, newA, bVolume, newB, result.Crop) is string refused)
                    {
                        failures.Add(refused);
                        continue;
                    }

                    aVolume = newA.Volume;
                    aMosaic = newA.Mosaic;
                    aExtras.AddRange(newA.Extras);
                    bVolume = newB.Volume;
                    bMosaic = newB.Mosaic;
                    bExtras.AddRange(newB.Extras);
                    changed = true;
                }

                if (changed)
                    settled.Add((neighbour, new SettledOutline(bVolume, bMosaic, bExtras)));
            }

            SettledOutline? a = settled.Count > 0 ? new SettledOutline(aVolume, aMosaic, aExtras) : null;
            return new OverlapSettleOutcome(a, settled, failures);
        }

        private sealed record PartResult(OverlapShares? Shares, Rectangle Crop, Vector2 KeepA, Vector2 KeepB, string? Failure)
        {
            public static PartResult Failed(string reason) => new(null, default, default, default, reason);
        }

        /// <summary>
        /// The outline after one part: the splice into the stored control ring when there is one and it matches the target,
        /// else the fallback polygon. Null when nothing is left.
        /// </summary>
        private static SettledOutline? WriteBack(Polygon volume, Polygon? mosaic, SqlGeometry share, PartResult part, Vector2 keep,
            IVolumeToSectionTransform transform, double pixel, double maxDeviation)
        {
            SqlGeometry target = OverlapOutlineSplice.Target(volume, part.Crop, share);
            List<Polygon> parts = OverlapGeometry.Parts(target);
            if (parts.Count == 1 && mosaic is not null)
            {
                SettledOutline? spliced = OverlapOutlineSplice.TrySplice(volume, mosaic, parts[0], transform,
                    SpliceTolerancePixels * pixel, SpliceExtensionPixels * pixel, maxDeviation);
                if (spliced is not null)
                    return spliced;
            }

            return OverlapOutlineSplice.Fallback(target, keep);
        }

        /// <summary>Settles one connected part of A ∩ B: the shares of A and B in its crop, or why not.</summary>
        private static async Task<PartResult> SettlePartAsync(OverlapSettleInput input, OverlapNeighbour neighbour, Polygon aVolume, Polygon bVolume,
            Polygon part, IOverlapSegmenter segmenter, CancellationToken cancellationToken)
        {
            int downsample = input.Downsample;
            Rectangle crop = OverlapCrop.Crop(part, downsample);
            OverlapLattice lattice = OverlapCrop.Lattice(crop, downsample);
            OverlapRasters rasters = OverlapRasters.Build(lattice, aVolume, bVolume, downsample);
            OverlapCores? cores = OverlapPromptErosion.TryBuild(rasters, out string failure);
            if (cores is null)
                return PartResult.Failed(failure);

            bool[] coreA = cores.CoreA;
            bool[] coreB = cores.CoreB;
            sbyte[] labels;
            float[] d;
            bool thin = rasters.IsThin;
            if (thin)
            {
                // About two thirds of real overlaps are thinner than 8 px (prototype, 2026-12-10): I is split by the nearer
                // core without a server call, and nothing outside I changes hands.
                labels = OverlapLogitAssignment.SplitByNearerCore(lattice, rasters.InA, rasters.InB, coreA, coreB);
                d = new float[lattice.Count];
            }
            else
            {
                IReadOnlyList<Polygon> polygonsA = OverlapPromptErosion.Trace(lattice, coreA);
                IReadOnlyList<Polygon> polygonsB = OverlapPromptErosion.Trace(lattice, coreB);
                if (polygonsA.Count == 0 || polygonsB.Count == 0)
                    return PartResult.Failed("a prompt could not be traced");

                IReadOnlyList<TileCell> TilesFor(int ds) => OverlapCrop.Tiles(crop, ds);
                long[] structures = [input.StructureId, neighbour.StructureId];
                OverlapRun runA = new(polygonsA, Interiors(lattice, coreA, polygonsA), polygonsB, TilesFor, structures, NextRequestId());
                OverlapRun runB = new(polygonsB, Interiors(lattice, coreB, polygonsB), polygonsA, TilesFor, structures, NextRequestId());
                OverlapRunResult[] results = await Task.WhenAll(segmenter.SegmentAsync(runA, cancellationToken), segmenter.SegmentAsync(runB, cancellationToken))
                    .ConfigureAwait(false);
                cancellationToken.ThrowIfCancellationRequested();
                if (results.FirstOrDefault(r => r.Failure is not null) is OverlapRunResult failed)
                    return PartResult.Failed(failed.Failure!);
                if (results.Any(r => r.Downsample != downsample))
                    return PartResult.Failed("the zoom changed while the server worked");

                float[] logitsA = OverlapLogitAssignment.Sample(lattice, results[0].Islands, downsample);
                float[] logitsB = OverlapLogitAssignment.Sample(lattice, results[1].Islands, downsample);
                d = OverlapLogitAssignment.Difference(lattice, logitsA, logitsB, input.Sigma);
                labels = OverlapLogitAssignment.Label(lattice, rasters.InA, rasters.InB, d, coreA, coreB);
            }

            OverlapLogitAssignment.ReassignStrays(lattice, labels, coreA, coreB, rasters.InA, rasters.InB);
            OverlapShares? shares = OverlapLogitAssignment.Shares(lattice, labels, d, aVolume, bVolume, crop, onlyInsideOverlap: thin);
            if (shares is null)
                return PartResult.Failed("the segmentation gave one cell all of the overlap's surroundings");

            // Guard (prototype, 2026-12-10): the settle may move the border near the overlap, not redraw the cells.
            if (OverlapLogitAssignment.ChangedOutsideOverlap(shares, aVolume, bVolume) > part.Area)
                return PartResult.Failed("the segmentation would move more of the border than the overlap itself");

            return new PartResult(shares, crop, FirstCentre(lattice, coreA), FirstCentre(lattice, coreB), null);
        }

        /// <summary>For each traced core polygon, the centre of a core sample inside it.</summary>
        private static List<Vector2> Interiors(OverlapLattice lattice, bool[] core, IReadOnlyList<Polygon> polygons)
        {
            List<Vector2> centres = [.. Enumerable.Range(0, core.Length).Where(i => core[i]).Select(i => lattice.Center(i))];
            return [.. polygons.Select(polygon =>
            {
                foreach (Vector2 centre in centres)
                {
                    if (polygon.Contains(centre))
                        return centre;
                }

                return polygon.Centroid;
            })];
        }

        private static Vector2 FirstCentre(OverlapLattice lattice, bool[] mask)
        {
            int index = Array.IndexOf(mask, true);
            return index >= 0 ? lattice.Center(index) : lattice.Footprint.Center;
        }

        private static ulong NextRequestId() => (ulong)Interlocked.Increment(ref nextRequestId);
    }
}
