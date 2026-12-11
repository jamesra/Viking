using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>
    /// The prompt cores (plan overlap-segmentation-resolution, "Prompt cores"): eroded cells that never overlap, keep clear of
    /// the contested area, pass the size gate and are of similar size.
    /// </summary>
    [TestClass]
    public class OverlapPromptErosionTests
    {
        private static OverlapRasters Rasters(Polygon a, Polygon b)
        {
            Polygon part = OverlapCrop.Parts(a, b).OrderByDescending(p => p.Area).First();
            OverlapLattice lattice = OverlapCrop.Lattice(OverlapCrop.Crop(part, 1), 1);
            return OverlapRasters.Build(lattice, a, b, 1);
        }

        [TestMethod]
        public void LensOverlapGivesTheHalfWidthAsNoOverlapRadius()
        {
            // Two discs of radius 100 whose centres are 180 apart overlap in a lens 20 wide.
            OverlapRasters rasters = Rasters(Disc(0, 0, 100, 360), Disc(180, 0, 100, 360));

            Assert.AreEqual(10, OverlapPromptErosion.NoOverlapRadius(rasters), 0.5);
        }

        [TestMethod]
        public void CoresNeverOverlapOrTouchTheContestedArea()
        {
            OverlapRasters rasters = Rasters(Disc(0, 0, 100), Disc(180, 0, 100));

            OverlapCores? cores = OverlapPromptErosion.TryBuild(rasters, out string failure);

            Assert.IsNotNull(cores, failure);
            for (int i = 0; i < rasters.Lattice.Count; i++)
            {
                Assert.IsFalse(cores.CoreA[i] && cores.CoreB[i], "the cores share a sample");
                if (cores.CoreA[i] || cores.CoreB[i])
                {
                    Assert.IsFalse(rasters.InI[i], "a core seeds inside the overlap");
                    Assert.IsTrue(rasters.DistanceToI[i] >= rasters.ContestMargin, "a core lies within the contest margin of the overlap");
                }

                if (cores.CoreA[i])
                    Assert.IsTrue(rasters.InA[i] && rasters.DistanceA[i] > cores.RadiusA);
                if (cores.CoreB[i])
                    Assert.IsTrue(rasters.InB[i] && rasters.DistanceB[i] > cores.RadiusB);
            }

            Assert.IsTrue(OverlapPromptErosion.PassesGate(rasters, true, cores.CoreA));
            Assert.IsTrue(OverlapPromptErosion.PassesGate(rasters, false, cores.CoreB));
        }

        [TestMethod]
        public void ExtraShrinkBacksOffAtTheGate()
        {
            // A band 40 px tall: a core's inscribed radius falls as the erosion grows, so the gate stops it.
            Polygon a = Box(-300, -20, 60, 20);
            Polygon b = Box(40, -200, 400, 200);
            OverlapRasters rasters = Rasters(a, b);

            double radius = -1;
            for (double r = 0; r < 20; r += 0.25)
            {
                if (OverlapPromptErosion.PassesGate(rasters, true, OverlapPromptErosion.Core(rasters, true, r)) &&
                    !OverlapPromptErosion.PassesGate(rasters, true, OverlapPromptErosion.Core(rasters, true, r * (1 + OverlapPromptErosion.ExtraShrink))))
                {
                    radius = r;
                    break;
                }
            }

            Assert.IsTrue(radius > 0, "the band has a radius where the full extra shrink fails the gate");
            double shrunk = OverlapPromptErosion.ShrinkFurther(rasters, true, radius);
            Assert.IsTrue(shrunk >= radius && shrunk < radius * (1 + OverlapPromptErosion.ExtraShrink));
            Assert.IsTrue(OverlapPromptErosion.PassesGate(rasters, true, OverlapPromptErosion.Core(rasters, true, shrunk)));
        }

        [TestMethod]
        public void UnequalRadiiWhenTheSmallCellFailsTheGateAtTheEqualRadius()
        {
            // A small disc pushed 15 px into a large one: at the equal radius its core is too small, so A erodes further and B less.
            OverlapRasters rasters = Rasters(Disc(0, 0, 200, 720), Disc(211, 0, 26, 180));
            double r0 = OverlapPromptErosion.NoOverlapRadius(rasters);
            Assert.IsFalse(OverlapPromptErosion.PassesGate(rasters, false, OverlapPromptErosion.Core(rasters, false, r0)), "precondition: B fails at r0");

            Assert.IsTrue(OverlapPromptErosion.TryUnequal(rasters, out double rA, out double rB));

            Assert.IsTrue(rA > rB);
            for (int i = 0; i < rasters.Lattice.Count; i++)
                Assert.IsFalse(rasters.InI[i] && rasters.DistanceA[i] > rA && rasters.DistanceB[i] > rB, "the eroded cells still share a sample of I");
            Assert.IsNotNull(OverlapPromptErosion.TryBuild(rasters, out _));
        }

        [TestMethod]
        public void ContestMarginIsTheNoOverlapRadiusBetweenFourAndEightPixels()
        {
            OverlapRasters thin = Rasters(Disc(0, 0, 100, 360), Disc(196, 0, 100, 360));    // lens 4 px wide, r0 2
            OverlapRasters middle = Rasters(Disc(0, 0, 100, 360), Disc(188, 0, 100, 360));  // 12 px, r0 6
            OverlapRasters wide = Rasters(Disc(0, 0, 100, 360), Disc(170, 0, 100, 360));    // 30 px, r0 15

            Assert.AreEqual(4, thin.ContestMargin, 1e-9);
            Assert.AreEqual(middle.NoOverlapRadius, middle.ContestMargin, 1e-9);
            Assert.AreEqual(6, middle.ContestMargin, 0.5);
            Assert.AreEqual(8, wide.ContestMargin, 1e-9);
            Assert.IsTrue(thin.IsThin, "an overlap under 8 px wide is split without the server");
            Assert.IsFalse(middle.IsThin);
        }

        [TestMethod]
        public void OneCellInsideTheOtherGivesUp()
        {
            OverlapRasters rasters = Rasters(Disc(0, 0, 200), Disc(20, 0, 50));

            Assert.IsNull(OverlapPromptErosion.TryBuild(rasters, out string failure));
            Assert.IsFalse(string.IsNullOrEmpty(failure));
        }

        [TestMethod]
        public void LargerCoreIsErodedToAnAreaRatioOfOneAndAHalf()
        {
            OverlapRasters rasters = Rasters(Disc(0, 0, 400, 720), Disc(470, 0, 100, 360));

            OverlapCores? cores = OverlapPromptErosion.TryBuild(rasters, out string failure);

            Assert.IsNotNull(cores, failure);
            double ratio = Math.Max(cores.CountA, cores.CountB) / (double)Math.Min(cores.CountA, cores.CountB);
            bool aLarger = cores.CountA > cores.CountB;
            double next = (aLarger ? cores.RadiusA : cores.RadiusB) + (rasters.Lattice.Step / 2);
            Assert.IsTrue(ratio <= OverlapPromptErosion.MaxAreaRatio + 1e-9 ||
                !OverlapPromptErosion.PassesGate(rasters, aLarger, OverlapPromptErosion.Core(rasters, aLarger, next)),
                $"ratio {ratio:0.00} with room to erode further");
        }

        [TestMethod]
        public void DistancesAreToTheWholeOutlineNotTheCropEdge()
        {
            Polygon a = Box(0, 0, 1000, 1000);
            Polygon b = Box(480, 480, 1500, 520);
            OverlapRasters rasters = Rasters(a, b);

            for (int i = 0; i < rasters.Lattice.Count; i++)
            {
                if (!rasters.InA[i])
                    continue;
                Vector2 c = rasters.Lattice.Center(i);
                double expected = new[] { c.X, c.Y, 1000 - c.X, 1000 - c.Y }.Min();
                Assert.AreEqual(expected, rasters.DistanceA[i], 1e-6);
            }
        }
    }
}
