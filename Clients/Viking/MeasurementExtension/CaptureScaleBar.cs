#nullable enable

using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;

namespace MeasurementExtension
{
    /// <summary>
    /// The scale bar of a captured figure (Capture Screen, Export Frames; James, q000953, 2026-12-06): one black bar with its
    /// length in white inside it, sized for the whole image, on a transparent background. The capture either stamps it on the
    /// bottom-right image or saves it as its own file to place in a figure. Registered with
    /// <see cref="Viking.UI.State.CaptureScaleBar"/> by <see cref="Global"/>.
    /// </summary>
    public static class CaptureScaleBar
    {
        /// <summary>Bar height as a fraction of the image's height, with <see cref="MinimumBarHeight"/> as the floor.</summary>
        public const double BarHeightFraction = 0.025;

        /// <summary>Smallest bar height in image pixels, so its label stays readable in a small capture.</summary>
        public const int MinimumBarHeight = 14;

        /// <summary>Label line height as a fraction of the bar's height.</summary>
        public const double LabelHeightFraction = 0.8;

        /// <summary>
        /// The bar for an image <paramref name="imageWidth"/> by <paramref name="imageHeight"/> pixels, each
        /// <paramref name="downsample"/> volume pixels across; null when the volume's scale is unknown (no Scale element and
        /// no Set Scale) or the size is not positive. The caller disposes it.
        /// </summary>
        public static Bitmap? Create(int imageWidth, int imageHeight, double downsample)
        {
            if (!Global.ScaleKnown || imageWidth <= 0 || imageHeight <= 0 || !ScaleBarLayout.IsPositiveFinite(downsample))
                return null;

            int barHeight = Math.Max(MinimumBarHeight, (int)Math.Round(imageHeight * BarHeightFraction));
            using Font font = new(FontFamily.GenericSansSerif, (float)(barHeight * LabelHeightFraction), FontStyle.Bold, GraphicsUnit.Pixel);
            using Bitmap measure = new(1, 1);
            using Graphics measureGraphics = Graphics.FromImage(measure);

            if (!ScaleBarLayout.TryChooseBar(imageWidth, Global.UnitsPerPixel * downsample, Global.UnitOfMeasure,
                    text => measureGraphics.MeasureString(text, font).Width,
                    MeasureOverlay.MeasureBarWidthScreenTargetFraction, MeasureOverlay.MeasureBarWidthScreenMinimumFraction,
                    MeasureOverlay.MeasureBarWidthScreenMaximumFraction, MeasureOverlay.LabelToBarMinimumRatio,
                    out _, out double barWidth, out string label))
                return null;

            int width = Math.Max(1, (int)Math.Round(barWidth));
            Bitmap bar = new(width, barHeight, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            using Graphics g = Graphics.FromImage(bar);
            g.Clear(Color.Transparent);
            g.FillRectangle(Brushes.Black, 0, 0, width, barHeight);
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            using StringFormat centred = new() { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(label, font, Brushes.White, new RectangleF(0, 0, width, barHeight), centred);
            return bar;
        }
    }
}
