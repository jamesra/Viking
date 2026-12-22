using Google.Protobuf;
using System;
using SegmentationServiceTypes = Viking.gRPC.SegmentationServiceTypes.V1;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// One decoded island as a reduced-size soft field plus where it sits on the request's tile grid.
    /// </summary>
    /// <param name="Data">
    /// Soft bytes, 0–255, with <see cref="SegmentationMaskPolygonizer.SoftMaskIsoLevel"/> as the object boundary.
    /// Smoothed for tracing. Null when the segment carried nothing decodable.
    /// </param>
    /// <param name="Width">Samples across.</param>
    /// <param name="Height">Samples down.</param>
    /// <param name="Scale">Grid pixels per sample: 4 for SAM2's native logit grid.</param>
    /// <param name="X">
    /// Grid-space pixel index X (at the grid's downsample, X right) of the top-left pixel of sample (0, 0):
    /// <see cref="SegmentationServiceTypes.SegmentResult.LogitsOrigin"/>.
    /// </param>
    /// <param name="Y">
    /// Grid-space pixel index Y (Y up) of that pixel; pixel y covers [y, y + 1), so the field's top edge is Y + 1 and row j
    /// lies below it.
    /// </param>
    /// <param name="ServerData">
    /// The same grid as <paramref name="Data"/> with the logits exactly as the server sent them (no smoothing), so the
    /// mask overlay shows the server's mask.
    /// </param>
    /// <param name="Threshold">
    /// The mask threshold, in logits, the soft bytes are centred on: 127.5 is this logit. NaN when nothing was decoded.
    /// </param>
    internal sealed record SegmentField(
        byte[]? Data,
        int Width,
        int Height,
        int Scale,
        int X,
        int Y,
        byte[]? ServerData = null,
        double Threshold = double.NaN)
    {
        /// <summary>Width of the field in grid pixels.</summary>
        public int PixelWidth => Width * Scale;

        /// <summary>Height of the field in grid pixels.</summary>
        public int PixelHeight => Height * Scale;
    }

    /// <summary>
    /// One island's raw logits on its own grid, placed as <see cref="SegmentField"/> is.
    /// </summary>
    /// <param name="Values">Row-major logits, row 0 at the top.</param>
    /// <param name="Width">Samples across.</param>
    /// <param name="Height">Samples down.</param>
    /// <param name="Scale">Grid pixels per sample.</param>
    /// <param name="X">Grid pixel column of the top-left pixel of sample (0, 0).</param>
    /// <param name="Y">Grid pixel row (Y up) of that pixel.</param>
    internal sealed record SegmentLogits(float[] Values, int Width, int Height, int Scale, int X, int Y)
    {
        /// <summary>
        /// The logit of the sample whose footprint holds world point (<paramref name="worldX"/>, <paramref name="worldY"/>) at
        /// <paramref name="downsample"/>, or null outside the grid.
        /// </summary>
        public float? At(double worldX, double worldY, int downsample)
        {
            double gridX = worldX / downsample;
            double gridY = worldY / downsample;
            int column = (int)Math.Floor((gridX - X) / Scale);
            int row = (int)Math.Floor((Y + 1 - gridY) / Scale);
            if (column < 0 || row < 0 || column >= Width || row >= Height)
                return null;

            return Values[(row * Width) + column];
        }
    }

    /// <summary>
    /// Turns the raw SAM2 logits of a <see cref="SegmentationServiceTypes.SegmentResult"/> into the soft byte field the rest of the
    /// segmentation code traces, without upscaling.
    /// </summary>
    /// <remarks>
    /// The logits stay at SAM2's native resolution (four image pixels per sample). Marching squares runs on them
    /// there, so each ring vertex sits where the logit really crosses the iso level, and the world transform that
    /// follows is what scales the ring up. A byte is <c>127.5 + (logit - iso) * <see cref="SoftBytesPerLogit"/></c>,
    /// clamped: the boundary stays at 127.5 and the slope is linear around it, so linear interpolation between two
    /// bytes finds the same crossing as interpolating the logits.
    /// </remarks>
    internal static class SegmentationLogitField
    {
        /// <summary>
        /// Bytes per logit. Plus or minus six logits, a confident SAM2 answer, spans the whole byte range.
        /// </summary>
        public const float SoftBytesPerLogit = 21.25f;

        /// <summary>
        /// Standard deviation, in logit samples (four pixels each), of the smoothing applied before the field is
        /// traced. SAM2's logits hover around the threshold along an edge, so contouring them raw leaves one-sample
        /// holes and islands (63 and 80 in one real capture, none deeper than 0.5 logit) and a zigzag one sample
        /// long. 0.75 removed 97% of them in captures while moving the inside area by about 2%, but it moved the
        /// contour outward by a quarter pixel and split thin necks in 2 of 40 captures; 0.5 split none. The value
        /// in use is the <c>SegmentationSmoothingSigma</c> preference; this is its default.
        /// </summary>
        public const double DefaultSmoothingSigma = 0.5;

        /// <summary>
        /// Logits of slack when a threshold is compared with a growth threshold. The server sends <c>growth_threshold</c> as a
        /// <c>float</c> and the preference it came from is a <c>double</c>, so asking again at the very threshold the field was
        /// grown at can land a few ulps (about 1e-7 at the usual magnitudes) below it. 1e-4 absorbs that and equals the dead
        /// band of the <c>SegmentationMaskThreshold</c> setter, which treats a smaller change as no change.
        /// </summary>
        public const double GrowthThresholdTolerance = Viking.Common.MathUtils.SettingChangeTolerance;

        /// <summary>
        /// Two mask thresholds (logits) closer than this are the same threshold, so a decoded or cached answer is reused.
        /// PROVISIONAL: no recorded source; far below <see cref="GrowthThresholdTolerance"/>, so it only absorbs rounding.
        /// </summary>
        internal const double ThresholdMatchTolerance = 1e-6;

        /// <summary>
        /// Gaussian kernel half-width in standard deviations: ±3σ holds 99.7% of the kernel's weight, so the truncated
        /// tail changes a smoothed logit by well under 1%.
        /// </summary>
        private const int GaussianKernelRadiusSigmas = 3;

        /// <summary>
        /// True when a field grown down to <paramref name="growthThreshold"/> can be drawn at <paramref name="threshold"/>
        /// without asking the server again: <paramref name="threshold"/> is the growth threshold or higher, within
        /// <see cref="GrowthThresholdTolerance"/>. Callers decide first whether they have a growth threshold at all; NaN gives false.
        /// </summary>
        internal static bool AnswersGrowthThreshold(double growthThreshold, double threshold) =>
            threshold >= growthThreshold - GrowthThresholdTolerance;

        /// <summary>
        /// True when <paramref name="segment"/> carries logits that match its declared size.
        /// </summary>
        public static bool HasLogits(SegmentationServiceTypes.SegmentResult segment) =>
            segment.LogitsSize is { Width: > 0, Height: > 0 } size &&
            segment.LogitsOrigin is not null &&
            segment.Logits.Length == 2L * size.Width * size.Height;

        /// <summary>
        /// Grid pixels per logit sample for <paramref name="segment"/>, 1 when it has no logits.
        /// </summary>
        public static int PixelScale(SegmentationServiceTypes.SegmentResult segment) =>
            HasLogits(segment) && segment.LogitsScale >= 1f ? (int)Math.Round(segment.LogitsScale) : 1;

        /// <summary>
        /// The segment's logits as a soft byte field at their own resolution, or null data when it has none.
        /// </summary>
        /// <param name="segment">One island of a response.</param>
        /// <param name="iso">The logit the server thresholded at; it becomes the boundary at byte 127.5.</param>
        /// <param name="sigma">Smoothing, in logit samples, applied to the traced field; 0 or less leaves it as sent.</param>
        public static SegmentField Decode(SegmentationServiceTypes.SegmentResult segment, double iso, double sigma = DefaultSmoothingSigma)
        {
            if (!HasLogits(segment))
                return new SegmentField(null, 0, 0, 1, 0, 0);

            int width = segment.LogitsSize.Width;
            int height = segment.LogitsSize.Height;
            float[] logits = DecodeHalf(segment.Logits, width * height);

            byte[] server = new byte[logits.Length];
            for (int i = 0; i < server.Length; i++)
                server[i] = ToSoftByte(logits[i], iso);

            float[] smoothed = Smooth(logits, width, height, sigma);
            byte[] soft = ReferenceEquals(smoothed, logits) ? server : new byte[logits.Length];
            if (!ReferenceEquals(soft, server))
            {
                for (int i = 0; i < soft.Length; i++)
                    soft[i] = ToSoftByte(smoothed[i], iso);
            }

            return new SegmentField(soft, width, height, PixelScale(segment), segment.LogitsOrigin.X, segment.LogitsOrigin.Y, server, iso);
        }

        /// <summary>
        /// The segment's logits as sent, as floats on their own grid (no smoothing, no threshold), for a caller that compares
        /// the logits of two runs (overlap settling, <c>OverlapLogitAssignment</c>). Null when the segment has none.
        /// </summary>
        public static SegmentLogits? DecodeLogits(SegmentationServiceTypes.SegmentResult segment)
        {
            if (!HasLogits(segment))
                return null;

            int width = segment.LogitsSize.Width;
            int height = segment.LogitsSize.Height;
            float[] logits = DecodeHalf(segment.Logits, width * height);

            return new SegmentLogits(logits, width, height, PixelScale(segment), segment.LogitsOrigin.X, segment.LogitsOrigin.Y);
        }

        /// <summary>
        /// <paramref name="soft"/>, soft bytes centred on <paramref name="fromIso"/>, re-centred on <paramref name="toIso"/>:
        /// a byte is linear in the logit, so moving the threshold up by d logits moves every byte down by
        /// d * <see cref="SoftBytesPerLogit"/>. Exact while the move stays within the six logits a byte spans either side of
        /// its centre; a byte already at 0 or 255 stays there. Returns <paramref name="soft"/> itself when nothing moves.
        /// </summary>
        internal static byte[] Recentre(byte[] soft, double fromIso, double toIso)
        {
            if (soft is null || double.IsNaN(fromIso) || double.IsNaN(toIso) || Math.Abs(toIso - fromIso) < ThresholdMatchTolerance)
                return soft!;

            double offset = (fromIso - toIso) * SoftBytesPerLogit;
            byte[] moved = new byte[soft.Length];
            for (int i = 0; i < soft.Length; i++)
            {
                byte value = soft[i];
                if (value == 0 || value == 255)
                {
                    moved[i] = value;
                    continue;
                }

                double shifted = value + offset;
                moved[i] = shifted <= 0 ? (byte)0 : shifted >= 255 ? (byte)255 : (byte)Math.Round(shifted);
            }

            return moved;
        }

        /// <summary>
        /// A separable Gaussian blur of a logit grid. Samples past the edge repeat the nearest one, so the crop's
        /// border of background samples stays background. A non-finite sample is treated as the lowest logit
        /// so it cannot spread. <paramref name="sigma"/> of 0 or less returns the input.
        /// </summary>
        internal static float[] Smooth(float[] logits, int width, int height, double sigma)
        {
            if (sigma <= 0 || width <= 0 || height <= 0 || logits.Length != width * height)
                return logits;

            int radius = Math.Max(1, (int)Math.Ceiling(GaussianKernelRadiusSigmas * sigma));
            float[] kernel = new float[(2 * radius) + 1];
            double total = 0;
            for (int i = -radius; i <= radius; i++)
            {
                double weight = Math.Exp(-(i * i) / (2 * sigma * sigma));
                kernel[i + radius] = (float)weight;
                total += weight;
            }

            for (int i = 0; i < kernel.Length; i++)
                kernel[i] = (float)(kernel[i] / total);

            float[] horizontal = new float[logits.Length];
            for (int y = 0; y < height; y++)
            {
                int row = y * width;
                for (int x = 0; x < width; x++)
                {
                    float sum = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int sx = Math.Min(width - 1, Math.Max(0, x + k));
                        float value = logits[row + sx];
                        sum += kernel[k + radius] * (float.IsNaN(value) ? AutoPolygonize.OverlapResolution.OverlapLogitAssignment.MissingLogit : value);
                    }

                    horizontal[row + x] = sum;
                }
            }

            float[] output = new float[logits.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    float sum = 0;
                    for (int k = -radius; k <= radius; k++)
                    {
                        int sy = Math.Min(height - 1, Math.Max(0, y + k));
                        sum += kernel[k + radius] * horizontal[(sy * width) + x];
                    }

                    output[(y * width) + x] = sum;
                }
            }

            return output;
        }

        /// <summary>
        /// One logit as a soft byte around <paramref name="iso"/>. A non-finite logit is background.
        /// </summary>
        internal static byte ToSoftByte(float logit, double iso)
        {
            if (float.IsNaN(logit))
                return 0;

            double value = 127.5 + ((logit - iso) * SoftBytesPerLogit);
            if (value <= 0)
                return 0;
            if (value >= 255)
                return 255;

            return (byte)Math.Round(value);
        }

        private static readonly float[] ExponentScale = BuildExponentScale();

        private static float[] BuildExponentScale()
        {
            float[] scale = new float[32];
            for (int exponent = 0; exponent < scale.Length; exponent++)
                scale[exponent] = (float)Math.Pow(2, exponent - 15);

            return scale;
        }

        /// <summary>
        /// The first <paramref name="count"/> little-endian half-precision values of <paramref name="bytes"/> as floats;
        /// the bytes must hold at least 2 x <paramref name="count"/> (<see cref="HasLogits"/> checks it for a segment).
        /// </summary>
        internal static float[] DecodeHalf(ByteString bytes, int count)
        {
            byte[] half = bytes.ToByteArray();
            float[] logits = new float[count];
            for (int i = 0; i < count; i++)
                logits[i] = HalfToSingle((ushort)(half[2 * i] | (half[(2 * i) + 1] << 8)));

            return logits;
        }

        /// <summary>
        /// IEEE 754 half-precision to single. .NET Framework has no <c>System.Half</c>.
        /// </summary>
        internal static float HalfToSingle(ushort bits)
        {
            int sign = (bits >> 15) & 1;
            int exponent = (bits >> 10) & 0x1F;
            int mantissa = bits & 0x3FF;
            float magnitude;
            if (exponent == 0)
                magnitude = mantissa / 1024f * ExponentScale[1];
            else if (exponent == 31)
                magnitude = mantissa == 0 ? float.PositiveInfinity : float.NaN;
            else
                magnitude = (1f + (mantissa / 1024f)) * ExponentScale[exponent];

            return sign == 1 ? -magnitude : magnitude;
        }

        /// <summary>Largest finite half-precision value.</summary>
        private const float HalfMax = 65504f;

        /// <summary>
        /// Single to IEEE 754 half-precision, rounded to nearest; NaN stays NaN and a magnitude beyond the half range is clamped
        /// to <see cref="HalfMax"/> rather than made infinite, so interpolating encoded logits never meets an infinity.
        /// </summary>
        internal static ushort SingleToHalf(float value)
        {
            if (float.IsNaN(value))
                return 0x7E00;

            int sign = value < 0 ? 0x8000 : 0;
            double magnitude = Math.Min(Math.Abs((double)value), HalfMax);

            // Subnormal: steps of 2^-24 below the smallest normal, 2^-14.
            if (magnitude < ExponentScale[1])
                return (ushort)(sign | (int)Math.Round(magnitude / ExponentScale[1] * 1024));

            int exponent = (int)Math.Floor(Math.Log(magnitude, 2));
            if (Math.Pow(2, exponent) > magnitude)
                exponent--;
            else if (Math.Pow(2, exponent + 1) <= magnitude)
                exponent++;

            int mantissa = (int)Math.Round(((magnitude / Math.Pow(2, exponent)) - 1) * 1024);
            if (mantissa == 1024)
            {
                mantissa = 0;
                exponent++;
            }

            if (exponent > 15)
                return (ushort)(sign | (30 << 10) | 0x3FF);

            return (ushort)(sign | ((exponent + 15) << 10) | mantissa);
        }
    }
}
