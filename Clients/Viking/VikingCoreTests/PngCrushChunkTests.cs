using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking;
using Viking.VolumeModel;

namespace VikingCoreTests
{
    /// <summary>Reads the gain and quanta Nornir writes into a crushed PNG tile's <c>nornir_crush</c> tEXt chunk.</summary>
    [TestClass]
    public class PngCrushChunkTests
    {
        private static uint Crc32(byte[] data)
        {
            uint crc = 0xFFFFFFFF;
            foreach (byte b in data)
            {
                crc ^= b;
                for (int i = 0; i < 8; i++)
                    crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
            }

            return ~crc;
        }

        private static byte[] BigEndian(uint value) => [(byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value];

        /// <summary>A real 4 x 4 greyscale PNG with a tEXt chunk inserted after IHDR, as Pillow writes it.</summary>
        private static MemoryStream PngWithText(string keyword, string text)
        {
            using Bitmap bitmap = new(4, 4, PixelFormat.Format24bppRgb);
            using MemoryStream plain = new();
            bitmap.Save(plain, ImageFormat.Png);
            byte[] png = plain.ToArray();

            byte[] type = Encoding.ASCII.GetBytes("tEXt");
            byte[] body = Encoding.ASCII.GetBytes(keyword + "\0" + text);
            byte[] typeAndBody = new byte[type.Length + body.Length];
            type.CopyTo(typeAndBody, 0);
            body.CopyTo(typeAndBody, type.Length);

            MemoryStream result = new();
            const int afterIhdr = 8 + 4 + 4 + 13 + 4;
            result.Write(png, 0, afterIhdr);
            result.Write(BigEndian((uint)body.Length), 0, 4);
            result.Write(typeAndBody, 0, typeAndBody.Length);
            result.Write(BigEndian(Crc32(typeAndBody)), 0, 4);
            result.Write(png, afterIhdr, png.Length - afterIhdr);
            result.Position = 0;
            return result;
        }

        // As nornir tile_gains.stamp_gain_png writes it (json.dumps, sort_keys=True) for step 120, offset 30, gain 1.0375.
        private const string StampedChunk =
            "{\"bits\": 8, \"effective_offset\": 86.74698795180723, \"effective_step\": 115.66265060240964, \"gain\": 1.0375, " +
            "\"k\": 3.0, \"offset\": 30, \"sigma\": 40.0, \"sigma_method\": \"mad\", \"source_dtype\": \"uint16\", \"step\": 120, \"version\": 1}";

        [TestMethod]
        public void ReadsTheChunkAndLeavesTheStreamReadyToDecode()
        {
            using MemoryStream stream = PngWithText("nornir_crush", StampedChunk);

            TileCrushChunk chunk = PngCrushChunk.TryRead(stream)!;
            Assert.AreEqual(new TileCrushChunk(1.0375, 120, 30, 115.66265060240964, 86.74698795180723), chunk);
            Assert.AreEqual(0, stream.Position, "the stream is back where it started");

            using Bitmap decoded = new(stream);
            Assert.AreEqual(4, decoded.Width);
        }

        [TestMethod]
        public void TileDecodeCarriesTheChunk()
        {
            using MemoryStream stream = PngWithText("nornir_crush", "{\"gain\": 0.5}");

            TextureData data = TextureReaderV2.TextureDataFromStream(stream);

            Assert.AreEqual(0.5, data.crushChunk!.Gain);
            Assert.AreEqual(16, data.pixelBytes.Length);
        }

        [TestMethod]
        public void NoChunkForAnOrdinaryPngAnotherKeywordOrNotAPng()
        {
            using (MemoryStream plain = new())
            {
                using Bitmap bitmap = new(2, 2, PixelFormat.Format24bppRgb);
                bitmap.Save(plain, ImageFormat.Png);
                plain.Position = 0;
                Assert.IsNull(PngCrushChunk.TryRead(plain), "an ordinary PNG");
            }

            using (MemoryStream other = PngWithText("Comment", "{\"gain\": 2}"))
                Assert.IsNull(PngCrushChunk.TryRead(other), "another keyword");

            using (MemoryStream notPng = new([1, 2, 3, 4, 5, 6, 7, 8, 9, 10]))
                Assert.IsNull(PngCrushChunk.TryRead(notPng), "not a PNG");
        }

        [TestMethod]
        public void AChunkWithoutGainHasTheTilesQuantaOnly()
        {
            using MemoryStream noGain = PngWithText("nornir_crush", "{\"step\": 7.5, \"offset\": 1012.25}");

            Assert.AreEqual(new TileCrushChunk(Step: 7.5, Offset: 1012.25), PngCrushChunk.TryRead(noGain), "a pyramid tile before TileGains ran");
        }

        [TestMethod]
        public void ParsesNumberFormsPythonWrites()
        {
            Assert.AreEqual(1.0, PngCrushChunk.Parse("{\"gain\": 1}").Gain);
            Assert.AreEqual(0.0125, PngCrushChunk.Parse("{\"gain\":1.25e-2}").Gain!.Value, 1e-12);
            Assert.AreEqual(new TileCrushChunk(1.5, EffectiveStep: 80), PngCrushChunk.Parse("{\"a\": 3, \"gain\":   1.5 , \"effective_step\": 80}"));
            Assert.IsNull(PngCrushChunk.Parse("{\"effective_gain\": 2}").Gain, "a longer key is not the gain");
        }

        [TestMethod]
        public void AMalformedChunkGivesNoUsableNumbers()
        {
            Assert.AreEqual(new TileCrushChunk(), PngCrushChunk.Parse("not json at all"));
            Assert.AreEqual(new TileCrushChunk(), PngCrushChunk.Parse("{\"gain\": NaN, \"effective_step\": Infinity, \"step\": \"120\"}"));
            Assert.AreEqual(new TileCrushChunk(Step: 120), PngCrushChunk.Parse("{\"step\": 120, \"offset\": --}"));
            Assert.IsNull(new TileCrushChunk(Step: 120).Counts(), "a step without an offset says nothing about the counts");
            Assert.IsNull(new TileCrushChunk(Gain: 2, EffectiveStep: 60).Counts(), "half an effective pair is not used");
        }
    }
}
