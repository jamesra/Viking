using BitMiracle.LibTiff.Classic;
using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;

namespace Viking.Common
{
    /// <summary>
    /// The rendered tiles of a capture that is saved as one image, kept as raw BGRA files in a temporary folder beside the
    /// image until <see cref="TiledTiffWriter"/> or <see cref="StreamingPngWriter"/> has written it. Only a few rows are in
    /// memory at a time, so a capture of any size fits; the folder needs the image's uncompressed size (4 bytes a pixel) on
    /// disk while the capture runs. Dispose deletes the folder.
    /// </summary>
    public sealed class CaptureTileSpool : IDisposable
    {
        private readonly FrameExportPlan plan;
        private readonly string folder;
        private readonly Dictionary<(int Col, int Row), FileStream> open = [];

        /// <summary>Creates the temporary folder <c>&lt;name&gt;.capture-tmp-&lt;id&gt;</c> beside <paramref name="filename"/>.</summary>
        public CaptureTileSpool(string filename, FrameExportPlan plan)
        {
            this.plan = plan;
            folder = Path.Combine(Path.GetDirectoryName(filename) ?? "",
                Path.GetFileNameWithoutExtension(filename) + ".capture-tmp-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(folder);
        }

        /// <summary>Width of the whole image in pixels.</summary>
        public int Width => plan.FinalImageWidth;
        /// <summary>Height of the whole image in pixels.</summary>
        public int Height => plan.FinalImageHeight;

        private int TileBytes => plan.CapturedTileSizeX * plan.CapturedTileSizeY * 4;

        private string TilePath(int col, int row) => Path.Combine(folder, $"c{col}r{row}.bgra");

        /// <summary>Stores tile (<paramref name="col"/>, <paramref name="row"/>) of the plan; row 0 is the bottom of the image, as in <see cref="FrameExportPlan.TileCenter"/>.</summary>
        public void WriteTile(int col, int row, byte[] bgra)
        {
            if (bgra.Length != TileBytes)
                throw new ArgumentException($"Tile has {bgra.Length} bytes, expected {TileBytes}", nameof(bgra));
            File.WriteAllBytes(TilePath(col, row), bgra);
        }

        /// <summary>Replaces a stored tile with <paramref name="change"/> of its bytes (the scale bar is stamped this way).</summary>
        public void UpdateTile(int col, int row, Func<byte[], byte[]> change)
        {
            CloseAll();
            string path = TilePath(col, row);
            WriteTile(col, row, change(File.ReadAllBytes(path)));
        }

        /// <summary>
        /// Copies <paramref name="count"/> pixels of image row <paramref name="y"/> (row 0 is the top), from column <paramref name="x"/>,
        /// to <paramref name="bgra"/> at <paramref name="offset"/>, in 32-bit BGRA (the byte order of <c>Format32bppArgb</c>).
        /// </summary>
        public void ReadRow(int y, int x, int count, byte[] bgra, int offset)
        {
            int tileW = plan.CapturedTileSizeX;
            int tileH = plan.CapturedTileSizeY;
            int bandFromTop = y / tileH;
            int row = plan.NumTilesY - 1 - bandFromTop;
            int line = y % tileH;
            CloseBandsAbove(bandFromTop - 1);

            while (count > 0)
            {
                int col = x / tileW;
                int within = x % tileW;
                int n = Math.Min(count, tileW - within);
                FileStream stream = Open(col, row);
                stream.Position = (((long)line * tileW) + within) * 4;
                ReadFully(stream, bgra, offset, n * 4);
                x += n;
                offset += n * 4;
                count -= n;
            }
        }

        private FileStream Open(int col, int row)
        {
            if (!open.TryGetValue((col, row), out FileStream? stream))
            {
                stream = new FileStream(TilePath(col, row), FileMode.Open, FileAccess.Read, FileShare.Read, 1 << 16);
                open[(col, row)] = stream;
            }

            return stream;
        }

        /// <summary>Rows are read top to bottom, so tiles of bands above <paramref name="bandFromTop"/> are not needed again.</summary>
        private void CloseBandsAbove(int bandFromTop)
        {
            int lowestRowKept = plan.NumTilesY - 1 - bandFromTop;
            List<(int, int)> done = [];
            foreach (KeyValuePair<(int Col, int Row), FileStream> entry in open)
            {
                if (entry.Key.Row > lowestRowKept)
                {
                    entry.Value.Dispose();
                    done.Add(entry.Key);
                }
            }

            foreach ((int, int) key in done)
                open.Remove(key);
        }

        private void CloseAll()
        {
            foreach (FileStream stream in open.Values)
                stream.Dispose();
            open.Clear();
        }

        private static void ReadFully(Stream stream, byte[] buffer, int offset, int count)
        {
            while (count > 0)
            {
                int read = stream.Read(buffer, offset, count);
                if (read == 0)
                    throw new EndOfStreamException("Capture tile file is shorter than its tile");
                offset += read;
                count -= read;
            }
        }

        public void Dispose()
        {
            CloseAll();
            try
            {
                if (Directory.Exists(folder))
                    Directory.Delete(folder, recursive: true);
            }
            catch (IOException e)
            {
                System.Diagnostics.Trace.WriteLine("Could not delete the capture's temporary folder " + folder + ": " + e.Message, "Capture");
            }
        }
    }

