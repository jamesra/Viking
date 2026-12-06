using System;

namespace MeasurementExtension
{
    /// <summary>
    /// Rounds a readable scale-bar length to a 1× or 5× power of ten in display units.
    /// Used by <see cref="MeasureOverlay"/> before converting back to pixels.
    /// </summary>
    public static class ScaleBarLayout
    {
        private static readonly double LogFive = Math.Log(5);

        /// <summary>
        /// True when <paramref name="value"/> is positive, finite, and safe to use as a scale length or units-per-pixel divisor.
        /// </summary>
        public static bool IsPositiveFinite(double value) =>
            value > 0 && !double.IsNaN(value) && !double.IsInfinity(value);

        /// <summary>
        /// Returns false when the length is not positive and finite; otherwise writes the rounded bar distance.
        /// </summary>
        public static bool TryRoundReadableLengthToBarDistance(double readableLength, out double measureBarDistance)
        {
            measureBarDistance = 0;
            if (!IsPositiveFinite(readableLength))
                return false;

            double log10 = Math.Log10(readableLength);
            int numDigits = Convert.ToInt32(Math.Ceiling(log10));
            measureBarDistance = Math.Pow(10, numDigits);

            if (log10 - Math.Floor(log10) > LogFive - 1)
                measureBarDistance *= 5;

            return true;
        }

        /// <summary>
        /// Chooses the scale bar for an image <paramref name="viewWidthInPixels"/> wide at <paramref name="unitsPerPixel"/>
        /// <paramref name="unit"/> per pixel: a readable length near <paramref name="targetFraction"/> of the width, doubled until
        /// it is at least <paramref name="minimumFraction"/> of it and at least <paramref name="labelToBarRatio"/> times its label
        /// (<paramref name="labelWidthInPixels"/>), but not past <paramref name="maximumFraction"/> for the label. The viewer's bar
        /// (<see cref="MeasureOverlay"/>) and captured figures (<see cref="CaptureScaleBar"/>) both use it.
        /// </summary>
        /// <returns>False when the width or scale is not positive and finite.</returns>
        public static bool TryChooseBar(double viewWidthInPixels, double unitsPerPixel, SIMeasurement.SILengthUnits unit,
            Func<string, double> labelWidthInPixels, double targetFraction, double minimumFraction, double maximumFraction,
            double labelToBarRatio, out SIMeasurement.LengthMeasurement bar, out double barWidthInPixels, out string label)
        {
            bar = default;
            barWidthInPixels = 0;
            label = "";
            // The viewer's starting estimate, kept as it is so captures match the bar users see; the doubling below sets the
            // final length (between minimumFraction and twice it).
            if (!MeasureOverlay.TryGetViewWidthInUnits(viewWidthInPixels, unitsPerPixel, out double viewWidthInUnits))
                return false;

            SIMeasurement.LengthMeasurement readable = SIMeasurement.LengthMeasurement.ConvertToReadableUnits(unit, viewWidthInUnits * targetFraction);
            if (!TryRoundReadableLengthToBarDistance(readable.Length, out double barDistance))
                return false;

            SIMeasurement.LengthMeasurement pixelWidth = new(unit, unitsPerPixel);
            bar = new SIMeasurement.LengthMeasurement(readable.Units, barDistance).ConvertTo(unit);
            barWidthInPixels = bar / pixelWidth;
            while (barWidthInPixels / viewWidthInPixels < minimumFraction)
            {
                bar *= 2;
                barWidthInPixels = bar / pixelWidth;
            }

            label = SIMeasurement.LengthMeasurement.ConvertToReadableUnits(bar).ToString();
            while (barWidthInPixels < labelWidthInPixels(label) * labelToBarRatio &&
                   barWidthInPixels * 2 <= viewWidthInPixels * maximumFraction)
            {
                bar *= 2;
                barWidthInPixels = bar / pixelWidth;
                label = SIMeasurement.LengthMeasurement.ConvertToReadableUnits(bar).ToString();
            }

            return true;
        }
    }
}
