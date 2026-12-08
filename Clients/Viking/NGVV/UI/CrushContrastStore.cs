#nullable enable

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using Viking.VolumeModel;

namespace Viking.UI
{
    /// <summary>
    /// What a user chose to show a crushed channel with: the codes shown from black to white and a gamma. A gamma above 1 lifts
    /// the dark and middle tones, 1 leaves the window linear. <paramref name="AutoGamma"/> true ignores <paramref name="Gamma"/> and
    /// uses the gamma that shows the window's median pixel at mid grey (<see cref="Viking.VolumeModel.CrushInfo.AutoGamma"/>), so it
    /// follows the black and white points.
    /// </summary>
    internal readonly record struct CrushContrastSetting(double Min, double Max, double Gamma = 1.0, bool AutoGamma = false)
    {
        public const double MinGamma = 0.25;
        public const double MaxGamma = 4.0;

        public static double ClampGamma(double gamma) => double.IsNaN(gamma) ? 1.0 : Math.Min(Math.Max(gamma, MinGamma), MaxGamma);
    }

    /// <summary>
    /// The contrast settings users chose for crushed channels, kept on this computer, per volume, section and channel. Nothing is
    /// sent to a server and the volume's VikingXML is not changed.
    /// <para>
    /// A window is in codes, and a code means counts only through the section's <c>CrushStep</c> and <c>CrushOffset</c>, so each
    /// window is saved with the step and offset it was chosen under. When Nornir rebuilds the section with other values,
    /// <see cref="Get"/> converts the window through counts (<see cref="ConvertWindow"/>) or, when the result does not fit the new
    /// codes, forgets it so the section shows Auto. A window saved without a step and offset is forgotten when the file is read.
    /// No histogram hash is kept: a window converted through counts shows the same intensities whatever the histogram, and
    /// Auto, which does follow the histogram, is never saved.
    /// </para>
    /// </summary>
    internal sealed class CrushContrastStore
    {
        private readonly object _lock = new();
        private readonly string _path;
        private Dictionary<(string Volume, int Section, string Channel), StoredWindow>? _settings;

        /// <summary>A setting and the section's <c>CrushStep</c> and <c>CrushOffset</c> when it was chosen.</summary>
        private readonly record struct StoredWindow(CrushContrastSetting Setting, int Step, int Offset);

        /// <summary>In the user's data folder, not the install folder (q000965; <see cref="Viking.Common.UserDataPaths"/>).</summary>
        public static string DefaultPath { get; } = Viking.Common.UserDataPaths.CrushContrastFile();

        public static CrushContrastStore Default { get; } = new(DefaultPath);

        public CrushContrastStore(string path) => _path = path;

        /// <summary>
        /// The setting the user chose for the section as it is now quantized (<paramref name="crush"/>), or null when the section
        /// uses the default (Auto) window and gamma. A setting saved under another step or offset is converted and saved again, or
        /// forgotten when it cannot be converted. Null <paramref name="crush"/> (the channel is not crushed) returns null and keeps
        /// whatever is saved. Called for every drawn section, so the usual case is one dictionary lookup.
        /// </summary>
        public CrushContrastSetting? Get(string? volume, int section, string channel, CrushInfo? crush)
        {
            if (crush is null)
                return null;

            lock (_lock)
            {
                var key = Key(volume, section, channel);
                if (!Settings().TryGetValue(key, out StoredWindow stored))
                    return null;

                if (stored.Step == crush.Step && stored.Offset == crush.Offset)
                    return stored.Setting;

                CrushContrastSetting? converted = ConvertWindow(stored.Setting, stored.Step, stored.Offset, crush);
                if (converted is { } window)
                    Settings()[key] = new StoredWindow(window, crush.Step, crush.Offset);
                else
                    Settings().Remove(key);

                Trace.WriteLine(
                    $"Crush contrast of {key.Item1} section {section} {key.Item3} was saved under step {stored.Step}, offset {stored.Offset}; " +
                    $"the section is now step {crush.Step}, offset {crush.Offset}: {(converted is null ? "reset to Auto" : "converted")}.",
                    "Crush");
                Save();
                return converted;
            }
        }

        /// <summary>
        /// <paramref name="setting"/>'s window, chosen in codes of <paramref name="oldStep"/> and <paramref name="oldOffset"/>, as
        /// codes of <paramref name="crush"/> that show the same counts: Nornir's <c>convert_codes</c>,
        /// <c>counts = (code + 0.5) * oldStep + oldOffset</c>, <c>code' = (counts - Offset) / Step - 0.5</c>. Null when the
        /// converted window leaves the new code range (clipping it would show other intensities) or the old step is unusable.
        /// Gamma and Auto gamma are kept.
        /// </summary>
        internal static CrushContrastSetting? ConvertWindow(CrushContrastSetting setting, int oldStep, int oldOffset, CrushInfo crush)
        {
            if (oldStep < 1 || crush.Step < 1)
                return null;

            double ToNew(double code) => ((((code + 0.5) * oldStep) + oldOffset - crush.Offset) / crush.Step) - 0.5;

            double min = ToNew(setting.Min);
            double max = ToNew(setting.Max);
            double maxCode = (1 << Math.Min(crush.Bits, 16)) - 1;
            const double tolerance = 1e-9;
            if (!(max > min) || min < -tolerance || max > maxCode + tolerance)
                return null;

            return setting with { Min = Math.Max(min, 0), Max = Math.Min(max, maxCode) };
        }

