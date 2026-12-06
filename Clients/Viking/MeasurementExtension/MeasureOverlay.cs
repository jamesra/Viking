using Geometry;
using Microsoft.Xna.Framework.Graphics;
using SIMeasurement;
using System;
using Viking.UI.Controls;
using VikingXNA;
using VikingXNAGraphics;

namespace MeasurementExtension
{
    [Viking.Common.SectionOverlay("Scale Bar")]
    public class MeasureOverlay : Viking.Common.ISectionOverlayExtension
    {
        /// <summary>Copies the scale-bar preference from the previous version before the first read.</summary>
        static MeasureOverlay() => Measurement.Properties.Settings.Default.UpgradeIfNeeded();

        private SectionViewerControl? Parent;

        public static double MeasureBarWidthScreenTargetFraction = 0.15;
        public static double MeasureBarWidthScreenMinimumFraction = 0.075;
        public static double MeasureBarHeight = double.NaN;

        /// <summary>The bar is lengthened until it is at least this many times its label's width, so the label sits inside it.</summary>
        public static double LabelToBarMinimumRatio = 1.4;

        /// <summary>The bar is never lengthened past this fraction of the view's width to fit its label.</summary>
        public static double MeasureBarWidthScreenMaximumFraction = 0.9;

        /// <summary>Width of <paramref name="text"/> in volume pixels at <paramref name="fontSize"/> (volume pixels per line), as <see cref="LabelView"/> draws it.</summary>
        private static double LabelWidthInPixels(string text, double fontSize)
        {
            SpriteFont font = VikingXNAGraphics.Global.DefaultFont;
            return font.MeasureString(text).X * fontSize / font.LineSpacing;
        }

        public static double ScaleBarStartXFraction = 0.01;
        public static double ScaleBarStartYFraction = 0.05;

        public static Geometry.Vector2 CornerOffsetFractions = new(0.01, 0.05);

        /// <summary>
        /// Converts a positive viewport width and units-per-pixel into a positive view width in display units.
        /// Returns false when the viewport is non-positive, scale is zero/non-finite, or the quotient is not positive.
        /// </summary>
        internal static bool TryGetViewWidthInUnits(double viewWidthInPixels, double unitsPerPixel, out double viewWidthInUnits)
        {
            viewWidthInUnits = 0;
            if (viewWidthInPixels <= 0 || !ScaleBarLayout.IsPositiveFinite(unitsPerPixel))
                return false;

            viewWidthInUnits = viewWidthInPixels / unitsPerPixel;
            return viewWidthInUnits > 0;
        }

        public void Draw(GraphicsDevice graphicsDevice, Scene scene, Texture BackgroundLuma, Texture BackgroundColors, ref int NextStencilValue)
        {
            // No scale bar without a known scale: it would read in yoctometres (Docs RC 2026-12-06).
            if (!Measurement.Properties.Settings.Default.ShowScaleBar || Parent is null || !Global.ScaleKnown)
                return;

            double ViewWidthInPixels = scene.VisibleWorldBounds.Width;
            if (!TryGetViewWidthInUnits(ViewWidthInPixels, Global.UnitsPerPixel, out double ViewWidthInUnits))
                return;

            LengthMeasurement ApproximateViewBarWidth = new(Global.UnitOfMeasure, ViewWidthInUnits * MeasureBarWidthScreenTargetFraction);
            LengthMeasurement AdjustedApproximateViewBarWidth = LengthMeasurement.ConvertToReadableUnits(Global.UnitOfMeasure, ViewWidthInUnits * MeasureBarWidthScreenTargetFraction);

            if (!ScaleBarLayout.TryRoundReadableLengthToBarDistance(AdjustedApproximateViewBarWidth.Length, out double MeasureBarDistance))
                return;

            LengthMeasurement FinalBarWidth = new(AdjustedApproximateViewBarWidth.Units, MeasureBarDistance);
            FinalBarWidth = FinalBarWidth.ConvertTo(Global.PixelWidth.Units);
            //Determine how large our scale bar is in screen pixels
            double BarWidthInPixels = FinalBarWidth / Global.PixelWidth;
            while (BarWidthInPixels / ViewWidthInPixels < MeasureBarWidthScreenMinimumFraction)
            {
                FinalBarWidth *= 2;
                BarWidthInPixels = FinalBarWidth / Global.PixelWidth;
            }

            double BarHeightInPixels = (VikingXNAGraphics.Global.DefaultFont.LineSpacing * Parent.Downsample) / 3;
            double FontSize = BarHeightInPixels * 0.9;

            // The label's size follows the font, not the view, so in a narrow view (or below DS 1) the bar could be shorter
            // than its own label (Docs RC, DS 0.7 in a 640-pixel frame). Lengthen it as the minimum-fraction rule does.
            string LabelText = LengthMeasurement.ConvertToReadableUnits(FinalBarWidth).ToString();
            while (BarWidthInPixels < LabelWidthInPixels(LabelText, FontSize) * LabelToBarMinimumRatio &&
                   BarWidthInPixels * 2 <= ViewWidthInPixels * MeasureBarWidthScreenMaximumFraction)
            {
                FinalBarWidth *= 2;
                BarWidthInPixels = FinalBarWidth / Global.PixelWidth;
                LabelText = LengthMeasurement.ConvertToReadableUnits(FinalBarWidth).ToString();
            }

            Geometry.Vector2 CornerOffset = new(scene.VisibleWorldBounds.Width * CornerOffsetFractions.X, scene.VisibleWorldBounds.Height * CornerOffsetFractions.Y);

            //double BarStartX = scene.VisibleWorldBounds.Left + CornerOffset.X;
            double BarStartY = scene.VisibleWorldBounds.Bottom + (CornerOffset.Y + (2 * BarHeightInPixels));

            double BarEndX = scene.VisibleWorldBounds.Right - CornerOffset.X;
            double BarStartX = BarEndX - BarWidthInPixels;

            Geometry.Rectangle scaleBarRect = new(new Geometry.Vector2(BarStartX, BarStartY), BarWidthInPixels, BarHeightInPixels);

            //Draw a black box
            RectangleView scaleBarView = new(scaleBarRect, Microsoft.Xna.Framework.Color.Black);

            RectangleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [scaleBarView]);

            LabelView label = new(LabelText, scaleBarRect.Center, scaleFontWithScene: true)
            {
                Color = Microsoft.Xna.Framework.Color.White,
                FontSize = FontSize
            };

            if (Parent.spriteBatch != null)
                LabelView.Draw(Parent.spriteBatch, VikingXNAGraphics.Global.DefaultFont, scene, new LabelView[] { label });
        }

        public int DrawOrder() => 10;

        public string Name() => "Scale Bar";

        public object? ObjectAtPosition(Geometry.Vector2 WorldPosition, out double distance)
        {
            distance = double.MaxValue;
            return null;
        }

        public void SetParent(SectionViewerControl parent) => Parent = parent;
    }
}
