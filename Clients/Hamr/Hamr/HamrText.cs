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
        /// (RC1 is a public volume; 4568 is a cone bipolar cell with its body, branches and synapses, which meshes in seconds and
        /// has few failed slices: 10, when structure 180 had 67, 2026-12-24).
        /// </summary>
        public const string FirstStep =
            "Hamr turns a cell's annotations into a 3D mesh.\n" +
            "Choose a volume and type a structure ID on the left,\n" +
            "for example RC1 and 4568, then press Mesh.";

        /// <summary>
        /// The empty area shows the first step until a mesh starts; a load that fails drops its view, so it returns.
        /// </summary>
        public static bool FirstStepShown(bool hasView) => !hasView;

        /// <summary>"1 structure", "5 structures".</summary>
        public static string Structures(int count) => count == 1 ? "1 structure" : $"{count} structures";

        /// <summary>
        /// Status bar text for a run whose structures are known.  <paramref name="done"/> counts the ones it is through with
        /// while it runs, and the ones that can be saved once it was stopped.  <paramref name="requested"/> is how many IDs
        /// were entered; when <paramref name="childrenIncluded"/> and the run has more structures than that, the count
        /// says it includes the children (synapses and so on).
        /// </summary>
        public static string Progress(int done, int total, bool stopped, int requested, bool childrenIncluded) =>
            stopped && done < total ? $"Stopped: {done} of {total} structures are finished"
            : done < total ? $"Meshing: {done} of {total} structures"
            : childrenIncluded && requested > 0 && total > requested
                ? $"Meshed {total} structures: {(requested == 1 ? "your structure and its" : $"your {requested} structures and their")} child structures (synapses and so on)"
                : $"Meshed {Structures(total)}";

        //Commands that are on a menu and also have a key.  The hotkey list names them as the menu does; the underscore
        //marks the menu's access key.
        public const string ProgressBoxes = "Show progress _boxes", HideInnerFaces = "Hide inner _faces", InvertZAxis = "Invert _Z axis",
            ResetCamera = "_Reset camera", SaveMesh = "_Save Mesh...", SaveEachStructure = "Save _Each Structure...", BrokenSurface = "Broken surface (red)";

        /// <summary>A menu command's name in running text: "Save Mesh", not "_Save Mesh...".</summary>
        public static string Plain(string menuHeader) => menuHeader.Replace("_", "").TrimEnd('.');

        /// <summary>Status bar text while turns pivot about a point set with P.</summary>
        public const string PivotSet = "Turning about the point set with P (P or Esc lets it go)";

        /// <summary>How the hotkey list marks a button of a gamepad; its rows come after the keys.</summary>
        public const string Gamepad = "Gamepad ";

        /// <summary>Said instead of opening the window when Windows offers no graphics adapter.</summary>
        public const string NoGraphics =
            "Hamr could not start its 3D view, because Windows reports no display or no graphics adapter that supports DirectX 11.\n\n" +
            "If you use Remote Desktop, start Hamr again while you are connected. Otherwise update the graphics driver.\n\n" +
            "Meshing without a window still works: add -q and an output folder (-o) to the command line.";

        /// <summary>What a slice is, said wherever the word first meets the user.</summary>
        public const string SliceDefinition = "a slice is the gap between two neighbouring sections";

        /// <summary>
        /// Status bar text for slices that could not be meshed, and the part of it that opens the report's folder.
        /// </summary>
        /// <param name="Text">The whole sentence.</param>
        /// <param name="Link">The report's file name, which ends <paramref name="Text"/>; null when there is no report file.</param>
        public readonly record struct FailedSlicesText(string Text, string Link);

        /// <summary>
        /// Status bar text for slices that could not be meshed.  <paramref name="reportPath"/> is the report file when
        /// one was written, else null; <paramref name="problem"/> then says why there is none.  Only the file's name is
        /// shown: the window makes it open the folder.
        /// </summary>
        public static FailedSlicesText FailedSlices(int failed, string reportPath, string problem = null)
        {
            if (failed == 0)
                return new("No failed slices", null);

            string text = $"{failed} slice(s) could not be meshed, so the surface may have gaps there ({SliceDefinition}).";
            if (reportPath is not null)
            {
                string name = System.IO.Path.GetFileName(reportPath);
                return new($"{text} The list is saved in {name}", name);
            }

            return new(problem is null ? text : $"{text} {problem}", null);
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

        /// <summary>The two number boxes under Advanced, named the same on the panel and in a message about them.</summary>
        public const string ContourSpacing = "Contour vertex spacing", ContourTolerance = "Contour tolerance";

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

        /// <summary>Details: which way up the 3D view is.</summary>
        public static string ZAxis(bool inverted) =>
            inverted ? "Z axis flipped in this view (key I flips it back)" : "Z axis as in the volume (key I flips it)";

        /// <summary>
        /// Details: the triangle that was clicked.  <paramref name="locations"/> are the annotations it joins, each with its
        /// section when known; <paramref name="unlocated"/> counts its corners that Hamr added and no annotation has.
        /// </summary>
        public static string Selection(ulong structure, IReadOnlyList<(ulong ID, int? Section)> locations, int unlocated) =>
            $"Structure {structure}  Locations " +
            (locations.Count == 0 ? "none" : string.Join(", ", locations.Select(l => l.Section is { } z ? $"{l.ID} (section {z})" : $"{l.ID}"))) +
            (unlocated > 0 ? $" (+{unlocated} added by Hamr, with no location)" : "");

        /// <summary>Details: what the slice colours mean (shown while the progress boxes are on).</summary>
        public const string SliceColours =
            "Slice colours (key B shows them, key R only the red ones): gray = being built, blue = waiting to be joined, " +
            "yellow = small flaw, orange = holes or inside-out faces, red = broken surface";

        /// <summary>Details: the kinds of failed slice, with the counts that are not zero.</summary>
        public static string FailedSliceKinds(int topology, int surfaceFailed, int brokenSurface, int unconnected)
        {
            List<string> parts = new(4);
            if (topology > 0)
                parts.Add($"{topology} whose outlines Hamr could not arrange");
            if (surfaceFailed > 0)
                parts.Add($"{surfaceFailed} where building the surface failed");
            if (brokenSurface > 0)
                parts.Add($"{brokenSurface} with a broken surface");
            if (unconnected > 0)
                parts.Add($"{unconnected} with linked outlines but no surface between them");
            return string.Join(", ", parts);
        }

        /// <summary>Details: how many slices could not be meshed, and why.</summary>
        public static string FailedSliceWarning(int total, string kinds) => $"{total} slice(s) could not be meshed: {kinds}";

        /// <summary>Details: a Viking link was asked for on a mesh that has no volume to link to.</summary>
        public const string NoVolumeForViking = "Viking was not opened: this mesh was not loaded from a volume Hamr can link to.";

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
