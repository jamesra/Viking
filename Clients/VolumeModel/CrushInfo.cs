#nullable enable

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Xml.Linq;
using Utils;

namespace Viking.VolumeModel
{
    /// <summary>
    /// The noise-crush parameters Nornir writes on a crushed filter's <c>Pyramid</c> and <c>Tileset</c> elements in VikingXML.
    /// A crushed tile stores a code per pixel instead of a contrast-stretched intensity. VikingXML gives every tile of a level the
    /// same quanta, but a tile's own <c>nornir_crush</c> chunk wins when it records them (<see cref="TileCounts"/>);
    /// levels share the section's quanta unless the export gives each level its own (<see cref="HasLevelQuanta"/>), and windows
    /// are always in full-resolution codes (<see cref="TileTransform"/> maps each level onto them). The PNG is normalized, so a code is the sample times the storage maximum
    /// (255 for 8-bit PNGs), not times <c>2^Bits - 1</c>.
    /// </summary>
    public sealed class CrushInfo
    {
        /// <summary>Counts per code (the quanta size).</summary>
        public int Step { get; }

        /// <summary>Counts below the first code.</summary>
        public int Offset { get; }

        /// <summary>Bits of the code range; the largest valid code is 2^Bits - 1.</summary>
        public int Bits { get; }

        /// <summary>Display range in codes from Nornir's code histogram, or null when the export did not include one.</summary>
        public (double Min, double Max)? DisplayRange { get; }

        /// <summary>Pixels per code over the whole section at full resolution; null when the export did not include it.</summary>
        public IReadOnlyList<long>? CodeHistogram { get; }

        /// <summary>True when the tiles are 8-bit PNGs, the only storage Viking decodes.</summary>
        public bool IsSupported => Bits <= 8;

        /// <summary>The largest code a PNG sample can hold: 255 for the 8-bit PNGs Viking decodes.</summary>
        public const double StorageMaximum = 255.0;

        public CrushInfo(int step, int offset, int bits, (double Min, double Max)? displayRange, IReadOnlyList<long>? codeHistogram,
                         IReadOnlyDictionary<int, (double Step, double Offset)>? levelQuanta = null)
        {
            _levelQuanta = levelQuanta;
            Step = step;
            Offset = offset;
            Bits = bits;
            DisplayRange = displayRange;
            CodeHistogram = codeHistogram;
            _defaultGamma = new Lazy<double>(() =>
            {
                (double min, double max) = AutoRange();
                return AutoGamma(Math.Round(min), Math.Round(max));
            });
        }

        /// <summary>
        /// Reads the Crush* attributes (and the optional <c>CodeHistogram</c> child) of a Pyramid or Tileset element.
        /// Returns null when the element is not marked crushed (no CrushVersion) or the attributes are unusable, so legacy
        /// output and a crushed filter's stretched tilesets keep drawing as they did.
        /// </summary>
        public static CrushInfo? FromElement(XElement element)
        {
            if (!element.TryGetAttributeCaseInsensitive("CrushVersion", out _))
                return null;

            if (!TryInt(element, "CrushStep", out int step) || step < 1 ||
                !TryInt(element, "CrushBits", out int bits) || bits < 1)
                return null;

            TryInt(element, "CrushOffset", out int offset);

            (double, double)? range = null;
            if (TryDouble(element, "CrushDisplayMin", out double min) && TryDouble(element, "CrushDisplayMax", out double max) && max > min)
                range = (min, max);

            long[]? histogram = null;
            XElement? histogramElement = element.Elements().FirstOrDefault(e => string.Equals(e.Name.LocalName, "CodeHistogram", StringComparison.OrdinalIgnoreCase));
            if (histogramElement is not null)
            {
                string[] parts = histogramElement.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
                long[] counts = new long[parts.Length];
                bool ok = parts.Length > 0;
                for (int i = 0; ok && i < parts.Length; i++)
                    ok = long.TryParse(parts[i], NumberStyles.Integer, CultureInfo.InvariantCulture, out counts[i]);

                if (ok)
                    histogram = counts;
            }

            return new CrushInfo(step, offset, bits, range, histogram, LevelQuantaFrom(element, step, offset));
        }

