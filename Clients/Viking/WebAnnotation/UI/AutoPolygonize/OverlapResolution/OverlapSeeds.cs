#nullable enable

using System.Collections.Generic;
using System.Linq;
using Geometry;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>The two cells and the overlap rasterised on a crop's logit lattice. Built once per overlap part; read-only afterwards.</summary>
    internal sealed class OverlapRasters
    {
        private OverlapRasters(OverlapLattice lattice, double pixel, bool[] inA, bool[] inB, double[] distanceToOverlap)
        {
            Lattice = lattice;
            Pixel = pixel;
            InA = inA;
            InB = inB;
            DistanceToOverlap = distanceToOverlap;
        }

        public OverlapLattice Lattice { get; }

        /// <summary>World units per grid pixel (the tiles' downsample).</summary>
        public double Pixel { get; }

        /// <summary>Samples inside A as drawn.</summary>
        public bool[] InA { get; }

        /// <summary>Samples inside B.</summary>
        public bool[] InB { get; }

        /// <summary>World distance from each sample centre to the overlap part I, 0 inside it.</summary>
        public double[] DistanceToOverlap { get; }

        /// <summary>Rasterises <paramref name="aDrawn"/>, <paramref name="b"/> and the overlap <paramref name="part"/> on <paramref name="lattice"/>.</summary>
        /// <param name="pixel">World units per grid pixel.</param>
        public static OverlapRasters Build(OverlapLattice lattice, Polygon aDrawn, Polygon b, Polygon part, double pixel)
        {
            bool[] inPart = lattice.Rasterize(part);
            double[] toPart = lattice.DistanceToBoundary(part);
            for (int i = 0; i < toPart.Length; i++)
            {
                if (inPart[i])
                    toPart[i] = 0;
            }

            return new OverlapRasters(lattice, pixel, lattice.Rasterize(aDrawn), lattice.Rasterize(b), toPart);
        }
    }

    /// <summary>The seeds of a pair: each run's foreground, and the other run's background.</summary>
    internal sealed record OverlapCores(bool[] CoreA, bool[] CoreB)
    {
        public int CountA => CoreA.Count(set => set);

        public int CountB => CoreB.Count(set => set);
    }

    /// <summary>
    /// The seeds (James, 2026-12-23, q002312: "I think we want larger seed areas"): each cell's own area, not the other cell's,
    /// more than <see cref="OverlapSettleRule.SeedMarginPixels"/> from the overlap, without components smaller than the
    /// server's minimum island. The review deleted the earlier erosion, gate, unequal search and size equalising: without them
    /// the reviewed borders were no worse. Pure.
    /// </summary>
    internal static class OverlapSeeds
    {
        /// <summary>The seed of A (<paramref name="forA"/>) or B on the rasters' lattice.</summary>
        public static bool[] Seed(OverlapRasters rasters, bool forA)
        {
            bool[] own = forA ? rasters.InA : rasters.InB;
            bool[] other = forA ? rasters.InB : rasters.InA;
            double margin = OverlapSettleRule.SeedMarginPixels * rasters.Pixel;
            bool[] seed = new bool[own.Length];
            for (int i = 0; i < seed.Length; i++)
                seed[i] = own[i] && !other[i] && rasters.DistanceToOverlap[i] > margin;

            int[] label = rasters.Lattice.Components(seed, out List<int> sizes);
            double minSamples = OverlapSettleRule.MinIslandPixels * rasters.Pixel * rasters.Pixel / rasters.Lattice.SampleArea;
            for (int i = 0; i < seed.Length; i++)
            {
                if (seed[i] && sizes[label[i]] < minSamples)
                    seed[i] = false;
            }

            return seed;
        }

        /// <summary>Both seeds, or null when a cell has no area of its own more than the margin from the overlap.</summary>
        public static OverlapCores? TryBuild(OverlapRasters rasters, out string failure)
        {
            bool[] coreA = Seed(rasters, true);
            bool[] coreB = Seed(rasters, false);
            if (!coreA.Any(set => set) || !coreB.Any(set => set))
            {
                failure = "one outline has no area of its own clear of the overlap to prompt with";
                return null;
            }

            failure = string.Empty;
            return new OverlapCores(coreA, coreB);
        }

        /// <summary>A seed traced to volume polygons (each sample at its centre), for the prompt.</summary>
        public static IReadOnlyList<Polygon> Trace(OverlapLattice lattice, bool[] core) => lattice.Trace(OverlapLattice.ToSoft(core));
    }
}
