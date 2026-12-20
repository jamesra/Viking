using Hamr.Core;
using MonogameTestbed;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;

namespace Hamr
{
    /// <summary>
    /// Hamr's window: what to mesh on the left, the 3D view in the centre, progress and failed slices below.
    /// Menus reach the view's save, slice-status and display switches; its hotkeys work while the 3D view has focus.
    /// </summary>
    internal sealed class MainWindow : Window
    {
        readonly HamrSceneHost _sceneHost = new();
        readonly TextBox _endpoint = new();
        readonly TextBox _structures = new();
        readonly CheckBox _excludeChildren = new() { Content = "Exclude child structures" };
        readonly CheckBox _invertZ = new() { Content = "Invert Z" };
        readonly TextBox _correction = new();
        readonly TextBox _stosGroup = new();
        readonly TextBox _simplifySpacing = new();
        readonly TextBox _simplifyTolerance = new();
        readonly Button _meshButton = new() { Content = "Mesh", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        readonly ItemsControl _legend = new();
        readonly TextBlock _progressText = new();
        readonly ProgressBar _progress = new() { Width = 200, Height = 14, Minimum = 0, Maximum = 1 };
        readonly TextBlock _failedText = new();

        readonly List<(MenuItem Item, Func<BajajMultiAssignmentTest, bool> Get, Action<BajajMultiAssignmentTest, bool> Set)> _checkItems = [];
        Task _meshTask;
        int _legendCount = -1;

        public MainWindow(HamrOptions options)
        {
            Title = Program.AppTitle;
            Width = 1600;
            Height = 1000;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            DockPanel root = new() { LastChildFill = true };
            Menu menu = BuildMenu();
            DockPanel.SetDock(menu, Dock.Top);
            root.Children.Add(menu);

            StatusBar status = BuildStatusBar();
            DockPanel.SetDock(status, Dock.Bottom);
            root.Children.Add(status);

            ScrollViewer panel = BuildPanel(options);
            DockPanel.SetDock(panel, Dock.Left);
            root.Children.Add(panel);

            root.Children.Add(new Border { Child = _sceneHost, Background = Brushes.Black });
            Content = root;

            _sceneHost.FrameDrawn += (_, _) => RefreshStatus();
            Loaded += (_, _) =>
            {
                if (options.StructureIDs.Count > 0)
                    StartMesh(options);
            };
            ContentRendered += async (_, _) => await HamrUpdates.CheckAsync(this);
        }

        BajajMultiAssignmentTest CurrentView => _sceneHost.View;

        #region Layout

        Menu BuildMenu()
        {
            Menu menu = new();

            MenuItem file = new() { Header = "_File" };
            file.Items.Add(Item("_Mesh", () => StartMeshFromPanel()));
            file.Items.Add(Item("_Save Mesh (COLLADA)", SaveMesh, "Ctrl+S"));
            file.Items.Add(new Separator());
            file.Items.Add(Item("E_xit", Close));
            menu.Items.Add(file);

            MenuItem view = new() { Header = "_View" };
            MenuItem sliceStatus = new() { Header = "Slice _Status" };
            sliceStatus.Items.Add(Check("In progress (gray)", v => v.ShowInProgressSliceStatus, (v, b) => v.ShowInProgressSliceStatus = b));
            sliceStatus.Items.Add(Check("Section ready (blue)", v => v.ShowSectionReadySliceStatus, (v, b) => v.ShowSectionReadySliceStatus = b));
            sliceStatus.Items.Add(Check("Minor issues (yellow)", v => v.ShowMinorIssueSliceStatus, (v, b) => v.ShowMinorIssueSliceStatus = b));
            sliceStatus.Items.Add(Check("Holes / winding (orange)", v => v.ShowWarningSliceStatus, (v, b) => v.ShowWarningSliceStatus = b));
            sliceStatus.Items.Add(Check("Non-manifold (red)", v => v.ShowCriticalSliceStatus, (v, b) => v.ShowCriticalSliceStatus = b));
            sliceStatus.Items.Add(Check("Untiled linked pairs (magenta)", v => v.ShowUntiledLinkedPairStatus, (v, b) => v.ShowUntiledLinkedPairStatus = b));
            view.Items.Add(sliceStatus);
            view.Items.Add(Check("Assembly _bounding boxes", v => v.ShowAssemblyBoundingBoxes, (v, b) => v.ShowAssemblyBoundingBoxes = b, "B"));
            view.Items.Add(Check("Backface _culling", v => v.BackfaceCulling, (v, b) => v.BackfaceCulling = b, "K"));
            view.Items.Add(Check("Invert _Z", v => v.InvertZ, (v, b) => v.InvertZ = b, "I"));
            view.Items.Add(new Separator());
            view.Items.Add(Item("_Frame mesh", () => CurrentView?.FrameCamera(), "F"));
            view.SubmenuOpened += (_, _) => RefreshChecks();
            menu.Items.Add(view);

            MenuItem help = new() { Header = "_Help" };
            help.Items.Add(Item("_Hotkeys", ShowHotkeys, "F1"));
            menu.Items.Add(help);

            return menu;
        }

        static MenuItem Item(string header, Action action, string gesture = null)
        {
            MenuItem item = new() { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => action();
            return item;
        }

        MenuItem Check(string header, Func<BajajMultiAssignmentTest, bool> get, Action<BajajMultiAssignmentTest, bool> set, string gesture = null)
        {
            MenuItem item = new() { Header = header, IsCheckable = true, InputGestureText = gesture };
            item.Click += (_, _) =>
            {
                if (CurrentView is { } v)
                    set(v, item.IsChecked);
                RefreshChecks();
            };
            _checkItems.Add((item, get, set));
            return item;
        }

        void RefreshChecks()
        {
            BajajMultiAssignmentTest v = CurrentView;
            foreach (var (item, get, _) in _checkItems)
            {
                item.IsEnabled = v is not null;
                item.IsChecked = v is not null && get(v);
            }
        }

        StatusBar BuildStatusBar()
        {
            StatusBar bar = new();
            bar.Items.Add(new StatusBarItem { Content = _progress });
            bar.Items.Add(new StatusBarItem { Content = _progressText });
            bar.Items.Add(new Separator());
            bar.Items.Add(new StatusBarItem { Content = _failedText });
            return bar;
        }

        ScrollViewer BuildPanel(HamrOptions options)
        {
            StackPanel stack = new() { Margin = new Thickness(8), Width = 240 };

            void Field(string label, Control input, string tip)
            {
                stack.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
                input.ToolTip = tip;
                stack.Children.Add(input);
            }

            _endpoint.Text = options.EndpointParam ?? "RC1";
            _structures.Text = string.Join(' ', options.StructureIDs);
            _excludeChildren.IsChecked = options.ExcludeChildren;
            _invertZ.IsChecked = options.InvertZ;
            _correction.Text = options.CorrectionParam ?? "";
            _stosGroup.Text = options.CorrectionStosGroup ?? "";
            _simplifySpacing.Text = options.ContourSimplifySpacingNm.ToString(CultureInfo.InvariantCulture);
            _simplifyTolerance.Text = options.ContourSimplifyTolNm.ToString(CultureInfo.InvariantCulture);

            Field("Volume or OData endpoint", _endpoint, "A volume name (RC1, RPC1, ...) or an OData URL (-e)");
            Field("Structure IDs", _structures, "IDs or ranges separated by spaces (-s)");
            stack.Children.Add(new Border { Height = 6 });
            stack.Children.Add(_excludeChildren);
            stack.Children.Add(_invertZ);
            Field("Registration correction", _correction, "none, neighbor, all, ... (--correction); empty keeps the default");
            Field("Stos group", _stosGroup, "Correction service stos group (--stos-group)");
            Field("Contour vertex spacing (nm)", _simplifySpacing, "--contour-simplify-spacing-nm");
            Field("Contour tolerance (nm)", _simplifyTolerance, "--contour-simplify-tol-nm");

            _meshButton.Click += (_, _) => StartMeshFromPanel();
            stack.Children.Add(_meshButton);

            stack.Children.Add(new TextBlock { Text = "Legend", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
            stack.Children.Add(_legend);

            return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        #endregion

        #region Meshing

        /// <summary>
        /// Mesh what the panel describes.  The other options (output folder, correction radius, ...) come from the
        /// command line Hamr started with.
        /// </summary>
        void StartMeshFromPanel()
        {
            HamrOptions options = Program.ParseStartupOptions();
            try
            {
                options.EndpointParam = string.IsNullOrWhiteSpace(_endpoint.Text) ? null : _endpoint.Text.Trim();
                options.StructureIDParams = _structures.Text.Split((char[])[' ', ',', ';'], StringSplitOptions.RemoveEmptyEntries);
                options.ExcludeChildren = _excludeChildren.IsChecked == true;
                options.InvertZ = _invertZ.IsChecked == true;
                options.CorrectionParam = string.IsNullOrWhiteSpace(_correction.Text) ? null : _correction.Text.Trim();
                options.CorrectionStosGroup = string.IsNullOrWhiteSpace(_stosGroup.Text) ? null : _stosGroup.Text.Trim();
                options.ContourSimplifySpacingNm = double.Parse(_simplifySpacing.Text, CultureInfo.InvariantCulture);
                options.ContourSimplifyTolNm = double.Parse(_simplifyTolerance.Text, CultureInfo.InvariantCulture);
                options.ProcessStrings();
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or System.IO.FileNotFoundException)
            {
                MessageBox.Show(this, ex.Message, Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Warning);
                return;
            }

            if (options.StructureIDs.Count == 0)
            {
                MessageBox.Show(this, "Enter at least one structure ID.", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            StartMesh(options);
        }

        void StartMesh(HamrOptions options)
        {
            if (_meshTask is { IsCompleted: false })
            {
                MessageBox.Show(this, "Meshing is still running.", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Program.UseOptions(options);
            BajajMultiAssignmentTest view = new();
            _sceneHost.View = view;
            _legendCount = -1;
            _meshButton.IsEnabled = false;
            _meshTask = RunMeshAsync(view);
        }

        async Task RunMeshAsync(BajajMultiAssignmentTest view)
        {
            try
            {
                //Init loads and meshes on worker threads; the device is created once the window shows.
                while (_sceneHost.GraphicsDevice is null)
                    await Task.Delay(50);
                await Task.Run(() => view.Init(_sceneHost));
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Meshing failed: {ex}");
                MessageBox.Show(this, $"Meshing failed: {ex.Message}", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _meshButton.IsEnabled = true;
            }
        }

        void SaveMesh()
        {
            BajajMultiAssignmentTest view = CurrentView;
            if (view is null || !view.TrySaveMesh())
                MessageBox.Show(this, "Nothing has been meshed yet.", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
            else
                MessageBox.Show(this, $"Saved to {BajajMultiAssignmentTest.SaveFolder}", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
        }

        #endregion

        void RefreshStatus()
        {
            BajajMultiAssignmentTest view = CurrentView;
            if (view is null)
            {
                _progressText.Text = "Enter structure IDs and press Mesh";
                return;
            }

            (int done, int total) = view.StructureProgress;
            _progress.Maximum = Math.Max(1, total);
            _progress.Value = done;
            _progressText.Text = !view.Initialized
                ? "Loading structures..."
                : done < total ? $"Meshing: {done} of {total} structures" : $"Meshed {total} structures";
            int failed = view.FailedSliceCount;
            _failedText.Text = failed == 0 ? "No failed slices" : $"{failed} failed slice(s)";

            IReadOnlyList<LegendEntry> entries = view.LegendEntries;
            if (entries.Count != _legendCount)
            {
                _legendCount = entries.Count;
                _legend.Items.Clear();
                foreach (LegendEntry entry in entries)
                {
                    StackPanel row = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 1, 0, 1) };
                    row.Children.Add(new Border
                    {
                        Width = 14,
                        Height = 14,
                        Margin = new Thickness(0, 0, 6, 0),
                        Background = new SolidColorBrush(System.Windows.Media.Color.FromArgb(255, entry.Color.R, entry.Color.G, entry.Color.B))
                    });
                    row.Children.Add(new TextBlock { Text = entry.Text, TextWrapping = TextWrapping.Wrap, MaxWidth = 210 });
                    _legend.Items.Add(row);
                }
            }
        }

        void ShowHotkeys()
        {
            IReadOnlyList<HotkeyBinding> bindings = CurrentView?.GetHotkeyBindings() ?? new BajajMultiAssignmentTest().GetHotkeyBindings();
            Grid grid = new() { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            List<HotkeyBinding> rows = [new("Left drag / Right drag / Wheel", "Pan / rotate / dolly the camera"),
                                        new("W A S D, E C", "Move the camera (Ctrl rotates, Shift is faster)"),
                                        new("Right click", "Slice menu: copy LocationId, open in Viking"),
                                        .. bindings];
            for (int i = 0; i < rows.Count; i++)
            {
                grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
                TextBlock key = new() { Text = rows[i].Keys, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 2, 16, 2) };
                TextBlock what = new() { Text = rows[i].Description, Margin = new Thickness(0, 2, 0, 2) };
                Grid.SetRow(key, i);
                Grid.SetRow(what, i);
                Grid.SetColumn(what, 1);
                grid.Children.Add(key);
                grid.Children.Add(what);
            }

            new Window
            {
                Title = $"{Program.AppTitle}: hotkeys",
                Owner = this,
                SizeToContent = SizeToContent.WidthAndHeight,
                ResizeMode = ResizeMode.NoResize,
                Content = grid
            }.ShowDialog();
        }

        protected override void OnPreviewKeyDown(System.Windows.Input.KeyEventArgs e)
        {
            base.OnPreviewKeyDown(e);
            if (e.Key == System.Windows.Input.Key.F1)
            {
                ShowHotkeys();
                e.Handled = true;
            }
        }
    }
}
