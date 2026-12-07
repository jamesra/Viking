using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Viking.VolumeModel;

namespace Viking.UI.WPF.Models
{
    /// <summary>
    /// Serializable DTO for ChannelInfo with hex color string
    /// </summary>
    public class ChannelInfoDto
    {
        public string ChannelName { get; set; }
        public int SectionSource { get; set; }
        public int? FixedSectionNumber { get; set; }
        public string ColorHex { get; set; }
    }

    /// <summary>
    /// Represents the reference sections (above and below) and channel mappings for a specific section
    /// </summary>
    public class SectionReferences
    {
        public int? ReferenceAbove { get; set; }
        public int? ReferenceBelow { get; set; }
        public ChannelInfoDto[] Channels { get; set; }
    }

    /// <summary>
    /// Manages persistence of section reference settings for a specific volume.
    /// Settings are stored in a JSON file in the volume's user-data folder (Viking.Common.UserDataPaths.VolumeFolder).
    /// </summary>
    public static class SectionReferenceSettings
    {
        private const string SettingsFileName = "section-references.json";

        /// <summary>
        /// Load section reference settings for a specific volume
        /// </summary>
        /// <param name="volumeLocalDir">The local directory path for the volume (Viking.Common.UserDataPaths.VolumeFolder)</param>
        /// <returns>Dictionary mapping section number to its reference settings</returns>
        public static Dictionary<int, SectionReferences> LoadForVolume(string volumeLocalDir)
        {
            if (string.IsNullOrWhiteSpace(volumeLocalDir))
            {
                return [];
            }

            string filePath = Path.Combine(volumeLocalDir, SettingsFileName);

            if (!File.Exists(filePath))
            {
                return [];
            }

            try
            {
                string json = File.ReadAllText(filePath);
                var settings = JsonSerializer.Deserialize<Dictionary<int, SectionReferences>>(json);
                return settings ?? [];
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to load section reference settings from {filePath}: {ex.Message}");
                return [];
            }
        }

        /// <summary>
        /// Save section reference settings for a specific volume
        /// </summary>
        /// <param name="volumeLocalDir">The local directory path for the volume (Viking.Common.UserDataPaths.VolumeFolder)</param>
        /// <param name="settings">Dictionary mapping section number to its reference settings</param>
        public static void SaveForVolume(string volumeLocalDir, Dictionary<int, SectionReferences> settings)
        {
            if (string.IsNullOrWhiteSpace(volumeLocalDir))
            {
                return;
            }

            try
            {
                // Ensure directory exists
                if (!Directory.Exists(volumeLocalDir))
                {
                    Directory.CreateDirectory(volumeLocalDir);
                }

                string filePath = Path.Combine(volumeLocalDir, SettingsFileName);

                // If settings dictionary is empty, delete the file
                if (settings is null || settings.Count == 0)
                {
                    if (File.Exists(filePath))
                    {
                        File.Delete(filePath);
                    }
                    return;
                }

                JsonSerializerOptions options = new()
                {
                    WriteIndented = true
                };

                string json = JsonSerializer.Serialize(settings, options);
                File.WriteAllText(filePath, json);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to save section reference settings to {volumeLocalDir}: {ex.Message}");
            }
        }

        /// <summary>
        /// Get the default reference section numbers for a given section
        /// </summary>
        /// <param name="currentSectionNumber">The current section number</param>
        /// <returns>Tuple of (defaultAbove, defaultBelow)</returns>
        public static (int defaultAbove, int defaultBelow) GetDefaultReferences(int currentSectionNumber) => (currentSectionNumber + 1, currentSectionNumber - 1);

        /// <summary>
        /// Check if the given references are different from defaults
        /// </summary>
        /// <param name="currentSectionNumber">The current section number</param>
        /// <param name="referenceAbove">The reference section above</param>
        /// <param name="referenceBelow">The reference section below</param>
        /// <returns>True if either reference differs from default</returns>
        public static bool IsNonDefault(int currentSectionNumber, int? referenceAbove, int? referenceBelow)
        {
            var (defaultAbove, defaultBelow) = GetDefaultReferences(currentSectionNumber);
            return referenceAbove != defaultAbove || referenceBelow != defaultBelow;
        }

