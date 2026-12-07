using BitMiracle.LibTiff.Classic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Drawing;
using System.IO;
using Viking.Common;

namespace VikingCoreTests
{
    /// <summary>
    /// A capture saved as one image (review q000961): the tiles spooled to disk come back as one picture, pixel for pixel,
    /// as a tiled TIFF and as a PNG written row by row.
    /// </summary>
    [TestClass]
    public class SingleImageWritersTests
    {
        private string folder = "";

        [TestInitialize]
        public void Init()
        {
            folder = Path.Combine(Path.GetTempPath(), "SingleImageWritersTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }

        /// <summary>A 3 x 3 grid of 700 x 683 tiles: 2100 x 2049 pixels, neither side a multiple of the TIFF tile.</summary>
        private static FrameExportPlan Plan()
        {
            FrameExportPlan plan = new(0, 0, 2100, 2050, 1, 1024);
            Assert.AreEqual(3, plan.NumTilesX);
            Assert.AreEqual(3, plan.NumTilesY);
            return plan;
        }

        private static (byte R, byte G, byte B) Expected(int x, int y) => ((byte)x, (byte)y, (byte)((x * 7) + (y * 3)));

        /// <summary>Fills the spool so image pixel (x, y), y from the top, is <see cref="Expected"/>.</summary>
        private static CaptureTileSpool Spool(string filename, FrameExportPlan plan)
        {
            CaptureTileSpool spool = new(filename, plan);
            int tw = plan.CapturedTileSizeX, th = plan.CapturedTileSizeY;
            for (int row = 0; row < plan.NumTilesY; row++)
            {
                for (int col = 0; col < plan.NumTilesX; col++)
                {
                    byte[] bgra = new byte[tw * th * 4];
                    for (int line = 0; line < th; line++)
                    {
                        int y = ((plan.NumTilesY - 1 - row) * th) + line; // row 0 is the bottom of the image
                        for (int c = 0; c < tw; c++)
                        {
                            (byte r, byte g, byte b) = Expected((col * tw) + c, y);
                            int o = ((line * tw) + c) * 4;
                            bgra[o] = b; bgra[o + 1] = g; bgra[o + 2] = r; bgra[o + 3] = 255;
                        }
                    }

                    spool.WriteTile(col, row, bgra);
                }
            }

            return spool;
        }

        [TestMethod]
        public void PngHoldsEveryPixel()
        {
            FrameExportPlan plan = Plan();
            string path = Path.Combine(folder, "capture.png");
            using (CaptureTileSpool spool = Spool(path, plan))
                StreamingPngWriter.Write(path, spool, pixelsPerMetre: 1.0 / 2.18e-9);

            using Bitmap bmp = new(path);
            Assert.AreEqual(plan.FinalImageWidth, bmp.Width);
            Assert.AreEqual(plan.FinalImageHeight, bmp.Height);
            byte[] bgra = bmp.ToBgraBytes();
            for (int y = 0; y < bmp.Height; y++)
            {
                for (int x = 0; x < bmp.Width; x++)
                {
                    (byte r, byte g, byte b) = Expected(x, y);
                    int o = ((y * bmp.Width) + x) * 4;
                    if (bgra[o + 2] != r || bgra[o + 1] != g || bgra[o] != b)
                        Assert.Fail($"Pixel {x}, {y} is {bgra[o + 2]},{bgra[o + 1]},{bgra[o]}, expected {r},{g},{b}");
                }
            }

            double dpi = 0.0254 / 2.18e-9;
            Assert.AreEqual(dpi, bmp.HorizontalResolution, dpi * 1e-4, "pHYs resolution (dpi) from the pixel size");
        }

        [DataTestMethod]
        [DataRow(false, DisplayName = "classic TIFF")]
        [DataRow(true, DisplayName = "BigTIFF")]
        public void TiffIsTiledAndHoldsEveryPixel(bool bigTiff)
        {
            FrameExportPlan plan = Plan();
            string path = Path.Combine(folder, "capture.tif");
            using (CaptureTileSpool spool = Spool(path, plan))
                TiledTiffWriter.Write(path, spool, pixelsPerMetre: 1e8, forceBigTiff: bigTiff);

            byte[] header = new byte[4];
            using (FileStream file = File.OpenRead(path))
                file.Read(header, 0, 4);
            Assert.AreEqual(bigTiff ? 43 : 42, header[2], "TIFF version: 42 classic, 43 BigTIFF");

            using Tiff tiff = Tiff.Open(path, "r");
            int width = tiff.GetField(TiffTag.IMAGEWIDTH)[0].ToInt();
            int height = tiff.GetField(TiffTag.IMAGELENGTH)[0].ToInt();
            Assert.AreEqual(plan.FinalImageWidth, width);
            Assert.AreEqual(plan.FinalImageHeight, height);
            Assert.IsTrue(tiff.IsTiled());
            Assert.AreEqual(TiledTiffWriter.TileSide, tiff.GetField(TiffTag.TILEWIDTH)[0].ToInt());
            Assert.AreEqual(1e6, tiff.GetField(TiffTag.XRESOLUTION)[0].ToDouble(), 1, "pixels per centimetre");

            int[] raster = new int[width * height];
            Assert.IsTrue(tiff.ReadRGBAImageOriented(width, height, raster, Orientation.TOPLEFT));
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    (byte r, byte g, byte b) = Expected(x, y);
                    int p = raster[(y * width) + x];
                    if (Tiff.GetR(p) != r || Tiff.GetG(p) != g || Tiff.GetB(p) != b)
                        Assert.Fail($"Pixel {x}, {y} is {Tiff.GetR(p)},{Tiff.GetG(p)},{Tiff.GetB(p)}, expected {r},{g},{b}");
                }
            }
        }

        [TestMethod]
        public void SpoolFolderIsDeleted()
        {
            FrameExportPlan plan = Plan();
            using (CaptureTileSpool spool = Spool(Path.Combine(folder, "capture.png"), plan))
                Assert.AreEqual(1, Directory.GetDirectories(folder).Length);

            Assert.AreEqual(0, Directory.GetDirectories(folder).Length);
        }

        [TestMethod]
        public void ResolutionNeedsAKnownLengthUnit()
        {
            Assert.AreEqual(1.0 / (2.18e-9 * 16), CaptureResolution.PixelsPerMetre((2.18, "nm"), 16)!.Value, 1e-3);
            Assert.AreEqual(1e6, CaptureResolution.PixelsPerMetre((1, "µm"), 1)!.Value, 1e-6);
            Assert.IsNull(CaptureResolution.PixelsPerMetre((2.18, "furlongs"), 1));
            Assert.IsNull(CaptureResolution.PixelsPerMetre(null, 1));
        }
    }
}
