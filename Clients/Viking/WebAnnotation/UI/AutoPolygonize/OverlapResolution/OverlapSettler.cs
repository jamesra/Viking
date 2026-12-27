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
    /// <param name="Sigma">The smoothing applied to each run's logits, as <c>SegmentationSmoothingSigma</c>.</param>
    /// <param name="ClaimLogit">The logit a run must exceed to claim a pixel: the user's <c>SegmentationMaskThreshold</c> (James, 2026-12-21, q002262).</param>
    internal sealed record OverlapSettleInput(
        long LocationId,
        long StructureId,
        Polygon DrawnVolume,
        Polygon DrawnMosaic,
        IReadOnlyList<OverlapNeighbour> Neighbours,
        IVolumeToSectionTransform Transform,
        int Downsample,
        double Sigma,
        double ClaimLogit);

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
    /// "Flow" 4), by the rule James approved on 2026-12-27 (<see cref="OverlapSettleRule"/>). Pairs go in sequence and each
    /// part of a pair's overlap on its own, largest first, on the outlines the earlier parts left; a part that fails stays as
    /// the trim left it. Touches no store and no UI: the queue applies the outcome.
    /// </summary>
    internal static class OverlapSettler
    {
        /// <summary>Largest distance, in grid pixels, between a spliced curve and the new border.</summary>
        public const double SpliceTolerancePixels = 1;

        /// <summary>How far, in grid pixels, the new border is extended past the old outline so the splice crosses it.</summary>
        public const double SpliceExtensionPixels = 4;

        /// <summary>
        /// A splice is kept when it differs from the rebuilt outline by at most this fraction of the change it makes (the old
        /// outline's difference from the rebuilt one); otherwise the rebuilt outline is saved whole. PROVISIONAL: 2% of the change
        /// is chosen to keep the splice from dropping a visible part of it; settle by measuring the splice's deviation on the
        /// reviewed prototype pairs.
        /// </summary>
        public const double SpliceDeviationFraction = 0.02;

        private static long nextRequestId = (long)(DateTime.UtcNow.Ticks & 0x0000FFFFFFFFFFFF);

        /// <summary>Runs the settle; cancellation throws <see cref="OperationCanceledException"/>.</summary>
        public static async Task<OverlapSettleOutcome> RunAsync(OverlapSettleInput input, IOverlapSegmenter segmenter, CancellationToken cancellationToken)
        {
            Polygon aVolume = input.DrawnVolume;
            Polygon? aMosaic = input.DrawnMosaic;
            List<(OverlapNeighbour, SettledOutline)> settled = [];
            List<string> failures = [];
            double pixel = input.Downsample;

            foreach (OverlapNeighbour neighbour in input.Neighbours)
            {
                Polygon bVolume = neighbour.Volume;
                Polygon? bMosaic = neighbour.Mosaic;
                bool changed = false;
                foreach (Polygon original in OverlapCrop.Parts(aVolume, bVolume).Take(OverlapSettleRule.MaxParts).ToList())
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    // An earlier part's crop may already have settled this one, or changed its shape.
                    Polygon? part = OverlapCrop.Parts(aVolume, bVolume).FirstOrDefault(now => now.Intersects(original));
                    if (part is null)
                        continue;

                    PartResult result = await SettlePartAsync(input, neighbour, aVolume, bVolume, part, segmenter, cancellationToken).ConfigureAwait(false);
                    if (result.Failure is not null)
                    {
                        failures.Add(result.Failure);
                        continue;
                    }

                    SettledOutline newA = WriteBack(aVolume, aMosaic, result.A!, input.Transform, pixel);
                    SettledOutline newB = WriteBack(bVolume, bMosaic, result.B!, input.Transform, pixel);
                    if (OverlapOutlineSplice.Check(newA, newB, result.Crop) is string refused)
                    {
                        failures.Add(refused);
                        continue;
                    }

                    aVolume = newA.Volume;
                    aMosaic = newA.Mosaic;
                    bVolume = newB.Volume;
                    bMosaic = newB.Mosaic;
                    changed = true;
                }

                if (changed)
                    settled.Add((neighbour, new SettledOutline(bVolume, bMosaic, [])));
            }

            SettledOutline? a = settled.Count > 0 ? new SettledOutline(aVolume, aMosaic, []) : null;
            return new OverlapSettleOutcome(a, settled, failures);
        }

        /// <summary>The rebuilt outlines of one part and its crop, or why the part keeps the trim.</summary>
        internal sealed record PartResult(Polygon? A, Polygon? B, Rectangle Crop, string? Failure)
        {
            public static PartResult Failed(string reason) => new(null, null, default, reason);
        }

        /// <summary>
        /// The outline to save: <paramref name="rebuilt"/> thinned (<see cref="OverlapOutlineRebuild.Thin"/>), spliced into the
        /// stored control ring when there is one and it matches, else saved whole from volume space.
        /// </summary>
        internal static SettledOutline WriteBack(Polygon volume, Polygon? mosaic, Polygon rebuilt, IVolumeToSectionTransform transform, double pixel)
        {
            Polygon target = OverlapOutlineRebuild.Thin(rebuilt, volume, pixel);
            if (mosaic is not null)
            {
                double maxDeviation = SpliceDeviationFraction * OverlapGeometry.Area(OverlapGeometry.Valid(volume).STSymDifference(OverlapGeometry.Valid(target)));
                SettledOutline? spliced = OverlapOutlineSplice.TrySplice(volume, mosaic, target, transform,
                    SpliceTolerancePixels * pixel, SpliceExtensionPixels * pixel, maxDeviation);
                if (spliced is not null)
                    return spliced;
            }

            return new SettledOutline(target, null, []);
        }

        /// <summary>Settles one connected part of A ∩ B: the two seeds, the two runs, then <see cref="Resolve"/>.</summary>
        private static async Task<PartResult> SettlePartAsync(OverlapSettleInput input, OverlapNeighbour neighbour, Polygon aVolume, Polygon bVolume,
            Polygon part, IOverlapSegmenter segmenter, CancellationToken cancellationToken)
        {
            int downsample = input.Downsample;
            OverlapPlan plan = OverlapCrop.Plan(aVolume, bVolume, part, downsample);
            OverlapLattice lattice = OverlapCrop.Lattice(plan.Crop, downsample);
            OverlapRasters rasters = OverlapRasters.Build(lattice, aVolume, bVolume, part, downsample);
            OverlapCores? cores = OverlapSeeds.TryBuild(rasters, out string failure);
            if (cores is null)
                return PartResult.Failed(failure);

            // Every overlap, however thin, goes to the server; without an answer the trim stands (James, 2026-12-10: "The
            // plan was always to use the segmentation server. If the segmentation server was not available we should use
            // the existing behavior that is in production.").
            IReadOnlyList<Polygon> polygonsA = OverlapSeeds.Trace(lattice, cores.CoreA);
            IReadOnlyList<Polygon> polygonsB = OverlapSeeds.Trace(lattice, cores.CoreB);
            if (polygonsA.Count == 0 || polygonsB.Count == 0)
                return PartResult.Failed("a prompt could not be traced");

            IReadOnlyList<TileCell> TilesFor(int ds) => OverlapCrop.Tiles(plan.Crop, ds);
            long[] structures = [input.StructureId, neighbour.StructureId];
            OverlapRun runA = new(polygonsA, Interiors(lattice, cores.CoreA, polygonsA), polygonsB, TilesFor, structures, NextRequestId());
            OverlapRun runB = new(polygonsB, Interiors(lattice, cores.CoreB, polygonsB), polygonsA, TilesFor, structures, NextRequestId());
            OverlapRunResult[] results = await Task.WhenAll(segmenter.SegmentAsync(runA, cancellationToken), segmenter.SegmentAsync(runB, cancellationToken))
                .ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (results.FirstOrDefault(r => r.Failure is not null) is OverlapRunResult failed)
                return PartResult.Failed(failed.Failure!);
            if (results.Any(r => r.Downsample != downsample))
                return PartResult.Failed("the zoom changed while the server worked");

            float[] logitsA = OverlapLogitAssignment.Smooth(lattice, OverlapLogitAssignment.Sample(lattice, results[0].Islands, downsample), input.Sigma);
            float[] logitsB = OverlapLogitAssignment.Smooth(lattice, OverlapLogitAssignment.Sample(lattice, results[1].Islands, downsample), input.Sigma);
            double unseen = OverlapLogitAssignment.UnseenInOverlap(logitsA, logitsB, rasters.InA, rasters.InB);
            if (unseen > OverlapSettleRule.UnseenMax)
                return PartResult.Failed($"neither segmentation run saw {unseen:P0} of the overlap");

            return Resolve(plan, lattice, logitsA, logitsB, input.ClaimLogit, aVolume, bVolume, downsample);
        }

        /// <summary>
        /// The new outlines of A and B for one part from the two runs' smoothed logits: who gets each pixel
        /// (<see cref="OverlapLogitAssignment.Assign"/>), then each outline rebuilt toward its new area
        /// (<see cref="OverlapOutlineRebuild"/>). Pure.
        /// </summary>
        /// <param name="pixel">World units per grid pixel.</param>
        internal static PartResult Resolve(OverlapPlan plan, OverlapLattice lattice, float[] logitsA, float[] logitsB, double claimLogit,
            Polygon a, Polygon b, double pixel)
        {
            try
            {
                // The reassigned area: every overlap inside the crop (one left outside would stay overlapping), plus the padded
                // overlap (James, 2026-12-16, q002068: everything in it can be redrawn from the segmentation).
                SqlGeometry crop = OverlapGeometry.Rect(plan.Crop);
                SqlGeometry overlaps = OverlapGeometry.Valid(OverlapGeometry.Valid(a).STIntersection(OverlapGeometry.Valid(b)));
                SqlGeometry reassigned = OverlapGeometry.Valid(OverlapGeometry.Valid(overlaps.STUnion(plan.Padded)).STIntersection(crop));
                OverlapAssignment assignment = OverlapLogitAssignment.Assign(lattice, logitsA, logitsB, claimLogit, a, b, reassigned, plan.Part);

                OverlapRebuildFields fields = OverlapOutlineRebuild.Fields(plan.Crop, reassigned, pixel);
                (double[] targetA, double[] targetB) = OverlapOutlineRebuild.Targets(fields, assignment);
                Polygon? newA = OverlapOutlineRebuild.Rebuild(a, targetA, fields, out double collapsedA);
                Polygon? newB = OverlapOutlineRebuild.Rebuild(b, targetB, fields, out double collapsedB);
                if (newA is null || newB is null)
                    return PartResult.Failed("a settled outline was empty");

                SqlGeometry band = OverlapGeometry.Valid(reassigned.STBuffer(OverlapSettleRule.BlendOutPixels * pixel).STIntersection(crop));
                double lossA = OverlapOutlineSplice.Loss(a, newA, band);
                double lossB = OverlapOutlineSplice.Loss(b, newB, band);
                if (lossA > OverlapSettleRule.ReportLossFraction || lossB > OverlapSettleRule.ReportLossFraction || collapsedA > 0 || collapsedB > 0)
                {
                    System.Diagnostics.Trace.WriteLine($"Overlap settle: A loses {lossA:P0}, B {lossB:P0} near the overlap; " +
                        $"lobes collapsed A {collapsedA:F0}, B {collapsedB:F0} (area)", "WebAnnotation");
                }

                return new PartResult(newA, newB, plan.Crop, null);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                System.Diagnostics.Trace.WriteLine($"Overlap settle failed: {ex.Message}", "WebAnnotation");
                return PartResult.Failed("the settled outlines could not be built");
            }
        }

        /// <summary>For each traced seed polygon, the centre of a seed sample inside it.</summary>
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

        private static ulong NextRequestId() => (ulong)Interlocked.Increment(ref nextRequestId);
    }
}
