using System;
using System.Collections.Generic;
using System.Configuration;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using Newtonsoft.Json;

namespace Viking.Common
{
    /// <summary>
    /// File > Export settings / Import settings: one .zip that carries Viking to another computer (q000966, 2026-12-07).
    /// </summary>
    /// <remarks>
    /// Zip layout, format version <see cref="FormatVersion"/>:
    /// <list type="bullet">
    /// <item><c>manifest.json</c>: <c>{"format": "viking-settings", "version": 1, "exported": "&lt;UTC ISO time&gt;", "viking": "&lt;version&gt;"}</c>.
    /// An archive with a higher version is refused.</item>
    /// <item><c>settings/&lt;settings class full name&gt;.json</c>: one object per .NET settings class (Viking, VikingCore, WebAnnotation,
    /// Measurement, ...), mapping each user-scoped setting's name to the string .NET itself saves in user.config
    /// (<see cref="SettingsPropertyValue.SerializedValue"/>). Read from the loaded values, not from user.config, whose path changes
    /// with every version and install folder. Settings a newer Viking added and this one lacks are skipped on import.</item>
    /// <item><c>userdata/...</c>: every file under <see cref="UserDataPaths.Root"/> (bookmarks, section references, crushed-channel
    /// contrast), by relative path.</item>
    /// </list>
    /// The annotation hotkeys are not included: they are the volume's downloaded <c>WebAnnotationUserSettings.xml</c>, which Viking
    /// fetches again, so an imported copy would be replaced on the next download.
    /// </remarks>
    public static class SettingsArchive
    {
        public const string Format = "viking-settings";
        public const int FormatVersion = 1;
        public const string ManifestEntry = "manifest.json";
        public const string SettingsFolder = "settings/";
        public const string UserDataFolder = "userdata/";

        public sealed class Manifest
        {
            [JsonProperty("format")] public string FormatName { get; set; } = Format;
            [JsonProperty("version")] public int Version { get; set; } = FormatVersion;
            [JsonProperty("exported")] public DateTime Exported { get; set; }
            [JsonProperty("viking")] public string? Viking { get; set; }
        }

        /// <summary>What an import changed.</summary>
        public readonly record struct ImportResult(int SettingsApplied, int SettingsSkipped, int UserFiles);

        /// <summary>The settings classes of the loaded Viking assemblies and extensions (each class's static <c>Default</c>).</summary>
        public static IReadOnlyList<ApplicationSettingsBase> LoadedSettings()
        {
            List<ApplicationSettingsBase> found = [];
            foreach (Assembly assembly in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type?[] types;
                try
                {
                    types = assembly.GetTypes();
                }
                catch (ReflectionTypeLoadException e)
                {
                    types = e.Types;
                }

                foreach (Type? type in types)
                {
                    if (type is null || type.IsAbstract || !typeof(ApplicationSettingsBase).IsAssignableFrom(type))
                        continue;
                    if (type.GetProperty("Default", BindingFlags.Public | BindingFlags.Static)?.GetValue(null) is ApplicationSettingsBase settings
                        && UserScoped(settings).Any())
                        found.Add(settings);
                }
            }

            return found;
        }

