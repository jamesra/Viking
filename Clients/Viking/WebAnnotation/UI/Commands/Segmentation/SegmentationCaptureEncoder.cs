using Microsoft.Xna.Framework;
using System;
using System.Diagnostics;
using System.IO;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// Encodes viewport captures for SAM2: 1–99 percentile luminance stretch, then
    /// an 8-bit greyscale PNG for single-channel views (RGBA PNG when color).
    /// Debug builds also write the exact upload bytes to %TEMP%\VikingSegmentation.
    /// </summary>
    internal static class SegmentationCaptureEncoder
    {
        /// <summary>Inclusive low percentile used by the luminance stretch.</summary>
        internal const int LowPercentile = 1;

        /// <summary>Inclusive high percentile used by the luminance stretch.</summary>
        internal const int HighPercentile = 99;

        // Luma weights of ITU-R BT.601 (0.299, 0.587, 0.114) in 8-bit fixed point: each times 256, summing to 256, so
        // a right shift by LumaShift divides by 256.
        private const int LumaRed = 77;
        private const int LumaGreen = 150;
        private const int LumaBlue = 29;
        private const int LumaShift = 8;

        /// <summary>
        /// Age after which debug captures are deleted (debug builds only). PROVISIONAL: no recorded source; one day keeps a
        /// working session's captures for review. Settled by how long reviews of captures actually take.
        /// </summary>
        private static readonly TimeSpan CaptureRetention = TimeSpan.FromHours(24);

        public static string CaptureDirectory { get; } =
            Path.Combine(Path.GetTempPath(), "VikingSegmentation");

        public static string LatestCapturePath { get; } =
            Path.Combine(CaptureDirectory, "segmentation_capture_latest.png");

        /// <summary>
        /// Stretches luminance, then writes L8 greyscale PNG when <paramref name="grayscale"/> is true, otherwise RGB.
        /// Color overlays keep RGB so SAM2 sees the overlay channels.
        /// </summary>
        public static byte[] EncodeToPng(Color[] pixels, int width, int height, bool grayscale)
        {
            if (pixels is null)
                throw new ArgumentNullException(nameof(pixels));
            if (pixels.Length != width * height)
                throw new ArgumentException("Pixel count must equal width * height.");

            byte[] luma = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                luma[i] = grayscale ? pixels[i].R : Luminance(pixels[i]);

            (byte lo, byte hi) = ComputeStretchRange(luma);

            return grayscale
                ? EncodeGrayscalePng(luma, width, height, lo, hi)
                : EncodeRgbPng(pixels, width, height, lo, hi);
        }

        /// <summary>
        /// The luminance SAM2 receives for a capture: the same luma and percentile stretch as <see cref="EncodeToPng"/>.
        /// </summary>
        public static byte[] StretchedLuma(Color[] pixels, bool grayscale)
        {
            if (pixels is null)
                throw new ArgumentNullException(nameof(pixels));

            byte[] luma = new byte[pixels.Length];
            for (int i = 0; i < pixels.Length; i++)
                luma[i] = grayscale ? pixels[i].R : Luminance(pixels[i]);

            (byte lo, byte hi) = ComputeStretchRange(luma);
            for (int i = 0; i < luma.Length; i++)
                luma[i] = Stretch(luma[i], lo, hi);

            return luma;
        }

        /// <summary>
        /// Inclusive 1st/99th percentile of an 8-bit histogram. Flat images return the same lo/hi
        /// so <see cref="Stretch"/> leaves values unchanged.
        /// </summary>
        public static (byte lo, byte hi) ComputeStretchRange(byte[] values)
        {
            if (values is null || values.Length == 0)
                return (0, 255);

            int[] histogram = new int[256];
            for (int i = 0; i < values.Length; i++)
                histogram[values[i]]++;

            int lowCount = Math.Max(1, (int)Math.Ceiling(values.Length * (LowPercentile / 100.0)));
            int highCount = Math.Max(lowCount, (int)Math.Ceiling(values.Length * (HighPercentile / 100.0)));

            byte lo = PercentileFromHistogram(histogram, lowCount);
            byte hi = PercentileFromHistogram(histogram, highCount);
            if (hi <= lo)
            {
                lo = FirstOccupied(histogram);
                hi = LastOccupied(histogram);
            }

            return (lo, hi);
        }

        /// <summary>
        /// Maps <paramref name="value"/> from [lo, hi] onto 0–255. Unchanged when the range is empty.
        /// </summary>
        public static byte Stretch(byte value, byte lo, byte hi)
        {
            if (hi <= lo)
                return value;

            int scaled = (value - lo) * 255 / (hi - lo);
            if (scaled < 0)
                return 0;
            if (scaled > 255)
                return 255;
            return (byte)scaled;
        }

        /// <summary>
        /// Debug-only: writes latest.png plus a timestamped copy, then deletes captures older than 24 hours.
        /// <paramref name="label"/> (section, downsample, row, column of the tile) goes in the file name so a capture
        /// can be matched to a debug dump.
        /// Release builds return immediately so %TEMP% is not filled in production.
        /// </summary>
        public static void SaveCaptureForReview(byte[] pngData, int width, int height, string? label = null)
        {
            if (pngData is null || pngData.Length == 0)
                return;

            try
            {
#if !DEBUG
                return;
#else
                // Tiles are captured concurrently (several requests and the prefetch at once): one writer at a time,
                // or two captures write latest.png together and delete each other's old files.
                lock (CaptureSaveGate)
                {
                    Directory.CreateDirectory(CaptureDirectory);
                    DeleteCapturesOlderThan(CaptureRetention);
                    File.WriteAllBytes(LatestCapturePath, pngData);
                    Debug.WriteLine($"[SegmentationProfile] Saved capture for review: {LatestCapturePath}");

                    string stamped = Path.Combine(
                        CaptureDirectory,
                        $"segmentation_capture_{DateTime.Now:yyyyMMdd_HHmmss}{(string.IsNullOrEmpty(label) ? string.Empty : "_" + label)}_{width}x{height}.png");
                    File.WriteAllBytes(stamped, pngData);
                }
#endif
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Failed to save captured image to disk: {ex.Message}");
            }
        }

        /// <summary>Serialises <see cref="SaveCaptureForReview"/>; debug builds only write captures.</summary>
        private static readonly object CaptureSaveGate = new();

        /// <summary>
        /// Deletes timestamped review PNGs older than <paramref name="age"/>. latest.png is included if it matches the pattern.
        /// </summary>
        private static void DeleteCapturesOlderThan(TimeSpan age)
        {
            if (!Directory.Exists(CaptureDirectory))
                return;

            DateTime cutoff = DateTime.Now - age;
            foreach (string path in Directory.EnumerateFiles(CaptureDirectory, "segmentation_capture_*.png"))
            {
                try
                {
                    if (File.GetLastWriteTime(path) < cutoff)
                        File.Delete(path);
                }
                catch (Exception ex)
                {
                    Debug.WriteLine($"Failed to delete old capture {path}: {ex.Message}");
                }
            }
        }

        // PNG stays lossless, so the server's pixel-keyed embedding cache still matches. A lossy format (JPEG or WebP at
        // quality 90 is about 45% smaller) needs a mask-quality comparison first.
        private static byte[] EncodeGrayscalePng(byte[] luma, int width, int height, byte lo, byte hi)
        {
            byte[] pixels = new byte[luma.Length];
            for (int i = 0; i < luma.Length; i++)
                pixels[i] = Stretch(luma[i], lo, hi);

            return SegmentationPng.EncodeGray8(pixels, width, height);
        }

        private static byte[] EncodeRgbPng(Color[] source, int width, int height, byte lo, byte hi)
        {
            byte[] bgra = new byte[source.Length * 4];
            for (int i = 0, j = 0; i < source.Length; i++, j += 4)
            {
                bgra[j] = Stretch(source[i].B, lo, hi);
                bgra[j + 1] = Stretch(source[i].G, lo, hi);
                bgra[j + 2] = Stretch(source[i].R, lo, hi);
                bgra[j + 3] = source[i].A;
            }

            return SegmentationPng.EncodeBgra32(bgra, width, height);
        }

        private static byte Luminance(Color color)
            => (byte)((color.R * LumaRed + color.G * LumaGreen + color.B * LumaBlue) >> LumaShift);

        private static byte PercentileFromHistogram(int[] histogram, int targetCount)
        {
            int running = 0;
            for (int i = 0; i < histogram.Length; i++)
            {
                running += histogram[i];
                if (running >= targetCount)
                    return (byte)i;
            }

            return 255;
        }

        private static byte FirstOccupied(int[] histogram)
        {
            for (int i = 0; i < histogram.Length; i++)
            {
                if (histogram[i] > 0)
                    return (byte)i;
            }

            return 0;
        }

        private static byte LastOccupied(int[] histogram)
        {
            for (int i = histogram.Length - 1; i >= 0; i--)
            {
                if (histogram[i] > 0)
                    return (byte)i;
            }

            return 255;
        }
    }
}
