using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace Viking.UI.Controls
{
    /// <summary>
    /// Renders toolbar glyphs drawn on a 16-unit design grid at the requested pixel size (for high-DPI) and caches
    /// one bitmap per size. Used by the zoom toolbar here and the annotation-mode toolbar in WebAnnotation.
    /// </summary>
    public static class ToolbarIconCache
    {
        private const float DesignSize = 16f;

        /// <summary>
        /// Returns the cached glyph at <paramref name="pixelSize"/> square (at least 16), drawing it with
        /// <paramref name="draw"/> in design units on first use. Cached bitmaps live for the process.
        /// </summary>
        public static Image GetOrCreate(Dictionary<int, Image> cache, int pixelSize, System.Action<Graphics> draw)
        {
            pixelSize = System.Math.Max(16, pixelSize);
            if (cache.TryGetValue(pixelSize, out Image? existing))
                return existing;

            Bitmap bmp = new(pixelSize, pixelSize);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.Clear(Color.Transparent);
                g.ScaleTransform(pixelSize / DesignSize, pixelSize / DesignSize);
                draw(g);
            }

            cache[pixelSize] = bmp;
            return bmp;
        }
    }
}
