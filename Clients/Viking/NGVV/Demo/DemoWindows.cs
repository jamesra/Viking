using System.Drawing;
using System.Windows.Forms;

namespace Viking.Demo
{
    /// <summary>Keeps record-mode windows off every screen and out of the taskbar, so a clip records without showing anything.</summary>
    public static class DemoWindows
    {
        /// <summary>Places <paramref name="form"/> just right of the virtual desktop. Call before the form is shown.</summary>
        public static void MoveOffScreen(Form form)
        {
            Rectangle desktop = SystemInformation.VirtualScreen;
            form.StartPosition = FormStartPosition.Manual;
            form.ShowInTaskbar = false;
            form.Location = new Point(desktop.Right + 200, desktop.Top);
        }

        /// <summary>
        /// Grows or shrinks <paramref name="form"/> until <paramref name="viewer"/>'s client area is
        /// <paramref name="width"/> x <paramref name="height"/>, so the annotations it loads cover the frames rendered at
        /// that size. Windows may cap a window at about the screen size; the caller checks the result.
        /// </summary>
        public static Size FitViewer(Form form, Control viewer, int width, int height)
        {
            form.WindowState = FormWindowState.Normal;
            for (int attempt = 0; attempt < 3; attempt++)
            {
                Size have = viewer.ClientSize;
                if (have.Width == width && have.Height == height)
                    break;
                form.Size = new Size(form.Width + width - have.Width, form.Height + height - have.Height);
            }

            return viewer.ClientSize;
        }
    }
}