        /// <summary>
        /// Convert ChannelInfo to ChannelInfoDto for serialization
        /// </summary>
        public static ChannelInfoDto ToDto(ChannelInfo channelInfo)
        {
            if (channelInfo is null)
            {
                return null;
            }

            return new ChannelInfoDto
            {
                ChannelName = channelInfo.ChannelName,
                SectionSource = (int)channelInfo.SectionSource,
                FixedSectionNumber = channelInfo.FixedSectionNumber,
                ColorHex = $"#{channelInfo.Color.A:X2}{channelInfo.Color.R:X2}{channelInfo.Color.G:X2}{channelInfo.Color.B:X2}"
            };
        }

        /// <summary>
        /// Convert ChannelInfoDto back to ChannelInfo
        /// </summary>
        public static ChannelInfo FromDto(ChannelInfoDto dto)
        {
            if (dto is null)
            {
                return null;
            }

            ChannelInfo channelInfo = new()
            {
                ChannelName = dto.ChannelName ?? string.Empty,
                SectionSource = (ChannelInfo.SectionInfo)dto.SectionSource,
                FixedSectionNumber = dto.FixedSectionNumber
            };

            // Parse color from hex string
            try
            {
                // ToDto writes #AARRGGBB; Color.FromInteger reads the alpha byte inverted, so read the bytes directly.
                channelInfo.Color = !string.IsNullOrWhiteSpace(dto.ColorHex)
                    ? ColorFromArgbHex(dto.ColorHex)
                    : new Geometry.Graphics.Color(255, 255, 255, 255);
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine($"Failed to parse color '{dto.ColorHex}': {ex.Message}");
                channelInfo.Color = new Geometry.Graphics.Color(255, 255, 255, 255);
            }

            return channelInfo;
        }

        /// <summary>
        /// Parses the #AARRGGBB string that <see cref="ToDto(ChannelInfo)"/> writes. A stored alpha of 00 loads as
        /// opaque (255); any other alpha is kept.
        /// </summary>
        /// <remarks>
        /// Until 2026-10-21 <see cref="FromDto(ChannelInfoDto)"/> read the alpha byte inverted, so re-saving a file wrote
        /// its opaque channels as #00RRGGBB. The channel color picker only makes opaque colors, so alpha 00 in this file
        /// means one of those files, not a channel the user made invisible.
        /// </remarks>
        private static Geometry.Graphics.Color ColorFromArgbHex(string hex)
        {
            uint argb = uint.Parse(hex.TrimStart('#'), System.Globalization.NumberStyles.HexNumber);
            byte alpha = (byte)(argb >> 24);
            // TODO: 2026-11-29 remove the alpha 00 -> opaque rule and return to a plain ARGB parse; it only heals
            // section-references.json files re-saved while the alpha was read inverted.
            if (alpha == 0)
            {
                alpha = byte.MaxValue;
            }

            return new Geometry.Graphics.Color((byte)(argb >> 16), (byte)(argb >> 8), (byte)argb, alpha);
        }

        /// <summary>
        /// Convert array of ChannelInfo to array of ChannelInfoDto
        /// </summary>
        public static ChannelInfoDto[] ToDto(ChannelInfo[] channels)
        {
            if (channels is null || channels.Length == 0)
            {
                return null;
            }

            return [.. channels.Select(ToDto)];
        }

        /// <summary>
        /// Convert array of ChannelInfoDto back to array of ChannelInfo
        /// </summary>
        public static ChannelInfo[] FromDto(ChannelInfoDto[] dtos)
        {
            if (dtos is null || dtos.Length == 0)
            {
                return [];
            }

            return [.. dtos.Select(FromDto).Where(c => c != null)];
        }

        /// <summary>
        /// Check if channel settings differ from defaults (default is empty array for greyscale mode)
        /// </summary>
        public static bool HasNonDefaultChannels(ChannelInfo[] channels) => channels != null && channels.Length > 0;
    }
}

