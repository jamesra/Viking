using AnnotationVizLib;
using System;
using System.Collections.Generic;
using System.Linq;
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

        /// <summary>
        /// Status bar text for a run whose structures are known.  <paramref name="done"/> counts the ones it is through with
        /// while it runs, and the ones that can be saved once it was stopped.
        /// </summary>
        public static string Progress(int done, int total, bool stopped) =>
            stopped && done < total ? $"Stopped: {done} of {total} structures are finished"
            : done < total ? $"Meshing: {done} of {total} structures"
            : $"Meshed {total} structures";

        /// <summary>What a slice is, said wherever the word first meets the user.</summary>
        public const string SliceDefinition = "a slice is the gap between two neighbouring sections";

        /// <summary>
        /// Status bar text for slices that could not be meshed.  <paramref name="reportPath"/> is the report file when
        /// one was written, else null; <paramref name="problem"/> then says why there is none.
        /// </summary>
        public static string FailedSlices(int failed, string reportPath, string problem = null)
        {
            if (failed == 0)
                return "No failed slices";

            string text = $"{failed} slice(s) could not be meshed, so the surface may have gaps there ({SliceDefinition}).";
            return reportPath is not null ? $"{text} The list is saved in {reportPath}" : problem is null ? text : $"{text} {problem}";
        }

        /// <summary>What the structure box takes; the rules are <see cref="Hamr.Core.StructureSearch"/>'s.</summary>
        public const string StructureHelp =
            "What to mesh, separated by commas:\n" +
            "180 or 180-185: structure IDs, which spaces can separate too\n" +
            "CBb3: every cell whose label contains this\n" +
            "CBb?: the whole label, where ? is any character and * any number of them\n" +
            "\"CBb3\": exactly this label\n" +
            "/^CBb[34]$/: a regular expression\n" +
            "Each cell is meshed together with its child structures, such as synapses.";

        /// <summary>Every registration correction, as the window lists them.</summary>
        public static IReadOnlyDictionary<CorrectionMode, string> Corrections { get; } = new Dictionary<CorrectionMode, string>
        {
            [CorrectionMode.None] = "None",
            [CorrectionMode.Neighbor] = "Neighbor (default)",
            [CorrectionMode.CurveFit] = "Curve fit",
            [CorrectionMode.All] = "Neighbor, then curve fit"
        };

        /// <summary>
        /// Status bar text for the triangle under the cursor.  <paramref name="locations"/> are the ones its corners come
        /// from, nearest first: a triangle spans two sections, so it usually joins two locations.
        /// </summary>
        public static string LocationUnderCursor(IReadOnlyList<(ulong ID, int Section)> locations, ulong structure) =>
            locations.Count == 0
                ? $"No location: Hamr added this part of structure {structure}"
                : $"Location {string.Join(" - ", locations.Select(l => $"{l.ID} (section {l.Section})"))}, structure {structure}";

        /// <summary>Status bar text for a magenta outline.</summary>
        public static string UnconnectedOutline(ulong location, int section, ulong structure) =>
            $"Location {location} (section {section}), structure {structure}: linked to a neighbour, but no surface could be built between them";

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