    /// <summary>Converts a capture's pixel size to the resolution stored in a single image.</summary>
    public static class CaptureResolution
    {
        /// <summary>
        /// Image pixels per metre for a volume pixel of <paramref name="volumePixelSize"/> at <paramref name="downsample"/>, or
        /// null when the scale is unknown or its unit is not a length Viking knows (nm, µm/um, mm, cm, m).
        /// </summary>
        public static double? PixelsPerMetre((double Length, string Unit)? volumePixelSize, double downsample)
        {
            if (volumePixelSize is not { } size || size.Length <= 0 || downsample <= 0)
                return null;

            double? metres = size.Unit?.Trim() switch
            {
                "nm" => 1e-9,
                "µm" or "um" or "μm" => 1e-6,
                "mm" => 1e-3,
                "cm" => 1e-2,
                "m" => 1.0,
                _ => null,
            };

            return metres is { } m ? 1.0 / (size.Length * downsample * m) : null;
        }
    }

    /// <summary>
    /// Writes an image of any size as one TIFF of 512-pixel tiles, 8-bit RGB, Deflate compressed (lossless). Fiji/ImageJ,
    /// QuPath, napari and Python's tifffile read only the tiles they show. Uses BigTIFF (64-bit offsets) only when the
    /// image could pass the 4 GB limit of a classic TIFF, so smaller files open in more programs. Alpha is dropped.
    /// </summary>
    public static class TiledTiffWriter
    {
        public const int TileSide = 512;

        /// <summary>Uncompressed size above which BigTIFF is used.</summary>
        public const long ClassicTiffMaxBytes = 3_500_000_000;

