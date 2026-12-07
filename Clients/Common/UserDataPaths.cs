using System;
using System.IO;

namespace Viking.Common
{
    /// <summary>
    /// Where Viking keeps what the user made: bookmarks, section references and crushed-channel contrast. They live in
    /// <c>%APPDATA%\Viking</c>, apart from the install folder (<c>%LOCALAPPDATA%\Viking</c>, which a Velopack uninstall
    /// deletes) and from the image cache, which may be trimmed or cleared at any time (q000965, 2026-12-07). Downloaded
    /// files (images, transforms, the annotation hotkeys file) and logs stay under <c>%LOCALAPPDATA%\Viking</c>.
    /// </summary>
    /// <remarks>
    /// Layout: <c>%APPDATA%\Viking\CrushContrast.xml</c>, <c>%APPDATA%\Viking\Volumes\&lt;volume&gt;\Bookmarks\</c> and
    /// <c>%APPDATA%\Viking\Volumes\&lt;volume&gt;\section-references.json</c>. Files written by an earlier Viking under
    /// <c>%LOCALAPPDATA%\Viking\Cache\&lt;volume&gt;\</c> are moved here once at startup (<c>UserDataMigration</c>).
    /// </remarks>
    public static class UserDataPaths
    {
        /// <summary>The folder name under the roaming and local application data folders.</summary>
        public const string AppFolderName = "Viking";

        /// <summary>Per-volume folders under <see cref="Root"/>.</summary>
        public const string VolumesFolderName = "Volumes";

        public const string BookmarksFolderName = "Bookmarks";
        public const string SectionReferencesFileName = "section-references.json";
        public const string CrushContrastFileName = "CrushContrast.xml";

        /// <summary><c>%APPDATA%\Viking</c>.</summary>
        public static string Root { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), AppFolderName);

        /// <summary><c>%LOCALAPPDATA%\Viking</c>: the install folder, image cache and logs.</summary>
        public static string LocalRoot { get; } =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppFolderName);

        /// <summary>The user-data folder of volume <paramref name="volumeName"/> under <paramref name="root"/>.</summary>
        public static string VolumeFolder(string volumeName, string root = null) =>
            Path.Combine(root ?? Root, VolumesFolderName, volumeName);

        public static string BookmarksFolder(string volumeName, string root = null) =>
            Path.Combine(VolumeFolder(volumeName, root), BookmarksFolderName);

        public static string CrushContrastFile(string root = null) => Path.Combine(root ?? Root, CrushContrastFileName);
    }
}
