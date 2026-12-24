#nullable enable

using System;
using System.Diagnostics;
using System.IO;
using System.Windows.Forms.Integration;
using Viking.UI.Forms;
using Viking.UI.WPF.Forms;

namespace Viking.UI
{
    /// <summary>
    /// The user changelog (<c>VikingChangelog.md</c>), installed beside Viking.exe: shown from Help > Change Log, and once the
    /// first time each version starts.
    /// </summary>
    public static class ChangelogStartup
    {
        /// <summary>The changelog installed beside Viking.exe.</summary>
        public static string ChangelogPath => Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "VikingChangelog.md");

        /// <summary>Shows the changelog. Called from Help > Change Log.</summary>
        public static void Show() => ChangelogWindow.Show(ChangelogPath, "Viking Change Log", beforeShow: ElementHost.EnableModelessKeyboardInterop);

        /// <summary>
        /// Shows the changelog when this version of Viking starts for the first time. Each version keeps its own marker in its
        /// local application data folder, so going back to an older version does not show it again. Does nothing when the
        /// changelog is not installed. Called once the main window is shown, on the UI thread.
        /// </summary>
        public static void ShowIfFirstRunOfVersion()
        {
            string marker;
            try
            {
                marker = Path.Combine(System.Windows.Forms.Application.LocalUserAppDataPath, "ChangelogShown");
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"Change log first-run check skipped: {e.Message}");
                return;
            }

            ChangelogWindow.ShowIfFirstRun(ChangelogPath, "Viking", AboutBox.AssemblyVersion, marker, ElementHost.EnableModelessKeyboardInterop);
        }
    }
}