        /// <param name="forceBigTiff">Writes BigTIFF whatever the size (tests).</param>
        public static void Write(string path, CaptureTileSpool source, double? pixelsPerMetre, bool forceBigTiff = false)
        {
            bool bigTiff = forceBigTiff || (long)source.Width * source.Height * 3 > ClassicTiffMaxBytes;
            using Tiff tiff = Tiff.Open(path, bigTiff ? "w8" : "w") ?? throw new IOException("Could not create " + path);

            tiff.SetField(TiffTag.IMAGEWIDTH, source.Width);
            tiff.SetField(TiffTag.IMAGELENGTH, source.Height);
            tiff.SetField(TiffTag.SAMPLESPERPIXEL, 3);
            tiff.SetField(TiffTag.BITSPERSAMPLE, 8);
            tiff.SetField(TiffTag.PHOTOMETRIC, Photometric.RGB);
            tiff.SetField(TiffTag.PLANARCONFIG, PlanarConfig.CONTIG);
            tiff.SetField(TiffTag.ORIENTATION, Orientation.TOPLEFT);
            tiff.SetField(TiffTag.COMPRESSION, Compression.ADOBE_DEFLATE);
            tiff.SetField(TiffTag.PREDICTOR, Predictor.HORIZONTAL);
            tiff.SetField(TiffTag.TILEWIDTH, TileSide);
            tiff.SetField(TiffTag.TILELENGTH, TileSide);
            tiff.SetField(TiffTag.SOFTWARE, "Viking");
            if (pixelsPerMetre is { } ppm)
            {
                tiff.SetField(TiffTag.XRESOLUTION, ppm / 100.0);
                tiff.SetField(TiffTag.YRESOLUTION, ppm / 100.0);
                tiff.SetField(TiffTag.RESOLUTIONUNIT, ResUnit.CENTIMETER);
            }

            byte[] row = new byte[TileSide * 4];
            byte[] tile = new byte[TileSide * TileSide * 3];
            for (int y0 = 0; y0 < source.Height; y0 += TileSide)
            {
                int rows = Math.Min(TileSide, source.Height - y0);
                for (int x0 = 0; x0 < source.Width; x0 += TileSide)
                {
                    int cols = Math.Min(TileSide, source.Width - x0);
                    Array.Clear(tile, 0, tile.Length);
                    for (int r = 0; r < rows; r++)
                    {
                        source.ReadRow(y0 + r, x0, cols, row, 0);
                        int o = r * TileSide * 3;
                        for (int c = 0; c < cols; c++)
                        {
                            tile[o + (c * 3)] = row[(c * 4) + 2];
                            tile[o + (c * 3) + 1] = row[(c * 4) + 1];
                            tile[o + (c * 3) + 2] = row[c * 4];
                        }
                    }

                    if (tiff.WriteTile(tile, x0, y0, 0, 0) < 0)
                        throw new IOException($"Could not write the tile at {x0}, {y0} of " + path);
                }
            }
        }
    }

    /// <summary>
    /// Writes an image of any size as one 8-bit RGB PNG, row by row, so only one row is in memory. Alpha is dropped. Very
    /// large PNGs are slow to open, since PNG is not tiled; TIFF suits those better.
    /// </summary>
    /// <summary>The 8-byte signature every PNG file starts with (PNG specification, section 5.2).</summary>
    public static class PngSignature
    {
        /// <summary>Length of the signature; the first chunk (IHDR) starts right after it.</summary>
        public const int Length = 8;

        internal static readonly byte[] Bytes = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

        /// <summary>True when the first <paramref name="count"/> bytes of <paramref name="data"/> match the signature's.</summary>
        public static bool IsPrefixOf(byte[] data, int count = Length)
        {
            if (data is null || data.Length < count)
                return false;

            for (int i = 0; i < count; i++)
            {
                if (data[i] != Bytes[i])
                    return false;
            }

            return true;
        }
    }

    public static class StreamingPngWriter
    {

        public static void Write(string path, CaptureTileSpool source, double? pixelsPerMetre)
        {
            using FileStream file = new(path, FileMode.Create, FileAccess.Write, FileShare.None, 1 << 16);
            file.Write(PngSignature.Bytes, 0, PngSignature.Length);

            byte[] header = new byte[13];
            PutUInt32(header, 0, (uint)source.Width);
            PutUInt32(header, 4, (uint)source.Height);
            header[8] = 8;  // bits per sample
            header[9] = 2;  // RGB
            WriteChunk(file, "IHDR", header, header.Length);

            if (pixelsPerMetre is { } ppm)
            {
                byte[] phys = new byte[9];
                uint value = (uint)Math.Round(ppm);
                PutUInt32(phys, 0, value);
                PutUInt32(phys, 4, value);
                phys[8] = 1; // unit: metre
                WriteChunk(file, "pHYs", phys, phys.Length);
            }

            using (IdatStream idat = new(file))
            {
                idat.Write([0x78, 0x9C], 0, 2); // zlib header: deflate, default compression
                Adler32 adler = new();
                byte[] bgra = new byte[source.Width * 4];
                byte[] line = new byte[1 + (source.Width * 3)];
                using (DeflateStream deflate = new(idat, CompressionLevel.Optimal, leaveOpen: true))
                {
                    for (int y = 0; y < source.Height; y++)
                    {
                        source.ReadRow(y, 0, source.Width, bgra, 0);
                        line[0] = 1; // filter Sub: each byte minus the same byte of the pixel to its left
                        for (int x = 0; x < source.Width; x++)
                        {
                            int o = 1 + (x * 3);
                            byte red = bgra[(x * 4) + 2], green = bgra[(x * 4) + 1], blue = bgra[x * 4];
                            if (x == 0)
                            {
                                line[o] = red; line[o + 1] = green; line[o + 2] = blue;
                            }
                            else
                            {
                                line[o] = (byte)(red - bgra[(x * 4) - 2]);
                                line[o + 1] = (byte)(green - bgra[(x * 4) - 3]);
                                line[o + 2] = (byte)(blue - bgra[(x * 4) - 4]);
                            }
                        }

                        adler.Update(line, line.Length);
                        deflate.Write(line, 0, line.Length);
                    }
                }

                byte[] checksum = new byte[4];
                PutUInt32(checksum, 0, adler.Value);
                idat.Write(checksum, 0, 4);
            }

            WriteChunk(file, "IEND", [], 0);
        }