        /// <summary>
        /// The per-level step and offset of an element marked <c>CrushLevelRule="1"</c>, keyed by downsample; null without the
        /// rule. A level above 1 without usable values keeps the full-resolution quanta, which is how those tiles were built
        /// before the rule.
        /// </summary>
        private static Dictionary<int, (double Step, double Offset)>? LevelQuantaFrom(XElement element, int step, int offset)
        {
            if (!TryInt(element, "CrushLevelRule", out int rule) || rule != 1)
                return null;

            Dictionary<int, (double Step, double Offset)> levels = [];
            foreach (XElement level in element.Elements().Where(e => string.Equals(e.Name.LocalName, "Level", StringComparison.OrdinalIgnoreCase)))
            {
                if (!TryInt(level, "Downsample", out int downsample) || downsample <= 1)
                    continue;

                if (TryDouble(level, "CrushStep", out double levelStep) && levelStep > 0 && !double.IsInfinity(levelStep) &&
                    TryDouble(level, "CrushOffset", out double levelOffset) && !double.IsNaN(levelOffset) && !double.IsInfinity(levelOffset))
                {
                    levels[downsample] = (levelStep, levelOffset);
                }
                else
                {
                    System.Diagnostics.Trace.WriteLine(
                        $"Crushed level {downsample} of {element.Name.LocalName} has CrushLevelRule=\"1\" but no usable CrushStep/CrushOffset; drawing it with the full-resolution quanta.",
                        "Crush");
                    levels[downsample] = (step, offset);
                }
            }

            return levels;
        }

        /// <summary>
        /// The display window in PNG sample units (0 to 1) a section is shown with until the user saves one: the Auto window
        /// (<see cref="AutoRange"/>). Nornir's display range is used only when there is no histogram to compute it from.
        /// </summary>
        public (float Min, float Max) DefaultWindow()
        {
            (double min, double max) = AutoRange();
            return ((float)(min / StorageMaximum), (float)(max / StorageMaximum));
        }

        /// <summary>
        /// The gamma a section is shown with until the user saves one: the Auto gamma (<see cref="AutoGamma"/>) for the default
        /// window, so the median pixel shows at mid grey. 1 (linear) without a usable histogram.
        /// </summary>
        public double DefaultGamma() => _defaultGamma.Value;

        // Read for every crushed tile batch drawn, so worked out once; the histogram never changes.
        private readonly Lazy<double> _defaultGamma;

        /// <summary>
        /// The step and offset of the codes stored at <paramref name="downsample"/>: the level's own when the export gives each
        /// level its quanta (<see cref="HasLevelQuanta"/>), otherwise the section's (<see cref="Step"/>, <see cref="Offset"/>).
        /// </summary>
        public (double Step, double Offset) QuantaFor(int downsample) =>
            _levelQuanta is not null && downsample > 1 && _levelQuanta.TryGetValue(downsample, out (double Step, double Offset) level)
                ? level
                : (Step, Offset);

        /// <summary>
        /// True when the export marks the element <c>CrushLevelRule="1"</c>: each level above full resolution stores codes of its
        /// own step and offset (its <c>Level</c> element's <c>CrushStep</c> and <c>CrushOffset</c>), so averaging does not round
        /// the coarse levels back to a few grey levels. The windows, histogram and display range stay in full-resolution codes.
        /// </summary>
        public bool HasLevelQuanta => _levelQuanta is not null;

        private readonly IReadOnlyDictionary<int, (double Step, double Offset)>? _levelQuanta;

        /// <summary>
        /// The scale and bias (<c>corrected = sample * Scale + Bias</c>, PNG samples 0 to 1) that turn a tile's samples into
        /// full-resolution codes, so one display window in those codes shows every level alike; null when the samples need no
        /// change. Gain-corrected counts of a tile code are <c>code * perCode + atCodeZero</c> (<see cref="TileCounts"/>), and the
        /// full-resolution code of those counts is <c>(counts - offset) / step - 0.5</c>.
        /// </summary>
        /// <param name="downsample">The drawn level.</param>
        /// <param name="chunk">The tile's <c>nornir_crush</c> PNG chunk, or null when the file carried none.</param>
        public (float Scale, float Bias)? TileTransform(int downsample, TileCrushChunk? chunk)
        {
            (double perCode, double atCodeZero) = TileCounts(downsample, chunk);

            double scale = perCode / Step;
            double biasCodes = ((atCodeZero - Offset) / Step) - 0.5;
            if (Math.Abs(scale - 1.0) < 1e-12 && Math.Abs(biasCodes) < 1e-12)
                return null;

            return ((float)scale, (float)(biasCodes / StorageMaximum));
        }

