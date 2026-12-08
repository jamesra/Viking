#nullable enable

using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Viking.VolumeModel;

namespace Viking
{
    /// <summary>
    /// Reads the <c>nornir_crush</c> tEXt chunk Nornir writes in crushed PNG tiles: the tile's <c>gain</c>, the <c>step</c> and
    /// <c>offset</c> it was quantized with, and the gain-corrected <c>effective_step</c> and <c>effective_offset</c>
    /// (<see cref="TileCrushChunk"/>). The chunk is JSON from Python's <c>json.dumps</c>; only these number fields are read.
    /// </summary>
    internal static class PngCrushChunk
    {
        private const string Keyword = "nornir_crush";
        private const int MaxTextChunkBytes = 64 * 1024;
        private static readonly byte[] Signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        private static readonly Regex NumberField = new("\"(?<key>[A-Za-z_]+)\"\\s*:\\s*(?<value>[-+0-9.eE]+)", RegexOptions.Compiled | RegexOptions.CultureInvariant);

        /// <summary>
        /// The PNG's <c>nornir_crush</c> chunk, or null when the stream is not a PNG or has no such chunk. Leaves the stream where
        /// it started so the image can be decoded afterwards; a stream that cannot seek is not read.
        /// </summary>
        public static TileCrushChunk? TryRead(Stream stream)
        {
            if (!stream.CanSeek)
                return null;

            long start = stream.Position;
            try
            {
                return Read(stream);
            }
            catch (Exception ex) when (ex is IOException or EndOfStreamException or ObjectDisposedException)
            {
                return null;
            }
            finally
            {
                stream.Position = start;
            }
        }

        private static TileCrushChunk? Read(Stream stream)
        {
            byte[] header = new byte[8];
            if (!ReadFully(stream, header, 8))
                return null;

            for (int i = 0; i < Signature.Length; i++)
            {
                if (header[i] != Signature[i])
                    return null;
            }

            // The chunk sits after IHDR, before the pixel data, so stop at the first IDAT.
            while (ReadFully(stream, header, 8))
            {
                long length = ((long)header[0] << 24) | ((long)header[1] << 16) | ((long)header[2] << 8) | header[3];
                string type = Encoding.ASCII.GetString(header, 4, 4);
                if (type is "IDAT" or "IEND")
                    return null;

                if (type == "tEXt" && length <= MaxTextChunkBytes)
                {
                    byte[] data = new byte[length];
                    if (!ReadFully(stream, data, (int)length))
                        return null;

                    stream.Seek(4, SeekOrigin.Current);
                    int separator = Array.IndexOf(data, (byte)0);
                    if (separator == Keyword.Length && Encoding.ASCII.GetString(data, 0, separator) == Keyword)
                        return Parse(Encoding.ASCII.GetString(data, separator + 1, data.Length - separator - 1));
                }
                else
                {
                    stream.Seek(length + 4, SeekOrigin.Current);
                }
            }

            return null;
        }

        /// <summary>
        /// The number fields of the chunk's JSON text. A field that is missing or not a number (including Python's <c>NaN</c> and
        /// <c>Infinity</c>) is null, so a malformed chunk gives an empty <see cref="TileCrushChunk"/> and the tile is drawn with
        /// VikingXML's quanta.
        /// </summary>
        internal static TileCrushChunk Parse(string json)
        {
            double? gain = null, step = null, offset = null, effectiveStep = null, effectiveOffset = null;
            foreach (Match match in NumberField.Matches(json))
            {
                if (!double.TryParse(match.Groups["value"].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value))
                    continue;

                switch (match.Groups["key"].Value)
                {
                    case "gain": gain = value; break;
                    case "step": step = value; break;
                    case "offset": offset = value; break;
                    case "effective_step": effectiveStep = value; break;
                    case "effective_offset": effectiveOffset = value; break;
                }
            }

            return new TileCrushChunk(gain, step, offset, effectiveStep, effectiveOffset);
        }

        private static bool ReadFully(Stream stream, byte[] buffer, int count)
        {
            int read = 0;
            while (read < count)
            {
                int n = stream.Read(buffer, read, count - read);
                if (n <= 0)
                    return false;

                read += n;
            }

            return true;
        }
    }
}
