using System;
using System.Drawing;
using MeasurementExtension;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SIMeasurement;

namespace VikingCoreTests
{
    /// <summary>
    /// The scale bar of captured figures (<see cref="CaptureScaleBar"/>, q000953) and the bar-length rule it shares with the
    /// viewer (<see cref="ScaleBarLayout.TryChooseBar"/>).
    /// </summary>
    [TestClass]
    public class CaptureScaleBarTests
    {
        private double savedScale;
        private SILengthUnits savedUnit;
        private bool savedKnown;

        [TestInitialize]
        public void SaveScale() => (savedScale, savedUnit, savedKnown) = (Global._UnitsPerPixel, Global._UnitOfMeasure, Global._ScaleKnown);

        [TestCleanup]
        public void RestoreScale() => (Global._UnitsPerPixel, Global._UnitOfMeasure, Global._ScaleKnown) = (savedScale, savedUnit, savedKnown);

        private static bool Choose(double width, double unitsPerPixel, out LengthMeasurement bar, out double pixels, out string label) =>
            ScaleBarLayout.TryChooseBar(width, unitsPerPixel, SILengthUnits.nm, _ => 0, 0.15, 0.075, 0.9, 1.4, out bar, out pixels, out label);

        [TestMethod]
        public void TheBarIsAtLeastTheMinimumFraction()
        {
            foreach (double width in new[] { 640.0, 1280, 4096, 20000 })
            {
                foreach (double unitsPerPixel in new[] { 2.18, 2.18 * 16, 0.5, 90 })
                {
                    Assert.IsTrue(Choose(width, unitsPerPixel, out LengthMeasurement bar, out double pixels, out _));
                    Assert.AreEqual(bar.ConvertTo(SILengthUnits.nm).Length / unitsPerPixel, pixels, 1e-6 * pixels, "pixels match the length");
                    Assert.IsTrue(pixels / width >= 0.075, $"{pixels} px of {width} at {unitsPerPixel} nm/px");
                }
            }
        }

        [TestMethod]
        public void ALongLabelLengthensTheBar()
        {
            Assert.IsTrue(ScaleBarLayout.TryChooseBar(1000, 2.18, SILengthUnits.nm, _ => 200, 0.15, 0.075, 0.9, 1.4, out _, out double pixels, out _));
            Assert.IsTrue(pixels >= 280, "at least 1.4 times a 200 px label");
        }

        [TestMethod]
        public void NoBarWithoutAKnownScale()
        {
            Global._ScaleKnown = false;
            Assert.IsNull(CaptureScaleBar.Create(2000, 1000, 4));
        }

        [TestMethod]
        public void TheBarIsBlackOnTransparentAndSizedForTheWholeImage()
        {
            (Global._UnitsPerPixel, Global._UnitOfMeasure, Global._ScaleKnown) = (2.18, SILengthUnits.nm, true);
            using Bitmap? bar = CaptureScaleBar.Create(8000, 6000, 4);
            Assert.IsNotNull(bar);
            Assert.AreEqual(150, bar!.Height, "2.5% of 6000 px");
            Assert.IsTrue(bar.Width >= 8000 * 0.075 && bar.Width <= 8000 * 0.9, $"{bar.Width} px of an 8000 px image");
            Assert.AreEqual(Color.Black.ToArgb(), bar.GetPixel(1, 1).ToArgb(), "the bar's corner is black");
        }
    }
}
