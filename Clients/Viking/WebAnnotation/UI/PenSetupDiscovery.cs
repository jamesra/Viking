using Viking.UI;
using Viking.UI.Controls;

namespace WebAnnotation.UI
{
    /// <summary>
    /// Remembers whether this user has used a pen and pressed its barrel button, so Annotation Preferences can open
    /// Advanced Settings (where the barrel button is set) for pen users who have not found the button yet
    /// (review q001281, James, 2026-12-08). Windows does not say whether a pen has a button until it is pressed, so a
    /// pen without one keeps the section open; that only makes the dialog longer.
    /// </summary>
    internal static class PenSetupDiscovery
    {
        /// <summary>Starts watching <paramref name="viewer"/>'s pen events.</summary>
        public static void Attach(SectionViewerControl viewer)
        {
            viewer.OnPenEnterRange += OnPenSeen;
            viewer.OnPenButtonDown += OnBarrelButtonDown;
        }

        /// <summary>True when Annotation Preferences should open with Advanced Settings expanded.</summary>
        public static bool ShouldExpandAdvancedSettings =>
            ShouldExpand(Properties.Settings.Default.PenUsed, Properties.Settings.Default.BarrelButtonUsed);

        internal static bool ShouldExpand(bool penUsed, bool barrelButtonUsed) => penUsed && !barrelButtonUsed;

        private static void OnPenSeen(object sender, PenEventArgs e)
        {
            if (Properties.Settings.Default.PenUsed)
                return;

            Properties.Settings.Default.PenUsed = true;
            Properties.Settings.Default.Save();
        }

        /// <summary>Fires for the button chosen as the barrel button (<see cref="BarrelButtonBinding"/>).</summary>
        private static void OnBarrelButtonDown(object sender, PenEventArgs e)
        {
            if (Properties.Settings.Default.BarrelButtonUsed)
                return;

            Properties.Settings.Default.PenUsed = true;
            Properties.Settings.Default.BarrelButtonUsed = true;
            Properties.Settings.Default.Save();
        }
    }
}
