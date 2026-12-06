#nullable enable

using System;
using System.Threading.Tasks;
using System.Windows.Interop;
using Viking.Demo;

namespace WebAnnotation.UI.Forms
{
    /// <summary>
    /// The clip recorder's <c>ui</c> step for F11 and F12 (<see cref="Viking.UI.State.CaptureDialogForRecording"/>): the
    /// real <see cref="GoToActionForm"/>, titled as <see cref="AnnotationOverlay"/> titles it, shown off screen with the
    /// text typed in and captured. The buttons show enabled, as for an ID that exists; nothing is looked up or opened.
    /// </summary>
    internal static class GoToDialogCapture
    {
        public static async Task<System.Drawing.Bitmap> CaptureAsync(string dialog, string text)
        {
            string title = dialog switch
            {
                ClipDialogs.GotoStructure => "Enter Structure ID",
                ClipDialogs.GotoLocationId => "Enter Location ID",
                _ => throw new InvalidOperationException($"the annotation extension does not show the \"{dialog}\" dialog"),
            };

            System.Drawing.Point offScreen = WindowCapture.OffScreen;
            GoToActionForm form = new()
            {
                Title = title,
                IsValidInput = _ => true,
                OnGo = _ => { },
                WindowStartupLocation = System.Windows.WindowStartupLocation.Manual,
                Left = offScreen.X,
                Top = offScreen.Y,
                ShowActivated = false,
                ShowInTaskbar = false,
            };
            try
            {
                form.Show();
                form.Input = text;

                // The enabled check runs on a worker and comes back through the dispatcher; then let WPF render.
                await Task.Delay(150);
                form.UpdateLayout();
                await form.Dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);

                // Off screen Windows draws only the title bar and frame; the WPF content is rendered here and put in place.
                IntPtr hwnd = new WindowInteropHelper(form).Handle;
                System.Drawing.Bitmap window = WindowCapture.Capture(hwnd);
                if (form.Content is System.Windows.FrameworkElement content && content.ActualWidth > 0 && content.ActualHeight > 0)
                {
                    System.Windows.DpiScale dpi = System.Windows.Media.VisualTreeHelper.GetDpi(form);
                    System.Windows.Media.Imaging.RenderTargetBitmap rendered = new(
                        (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX), (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY),
                        dpi.PixelsPerInchX, dpi.PixelsPerInchY, System.Windows.Media.PixelFormats.Pbgra32);
                    System.Windows.Media.DrawingVisual background = new();
                    using (var dc = background.RenderOpen())
                        dc.DrawRectangle(System.Windows.SystemColors.WindowBrush, null, new System.Windows.Rect(0, 0, content.ActualWidth, content.ActualHeight));
                    rendered.Render(background);
                    rendered.Render(content);

                    System.Windows.Media.Imaging.PngBitmapEncoder png = new();
                    png.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(rendered));
                    using System.IO.MemoryStream stream = new();
                    png.Save(stream);
                    stream.Position = 0;
                    using System.Drawing.Bitmap client = new(stream);
                    System.Drawing.Point origin = WindowCapture.ClientOrigin(hwnd);
                    using System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(window);
                    g.DrawImage(client, origin.X, origin.Y, client.Width, client.Height);
                }

                return window;
            }
            finally
            {
                form.Close();
            }
        }
    }
}
