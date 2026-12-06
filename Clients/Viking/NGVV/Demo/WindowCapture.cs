using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Viking.Demo
{
    /// <summary>
    /// Captures a shown top-level window, title bar included, as a bitmap for a clip frame. Uses PrintWindow with
    /// PW_RENDERFULLCONTENT, so the window may be off-screen or covered; WPF and WinForms windows both work.
    /// </summary>
    public static class WindowCapture
    {
        private const uint PW_RENDERFULLCONTENT = 2;
        private const int DWMWA_EXTENDED_FRAME_BOUNDS = 9;

        [StructLayout(LayoutKind.Sequential)]
        private struct RECT
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool GetWindowRect(IntPtr hWnd, out RECT rect);

        [DllImport("user32.dll", SetLastError = true)]
        private static extern bool PrintWindow(IntPtr hWnd, IntPtr hdc, uint flags);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hWnd, int attribute, out RECT value, int size);

        /// <summary>
        /// The window's visible frame (without the invisible resize border Windows 10 and later add), in device pixels.
        /// Throws <see cref="InvalidOperationException"/> when Windows cannot render it.
        /// </summary>
        public static Bitmap Capture(IntPtr hwnd)
        {
            if (!GetWindowRect(hwnd, out RECT window))
                throw new InvalidOperationException("the dialog's window has no size");
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) != 0)
                frame = window;

            int width = window.Right - window.Left;
            int height = window.Bottom - window.Top;
            if (width <= 0 || height <= 0)
                throw new InvalidOperationException("the dialog's window has no size");

            using Bitmap whole = new(width, height, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(whole))
            {
                IntPtr hdc = g.GetHdc();
                try
                {
                    if (!PrintWindow(hwnd, hdc, PW_RENDERFULLCONTENT))
                        throw new InvalidOperationException("Windows could not render the dialog (PrintWindow failed)");
                }
                finally
                {
                    g.ReleaseHdc(hdc);
                }
            }

            Rectangle visible = Rectangle.Intersect(
                new Rectangle(frame.Left - window.Left, frame.Top - window.Top, frame.Right - frame.Left, frame.Bottom - frame.Top),
                new Rectangle(0, 0, width, height));
            return whole.Clone(visible, PixelFormat.Format32bppArgb);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct POINT
        {
            public int X, Y;
        }

        [DllImport("user32.dll")]
        private static extern bool ClientToScreen(IntPtr hWnd, ref POINT point);

        /// <summary>
        /// Where the window's client area starts in a <see cref="Capture"/> of it, for drawing content Windows does not
        /// render off screen (WPF) into place.
        /// </summary>
        public static Point ClientOrigin(IntPtr hwnd)
        {
            if (!GetWindowRect(hwnd, out RECT window))
                return Point.Empty;
            if (DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out RECT frame, Marshal.SizeOf<RECT>()) != 0)
                frame = window;
            POINT origin = new();
            ClientToScreen(hwnd, ref origin);
            return new Point(origin.X - frame.Left, origin.Y - frame.Top);
        }

        /// <summary>A top-left position no monitor shows, for a window that is shown only to be captured.</summary>
        public static Point OffScreen => new(System.Windows.Forms.SystemInformation.VirtualScreen.Left - 4000,
                                             System.Windows.Forms.SystemInformation.VirtualScreen.Top - 4000);
    }
}
