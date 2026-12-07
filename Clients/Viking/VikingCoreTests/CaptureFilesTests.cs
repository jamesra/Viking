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
            string text = CaptureFiles.Description(@"C:\figs\figure1.png", plan, 64000, 66240, 24512, 14416, 184, 16, (2.18, "nm"));
            StringAssert.Contains(text, "Section (Z):\t184");
            StringAssert.Contains(text, "Center X, Y (volume pixels):\t64000, 66240");
            StringAssert.Contains(text, "Width, Height (volume pixels):\t24512, 14416");
            StringAssert.Contains(text, $"Image size (pixels):\t{plan.FinalImageWidth} x {plan.FinalImageHeight}");
            StringAssert.Contains(text, "Image pixel size:\t34.88 nm (volume pixel 2.18 nm)");
        }

        [TestMethod]
        public void DescriptionSaysWhenTheScaleIsUnknown() =>
            StringAssert.Contains(CaptureFiles.Description("figure1.png", new FrameExportPlan(0, 0, 100, 100, 1, 4096), 0, 0, 100, 100, 1, 1, null),
                "unknown (the volume has no scale)");
    }
}
