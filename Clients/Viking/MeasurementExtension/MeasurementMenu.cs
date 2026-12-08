using System;
using System.Diagnostics;

namespace MeasurementExtension
{
    [Viking.Common.MenuAttribute("Measurement")]
    class MeasurementMenu
    {
        /// <summary>Copies the scale-bar preference from the previous version before the first read.</summary>
        static MeasurementMenu() => Measurement.Properties.Settings.Default.UpgradeIfNeeded();

        [Viking.Common.MenuItem("Set Scale")]
        public static void OnMenuSetScale(object sender, EventArgs e)
        {
            Debug.Print("Set Scale");

            using ScaleForm form = new(Global.UnitOfMeasure, Global.UnitsPerPixel);

            if (form.ShowDialog() == System.Windows.Forms.DialogResult.OK)
            {
                Global._UnitsPerPixel = form.UnitsPerPixel;
                Global._UnitOfMeasure = form.UnitOfMeasure;
                Global._ScaleKnown = true;
            }
        }

        private static bool ScaleBarShown => Measurement.Properties.Settings.Default.ShowScaleBar;

        [Viking.Common.MenuItem("Show Scale Bar", CheckedBy = nameof(ScaleBarShown))]
        public static void OnMenuShowScaleBar(object sender, EventArgs e)
        {
            Debug.Print("Show Scale Bar");

            Measurement.Properties.Settings.Default.ShowScaleBar = !Measurement.Properties.Settings.Default.ShowScaleBar;
            Measurement.Properties.Settings.Default.Save();
        }

        [Viking.Common.MenuItem("Measure Line")]
        public static void OnMenuMeasureLine(object sender, EventArgs e)
        {
            Debug.Print("Measure Line");

            Viking.UI.Controls.SectionViewerControl? viewer = Viking.UI.State.ViewerControl;

            viewer?.CommandQueue.EnqueueCommand<MeasureCommand>(viewer, Global.PixelWidth);
        }
    }
}
