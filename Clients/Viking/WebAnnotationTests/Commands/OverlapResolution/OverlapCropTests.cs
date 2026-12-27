using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotation.UI.Commands.Segmentation;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>
    /// The crop an overlap is settled in, its logit lattice, and the tiles the server is asked for (plan
    /// overlap-segmentation-resolution, "Crop and tile" as changed by the prototype: the cells under the crop).
    /// </summary>
    [TestClass]
    public class OverlapCropTests
    {
        [TestMethod]
        public void TheOverlapIsPaddedByItsDepthAndTheCropReachesPastIt()
        {
            // Two boxes overlapping in a strip 20 wide. Near-touch grows each by NearTouchPixels / 2, so the strip measured is
            // 20 + NearTouchPixels wide, and its depth (largest inscribed circle's diameter) is that width.
            Polygon a = Box(0, 0, 120, 300);
            Polygon b = Box(100, 0, 300, 300);
            Polygon part = OverlapCrop.Parts(a, b).Single();

            OverlapPlan plan = OverlapCrop.Plan(a, b, part, downsample: 1);

            double depth = 20 + OverlapSettleRule.NearTouchPixels;
            Assert.AreEqual(depth, plan.Pad, 1, "padded by the overlap's depth");
            Rectangle padded = OverlapGeometry.Bounds(plan.Padded)!.Value;
            Assert.AreEqual(100 - (OverlapSettleRule.NearTouchPixels / 2) - depth, padded.Left, 1.5);
            Assert.AreEqual(120 + (OverlapSettleRule.NearTouchPixels / 2) + depth, padded.Right, 1.5);
            Assert.AreEqual(padded.Left - OverlapSettleRule.CropPaddingPixels, plan.Crop.Left, 1e-9);
            Assert.AreEqual(padded.Top + OverlapSettleRule.CropPaddingPixels, plan.Crop.Top, 1e-9);
        }

        [TestMethod]
        public void AThinOverlapIsPaddedByTheNearTouchDistanceAndJoinsItsNearTouchingStretch()
        {
            // The boxes overlap by 2 over y 0..40 and run 4 apart (closer than NearTouchPixels) over y 40..300.
            Polygon a = new([new Vector2(0, 0), new Vector2(102, 0), new Vector2(102, 40), new Vector2(98, 40), new Vector2(98, 300),
                new Vector2(0, 300), new Vector2(0, 0)]);
            Polygon b = Box(100, 0, 300, 300);
            Polygon part = OverlapCrop.Parts(a, b).Single();

            OverlapPlan plan = OverlapCrop.Plan(a, b, part, downsample: 1);

            Assert.IsTrue(plan.Pad >= OverlapSettleRule.NearTouchPixels, "at least the near-touch distance");
            Assert.IsTrue(OverlapGeometry.Bounds(plan.Padded)!.Value.Top > 250, "the near-touching stretch is padded too (q001999)");
        }

        [TestMethod]
        public void TheRequestNamesTheCellsUnderTheCrop()
        {
            // The server walks its own 1024 windows at a 512 stride from these cells (prototype, 2026-12-10).
            CollectionAssert.AreEquivalent(new[] { new TileCell(0, 0) }, OverlapCrop.Tiles(new Rectangle(250, 350, 250, 350), 1));
            CollectionAssert.AreEquivalent(
                new[] { new TileCell(0, 0), new TileCell(0, 1), new TileCell(1, 0), new TileCell(1, 1) },
                OverlapCrop.Tiles(new Rectangle(924, 1124, 924, 1124), 1), "a crop across a corner names the four cells");
            CollectionAssert.AreEquivalent(new[] { new TileCell(0, 0), new TileCell(0, 1) }, OverlapCrop.Tiles(new Rectangle(100, 1600, 100, 300), 1));
            CollectionAssert.AreEquivalent(new[] { new TileCell(0, 0) }, OverlapCrop.Tiles(new Rectangle(100, 1600, 100, 300), 2),
                "cells are 1024 grid pixels at the downsample");
        }

        [TestMethod]
        public void LatticeIsAlignedToTheLogitGridAndReachesPastTheCrop()
        {
            Rectangle crop = new(101, 203, 55, 98);

            OverlapLattice lattice = OverlapCrop.Lattice(crop, 1);

            Assert.AreEqual(4, lattice.Step, 1e-9);
            Assert.AreEqual(0, lattice.Left % 4, 1e-9);
            Assert.AreEqual(0, lattice.Top % 4, 1e-9);
            Assert.IsTrue(lattice.Center(0).X < crop.Left && lattice.Center(0).Y > crop.Top, "the outer sample centres lie outside the crop");
            Assert.IsTrue(lattice.Center(lattice.Count - 1).X > crop.Right && lattice.Center(lattice.Count - 1).Y < crop.Bottom);
        }

        [TestMethod]
        public void RasterisingFollowsSampleCentresAndHoles()
        {
            OverlapLattice lattice = new(0, 40, 4, 10, 10);
            Polygon ring = new(Box(0, 0, 40, 40).ExteriorRing, [Box(12, 12, 28, 28).ExteriorRing]);

            bool[] inside = lattice.Rasterize(ring);

            Assert.AreEqual(100 - 16, inside.Count(x => x));
            Assert.IsFalse(inside[(5 * 10) + 5], "the hole's samples are outside");
        }

        [TestMethod]
        public void DistanceTransformIsEuclidean()
        {
            OverlapLattice lattice = new(0, 40, 4, 10, 10);
            bool[] seeds = new bool[100];
            seeds[0] = true;

            double[] distance = lattice.DistanceTo(seeds);

            Assert.AreEqual(0, distance[0], 1e-9);
            Assert.AreEqual(4 * System.Math.Sqrt(3 * 3 + 4 * 4), distance[(4 * 10) + 3], 1e-9);
        }
    }
}
