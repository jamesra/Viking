using System;

namespace Viking.Common
{
    /// <summary>
    /// Where a captured figure's scale bar goes (Capture Screen, Export Frames; James, q000953, 2026-12-06). The bar is sized
    /// for the whole image; a capture split into several files gets it only on the bottom-right one.
    /// </summary>
    [Flags]
    public enum CaptureScaleBarOptions
    {
        /// <summary>No scale bar.</summary>
        None = 0,

        /// <summary>Drawn into the lower-right corner of the image (the bottom-right file of a split capture).</summary>
        OnImage = 1,

        /// <summary>Saved as <c>&lt;name&gt;_scalebar.png</c>: the bar in black on a transparent background, to place in a figure.</summary>
        SeparateFile = 2,
    }
}
