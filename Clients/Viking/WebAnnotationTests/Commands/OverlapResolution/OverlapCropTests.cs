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
    /// The crop an overlap is settled in and the tiles the server is asked for (plan overlap-segmentation-resolution,
    /// "Crop and tile"): a small overlap gets the 1024-pixel window, at whole or half steps, centred nearest it; a large one
    /// the tiles under its crop.
    /// </summary>
    [TestClass]
    public class OverlapCropTests
    {
        private static bool Contains(Rectangle outer, Rectangle inner) =>
            outer.Left <= inner.Left && outer.Right >= inner.Right && outer.Bottom <= inner.Bottom && outer.Top >= inner.Top;

        [TestMethod]
        public void CropIsTheOverlapPaddedBy64Pixels()
        {
            Rectangle crop = OverlapCrop.Crop(Box(100, 200, 140, 260), downsample: 2);

            Assert.AreEqual(100 - 128, crop.Left, 1e-9);
            Assert.AreEqual(140 + 128, crop.Right, 1e-9);
            Assert.AreEqual(200 - 128, crop.Bottom, 1e-9);
            Assert.AreEqual(260 + 128, crop.Top, 1e-9);
        }

        [TestMethod]
        public void TileChoiceCentresASmallOverlapAndContainsIt()
        {
            Rectangle crop = new(250, 350, 250, 350);

            Rectangle? window = OverlapCrop.ChooseWindow(crop, 1);

            Assert.IsNotNull(window);
            Assert.IsTrue(Contains(window.Value, crop));
            Assert.AreEqual(0, window.Value.Left, 1e-9, "of the windows that hold it, (0..1024) is centred nearest");
            Assert.AreEqual(0, window.Value.Bottom, 1e-9);
            List<TileCell> tiles = OverlapCrop.Tiles(crop, 1);
            Assert.AreEqual(1, tiles.Count);
            Assert.AreEqual(new TileCell(0, 0), tiles[0]);
        }

        [TestMethod]
        public void HalfStepWindowIsChosenWhenItCentresTheOverlapBetter()
        {
            Rectangle crop = new(924, 1124, 924, 1124);

            Rectangle? window = OverlapCrop.ChooseWindow(crop, 1);

            Assert.IsNotNull(window);
            Assert.AreEqual(512, window.Value.Left, 1e-9);
            Assert.AreEqual(512, window.Value.Bottom, 1e-9);
            CollectionAssert.AreEquivalent(
                new[] { new TileCell(0, 0), new TileCell(0, 1), new TileCell(1, 0), new TileCell(1, 1) },
                OverlapCrop.Tiles(crop, 1), "a half-step window is asked for as the normal cells under it");
        }

        [TestMethod]
        public void ALargeOverlapUsesTheTilesUnderTheCrop()
        {
            Rectangle crop = new(100, 1600, 100, 300);

            Assert.IsNull(OverlapCrop.ChooseWindow(crop, 1));
            CollectionAssert.AreEquivalent(new[] { new TileCell(0, 0), new TileCell(0, 1) }, OverlapCrop.Tiles(crop, 1));
        }

        [TestMethod]
        public void WindowsScaleWithTheDownsample()
        {
            Rectangle crop = new(1848, 2248, 1848, 2248);

            Rectangle? window = OverlapCrop.ChooseWindow(crop, 2);

            Assert.IsNotNull(window);
            Assert.AreEqual(2048, window.Value.Width, 1e-9);
            Assert.AreEqual(1024, window.Value.Left, 1e-9);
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