        /// <summary>
        /// How a tile's codes become gain-corrected counts, <c>counts = code * PerCode + AtCodeZero</c>. The tile's own chunk wins
        /// (<see cref="TileCrushChunk.Counts"/>): it records the quanta the pixels were written with, which VikingXML's level values
        /// may not match. Without them it is Nornir's rule in the level's VikingXML quanta (<see cref="QuantaFor"/>) and the chunk's
        /// gain: <c>((code + 0.5) * stepL + offsetL) / gain</c>. The gain is applied once: the chunk's effective pair already holds it.
        /// </summary>
        public (double PerCode, double AtCodeZero) TileCounts(int downsample, TileCrushChunk? chunk)
        {
            if (chunk?.Counts() is { } own)
                return own;

            double g = chunk?.UsableGain ?? 1.0;
            (double stepL, double offsetL) = QuantaFor(downsample);
            return (stepL / g, ((0.5 * stepL) + offsetL) / g);
        }

        /// <summary>
        /// A window in codes that clips the darkest 0.1% and the brightest 0.1% of the pixels, skipping bin 0 (the section edge puts
        /// millions of empty pixels there). This is the default and the contrast editor's Auto. Without a usable histogram it is
        /// Nornir's display range, otherwise every code.
        /// </summary>
        public (double Min, double Max) AutoRange()
        {
            return HistogramRange(0.001, 0.999) ?? DisplayRange ?? (0, (1 << Math.Min(Bits, 16)) - 1);
        }

        /// <summary>
        /// The gamma that shows the median pixel of the window at mid grey, which is the Auto placement. The shader shows
        /// value^(1/gamma), so a median in the dark half of the window gives a gamma above 1 that lifts it. Bin 0 is skipped.
        /// Returns 1 (linear) without a usable histogram or when no pixel lies inside the window.
        /// </summary>
        /// <param name="black">Code shown as black.</param>
        /// <param name="white">Code shown as white; must be above <paramref name="black"/>.</param>
        public double AutoGamma(double black, double white)
        {
            if (CodeHistogram is null || !(white > black))
                return 1.0;

            long inside = 0;
            for (int i = 1; i < CodeHistogram.Count; i++)
            {
                if (i >= black && i <= white)
                    inside += CodeHistogram[i];
            }

            if (inside <= 0)
                return 1.0;

            long running = 0;
            int median = 1;
            for (int i = 1; i < CodeHistogram.Count; i++)
            {
                if (i < black || i > white)
                    continue;

                running += CodeHistogram[i];
                if (running * 2 >= inside)
                {
                    median = i;
                    break;
                }
            }

            // Keep the median strictly inside the window so the logarithm is finite.
            double t = Math.Min(Math.Max((median - black) / (white - black), 0.02), 0.98);
            double gamma = Math.Log(t) / Math.Log(0.5);
            return Math.Min(Math.Max(gamma, 0.25), 4.0);
        }

        /// <summary>The codes that hold <paramref name="lowFraction"/> and <paramref name="highFraction"/> of the pixels, skipping bin 0.</summary>
        private (double, double)? HistogramRange(double lowFraction, double highFraction)
        {
            if (CodeHistogram is null || CodeHistogram.Count < 2)
                return null;

            long total = 0;
            for (int i = 1; i < CodeHistogram.Count; i++)
                total += CodeHistogram[i];

            if (total <= 0)
                return null;

            double low = -1;
            double high = CodeHistogram.Count - 1;
            long running = 0;
            for (int i = 1; i < CodeHistogram.Count; i++)
            {
                running += CodeHistogram[i];
                if (low < 0 && running >= total * lowFraction)
                    low = i;

                if (running >= total * highFraction)
                {
                    high = i;
                    break;
                }
            }

            return high > low ? (low, high) : null;
        }

        // Every Crush* attribute is optional, so these use the non-throwing lookup.
        private static bool TryInt(XElement element, string name, out int value)
        {
            value = 0;
            return element.TryGetAttributeCaseInsensitive(name, out XAttribute attribute) &&
                   int.TryParse(attribute.Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }

        private static bool TryDouble(XElement element, string name, out double value)
        {
            value = 0;
            return element.TryGetAttributeCaseInsensitive(name, out XAttribute attribute) &&
                   double.TryParse(attribute.Value, NumberStyles.Float, CultureInfo.InvariantCulture, out value);
        }
    }
}
