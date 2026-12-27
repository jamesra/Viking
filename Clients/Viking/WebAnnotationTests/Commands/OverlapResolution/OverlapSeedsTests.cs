using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>The seeds: each cell's own area more than <see cref="OverlapSettleRule.SeedMarginPixels"/> from the overlap.</summary>
    [TestClass]
    public class OverlapSeedsTests
    {
        private static OverlapRasters Rasters(Polygon a, Polygon b, int downsample = 1)
        {
            Polygon part = OverlapCrop.Parts(a, b).First();
            OverlapPlan plan = OverlapCrop.Plan(a, b, part, downsample);
            return OverlapRasters.Build(OverlapCrop.Lattice(plan.Crop, downsample), a, b, part, downsample);
        }

        [TestMethod]
        public void ASeedIsTheCellsOwnAreaClearOfTheOverlap()
        {
            Polygon a = Disc(0, 0, 100);
            Polygon b = Disc(170, 0, 100);
            OverlapRasters rasters = Rasters(a, b);

            OverlapCores? cores = OverlapSeeds.TryBuild(rasters, out string failure);

            Assert.IsNotNull(cores, failure);
            OverlapLattice lattice = rasters.Lattice;
            for (int i = 0; i < lattice.Count; i++)
            {
                if (cores.CoreA[i])
                {
                    Assert.IsTrue(rasters.InA[i] && !rasters.InB[i], "A's seed is A's own area");
                    Assert.IsTrue(rasters.DistanceToOverlap[i] > OverlapSettleRule.SeedMarginPixels, "and clear of the overlap");
                }

                if (cores.CoreB[i])
                    Assert.IsTrue(rasters.InB[i] && !rasters.InA[i]);
            }

            int ownA = Enumerable.Range(0, lattice.Count).Count(i => rasters.InA[i] && !rasters.InB[i]);
            Assert.IsTrue(cores.CountA > ownA / 2, "the seed is most of the cell's own area in the crop, not an eroded core");
        }

        [TestMethod]
        public void TheMarginScalesWithTheDownsample()
        {
            OverlapRasters rasters = Rasters(Disc(0, 0, 400, 360), Disc(680, 0, 400, 360), downsample: 4);
            bool[] seed = OverlapSeeds.Seed(rasters, true);

            double nearest = Enumerable.Range(0, seed.Length).Where(i => seed[i]).Min(i => rasters.DistanceToOverlap[i]);
            Assert.IsTrue(nearest > OverlapSettleRule.SeedMarginPixels * 4);
        }

        [TestMethod]
        public void ACellInsideTheOtherHasNoSeed()
        {
            OverlapRasters rasters = Rasters(Disc(0, 0, 200), Disc(20, 0, 50));

            Assert.IsNull(OverlapSeeds.TryBuild(rasters, out string failure));
            StringAssert.Contains(failure, "no area of its own");
        }
    }
}
