using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using Viking.UI.Forms;

namespace Viking.UI.Commands
{
    public class ScreenCaptureCommand : RectangleCommand
    {
        /// <summary>Shown after "Active command" in the help window.</summary>
        public override string Purpose => "Capture screen";

        public ScreenCaptureCommand(Viking.UI.Controls.SectionViewerControl parent)
            : base(parent)
        {
            parent.Cursor = Cursors.Cross;
        }

        /// <summary>
        /// Take the screenshot
        /// </summary>
        protected override void Execute()
        {
            using (ScreenshotForm form = new(MyRect, Parent.Downsample, Parent.Section.Number))
            {
                form.ShowDialog();

                if (form.DialogResult == DialogResult.OK)
                {
                    MyRect = form.Rect;

                    double Downsample = form.Downsample;
                    _ = ExportImageReportingErrorsAsync(form.Filename, MyRect, Parent.Section.Number, Downsample, form.IncludeOverlays, form.ScaleBar, form.SingleImage);
                }
            }

            base.Execute();
        }

        /// <summary>
        /// Runs the export without blocking the UI thread and shows a failure (for example a PNG that cannot be written)
        /// instead of leaving it in an unobserved task.
        /// </summary>
        private async Task ExportImageReportingErrorsAsync(string filename, Geometry.Rectangle rect, int z, double downsample, bool includeOverlays,
            Viking.Common.CaptureScaleBarOptions scaleBar, bool singleImage)
        {
            try
            {
                await Parent.ExportImage(filename, rect, z, downsample, includeOverlays, scaleBar, singleImage);
            }
            catch (Exception ex)
            {
                MessageBox.Show(Parent, "Could not save the screenshot: " + ex.Message, "Screen capture", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }
    }
}
