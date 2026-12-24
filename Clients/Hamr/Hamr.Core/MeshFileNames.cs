using AnnotationVizLib;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Hamr.Core
{
    /// <summary>What a saved mesh is called, and what to tell the person when it could not be saved.</summary>
    public static class MeshFileNames
    {
        //Win32 error codes in the low word of an IOException's HResult.
        const int ErrorSharingViolation = 32;
        const int ErrorLockViolation = 33;
        const int ErrorHandleDiskFull = 39;
        const int ErrorDiskFull = 112;

        /// <summary>
        /// What explorer.exe takes to show <paramref name="path"/>: the file selected, or the folder alone when the file is
        /// gone.  Null when the folder is gone too.
        /// </summary>
        public static string ExplorerArguments(string path) =>
            File.Exists(path) ? $"/select,\"{path}\""
            : Path.GetDirectoryName(path) is { Length: > 0 } folder && Directory.Exists(folder) ? $"\"{folder}\""
            : null;

        /// <summary>Volume and structures: "RC1 180", or "RC1 180 and 2 more".</summary>
        public static string Label(string volume, IReadOnlyList<ulong> structures)
        {
            string ids = structures.Count switch
            {
                0 => "mesh",
                1 => $"{structures[0]}",
                _ => $"{structures[0]} and {structures.Count - 1} more"
            };
            return string.IsNullOrWhiteSpace(volume) ? ids : $"{volume.Trim()} {ids}";
        }

        /// <summary>The label of a run: its volume and the structures it was asked for that the volume has.</summary>
        /// <param name="volumeName">The volume's name when it is known.</param>
        public static string Label(MeshingOptions options, string volumeName, MorphologyGraph graph)
        {
            HashSet<ulong> found = [.. StructureLookup.AllIDs(graph)];
            ulong[] requested = [.. options.StructureIDs.Distinct().Where(found.Contains)];
            return Label(Volume(options, volumeName), requested.Length > 0 ? requested : [.. graph.Subgraphs.Keys]);
        }

        /// <summary>The volume's name when it is known; otherwise what its endpoint says.</summary>
        public static string Volume(MeshingOptions options, string volumeName) => volumeName ?? VolumeOf(options.EndpointParam);

        /// <summary>
        /// A volume's name from what was typed for it: a built-in name as it is, or the last part of an OData address
        /// that is not "OData" (https://host/RC1/OData is RC1).
        /// </summary>
        internal static string VolumeOf(string endpoint)
        {
            if (!Uri.TryCreate(endpoint, UriKind.Absolute, out Uri uri))
                return endpoint;

            return uri.Segments.Select(s => Uri.UnescapeDataString(s.Trim('/')))
                .LastOrDefault(s => s.Length > 0 && !s.Equals("OData", StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>The file name to suggest for a label: RC1_180.glb, RC1_180_and_2_more.glb.</summary>
        public static string Suggested(string label, string extension) =>
            string.Join('_', label.Split([' ', .. Path.GetInvalidFileNameChars()], StringSplitOptions.RemoveEmptyEntries)) + extension;

        /// <summary>What to ask before saving while some structures are still meshing, or after the run was stopped.</summary>
        public static string UnfinishedQuestion(int finished, int total, bool stopped) =>
            $"{finished} of {total} structures are finished. The others {(stopped ? "were stopped" : "are still being meshed")} and would be left out of the file.\n\n" +
            "Save the finished ones now?";

        /// <summary>What to ask before writing one file per structure.</summary>
        public static string SaveEachQuestion(int count, string folder) =>
            $"Save {(count == 1 ? "the finished structure" : $"each of the {count} finished structures")} to its own COLLADA file (.dae)?\n\n" +
            $"Folder: {folder}\nFiles with the same names are replaced.\n\n" +
            "To save everything in one file, choose File > Save Mesh.";

        /// <summary>What came of writing one file per structure.</summary>
        /// <param name="failures">One message per file that was not written.</param>
        public static string SavedEach(int saved, string folder, IReadOnlyList<string> failures) =>
            failures.Count == 0
                ? $"Saved {saved} {(saved == 1 ? "file" : "files")} to\n{folder}"
                : $"{saved} of {saved + failures.Count} files were saved to\n{folder}\n\nThe first problem:\n\n{failures[0]}";

        /// <summary>
        /// True when Windows looks to be protecting the folder.  Controlled folder access hides a file it kept a program from
        /// creating behind "could not find file", which writing a new file never means otherwise.  Replacing an older file
        /// there is refused as access denied, which a file marked read-only explains by itself.
        /// </summary>
        static bool FolderLooksProtected(string path, Exception cause) =>
            cause is FileNotFoundException
            || (cause is UnauthorizedAccessException && Directory.Exists(Path.GetDirectoryName(path))
                && !(File.Exists(path) && File.GetAttributes(path).HasFlag(FileAttributes.ReadOnly)));

        /// <summary>Why there is no failed-slice report at <paramref name="path"/>, short enough for the status bar.</summary>
        public static string ReportFailure(string path, Exception error) =>
            FolderLooksProtected(path, error.GetBaseException())
                ? $"The list was not saved: Windows may be protecting {Path.GetDirectoryName(path)}."
                : $"The list could not be saved in {Path.GetDirectoryName(path)}.";

        /// <summary>Why <paramref name="path"/> could not be written and what to do about it.</summary>
        public static string FailureMessage(string path, Exception error)
        {
            Exception cause = error.GetBaseException(); //The XML writer wraps the disk's error in its own.
            string reason = cause switch
            {
                _ when FolderLooksProtected(path, cause) =>
                    "Windows may be protecting this folder. Save to a folder outside Documents, Pictures and Desktop, " +
                    "or allow Hamr in Windows Security under Ransomware protection.",
                DirectoryNotFoundException => "The folder does not exist. Choose another folder.",
                UnauthorizedAccessException => "Windows does not allow writing there, or the file is read-only. Choose another folder or name.",
                IOException when (cause.HResult & 0xFFFF) is ErrorSharingViolation or ErrorLockViolation =>
                    "The file is open in another program. Close it there, or choose another name.",
                IOException when (cause.HResult & 0xFFFF) is ErrorDiskFull or ErrorHandleDiskFull =>
                    "The disk is full. Free some space, or choose another disk.",
                _ => cause.Message
            };
            string older = File.Exists(path) ? "\n\nThe older file with this name was not changed." : "";
            return $"The mesh was not saved to\n{path}\n\n{reason}{older}";
        }
    }
}
