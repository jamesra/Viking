using System;
using System.Diagnostics;
using System.IO;
using System.Text.Json;
using Viking.Common;

namespace Hamr
{
    /// <summary>
    /// How the mouse and keyboard move the camera.  Speeds are relative to the view distance (how far away the thing
    /// you look at is), so they feel the same up close and far out.  The mouse defaults are those of the
    /// SBFSEM-pytools 3D view (see <see cref="MeshCameraControls"/>); the key defaults were chosen by eye on RC1 cells.
    /// </summary>
    public sealed class CameraSettings
    {
        /// <summary>How much of the way to the surface one wheel notch covers, in percent.</summary>
        public double ZoomPercentPerNotch { get; set; } = 5;

        /// <summary>Wheel forward moves away instead of closer.</summary>
        public bool ReverseWheel { get; set; }

        /// <summary>1 keeps the grabbed point under the cursor; 2 moves twice as far.</summary>
        public double PanSpeed { get; set; } = 1;

        /// <summary>Degrees the mesh turns when dragging across the full height.</summary>
        public double OrbitDegreesPerHeight { get; set; } = 360;

        /// <summary>View distances travelled per second while a movement key is held.</summary>
        public double KeySpeed { get; set; } = 0.4;

        /// <summary>Degrees per second while an arrow key is held.</summary>
        public double KeyOrbitDegreesPerSecond { get; set; } = 45;

        /// <summary>How many times faster the keys are with Shift held.</summary>
        public double ShiftMultiplier { get; set; } = 3;
    }

    /// <summary>What Hamr remembers between runs, one property per topic (a tab of the settings window).</summary>
    public sealed class HamrSettings
    {
        /// <summary>This user's settings, read from <see cref="FilePath"/> on first use.</summary>
        public static HamrSettings Current { get; } = Load(FilePath);

        /// <summary>Beside Viking's other per-user files, which survive an update or a reinstall.</summary>
        static string FilePath => Path.Combine(UserDataPaths.Root, "Hamr.json");

        static readonly JsonSerializerOptions Indented = new() { WriteIndented = true };

        public CameraSettings Camera { get; set; } = new();

        internal static HamrSettings Load(string path)
        {
            try
            {
                if (File.Exists(path))
                {
                    HamrSettings settings = JsonSerializer.Deserialize<HamrSettings>(File.ReadAllText(path)) ?? new();
                    settings.Camera ??= new();
                    return settings;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Trace.WriteLine($"Settings in {path} were not read, using defaults: {ex.Message}");
            }

            return new();
        }

        public void Save() => Save(FilePath);

        internal void Save(string path)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonSerializer.Serialize(this, Indented));
        }

        /// <summary>Names the settings window ("Hamr Properties").</summary>
        public override string ToString() => "Hamr";
    }
}
