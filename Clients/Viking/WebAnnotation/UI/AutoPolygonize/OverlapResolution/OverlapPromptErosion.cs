#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// The two cells rasterised on a crop's lattice, with the distances prompt erosion needs. Built once per overlap part by
    /// <see cref="Build"/>; read-only afterwards.
    /// </summary>
    internal sealed class OverlapRasters
    {
        private OverlapRasters(OverlapLattice lattice, double pixel, bool[] inA, bool[] inB, bool[] inI, double[] distanceA, double[] distanceB,
            double[] distanceToI)
        {
            Lattice = lattice;
            Pixel = pixel;
            InA = inA;
            InB = inB;
            InI = inI;
            DistanceA = distanceA;
            DistanceB = distanceB;
            DistanceToI = distanceToI;
        }

        public OverlapLattice Lattice { get; }

        /// <summary>World units per grid pixel (the tiles' downsample); every threshold in grid pixels is scaled by it.</summary>
        public double Pixel { get; }

        /// <summary>Samples inside A as drawn.</summary>
        public bool[] InA { get; }

        /// <summary>Samples inside B.</summary>
        public bool[] InB { get; }

        /// <summary>Samples inside both: the contested area I.</summary>
        public bool[] InI { get; }

        /// <summary>World distance from each sample of A to A's whole outline (infinity off A).</summary>
        public double[] DistanceA { get; }

        /// <summary>World distance from each sample of B to B's whole outline (infinity off B).</summary>
        public double[] DistanceB { get; }

        /// <summary>World distance from each sample to the nearest sample of I.</summary>
        public double[] DistanceToI { get; }

        /// <summary>
        /// The no-overlap radius r0 = max over I of min(DA, DB), world units: about half the width of I, 0 when I has no sample.
        /// </summary>
        public double NoOverlapRadius => noOverlapRadius ??= ComputeNoOverlapRadius();

        private double? noOverlapRadius;

        private double ComputeNoOverlapRadius()
        {
            double r0 = 0;
            for (int i = 0; i < InI.Length; i++)
            {
                if (InI[i])
                    r0 = Math.Max(r0, Math.Min(DistanceA[i], DistanceB[i]));
            }

            return r0;
        }

        /// <summary>
        /// How far, world units, every core keeps from I: r0 clamped to [<see cref="OverlapPromptErosion.MinContestMarginPixels"/>,
        /// <see cref="OverlapPromptErosion.MaxContestMarginPixels"/>] grid pixels. A fixed 8 px failed a small RPC1 cell by 48 px²
        /// in the prototype (2026-12-10).
        /// </summary>
        public double ContestMargin => Math.Max(OverlapPromptErosion.MinContestMarginPixels * Pixel,
            Math.Min(OverlapPromptErosion.MaxContestMarginPixels * Pixel, NoOverlapRadius));

        /// <summary>True when I is thinner than <see cref="OverlapPromptErosion.ThinOverlapPixels"/> (2 r0 below it): split without the server.</summary>
        public bool IsThin => 2 * NoOverlapRadius < OverlapPromptErosion.ThinOverlapPixels * Pixel;

        /// <summary>Rasterises <paramref name="aDrawn"/> and <paramref name="b"/> on <paramref name="lattice"/>.</summary>
        /// <param name="pixel">World units per grid pixel.</param>
        public static OverlapRasters Build(OverlapLattice lattice, Polygon aDrawn, Polygon b, double pixel)
        {
            bool[] inA = lattice.Rasterize(aDrawn);
            bool[] inB = lattice.Rasterize(b);
            bool[] inI = [.. inA.Zip(inB, (x, y) => x && y)];
            return new OverlapRasters(lattice, pixel, inA, inB, inI, lattice.DistanceToBoundary(aDrawn, inA), lattice.DistanceToBoundary(b, inB),
                lattice.DistanceTo(inI));
        }
    }

    /// <summary>The prompt cores of a pair: where each run's foreground (and the other run's background) is.</summary>
    /// <param name="CoreA">Samples of A's core.</param>
    /// <param name="CoreB">Samples of B's core.</param>
    /// <param name="RadiusA">World erosion radius of A's core: its samples are farther than this from A's outline.</param>
    /// <param name="RadiusB">World erosion radius of B's core.</param>
    internal sealed record OverlapCores(bool[] CoreA, bool[] CoreB, double RadiusA, double RadiusB)
    {
        public int CountA => CoreA.Count(set => set);

        public int CountB => CoreB.Count(set => set);
    }

    /// <summary>
    /// Builds the two prompt cores, each an eroded copy of its cell well clear of the contested area (plan "Prompt cores").
    /// The cores tell the server which object is which without pinning any edge: they never overlap, never touch I, keep
    /// back from the cell's own outline, and are of similar size so neither run is favoured. Pure.
    /// </summary>
    /// <remarks>
    /// A core of radius r is the samples of the cell farther than r from its whole outline, minus I and the samples within
    /// the contest margin (r0 clamped to 4..8 px) of it, minus components smaller than the server's minimum island. The I clearance is
    /// applied in every gate evaluation (the plan lists it as step 3), so the gate always judges the cores that are sent.
    /// </remarks>
    internal static class OverlapPromptErosion
    {
        /// <summary>Smallest core area, grid pixels squared.</summary>
        public const double MinCoreAreaPixels = 1024;

        /// <summary>Smallest core area as a fraction of its cell's area in the crop.</summary>
        public const double MinCoreFraction = 0.05;

        /// <summary>Smallest inscribed radius of a core, grid pixels.</summary>
        public const double MinInscribedRadiusPixels = 8;

        /// <summary>The server's smallest island, grid pixels squared: smaller core components are dropped.</summary>
        public const double MinIslandPixels = 16;

        /// <summary>The smallest contest margin, grid pixels: no core sample lies nearer I (<see cref="OverlapRasters.ContestMargin"/>).</summary>
        public const double MinContestMarginPixels = 4;

        /// <summary>The largest contest margin, grid pixels.</summary>
        public const double MaxContestMarginPixels = 8;

        /// <summary>An overlap thinner than this many grid pixels is split by nearer core without asking the server.</summary>
        public const double ThinOverlapPixels = 8;

        /// <summary>Extra erosion after the gate passes, as a fraction of the radius.</summary>
        public const double ExtraShrink = 0.10;

        /// <summary>The larger core is eroded until it is at most this many times the smaller one's area.</summary>
        public const double MaxAreaRatio = 1.5;

        /// <summary>
        /// The no-overlap radius r0 = max over I of min(DA, DB): the smallest equal erosion at which the eroded cells no longer
        /// share a sample. 0 when I has no sample.
        /// </summary>
        public static double NoOverlapRadius(OverlapRasters rasters) => rasters.NoOverlapRadius;

        /// <summary>
        /// A's core at radius <paramref name="radius"/> (<paramref name="forA"/>) or B's: the cell's samples farther than the
        /// radius from its outline and at least the contest margin (<see cref="OverlapRasters.ContestMargin"/>) from I, without components below
        /// <see cref="MinIslandPixels"/>.
        /// </summary>
        public static bool[] Core(OverlapRasters rasters, bool forA, double radius)
        {
            bool[] inCell = forA ? rasters.InA : rasters.InB;
            double[] distance = forA ? rasters.DistanceA : rasters.DistanceB;
            double clearance = rasters.ContestMargin;
            bool[] core = new bool[inCell.Length];
            for (int i = 0; i < core.Length; i++)
                core[i] = inCell[i] && !rasters.InI[i] && distance[i] > radius && rasters.DistanceToI[i] >= clearance;

            return DropSmallComponents(rasters, core);
        }

        private static bool[] DropSmallComponents(OverlapRasters rasters, bool[] core)
        {
            int[] label = rasters.Lattice.Components(core, out List<int> sizes);
            double minSamples = MinIslandPixels * rasters.Pixel * rasters.Pixel / rasters.Lattice.SampleArea;
            for (int i = 0; i < core.Length; i++)
            {
                if (core[i] && sizes[label[i]] < minSamples)
                    core[i] = false;
            }

            return core;
        }

        /// <summary>World area of the cell's samples in the crop.</summary>
        private static double CellArea(OverlapRasters rasters, bool forA) =>
            (forA ? rasters.InA : rasters.InB).Count(set => set) * rasters.Lattice.SampleArea;

        /// <summary>
        /// True when <paramref name="core"/> is big enough to prompt with: area at least max(1024 px², 5% of the cell's area in
        /// the crop), an inscribed radius of at least 8 px, and a component of at least the server's minimum island.
        /// </summary>
        public static bool PassesGate(OverlapRasters rasters, bool forA, bool[] core)
        {
            OverlapLattice lattice = rasters.Lattice;
            int count = core.Count(set => set);
            double area = count * lattice.SampleArea;
            double pixelArea = rasters.Pixel * rasters.Pixel;
            double minArea = Math.Max(MinCoreAreaPixels * pixelArea, MinCoreFraction * CellArea(rasters, forA));
            if (count == 0 || area < minArea || area < MinIslandPixels * pixelArea)
                return false;

            return InscribedRadius(lattice, core) >= MinInscribedRadiusPixels * rasters.Pixel;
        }

        /// <summary>The largest distance from a core sample to the nearest sample outside the core, less half a sample.</summary>
        internal static double InscribedRadius(OverlapLattice lattice, bool[] core)
        {
            double[] toOutside = lattice.DistanceTo([.. core.Select(set => !set)]);
            double best = 0;
            for (int i = 0; i < core.Length; i++)
            {
                if (!core[i])
                    continue;
                // A core that fills the lattice has no outside sample; its radius is then bounded by the lattice.
                double d = double.IsInfinity(toOutside[i]) ? Math.Min(lattice.Width, lattice.Height) * lattice.Step / 2 : toOutside[i];
                best = Math.Max(best, d);
            }

            return Math.Max(0, best - (lattice.Step / 2));
        }

        /// <summary>
        /// The cores for one overlap part, or null when no pair of cores passes the gate (one cell inside the other, or both
        /// too thin here): the caller then keeps the trim.
        /// </summary>
        public static OverlapCores? TryBuild(OverlapRasters rasters, out string failure)
        {
            failure = string.Empty;
            double r0 = NoOverlapRadius(rasters);
            double rA = r0;
            double rB = r0;
            if (!PassesGate(rasters, true, Core(rasters, true, r0)) || !PassesGate(rasters, false, Core(rasters, false, r0)))
            {
                if (!TryUnequal(rasters, out rA, out rB))
                {
                    failure = "one outline has no room for a prompt clear of the overlap";
                    return null;
                }
            }

            rA = ShrinkFurther(rasters, true, rA);
            rB = ShrinkFurther(rasters, false, rB);
            (rA, rB) = Equalise(rasters, rA, rB);

            bool[] coreA = Core(rasters, true, rA);
            bool[] coreB = Core(rasters, false, rB);
            if (!PassesGate(rasters, true, coreA) || !PassesGate(rasters, false, coreB))
            {
                failure = "one outline has no room for a prompt clear of the overlap";
                return null;
            }

            return new OverlapCores(coreA, coreB, rA, rB);
        }

        /// <summary>
        /// Searches unequal radii along the no-overlap boundary: for each rA, the smallest rB at which no sample of I is in both
        /// eroded cells; keeps the pair whose smaller core is largest.
        /// </summary>
        internal static bool TryUnequal(OverlapRasters rasters, out double radiusA, out double radiusB)
        {
            radiusA = radiusB = 0;
            double maxA = rasters.DistanceA.Where(d => !double.IsInfinity(d)).DefaultIfEmpty(0).Max();
            double stepSize = rasters.Lattice.Step / 2;
            double bestSmaller = -1;
            for (double rA = 0; rA <= maxA; rA += stepSize)
            {
                double rB = 0;
                for (int i = 0; i < rasters.InI.Length; i++)
                {
                    if (rasters.InI[i] && rasters.DistanceA[i] > rA)
                        rB = Math.Max(rB, rasters.DistanceB[i]);
                }

                bool[] coreA = Core(rasters, true, rA);
                bool[] coreB = Core(rasters, false, rB);
                if (!PassesGate(rasters, true, coreA) || !PassesGate(rasters, false, coreB))
                    continue;

                double smaller = Math.Min(coreA.Count(set => set), coreB.Count(set => set));
                if (smaller > bestSmaller)
                {
                    bestSmaller = smaller;
                    radiusA = rA;
                    radiusB = rB;
                }
            }

            return bestSmaller >= 0;
        }

        /// <summary>
        /// <paramref name="radius"/> grown by <see cref="ExtraShrink"/>, backed off toward <paramref name="radius"/> while the
        /// core would fail the gate.
        /// </summary>
        internal static double ShrinkFurther(OverlapRasters rasters, bool forA, double radius)
        {
            double extra = radius * ExtraShrink;
            for (int quarter = 4; quarter > 0; quarter--)
            {
                double candidate = radius + (extra * quarter / 4);
                if (PassesGate(rasters, forA, Core(rasters, forA, candidate)))
                    return candidate;
            }

            return radius;
        }

        /// <summary>
        /// Erodes the larger core, half a sample at a time, until the area ratio is at most <see cref="MaxAreaRatio"/> or a further
        /// step would fail the gate.
        /// </summary>
        internal static (double RadiusA, double RadiusB) Equalise(OverlapRasters rasters, double radiusA, double radiusB)
        {
            double step = rasters.Lattice.Step / 2;
            for (int guard = 0; guard < 10000; guard++)
            {
                int countA = Core(rasters, true, radiusA).Count(set => set);
                int countB = Core(rasters, false, radiusB).Count(set => set);
                if (countA == 0 || countB == 0)
                    break;

                bool aLarger = countA > countB;
                double ratio = aLarger ? countA / (double)countB : countB / (double)countA;
                if (ratio <= MaxAreaRatio)
                    break;

                double next = (aLarger ? radiusA : radiusB) + step;
                if (!PassesGate(rasters, aLarger, Core(rasters, aLarger, next)))
                    break;

                if (aLarger)
                    radiusA = next;
                else
                    radiusB = next;
            }

            return (radiusA, radiusB);
        }

        /// <summary>A core traced to volume polygons (each sample at its centre), for the prompt.</summary>
        public static IReadOnlyList<Polygon> Trace(OverlapLattice lattice, bool[] core) => lattice.Trace(OverlapLattice.ToSoft(core));
    }
}
