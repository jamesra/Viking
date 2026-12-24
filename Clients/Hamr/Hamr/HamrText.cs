using System;
using System.Reflection;

namespace Hamr
{
    /// <summary>Words the window shows a new user that depend on state, kept apart from the layout so tests can read them.</summary>
    internal static class HamrText
    {
        /// <summary>The how-to page for a first mesh (Help > Getting started).</summary>
        public const string GettingStartedUrl = "https://connectomes.pitt.edu/how-to/make-a-3d-mesh-of-a-cell-with-hamr.html";

        /// <summary>
        /// Shown in the empty 3D area before the first mesh: what Hamr is, and the first step with a real example
        /// (RC1 is a public volume; 180 is a small structure in it).
        /// </summary>
        public const string FirstStep =
            "Hamr turns a cell's annotations into a 3D mesh.\n" +
            "Choose a volume and type a structure ID on the left,\n" +
            "for example RC1 and 180, then press Mesh.";

        /// <summary>
        /// The empty area shows the first step until a mesh starts; a load that fails drops its view, so it returns.
        /// </summary>
        public static bool FirstStepShown(bool hasView) => !hasView;

        /// <summary>What a slice is, said wherever the word first meets the user.</summary>
        public const string SliceDefinition = "a slice is the gap between two neighbouring sections";

        /// <summary>
        /// Status bar text for slices that could not be meshed.  <paramref name="reportPath"/> is the report file when
        /// one was written, else null.
        /// </summary>
        public static string FailedSlices(int failed, string reportPath)
        {
            if (failed == 0)
                return "No failed slices";

            string text = $"{failed} slice(s) could not be meshed, so the surface may have gaps there ({SliceDefinition}).";
            return reportPath is null ? text : $"{text} The list is saved in {reportPath}";
        }

        /// <summary>The program version without the build metadata the SDK appends (+commit).</summary>
        public static string Version
        {
            get
            {
                Assembly assembly = typeof(HamrText).Assembly;
                string version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
                                 ?? assembly.GetName().Version?.ToString(3) ?? "unknown";
                int plus = version.IndexOf('+');
                return plus < 0 ? version : version[..plus];
            }
        }

        /// <summary>Help > About Hamr.</summary>
        public static string About(string version) =>
            $"Hamr (Viking Mesh) {version}\n\n" +
            "Hamr builds 3D meshes of cells and their child structures from Viking annotations, and saves them as glTF or COLLADA files.";
    }
}
