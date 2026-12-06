using System;
using System.Collections.Generic;

namespace Viking.Demo
{
    /// <summary>
    /// A Pen Mode stroke started by <see cref="UI.State.PenForRecording"/>: the real stroke command, fed the clip's points,
    /// then the real choice buttons. Nothing is saved; disposing cancels whatever is shown. UI thread.
    /// </summary>
    public interface IPenDemo : IDisposable
    {
        /// <summary>Adds one point (volume pixels, current section) to the stroke, as a pen move in contact would.</summary>
        void AddPoint(Geometry.Vector2 point);

        /// <summary>
        /// Ends the stroke as lifting the pen would and shows the choice buttons; returns their captions (line breaks as
        /// spaces). Throws <see cref="InvalidOperationException"/> when the stroke offers no choice.
        /// </summary>
        IReadOnlyList<string> Finish();

        /// <summary>Shows the choice captioned <paramref name="label"/> as hovering its button does; nothing runs.</summary>
        void Highlight(string label);

        /// <summary>
        /// Runs the highlighted choice as clicking it does, keeping the edited outline in memory for the rest of the clip
        /// (record mode never saves). Only edits of an existing outline may be kept; anything else throws.
        /// </summary>
        void Keep();
    }
}
