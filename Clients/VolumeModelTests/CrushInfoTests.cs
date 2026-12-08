using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Xml.Linq;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// <see cref="CrushInfo"/> reads the Crush* attributes Nornir writes on a crushed filter's Pyramid and Tileset elements.
    /// </summary>
    [TestClass]
    public class CrushInfoTests
    {
        private const string Crushed =
            "<Tileset path=\"t\" CrushVersion=\"1\" CrushStep=\"120\" CrushOffset=\"0\" CrushBits=\"8\" CrushDisplayMin=\"0\" CrushDisplayMax=\"46\">" +
            "<CodeHistogram Bins=\"4\">5 10 20 5</CodeHistogram></Tileset>";

        [TestMethod]
        public void TheCrushAttributesAndHistogramAreRead()
        {
            CrushInfo? crush = CrushInfo.FromElement(XElement.Parse(Crushed));

            Assert.IsNotNull(crush);
            Assert.AreEqual(120, crush.Step);
            Assert.AreEqual(0, crush.Offset);
            Assert.AreEqual(8, crush.Bits);
            Assert.AreEqual((0.0, 46.0), crush.DisplayRange);
            CollectionAssert.AreEqual(new long[] { 5, 10, 20, 5 }, (System.Collections.ICollection)crush.CodeHistogram!);
            Assert.IsTrue(crush.IsSupported);
        }

        [TestMethod]
        public void AnElementWithoutACrushVersionIsNotCrushed()
        {
            Assert.IsNull(CrushInfo.FromElement(XElement.Parse("<Tileset path=\"t\" CrushStep=\"120\" CrushBits=\"8\" />")));
        }

        [TestMethod]
        public void AnElementWithAnUnusableStepIsNotCrushed()
        {
            Assert.IsNull(CrushInfo.FromElement(XElement.Parse("<Pyramid CrushVersion=\"1\" CrushStep=\"0\" CrushBits=\"8\" />")));
            Assert.IsNull(CrushInfo.FromElement(XElement.Parse("<Pyramid CrushVersion=\"1\" CrushBits=\"8\" />")));
        }

        [TestMethod]
        public void TheDefaultWindowIsTheAutoRangeEvenWhenTheVolumeSentADisplayRange()
        {
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(Crushed))!;
            (float min, float max) = crush.DefaultWindow();

            // Codes 1..3 hold every pixel outside the empty bin; Nornir's 0..46 is ignored.
            Assert.AreEqual(1f / 255f, min, 1e-6);
            Assert.AreEqual(3f / 255f, max, 1e-6);
            Assert.AreEqual((1.0, 3.0), crush.AutoRange(), "same window as Auto");
        }

        [TestMethod]
        public void WithoutAHistogramTheDefaultWindowIsTheDisplayRange()
        {
            (float min, float max) = CrushInfo.FromElement(XElement.Parse(
                "<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"8\" CrushDisplayMin=\"0\" CrushDisplayMax=\"46\" />"))!.DefaultWindow();

            Assert.AreEqual(0f, min);
            Assert.AreEqual(46f / 255f, max, 1e-6);
        }

        [TestMethod]
        public void TheDefaultGammaIsTheAutoGammaOfTheDefaultWindow()
        {
            CrushInfo dark = new(10, 0, 8, null, [1000000, 100, 100, 100, 100, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]);
            (double min, double max) = dark.AutoRange();

            Assert.AreEqual(dark.AutoGamma(min, max), dark.DefaultGamma(), 1e-12);
            Assert.IsTrue(dark.DefaultGamma() > 1.0, "a dark section is lifted");
            Assert.AreEqual(1.0, new CrushInfo(10, 0, 8, (5.0, 40.0), null).DefaultGamma(), "linear without a histogram");
        }

        [TestMethod]
        public void WithoutADisplayRangeTheWindowComesFromTheHistogramSkippingTheEmptyBin()
        {
            // Bin 0 holds the empty section edge and must not set the black point.
            XElement element = XElement.Parse(
                "<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"8\"><CodeHistogram>1000000 0 0 100 0 0 0 100 0 0</CodeHistogram></Pyramid>");

            (float min, float max) = CrushInfo.FromElement(element)!.DefaultWindow();

            Assert.AreEqual(3f / 255f, min, 1e-6);
            Assert.AreEqual(7f / 255f, max, 1e-6);
        }

        [TestMethod]
        public void WithNeitherRangeNorHistogramTheWindowCoversEveryCode()
        {
            (float min, float max) = CrushInfo.FromElement(XElement.Parse("<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"8\" />"))!.DefaultWindow();

            Assert.AreEqual(0f, min);
            Assert.AreEqual(1f, max, 1e-6);
        }

        [TestMethod]
        public void AutoRangeClipsTheTails_SkippingTheEmptyBin_EvenWhenTheVolumeSentADisplayRange()
        {
            // 2000 pixels in codes 2..5 with a heavy dim tail: the tenth of a percent tails sit at the first and last used codes.
            XElement element = XElement.Parse(
                "<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"8\" CrushDisplayMin=\"0\" CrushDisplayMax=\"9\">" +
                "<CodeHistogram>1000000 0 500 500 500 500 0 0 0 0</CodeHistogram></Pyramid>");

            (double min, double max) = CrushInfo.FromElement(element)!.AutoRange();

            Assert.AreEqual(2.0, min);
            Assert.AreEqual(5.0, max);
        }

        [TestMethod]
        public void AutoRangeFallsBackToTheDefaultWindowWithoutAHistogram()
        {
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(
                "<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"8\" CrushDisplayMin=\"20\" CrushDisplayMax=\"49\" />"))!;

            Assert.AreEqual((20.0, 49.0), crush.AutoRange());
        }

        [TestMethod]
        public void AutoGammaPutsTheMedianPixelAtMidGrey()
        {
            // Codes 1..4 with the median at code 2: in a 0..4 window that is 0.5 of the way up, so no lift is needed.
            CrushInfo even = new(10, 0, 8, null, [0, 10, 40, 40, 10]);
            Assert.AreEqual(1.0, even.AutoGamma(0, 4), 1e-9);

            // A median at 0.4 of the window needs gamma ln(0.4)/ln(0.5) so that 0.4^(1/gamma) = 0.5.
            CrushInfo dark = new(10, 0, 8, null, [0, 0, 100, 5, 5, 5]);
            Assert.AreEqual(System.Math.Log(0.4) / System.Math.Log(0.5), dark.AutoGamma(0, 5), 1e-9);
            Assert.AreEqual(2.0, new CrushInfo(10, 0, 8, null, [0, 0, 0, 100, 1, 1, 1, 1, 1]).AutoGamma(0, 12), 1e-9); // median code 3 of 0..12 is a quarter of the way up

            // A bright median needs gamma below 1.
            Assert.IsTrue(new CrushInfo(10, 0, 8, null, [0, 1, 1, 100]).AutoGamma(0, 4) < 1.0);
        }

        [TestMethod]
        public void AutoGammaIsLinearWithoutAHistogramOrWithNoPixelsInTheWindow_AndClamped()
        {
            Assert.AreEqual(1.0, new CrushInfo(10, 0, 8, null, null).AutoGamma(0, 10));
            Assert.AreEqual(1.0, new CrushInfo(10, 0, 8, null, [0, 0, 0, 5]).AutoGamma(0, 2), "no pixels inside");
            Assert.AreEqual(1.0, new CrushInfo(10, 0, 8, null, [0, 5, 5]).AutoGamma(2, 2), "window with no width");
            Assert.AreEqual(4.0, new CrushInfo(10, 0, 8, null, [0, 100, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]).AutoGamma(0, 20), "clamped to the maximum");
        }

        [TestMethod]
        public void TileTransformGainFollowsNornirsRule_CountsAreCodeTimesStepPlusHalfStepPlusOffsetOverGain()
        {
            CrushInfo crush = new(step: 120, offset: 30, bits: 8, displayRange: null, codeHistogram: null);
            const double gain = 2.0;

            (float scale, float bias) = crush.TileTransform(1, new TileCrushChunk(gain))!.Value;

            // Gain corrected counts of code c are (c*step + step/2 + offset)/gain; as a code of the section quanta that is
            // (counts - step/2 - offset)/step, and as a PNG sample it is divided by 255.
            foreach (int code in new[] { 0, 7, 46, 255 })
            {
                double counts = ((code * 120.0) + 60.0 + 30.0) / gain;
                double expectedSample = (counts - 60.0 - 30.0) / 120.0 / 255.0;
                Assert.AreEqual(expectedSample, (code / 255.0 * scale) + bias, 1e-6, $"code {code}");
            }
        }

        [TestMethod]
        public void TileTransformIsNullForUnitOrUnusableGainWithoutLevelQuanta()
        {
            CrushInfo crush = new(120, 0, 8, null, null);

            Assert.IsNull(crush.TileTransform(1, null));
            Assert.IsNull(crush.TileTransform(1, new TileCrushChunk(1.0)));
            Assert.IsNull(crush.TileTransform(1, new TileCrushChunk(0)));
            Assert.IsNull(crush.TileTransform(1, new TileCrushChunk(-2)));
            Assert.IsNull(crush.TileTransform(1, new TileCrushChunk(double.NaN)));
            Assert.IsNull(crush.TileTransform(1, new TileCrushChunk(double.PositiveInfinity)));
            Assert.IsNull(crush.TileTransform(16, null), "without CrushLevelRule every level shares the section quanta");
            Assert.AreEqual(1f / 0.8f, crush.TileTransform(1, new TileCrushChunk(0.8))!.Value.Scale, 1e-6);
        }

        private const string LevelRule =
            "<Pyramid CrushVersion=\"1\" CrushStep=\"120\" CrushOffset=\"30\" CrushBits=\"8\" CrushLevelRule=\"1\">" +
            "<Level Downsample=\"1\" Path=\"001\" />" +
            "<Level Downsample=\"16\" Path=\"016\" CrushStep=\"7.5\" CrushOffset=\"1012.25\" />" +
            "<Level Downsample=\"32\" Path=\"032\" />" +
            "</Pyramid>";

        [TestMethod]
        public void LevelRuleReadsEachLevelsQuantaAndFallsBackToTheSections()
        {
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(LevelRule))!;

            Assert.IsTrue(crush.HasLevelQuanta);
            Assert.AreEqual((120.0, 30.0), crush.QuantaFor(1));
            Assert.AreEqual((7.5, 1012.25), crush.QuantaFor(16));
            Assert.AreEqual((120.0, 30.0), crush.QuantaFor(32), "a level without values keeps the full-resolution quanta");
            Assert.AreEqual((120.0, 30.0), crush.QuantaFor(64), "a level the element does not list");
            Assert.IsFalse(CrushInfo.FromElement(XElement.Parse(LevelRule.Replace(" CrushLevelRule=\"1\"", "")))!.HasLevelQuanta);
        }

        [TestMethod]
        public void TileTransformMapsALevelsCodesToFullResolutionCodesThroughCounts()
        {
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(LevelRule))!;

            foreach (double gain in new[] { 1.0, 0.8, 2.0 })
            {
                (float scale, float bias) = crush.TileTransform(16, new TileCrushChunk(gain))!.Value;
                foreach (int code in new[] { 0, 3, 128, 255 })
                {
                    // Level 16 code -> counts with that level's quanta and the tile's gain -> code of the full-resolution quanta.
                    double counts = (((code + 0.5) * 7.5) + 1012.25) / gain;
                    double expectedCode = ((counts - 30.0) / 120.0) - 0.5;
                    Assert.AreEqual(expectedCode / 255.0, (code / 255.0 * scale) + bias, 1e-6, $"gain {gain} code {code}");
                }
            }
        }

        [TestMethod]
        public void ATileWhoseChunkDiffersFromVikingXmlIsDrawnWithTheChunksQuanta()
        {
            // VikingXML says level 16 is step 7.5, offset 1012.25; this tile was written with step 9 and offset 1000.
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(LevelRule))!;
            const double gain = 0.8;
            TileCrushChunk stamped = new(gain, 9, 1000, EffectiveStep: 9 / gain, EffectiveOffset: (4.5 + 1000) / gain);
            TileCrushChunk unstamped = new(Step: 9, Offset: 1000);

            foreach ((TileCrushChunk chunk, double g) in new[] { (stamped, gain), (unstamped, 1.0) })
            {
                (float scale, float bias) = crush.TileTransform(16, chunk)!.Value;
                foreach (int code in new[] { 0, 3, 128, 255 })
                {
                    double counts = (((code + 0.5) * 9.0) + 1000.0) / g;
                    double expectedCode = ((counts - 30.0) / 120.0) - 0.5;
                    Assert.AreEqual(expectedCode / 255.0, (code / 255.0 * scale) + bias, 1e-6, $"gain {g} code {code}");
                }
            }
        }

        [TestMethod]
        public void TheEffectivePairAlreadyHoldsTheGainSoItIsNotAppliedTwice()
        {
            CrushInfo crush = new(120, 30, 8, null, null);

            // Nornir's effective pair for step 120, offset 30 and gain 2 is the same transform as the gain alone.
            (float Scale, float Bias)? fromGain = crush.TileTransform(1, new TileCrushChunk(2.0));
            (float Scale, float Bias)? fromPair = crush.TileTransform(1, new TileCrushChunk(2.0, 120, 30, 60, 45));

            Assert.AreEqual(0.5f, fromPair!.Value.Scale, 1e-7);
            Assert.AreEqual(fromGain!.Value.Scale, fromPair.Value.Scale, 1e-7);
            Assert.AreEqual(fromGain.Value.Bias, fromPair.Value.Bias, 1e-7);
        }

        [TestMethod]
        public void AChunkWithoutQuantaUsesTheLevelsVikingXmlQuanta()
        {
            CrushInfo crush = CrushInfo.FromElement(XElement.Parse(LevelRule))!;

            Assert.AreEqual(crush.TileTransform(16, new TileCrushChunk(0.8)), crush.TileTransform(16, new TileCrushChunk(0.8, Step: 9)),
                "a step without an offset is not enough");
            Assert.AreEqual((7.5, 1012.25 + 3.75), crush.TileCounts(16, new TileCrushChunk()));
        }

        [TestMethod]
        public void MoreThanEightBitsIsNotSupported()
        {
            Assert.IsFalse(CrushInfo.FromElement(XElement.Parse("<Pyramid CrushVersion=\"1\" CrushStep=\"10\" CrushBits=\"9\" />"))!.IsSupported);
        }
    }
}
