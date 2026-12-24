using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Viking.Common;
using Viking.UI.WPF.Controls;
using Viking.UI.WPF.PropertyPages;

namespace Hamr
{
    /// <summary>The Camera tab of Hamr's settings window.  OK and Apply take effect in the open view at once.</summary>
    [PropertyPage(typeof(HamrSettings), priority: 0)]
    public sealed class CameraPageView : PropertyPageViewBase
    {
        readonly StackPanel _rows = new() { Margin = new Thickness(8) };
        readonly List<(SliderWithValueBox Slider, Func<CameraSettings, double> Get, Action<CameraSettings, double> Set)> _sliders = [];
        readonly CheckBox _reverseWheel = new() { Content = "Reverse the wheel (forward moves away)", Margin = new Thickness(0, 0, 0, 12) };

        public override string Title => "Camera";

        public CameraPageView()
        {
            Heading("Mouse");
            Row("Wheel zoom (% closer per notch)", 1, 60, "F0", "One notch covers this much of the way to the surface under the cursor.",
                c => c.ZoomPercentPerNotch, (c, v) => c.ZoomPercentPerNotch = v);
            _rows.Children.Add(_reverseWheel);
            Row("Pan speed (middle or right drag)", 0.25, 4, "F2", "1 keeps what you grabbed under the cursor.",
                c => c.PanSpeed, (c, v) => c.PanSpeed = v);
            Row("Orbit speed (left drag, degrees)", 90, 720, "F0", "How far a drag across the full height of the view turns the mesh.",
                c => c.OrbitDegreesPerHeight, (c, v) => c.OrbitDegreesPerHeight = v);

            Heading("Keyboard");
            Row("Move speed (W A S D, E C)", 0.1, 4, "F2", "View distances per second: slower near a surface, faster far away.",
                c => c.KeySpeed, (c, v) => c.KeySpeed = v);
            Row("Orbit speed (arrow keys, degrees/s)", 10, 180, "F0", null,
                c => c.KeyOrbitDegreesPerSecond, (c, v) => c.KeyOrbitDegreesPerSecond = v);
            Row("Shift makes keys this much faster", 1, 20, "F0", null,
                c => c.ShiftMultiplier, (c, v) => c.ShiftMultiplier = v);

            Button defaults = new() { Content = "Restore defaults", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
            defaults.Click += (_, _) => Show(new CameraSettings());
            _rows.Children.Add(defaults);

            Content = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        void Heading(string text) =>
            _rows.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 4, 0, 6) });

        void Row(string label, double minimum, double maximum, string format, string help,
            Func<CameraSettings, double> get, Action<CameraSettings, double> set)
        {
            SliderWithValueBox slider = new()
            {
                Minimum = minimum,
                Maximum = maximum,
                TickFrequency = (maximum - minimum) / 20,
                SmallChange = (maximum - minimum) / 100,
                ValueFormat = format,
                Width = 260
            };
            _sliders.Add((slider, get, set));

            DockPanel row = new() { ToolTip = help, Margin = new Thickness(0, 0, 0, 6) };
            DockPanel.SetDock(slider, Dock.Right);
            row.Children.Add(slider);
            row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap });
            _rows.Children.Add(row);
            if (help is not null)
                _rows.Children.Add(new TextBlock { Text = help, Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) });
        }

        protected override void OnContextUpdated(object context) => Show(((HamrSettings)context).Camera);

        void Show(CameraSettings camera)
        {
            _reverseWheel.IsChecked = camera.ReverseWheel;
            foreach (var (slider, get, _) in _sliders)
                slider.Value = get(camera);
        }

        public override void SaveChanges()
        {
            HamrSettings settings = (HamrSettings)Context;
            settings.Camera.ReverseWheel = _reverseWheel.IsChecked == true;
            foreach (var (slider, _, set) in _sliders)
                set(settings.Camera, slider.Value);
            settings.Save();
        }
    }
}
