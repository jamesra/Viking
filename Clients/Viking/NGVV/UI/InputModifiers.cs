using System.Windows.Forms;

namespace Viking.UI
{
    /// <summary>
    /// The modifier keys held now, for mouse and pen gestures. Read this instead of <see cref="Control.ModifierKeys"/>, so the
    /// clip recorder's mouse steps (<c>--demo --record</c>) can hold Shift, Ctrl or Alt without touching the keyboard.
    /// </summary>
    public static class InputModifiers
    {
        /// <summary>The modifiers the recorder holds, or null for the real keyboard. Only the clip recorder sets it.</summary>
        public static Keys? Override { get; set; }

        public static Keys Current => Override ?? Control.ModifierKeys;
    }
}
