using Viking.UI;
using Viking.VolumeModel;

namespace Viking.Demo
{
    /// <summary>
    /// View settings a clip recording sets with its <c>channel</c> and <c>contrast</c> ops (<see cref="ClipRecorder"/>).
    /// While <see cref="Active"/>, the drawing code reads these instead of the user's own settings, so a clip looks the
    /// same on every computer. UI thread.
    /// </summary>
    internal static class RecordingOverrides
    {
        /// <summary>True for the whole of a recording.</summary>
        public static bool Active { get; set; }

        /// <summary>The channels every section draws, or null for each section's own (<see cref="ViewModels.SectionViewModel.ChannelInfoArray"/>).</summary>
        public static ChannelInfo[]? Channels { get; set; }

        /// <summary>
        /// The crushed-channel window and gamma for every section, or null for the Auto window and gamma. The contrast the
        /// user saved on this computer (<see cref="CrushContrastStore"/>) is never used while recording.
        /// </summary>
        public static CrushContrastSetting? Contrast { get; set; }

        /// <summary>
        /// True while a <c>segment</c> step holds its proposal: frames then draw the active command (the painted seed and
        /// the server's outline), which a capture normally leaves out.
        /// </summary>
        public static bool DrawActiveCommand { get; set; }

        /// <summary>The context menu a right double-click opened during a recording, for the next <c>menu</c> step; null after it.</summary>
        public static System.Windows.Forms.ContextMenuStrip? OpenMenu { get; set; }
    }
}