        private static void PutUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value >> 24);
            buffer[offset + 1] = (byte)(value >> 16);
            buffer[offset + 2] = (byte)(value >> 8);
            buffer[offset + 3] = (byte)value;
        }

        private static void WriteChunk(Stream output, string type, byte[] data, int length)
        {
            byte[] lengthBytes = new byte[4];
            PutUInt32(lengthBytes, 0, (uint)length);
            output.Write(lengthBytes, 0, 4);
            byte[] typeBytes = System.Text.Encoding.ASCII.GetBytes(type);
            output.Write(typeBytes, 0, 4);
            output.Write(data, 0, length);
            uint crc = Crc32.Update(Crc32.Update(0xFFFFFFFF, typeBytes, 4), data, length) ^ 0xFFFFFFFF;
            byte[] crcBytes = new byte[4];
            PutUInt32(crcBytes, 0, crc);
            output.Write(crcBytes, 0, 4);
        }

        /// <summary>Cuts the zlib stream into IDAT chunks of up to 1 MB as it is written.</summary>
        private sealed class IdatStream(Stream output) : Stream
        {
            private const int ChunkSize = 1 << 20;
            private readonly byte[] buffer = new byte[ChunkSize];
            private int used;

            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => throw new NotSupportedException();
            public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] b, int o, int c) => throw new NotSupportedException();
            public override long Seek(long o, SeekOrigin s) => throw new NotSupportedException();
            public override void SetLength(long v) => throw new NotSupportedException();

            public override void Write(byte[] data, int offset, int count)
            {
                while (count > 0)
                {
                    int n = Math.Min(count, ChunkSize - used);
                    Buffer.BlockCopy(data, offset, buffer, used, n);
                    used += n;
                    offset += n;
                    count -= n;
                    if (used == ChunkSize)
                        Emit();
                }
            }

            private void Emit()
            {
                if (used == 0)
                    return;
                WriteChunk(output, "IDAT", buffer, used);
                used = 0;
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                    Emit();
                base.Dispose(disposing);
            }
        }

        private sealed class Adler32
        {
            private uint a = 1, b;

            public uint Value => (b << 16) | a;

            public void Update(byte[] data, int length)
            {
                int i = 0;
                while (i < length)
                {
                    int n = Math.Min(length - i, 5552); // the largest run without a uint overflow
                    for (int end = i + n; i < end; i++)
                    {
                        a += data[i];
                        b += a;
                    }

                    a %= 65521;
                    b %= 65521;
                }
            }
        }

        private static class Crc32
        {
            private static readonly uint[] Table = BuildTable();

            private static uint[] BuildTable()
            {
                uint[] table = new uint[256];
                for (uint n = 0; n < 256; n++)
                {
                    uint c = n;
                    for (int k = 0; k < 8; k++)
                        c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1;
                    table[n] = c;
                }

                return table;
            }

            public static uint Update(uint crc, byte[] data, int length)
            {
                for (int i = 0; i < length; i++)
                    crc = Table[(crc ^ data[i]) & 0xFF] ^ (crc >> 8);
                return crc;
            }
        }
    }
}
