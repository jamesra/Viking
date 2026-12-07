using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Viking.Common
{
    /// <summary>
    /// Moves the user's files from where earlier Vikings kept them (<c>%LOCALAPPDATA%\Viking</c>, the install folder) to
    /// <see cref="UserDataPaths.Root"/> (q000965, 2026-12-07). Run once at startup, before anything reads them:
    /// <list type="bullet">
    /// <item><c>Cache\&lt;volume&gt;\Bookmarks\*</c> to <c>Volumes\&lt;volume&gt;\Bookmarks\</c></item>
    /// <item><c>Cache\&lt;volume&gt;\section-references.json</c> to <c>Volumes\&lt;volume&gt;\</c></item>
    /// <item><c>CrushContrast.xml</c> to the root</item>
    /// </list>
    /// A file already at the destination is replaced only when the old one is newer. When the destination is newer the old
    /// file is deleted if it is identical and otherwise left where it is (and reported again next start), so nothing the user
    /// made is lost. The annotation hotkeys file (<c>WebAnnotation\UserSettings.xml</c>) is a download and stays in the cache.
    /// </summary>
    public static class UserDataMigration
    {
        public enum Outcome { Moved, Replaced, DuplicateRemoved, KeptBoth }

        public readonly record struct Step(string Source, string Destination, Outcome Outcome);

        /// <summary>Moves the files from <paramref name="localRoot"/> to <paramref name="userRoot"/> and says what happened to each.</summary>
        public static IReadOnlyList<Step> Run(string localRoot, string userRoot)
        {
            List<Step> steps = [];

            string cache = Path.Combine(localRoot, "Cache");
            if (Directory.Exists(cache))
            {
                foreach (string volumeDir in Directory.GetDirectories(cache))
                {
                    string volume = Path.GetFileName(volumeDir);

                    string bookmarks = Path.Combine(volumeDir, UserDataPaths.BookmarksFolderName);
                    if (Directory.Exists(bookmarks))
                    {
                        foreach (string file in Directory.GetFiles(bookmarks))
                            MoveFile(file, Path.Combine(UserDataPaths.BookmarksFolder(volume, userRoot), Path.GetFileName(file)), steps);

                        TryDeleteEmptyFolder(bookmarks);
                    }

                    string references = Path.Combine(volumeDir, UserDataPaths.SectionReferencesFileName);
                    if (File.Exists(references))
                        MoveFile(references, Path.Combine(UserDataPaths.VolumeFolder(volume, userRoot), UserDataPaths.SectionReferencesFileName), steps);
                }
            }

            string crush = Path.Combine(localRoot, UserDataPaths.CrushContrastFileName);
            if (File.Exists(crush))
                MoveFile(crush, UserDataPaths.CrushContrastFile(userRoot), steps);

            return steps;
        }

        /// <summary>Runs <see cref="Run"/> on the real folders and traces each step; never throws.</summary>
        public static void RunAtStartup()
        {
            try
            {
                foreach (Step step in Run(UserDataPaths.LocalRoot, UserDataPaths.Root))
                {
                    System.Diagnostics.Trace.WriteLine(step.Outcome == Outcome.KeptBoth
                        ? $"User data: kept {step.Source}; {step.Destination} is newer and differs"
                        : $"User data: {step.Outcome} {step.Source} -> {step.Destination}", "Viking");
                }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException)
            {
                System.Diagnostics.Trace.WriteLine($"User data: could not move the user files to {UserDataPaths.Root}: {e.Message}", "Viking");
            }
        }

        private static void MoveFile(string source, string destination, List<Step> steps)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(destination)!);
            if (!File.Exists(destination))
            {
                File.Move(source, destination);
                steps.Add(new Step(source, destination, Outcome.Moved));
                return;
            }

            if (File.GetLastWriteTimeUtc(source) > File.GetLastWriteTimeUtc(destination))
            {
                File.Copy(source, destination, overwrite: true);
                File.Delete(source);
                steps.Add(new Step(source, destination, Outcome.Replaced));
                return;
            }

            if (File.ReadAllBytes(source).SequenceEqual(File.ReadAllBytes(destination)))
            {
                File.Delete(source);
                steps.Add(new Step(source, destination, Outcome.DuplicateRemoved));
                return;
            }

            steps.Add(new Step(source, destination, Outcome.KeptBoth));
        }

        private static void TryDeleteEmptyFolder(string folder)
        {
            try
            {
                if (!Directory.EnumerateFileSystemEntries(folder).Any())
                    Directory.Delete(folder);
            }
            catch (IOException)
            {
            }
        }
    }
}
