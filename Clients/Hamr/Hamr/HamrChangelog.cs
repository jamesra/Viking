using System;
using System.IO;
using Viking.Common;
using Viking.UI.WPF.Forms;

namespace Hamr
{
    /// <summary>
    /// The user changelog (<c>HamrChangelog.md</c>), installed beside Hamr.exe and shown in Viking's change log window: from
    /// Help > Change Log, and once the first time each version starts.
    /// </summary>
    internal static class HamrChangelog
    {
        internal static string FilePath => Path.Combine(AppContext.BaseDirectory, "HamrChangelog.md");

        public static void Show() => ChangelogWindow.Show(FilePath, "Hamr Change Log");

        /// <summary>The markers are kept beside <see cref="HamrSettings"/>, one per version.</summary>
        public static void ShowIfFirstRunOfVersion() =>
            ChangelogWindow.ShowIfFirstRun(FilePath, "Hamr", HamrText.Version,
                Path.Combine(UserDataPaths.Root, "HamrChangelogShown", HamrText.Version));
    }
}