        /// <summary>Writes <paramref name="zipPath"/> (replacing it) from <paramref name="settings"/> and the files under <paramref name="userRoot"/>.</summary>
        public static void Export(string zipPath, IEnumerable<ApplicationSettingsBase> settings, string userRoot, string? vikingVersion)
        {
            string temp = zipPath + ".tmp";
            if (File.Exists(temp))
                File.Delete(temp);

            using (ZipArchive zip = ZipFile.Open(temp, ZipArchiveMode.Create))
            {
                WriteText(zip, ManifestEntry, JsonConvert.SerializeObject(
                    new Manifest { Exported = DateTime.UtcNow, Viking = vikingVersion }, Formatting.Indented));

                foreach (ApplicationSettingsBase s in settings)
                {
                    SortedDictionary<string, string> values = new(StringComparer.Ordinal);
                    foreach (SettingsProperty property in UserScoped(s))
                    {
                        _ = s[property.Name]; // loads the value, so PropertyValues holds it
                        if (s.PropertyValues[property.Name]?.SerializedValue is string text)
                            values[property.Name] = text;
                    }

                    WriteText(zip, SettingsFolder + s.GetType().FullName + ".json", JsonConvert.SerializeObject(values, Formatting.Indented));
                }

                if (Directory.Exists(userRoot))
                {
                    string root = Path.GetFullPath(userRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                    foreach (string file in Directory.GetFiles(root, "*", SearchOption.AllDirectories))
                    {
                        string relative = file.Substring(root.Length).Replace(Path.DirectorySeparatorChar, '/');
                        zip.CreateEntryFromFile(file, UserDataFolder + relative);
                    }
                }
            }

            if (File.Exists(zipPath))
                File.Delete(zipPath);
            File.Move(temp, zipPath);
        }

        /// <summary>Reads the manifest of <paramref name="zipPath"/>; throws <see cref="InvalidDataException"/> when it is not a settings archive this Viking can read.</summary>
        public static Manifest ReadManifest(string zipPath)
        {
            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            return ReadManifest(zip);
        }

        /// <summary>
        /// Applies <paramref name="zipPath"/>: each setting to the matching class in <paramref name="settings"/> (then saved), and
        /// each user file to <paramref name="userRoot"/>, replacing a file of the same name. Files the archive does not hold are kept.
        /// </summary>
        public static ImportResult Import(string zipPath, IEnumerable<ApplicationSettingsBase> settings, string userRoot)
        {
            using ZipArchive zip = ZipFile.OpenRead(zipPath);
            ReadManifest(zip);

            Dictionary<string, ApplicationSettingsBase> byName = settings.ToDictionary(s => s.GetType().FullName!, StringComparer.Ordinal);
            int applied = 0, skipped = 0, files = 0;
            string root = Path.GetFullPath(userRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;

            foreach (ZipArchiveEntry entry in zip.Entries)
            {
                if (entry.FullName.StartsWith(SettingsFolder, StringComparison.Ordinal) && entry.FullName.EndsWith(".json", StringComparison.Ordinal))
                {
                    string className = entry.FullName.Substring(SettingsFolder.Length, entry.FullName.Length - SettingsFolder.Length - ".json".Length);
                    Dictionary<string, string>? values = JsonConvert.DeserializeObject<Dictionary<string, string>>(ReadText(entry));
                    if (values is null)
                        continue;
                    if (!byName.TryGetValue(className, out ApplicationSettingsBase? target))
                    {
                        skipped += values.Count;
                        continue;
                    }

                    Dictionary<string, SettingsProperty> properties = UserScoped(target).ToDictionary(p => p.Name, StringComparer.Ordinal);
                    foreach (KeyValuePair<string, string> pair in values)
                    {
                        if (!properties.TryGetValue(pair.Key, out SettingsProperty? property))
                        {
                            skipped++;
                            continue;
                        }

                        try
                        {
                            SettingsPropertyValue value = new(property) { SerializedValue = pair.Value };
                            target[pair.Key] = value.PropertyValue;
                            applied++;
                        }
                        catch (Exception e) when (e is not OutOfMemoryException)
                        {
                            System.Diagnostics.Trace.WriteLine($"Import settings: skipped {className}.{pair.Key}: {e.Message}", "Viking");
                            skipped++;
                        }
                    }

                    target.Save();
                }
                else if (entry.FullName.StartsWith(UserDataFolder, StringComparison.Ordinal) && !entry.FullName.EndsWith("/", StringComparison.Ordinal))
                {
                    string destination = Path.GetFullPath(Path.Combine(root, entry.FullName.Substring(UserDataFolder.Length)));
                    if (!destination.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException($"The settings file names a path outside the Viking folder: {entry.FullName}");

                    Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
                    entry.ExtractToFile(destination, overwrite: true);
                    files++;
                }
            }

            return new ImportResult(applied, skipped, files);
        }

        private static IEnumerable<SettingsProperty> UserScoped(ApplicationSettingsBase settings) =>
            settings.Properties.Cast<SettingsProperty>().Where(p => p.Attributes.ContainsKey(typeof(UserScopedSettingAttribute)));

        private static Manifest ReadManifest(ZipArchive zip)
        {
            ZipArchiveEntry entry = zip.GetEntry(ManifestEntry)
                ?? throw new InvalidDataException("This is not a Viking settings file: it has no manifest.json.");
            Manifest manifest = JsonConvert.DeserializeObject<Manifest>(ReadText(entry))
                ?? throw new InvalidDataException("This Viking settings file has an empty manifest.json.");
            if (manifest.FormatName != Format)
                throw new InvalidDataException("This is not a Viking settings file.");
            if (manifest.Version > FormatVersion)
                throw new InvalidDataException($"This settings file was written by a newer Viking (format {manifest.Version}); update Viking to import it.");
            return manifest;
        }

        private static void WriteText(ZipArchive zip, string name, string text)
        {
            using StreamWriter writer = new(zip.CreateEntry(name).Open());
            writer.Write(text);
        }

        private static string ReadText(ZipArchiveEntry entry)
        {
            using StreamReader reader = new(entry.Open());
            return reader.ReadToEnd();
        }
    }
}
