using Geometry;
using Google.Protobuf;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotationTests.Tools;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;
using GeometryProto = Viking.gRPC.Geometry.V1;
using SegmentationServiceTypes = Viking.gRPC.SegmentationServiceTypes.V1;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// A segmentation request on one section goes in the section's own mosaic (<see cref="SegmentationMosaicPrompt"/>), so
    /// the server reads the tiles itself; its answer, on the mosaic grid at the view's tile level, is redrawn on the volume
    /// grid (<see cref="SegmentationFieldResampler"/> with a downsample).
    /// </summary>
    [TestClass]
    public class SegmentationMosaicRequestTests
    {
        /// <summary>volume = 2 · mosaic + (50, -20).</summary>
        private static readonly ScaleTransform Doubling = new(2, new Vector2(50, -20));

        [TestMethod]
        public void TheMosaicSignatureKeepsTheSectionTransformAndDropsTheVolumeTransform()
        {
            SegmentationViewportSession.TileSignature view = new("RC1", 250, "TEM.Quantized", "SliceToVolume1|Grid", 4, CoordinateSpace.Volume);

            SegmentationViewportSession.TileSignature mosaic = SegmentationViewportSession.MosaicSignatureOf(view);

            Assert.AreEqual(CoordinateSpace.Mosaic, mosaic.Space);
            Assert.AreEqual("|Grid", mosaic.Transform);
            Assert.AreEqual("RC1", mosaic.Volume);
            Assert.AreEqual(250, mosaic.Section);
            Assert.AreEqual("TEM.Quantized", mosaic.Channel);
            Assert.AreEqual(4, mosaic.Downsample);
            Assert.AreNotEqual(
                SegmentationViewportSession.TileKey(view, 1, 2),
                SegmentationViewportSession.TileKey(mosaic, 1, 2),
                "a mosaic cell is a different tile from the volume cell with the same row and column");
        }

        [TestMethod]
        private static SegmentationViewportSession.TileSignature View(string channel, bool drawsViewedSectionOnly = true) =>
            new("RC1", 250, channel, "SliceToVolume1|Grid", 1, CoordinateSpace.Volume, drawsViewedSectionOnly);

        [TestMethod]
        public void OnlyThePlainViewedSectionWithoutPaintedBitmapsGoesInMosaicSpace()
        {
            Assert.IsTrue(SegmentationMosaicPrompt.CanMap(View("TEM.Quantized"), null, null));
            Assert.IsTrue(SegmentationMosaicPrompt.CanMap(View("TEM"), [SegmentationSeed.FromCircle(new Circle(new Vector2(0, 0), 5))], null));
            Assert.IsFalse(SegmentationMosaicPrompt.CanMap(View("TEM", drawsViewedSectionOnly: false), null, null),
                "a channel drawn from the section above, below or a fixed section is not this section's mosaic");
            Assert.IsFalse(SegmentationMosaicPrompt.CanMap(View("TEM[blend=TEM:255,255,255,255@Fixed1]"), null, null), "a blend may draw other sections");
            Assert.IsFalse(SegmentationMosaicPrompt.CanMap(View("TEM[colorize]"), null, null), "the server reads plain channels only");
            Assert.IsFalse(SegmentationMosaicPrompt.CanMap(View(string.Empty), null, null));
            Assert.IsFalse(SegmentationMosaicPrompt.CanMap(View("TEM"), null, new SegmentationMaskUnion()), "a painted background bitmap is a volume raster");
        }

        [TestMethod]
        public void ClicksSeedsAndBoxesAreMappedIntoTheMosaic()
        {
            Vector2 click = new(250, 180);
            SegmentationSeed circle = SegmentationSeed.FromCircle(new Circle(new Vector2(450, 380), 40));
            SegmentationSeed box = new Rectangle(new Vector2(50, -20), new Vector2(250, 180));

            SegmentationMosaicPrompt.Mapped? mapped = SegmentationMosaicPrompt.TryMap([click], [click], [circle, box], null, Doubling);

            Assert.IsNotNull(mapped);
            AssertNear(new Vector2(100, 100), mapped.ForegroundPoints.Single());
            AssertNear(new Vector2(100, 100), mapped.BackgroundPoints.Single());
            Assert.AreEqual(2, mapped.Seeds!.Count);
            AssertNear(new Vector2(200, 200), mapped.Seeds[0].Circle!.Value.Center);
            Assert.AreEqual(20, mapped.Seeds[0].Circle!.Value.Radius, 1e-3, "the radius follows the five-point scale");
            Assert.IsNull(mapped.Seeds[1].Circle);
            Assert.IsNotNull(mapped.Seeds[1].Rings, "a box goes as the polygon its corners map to");
            Assert.AreEqual(0, mapped.Seeds[1].Bounds.Left, 1e-9);
            Assert.AreEqual(100, mapped.Seeds[1].Bounds.Right, 1e-9);
            AssertNear(new Vector2(50, 50), mapped.Seeds[1].Center);
        }

        [TestMethod]
        public void APromptThatDoesNotMapWholeStaysInVolumeSpace()
        {
            UnmappableTransform unmappable = new(Doubling);

            Assert.IsNull(SegmentationMosaicPrompt.TryMap([new Vector2(1, 1)], null, null, null, unmappable));
            Assert.IsNull(SegmentationMosaicPrompt.TryMap(null, null, [SegmentationSeed.FromCircle(new Circle(new Vector2(1, 1), 3))], null, unmappable));
            Assert.IsNotNull(SegmentationMosaicPrompt.TryMap(null, null, null, null, unmappable), "an empty prompt has nothing to fail");
        }

        [TestMethod]
        public void BackgroundShapesAreMappedAndALineKeepsItsWidthInMosaicUnits()
        {
            SegmentationBackgroundShapes volume = new();
            volume.AddCircle(new Circle(new Vector2(250, 180), 30));
            volume.AddPolygon([[new Vector2(50, -20), new Vector2(250, -20), new Vector2(250, 180)]]);
            volume.AddLine([new Vector2(50, -20), new Vector2(450, -20)], closed: false, width: 16);

            SegmentationBackgroundShapes mosaic = volume.MapToMosaic(Doubling, out int dropped);

            Assert.AreEqual(0, dropped);
            Assert.AreEqual(3, mosaic.Count);
            GeometryProto.Shape circle = mosaic.ToShape(0, 1)!;
            Assert.AreEqual(100, circle.Circle.Center.X, 1e-6);
            Assert.AreEqual(15, circle.Circle.Radius, 1e-3);
            GeometryProto.Shape polygon = mosaic.ToShape(1, 1)!;
            Assert.AreEqual(100, polygon.Polygon.Exterior.Points.Max(point => point.X), 1e-9);
            GeometryProto.Shape line = mosaic.ToShape(2, 1)!;
            Assert.AreEqual(8, line.Line.Width, 1e-3, "volume width 16 at scale 2 is mosaic width 8");
            Assert.AreEqual(200, line.Line.Points[1].X, 1e-9);
        }

        [TestMethod]
        public void BackgroundShapesThatDoNotMapAreDropped()
        {
            SegmentationBackgroundShapes volume = new();
            volume.AddCircle(new Circle(new Vector2(250, 180), 30));

            SegmentationBackgroundShapes mosaic = volume.MapToMosaic(new UnmappableTransform(Doubling), out int dropped);

            Assert.AreEqual(1, dropped);
            Assert.IsTrue(mosaic.IsEmpty);
            Assert.IsNull(SegmentationMosaicPrompt.TryMap(null, null, null, volume, new UnmappableTransform(Doubling)),
                "a neighbour that cannot be sent keeps the whole request in volume space (overlap settling's core)");
        }

        [TestMethod]
        public void AVolumeWindowNamesTheMosaicCellsUnderIt()
        {
            // Volume cell (0, 1) at downsample 1 spans x 1024..2048, y 0..1024; in mosaic x 487..999, y 10..522.
            List<TileCell>? cells = SegmentationMosaicPrompt.TryMapCells([new TileCell(0, 1)], 1, Doubling);

            Assert.IsNotNull(cells);
            CollectionAssert.AreEquivalent(new[] { new TileCell(0, 0) }, cells);
            Assert.IsNull(SegmentationMosaicPrompt.TryMapCells([new TileCell(0, 1)], 1, new UnmappableTransform(Doubling)));
        }

        /// <summary>
        /// A field whose logit is a linear ramp of mosaic world X: logit = (x - 400) / 40 at each sample centre, with the
        /// origin a grid pixel at <paramref name="downsample"/>.
        /// </summary>
        private static SegmentationServiceTypes.SegmentResult Ramp(int originX, int originY, int width, int height, int scale, int downsample)
        {
            byte[] half = new byte[width * height * 2];
            for (int row = 0; row < height; row++)
            {
                for (int column = 0; column < width; column++)
                {
                    double worldX = (originX + ((column + 0.5) * scale)) * downsample;
                    double worldY = (originY + 1 - ((row + 0.5) * scale)) * downsample;
                    ushort bits = SegmentationLogitField.SingleToHalf((float)(((worldX - 400) / 40) + ((worldY - 100) / 80)));
                    int i = (row * width) + column;
                    half[2 * i] = (byte)(bits & 0xFF);
                    half[(2 * i) + 1] = (byte)(bits >> 8);
                }
            }

            return new SegmentationServiceTypes.SegmentResult
            {
                Island = 1,
                Logits = ByteString.CopyFrom(half),
                LogitsSize = new GeometryProto.IntSize { Width = width, Height = height },
                LogitsOrigin = new GeometryProto.IntPoint { X = originX, Y = originY },
                LogitsScale = scale
            };
        }

        private static float LogitAt(SegmentationServiceTypes.SegmentResult segment, int column, int row)
        {
            byte[] bytes = segment.Logits.ToByteArray();
            int i = (row * segment.LogitsSize.Width) + column;
            return SegmentationLogitField.HalfToSingle((ushort)(bytes[2 * i] | (bytes[(2 * i) + 1] << 8)));
        }

        /// <summary>
        /// At downsample 4 the origins are grid pixels at that level: the volume copy's footprint, in world units, is the
        /// mapped mosaic footprint, and each sample holds the mosaic logit where its centre maps back.
        /// </summary>
        [TestMethod]
        public void AnAnswerAtACoarseLevelIsRedrawnOnTheVolumeGridAtThatLevel()
        {
            const int ds = 4;
            // Origin (25, 49) in grid pixels at 4, 10 x 8 samples of 4 pixels: world x 100..260, y 72..200.
            SegmentationServiceTypes.SegmentResult mosaic = Ramp(25, 49, 10, 8, 4, ds);

            SegmentationServiceTypes.SegmentResult? volume = SegmentationFieldResampler.TryResample(mosaic, Doubling, ds);

            Assert.IsNotNull(volume);
            // Mosaic world footprint: x 100..260, y 72..200; volume: x 250..570, y 124..380; in grid pixels at 4:
            // x 62.5..142.5 -> origin 62, y top 95 -> origin 94.
            Assert.AreEqual(62, volume.LogitsOrigin.X);
            Assert.AreEqual(94, volume.LogitsOrigin.Y);
            Assert.AreEqual(21, volume.LogitsSize.Width);
            Assert.AreEqual(16, volume.LogitsSize.Height);

            double firstCentreX = (25 + 2) * ds;
            double lastCentreX = (25 + (9.5 * 4)) * ds;
            double topCentreY = (49 + 1 - 2) * ds;
            double bottomCentreY = (49 + 1 - (7.5 * 4)) * ds;
            for (int row = 1; row < volume.LogitsSize.Height - 1; row += 3)
            {
                for (int column = 1; column < volume.LogitsSize.Width - 1; column += 2)
                {
                    double volumeX = (volume.LogitsOrigin.X + ((column + 0.5) * 4)) * ds;
                    double volumeY = (volume.LogitsOrigin.Y + 1 - ((row + 0.5) * 4)) * ds;
                    Vector2 mosaicPoint = Doubling.Inverse(new Vector2(volumeX, volumeY));
                    double expectedX = Math.Max(firstCentreX, Math.Min(lastCentreX, mosaicPoint.X));
                    double expectedY = Math.Max(bottomCentreY, Math.Min(topCentreY, mosaicPoint.Y));
                    Assert.AreEqual(((expectedX - 400) / 40) + ((expectedY - 100) / 80), LogitAt(volume, column, row), 0.02, $"sample ({column}, {row})");
                }
            }
        }

        [TestMethod]
        public void AtDownsampleOneTheRedrawIsUnchanged()
        {
            SegmentationServiceTypes.SegmentResult mosaic = Ramp(100, 199, 40, 30, 4, 1);

            SegmentationServiceTypes.SegmentResult a = SegmentationFieldResampler.TryResample(mosaic, Doubling)!;
            SegmentationServiceTypes.SegmentResult b = SegmentationFieldResampler.TryResample(mosaic, Doubling, 1)!;

            Assert.AreEqual(a.LogitsOrigin, b.LogitsOrigin);
            Assert.AreEqual(a.LogitsSize, b.LogitsSize);
            Assert.AreEqual(a.Logits, b.Logits);
        }

        private static void AssertNear(Vector2 expected, Vector2 actual, double tolerance = 1e-6)
        {
            Assert.AreEqual(expected.X, actual.X, tolerance, $"X of {actual}");
            Assert.AreEqual(expected.Y, actual.Y, tolerance, $"Y of {actual}");
        }
    }
}
