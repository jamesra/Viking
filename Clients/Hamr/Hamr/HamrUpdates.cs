using System;
using System.Diagnostics;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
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
        /// Checks the feed once the window is up and, when a newer release exists, shows a bar that offers it.  A bar
        /// leaves the window usable; a message box would hold up the 3D view until it is answered.
        /// Runs only in an installed copy, and never stops Hamr on a failure.
        /// </summary>
        /// <param name="bar">Empty, collapsed border in the window; shown and filled when there is an update.</param>
        /// <param name="mayRestart">Asked before restarting; false while something must finish first.</param>
        public static async Task CheckAsync(Border bar, Func<bool> mayRestart)
        {
            try
            {
                UpdateManager mgr = new(UpdateUrl);
                if (!mgr.IsInstalled)
                    return;

                UpdateInfo update = await mgr.CheckForUpdatesAsync();
                if (update is not null)
                    Offer(bar, update.TargetFullRelease.Version.ToString(), async progress =>
                    {
                        await mgr.DownloadUpdatesAsync(update, progress);
                        if (mayRestart())
                            mgr.ApplyUpdatesAndRestart(update.TargetFullRelease);
                    });
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[Velopack] Update check failed: {ex.Message}");
            }
        }

        /// <summary>Fill and show the bar.</summary>
        /// <param name="install">Downloads and restarts; reports percent, and returns only when it did not restart.</param>
        internal static void Offer(Border bar, string version, Func<Action<int>, Task> install)
        {
            TextBlock text = new() { Text = $"Hamr {version} is available.", VerticalAlignment = VerticalAlignment.Center };
            Button update = new() { Content = "Update and restart", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(12, 0, 0, 0) };
            Button later = new() { Content = "Later", Padding = new Thickness(8, 1, 8, 1), Margin = new Thickness(6, 0, 0, 0) };
            later.Click += (_, _) => bar.Visibility = Visibility.Collapsed;
            update.Click += async (_, _) =>
            {
                update.IsEnabled = later.IsEnabled = false;
                try
                {
                    await install(percent => bar.Dispatcher.BeginInvoke(() => text.Text = $"Downloading Hamr {version}: {percent} %"));
                    text.Text = $"Hamr {version} is downloaded. Press Update and restart again when the mesh is saved.";
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[Velopack] Update failed: {ex}");
                    text.Text = $"Hamr {version} could not be installed, so this version stays: {ex.Message}";
                }
                update.IsEnabled = later.IsEnabled = true;
            };

            bar.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { text, update, later } };
            bar.Background = SystemColors.InfoBrush;
            bar.Padding = new Thickness(8, 4, 8, 4);
            bar.Visibility = Visibility.Visible;
        }
    }
}
