using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;

namespace VikingCoreTests
{
    /// <summary>A capture takes exactly the typed name; its description holds the volume-space numbers (q000960).</summary>
    [TestClass]
    public class CaptureFilesTests
    {
        [TestMethod]
        public void OneTileCaptureIsTheTypedName()
        {
            FrameExportPlan plan = new(64000, 66240, 1000, 800, 1, 4096);
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "figure1.png"), CaptureFiles.TileFileName(@"C:\figs\figure1.png", plan, 0, 0));
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "figure1.txt"), CaptureFiles.DescriptionFileName(@"C:\figs\figure1.png"));
        }

        [TestMethod]
        public void GridTilesNumberRowsFromTheTop()
        {
            FrameExportPlan plan = new(0, 0, 10000, 10000, 1, 4096);
            Assert.IsTrue(plan.NumTilesY > 1);
            int top = plan.NumTilesY - 1; // row index of the highest Y
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "figure1_r1c1.png"), CaptureFiles.TileFileName(@"C:\figs\figure1.png", plan, 0, top));
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", $"figure1_r{plan.NumTilesY}c2.png"), CaptureFiles.TileFileName(@"C:\figs\figure1.png", plan, 1, 0));
        }

        [TestMethod]
        public void DescriptionGivesVolumeSizeImageSizeAndPixelSize()
        {
            FrameExportPlan plan = new(64000, 66240, 24512, 14416, 16, 4096);
            string text = CaptureFiles.Description(@"C:\figs\figure1.png", plan, 64000, 66240, 24512, 14416, 184, 16, (2.18, "nm"), singleImage: false);
            StringAssert.Contains(text, "Section (Z):\t184");
            StringAssert.Contains(text, "Center X, Y (volume pixels):\t64000, 66240");
            StringAssert.Contains(text, "Width, Height (volume pixels):\t24512, 14416");
            StringAssert.Contains(text, $"Image size (pixels):\t{plan.FinalImageWidth} x {plan.FinalImageHeight}");
            StringAssert.Contains(text, "Image pixel size:\t34.88 nm (volume pixel 2.18 nm)");
        }

        [TestMethod]
        public void CapturesUpTo16kAreOneImage()
        {
            FrameExportPlan grid = new(0, 0, 16000, 9000, 1, 4096);
            Assert.IsTrue(grid.NumTilesX > 1);
            Assert.IsFalse(CaptureFiles.OffersSingleImageChoice(grid.FinalImageWidth, grid.FinalImageHeight));
            Assert.IsTrue(CaptureFiles.WritesSingleImage(grid, singleImageRequested: false));
        }

        [TestMethod]
        public void LargerCapturesAreTilesUnlessAsked()
        {
            FrameExportPlan large = new(0, 0, 40000, 1000, 1, 4096);
            Assert.IsTrue(CaptureFiles.OffersSingleImageChoice(large.FinalImageWidth, large.FinalImageHeight));
            Assert.IsFalse(CaptureFiles.WritesSingleImage(large, singleImageRequested: false));
            Assert.IsTrue(CaptureFiles.WritesSingleImage(large, singleImageRequested: true));
        }

        [TestMethod]
        public void TiffNamesKeepTheirExtensionOtherNamesArePng()
        {
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "big.tif"), CaptureFiles.SingleImageFileName(@"C:\figs\big.tif"));
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "big.TIFF"), CaptureFiles.SingleImageFileName(@"C:\figs\big.TIFF"));
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "big.png"), CaptureFiles.SingleImageFileName(@"C:\figs\big.jpg"));

            FrameExportPlan large = new(0, 0, 40000, 1000, 1, 4096);
            Assert.AreEqual(System.IO.Path.Combine(@"C:\figs", "big_r1c1.tif"), CaptureFiles.TileFileName(@"C:\figs\big.tif", large, 0, 0));
        }

        [TestMethod]
        public void DescriptionNamesTheSingleImageOrTheTiles()
        {
            FrameExportPlan large = new(0, 0, 40000, 1000, 1, 4096);
            StringAssert.Contains(CaptureFiles.Description("big.tif", large, 0, 0, 40000, 1000, 1, 1, null, singleImage: true), "Image:\tbig.tif\r\n");
            StringAssert.Contains(CaptureFiles.Description("big.tif", large, 0, 0, 40000, 1000, 1, 1, null, singleImage: false), "Image:\tbig_r<row>c<column>.tif (");
        }

        [TestMethod]
        public void DescriptionSaysWhenTheScaleIsUnknown() =>
            StringAssert.Contains(CaptureFiles.Description("figure1.png", new FrameExportPlan(0, 0, 100, 100, 1, 4096), 0, 0, 100, 100, 1, 1, null, singleImage: true),
                "unknown (the volume has no scale)");
    }
}
