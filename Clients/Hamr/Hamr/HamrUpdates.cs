using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using Velopack;

namespace Hamr
{
    /// <summary>
    /// Release channel and Velopack updates.  The unsigned test build (MSBuild <c>HamrTestChannel=true</c>) updates from
    /// Software/HamrTest; the signed build from Software/Hamr.
    /// </summary>
    internal static class HamrUpdates
    {
#if HAMR_TEST_CHANNEL
        public const string UpdateUrl = "https://websvc.codepharm.net/Software/HamrTest";
#else
        public const string UpdateUrl = "https://websvc.codepharm.net/Software/Hamr";
#endif

        /// <summary>
        /// Checks the feed once the window is up; when a newer release exists, offers to download it and restart.
        /// Runs only in an installed copy, and never stops Hamr on a failure.
        /// </summary>
        public static async Task CheckAsync(Window owner)
        {
            try
            {
                UpdateManager mgr = new(UpdateUrl);
                if (!mgr.IsInstalled)
                    return;

                UpdateInfo update = await mgr.CheckForUpdatesAsync();
                if (update is null)
                    return;

                string version = update.TargetFullRelease.Version.ToString();
                if (MessageBox.Show(owner, $"Hamr {version} is available. Download it and restart now?", Program.AppTitle,
                        MessageBoxButton.YesNo, MessageBoxImage.Information) != MessageBoxResult.Yes)
                    return;

                await mgr.DownloadUpdatesAsync(update);
                mgr.ApplyUpdatesAndRestart(update.TargetFullRelease);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[Velopack] Update check failed: {ex.Message}");
            }
        }
    }
}