        /// <summary>
        /// Remembers a setting chosen for the section as <paramref name="crush"/> quantizes it, and saves it. A window with no
        /// width is ignored; a gamma outside the range is clamped.
        /// </summary>
        public void Set(string? volume, int section, string channel, CrushInfo crush, double min, double max, double gamma = 1.0, bool autoGamma = false)
        {
            if (!(max > min))
                return;

            lock (_lock)
            {
                Settings()[Key(volume, section, channel)] = new StoredWindow(
                    new CrushContrastSetting(min, max, CrushContrastSetting.ClampGamma(gamma), autoGamma), crush.Step, crush.Offset);
                Save();
            }
        }

        /// <summary>Forgets the user's setting so the section returns to the default (Auto) window and gamma.</summary>
        public void Clear(string? volume, int section, string channel)
        {
            lock (_lock)
            {
                if (Settings().Remove(Key(volume, section, channel)))
                    Save();
            }
        }

        private static (string, int, string) Key(string? volume, int section, string channel) =>
            ((volume ?? "").ToUpperInvariant(), section, channel.ToUpperInvariant());

        /// <summary>
        /// The saved windows, read from the file the first time. An entry without every attribute <see cref="Save"/> writes
        /// (a file from before windows carried <c>crushStep</c> and <c>crushOffset</c>) is dropped, and the file is rewritten
        /// without it, since nothing says which codes it was chosen in.
        /// </summary>
        private Dictionary<(string Volume, int Section, string Channel), StoredWindow> Settings()
        {
            if (_settings is not null)
                return _settings;

            _settings = [];
            bool dropped = false;
            try
            {
                if (!File.Exists(_path))
                    return _settings;

                foreach (XElement e in XDocument.Load(_path).Root?.Elements("Window") ?? Enumerable.Empty<XElement>())
                {
                    if (int.TryParse((string?)e.Attribute("section"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int section) &&
                        double.TryParse((string?)e.Attribute("min"), NumberStyles.Float, CultureInfo.InvariantCulture, out double min) &&
                        double.TryParse((string?)e.Attribute("max"), NumberStyles.Float, CultureInfo.InvariantCulture, out double max) &&
                        max > min &&
                        double.TryParse((string?)e.Attribute("gamma"), NumberStyles.Float, CultureInfo.InvariantCulture, out double gamma) &&
                        bool.TryParse((string?)e.Attribute("autoGamma"), out bool autoGamma) &&
                        int.TryParse((string?)e.Attribute("crushStep"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int step) && step >= 1 &&
                        int.TryParse((string?)e.Attribute("crushOffset"), NumberStyles.Integer, CultureInfo.InvariantCulture, out int offset))
                    {
                        _settings[Key((string?)e.Attribute("volume"), section, (string?)e.Attribute("channel") ?? "")] =
                            new StoredWindow(new CrushContrastSetting(min, max, CrushContrastSetting.ClampGamma(gamma), autoGamma), step, offset);
                    }
                    else
                    {
                        dropped = true;
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Xml.XmlException)
            {
                // An unreadable file means no saved settings; the next Set writes a fresh one.
                Trace.WriteLine($"Could not read crush contrast settings from {_path}: {ex.Message}", "Crush");
                _settings = [];
            }

            if (dropped)
                Save();

            return _settings;
        }

        private void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
                XDocument doc = new(new XElement("CrushContrast",
                    Settings().OrderBy(w => w.Key.Volume).ThenBy(w => w.Key.Section).ThenBy(w => w.Key.Channel).Select(w =>
                        new XElement("Window",
                            new XAttribute("volume", w.Key.Volume),
                            new XAttribute("section", w.Key.Section.ToString(CultureInfo.InvariantCulture)),
                            new XAttribute("channel", w.Key.Channel),
                            new XAttribute("min", w.Value.Setting.Min.ToString("R", CultureInfo.InvariantCulture)),
                            new XAttribute("max", w.Value.Setting.Max.ToString("R", CultureInfo.InvariantCulture)),
                            new XAttribute("gamma", w.Value.Setting.Gamma.ToString("R", CultureInfo.InvariantCulture)),
                            new XAttribute("autoGamma", w.Value.Setting.AutoGamma ? "true" : "false"),
                            new XAttribute("crushStep", w.Value.Step.ToString(CultureInfo.InvariantCulture)),
                            new XAttribute("crushOffset", w.Value.Offset.ToString(CultureInfo.InvariantCulture))))));

                string temp = _path + ".tmp";
                doc.Save(temp);
                if (File.Exists(_path))
                    File.Delete(_path);
                File.Move(temp, _path);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Losing the file only loses the remembered settings, so the viewer keeps working.
                Trace.WriteLine($"Could not save crush contrast settings to {_path}: {ex.Message}", "Crush");
            }
        }
    }
}
