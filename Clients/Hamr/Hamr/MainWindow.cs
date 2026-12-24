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
using System.Windows.Data;
using System.Windows.Media;
using Viking.UI.WPF.Properties;
using Viking.UI.WPF.PropertyPages;
using Viking.UI.WPF.ViewModels;

namespace Hamr
{
    /// <summary>
    /// Hamr's window: what to mesh on the left, the 3D view in the centre, progress and failed slices below.
    /// Menus reach the view's save, slice-status and display switches; its hotkeys work while the 3D view has focus.
    /// </summary>
    internal sealed class MainWindow : Window
    {
        readonly HamrSceneHost _sceneHost = new();
        readonly ComboBox _volume = new() { IsEditable = true };
        readonly TextBlock _signedInAs = new() { Text = "Not signed in", TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _volumeStatus = new() { Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        readonly TextBox _structures = new();
        readonly CheckBox _excludeChildren = new() { Content = "Exclude child structures" };
        readonly CheckBox _invertZ = new() { Content = "Invert Z", ToolTip = "Flip the view (I). Exported meshes keep volume Z." };
        readonly TextBox _correction = new();
        readonly TextBox _stosGroup = new();
        readonly TextBox _simplifySpacing = new();
        readonly TextBox _simplifyTolerance = new();
        readonly Button _meshButton = new() { Content = "Mesh", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        readonly TextBlock _pendingText = new() { Text = "Press Mesh to apply the changed settings.", Foreground = Brushes.DarkOrange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        readonly Button _resetCameraButton = new() { Content = "Reset Camera", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        readonly ItemsControl _legend = new();
        readonly TextBlock _progressText = new();
        readonly ProgressBar _progress = new() { Width = 200, Height = 14, Minimum = 0, Maximum = 1 };
        readonly TextBlock _failedText = new() { TextWrapping = TextWrapping.Wrap };

        readonly List<(MenuItem Item, Func<BajajMultiAssignmentTest, bool> Get, Action<BajajMultiAssignmentTest, bool> Set)> _checkItems = [];
        List<MeshVolume> _volumes = [];
        VolumeSelectionViewModel _volumeSource;
        Task _meshTask;
        int _legendCount = -1;

        /// <summary>Where the save dialog opens: the last folder saved to since Hamr started.</summary>
        string _saveFolder = MeshExporter.DefaultOutputPath;
        bool _saveOpen;

        /// <summary>Status bar text while a file is being written; null otherwise.</summary>
        string _savingText;

        /// <summary>The panel's mesh settings as they were when the mesh on screen was started; null before the first.</summary>
        string _meshedSettings;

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
            ContentRendered += async (_, _) =>
            {
                LoginSettingsUpgrade.UpgradeIfNeeded();
                //Structures on the command line start meshing at once; do not cover them with a dialog.
                if (options.StructureIDs.Count == 0)
                    SignIn();
                await HamrUpdates.CheckAsync(this);
            };
        }

        BajajMultiAssignmentTest CurrentView => _sceneHost.View;

        #region Layout

        Menu BuildMenu()
        {
            Menu menu = new();

            MenuItem file = new() { Header = "_File" };
            file.Items.Add(Item("Sign _in...", SignIn));
            file.Items.Add(new Separator());
            file.Items.Add(Item("_Mesh", () => StartMeshFromPanel()));
            file.Items.Add(Item("_Save Mesh...", SaveMesh, "Ctrl+S"));
            file.Items.Add(new Separator());
            file.Items.Add(Item("Se_ttings...", () => PropertySheetService.ShowDialog(HamrSettings.Current, this)));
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
            view.Items.Add(Item("_Reset camera", ResetCamera, "F"));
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

            Button signIn = new() { Content = "Sign in...", Padding = new Thickness(8, 2, 8, 2), Margin = new Thickness(8, 0, 0, 0) };
            signIn.Click += (_, _) => SignIn();
            DockPanel.SetDock(signIn, Dock.Right);
            _signedInAs.VerticalAlignment = VerticalAlignment.Center;
            stack.Children.Add(new DockPanel { Children = { signIn, _signedInAs } });

            _volume.DisplayMemberPath = nameof(MeshVolume.Name);
            FrameworkElementFactory header = new(typeof(TextBlock));
            header.SetBinding(TextBlock.TextProperty, new Binding(nameof(CollectionViewGroup.Name)));
            header.SetValue(TextBlock.FontWeightProperty, FontWeights.Bold);
            _volume.GroupStyle.Add(new GroupStyle { HeaderTemplate = new DataTemplate { VisualTree = header } });
            _volume.Text = options.EndpointParam ?? "RC1";
            _structures.Text = string.Join(' ', options.StructureIDs);
            _excludeChildren.IsChecked = options.ExcludeChildren;
            _invertZ.IsChecked = options.InvertZ;
            _correction.Text = options.CorrectionParam ?? "";
            _stosGroup.Text = options.CorrectionStosGroup ?? "";
            _simplifySpacing.Text = options.ContourSimplifySpacingNm.ToString(CultureInfo.InvariantCulture);
            _simplifyTolerance.Text = options.ContourSimplifyTolNm.ToString(CultureInfo.InvariantCulture);

            void Heading(string text) =>
                stack.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });

            Heading("Mesh");
            Field("Volume or OData endpoint", _volume, "Pick a volume you can see, or type its name or an OData URL (-e)");
            stack.Children.Add(_volumeStatus);
            Field("Structure IDs", _structures, "IDs or ranges separated by spaces (-s)");
            stack.Children.Add(new Border { Height = 6 });
            stack.Children.Add(_excludeChildren);
            Field("Registration correction", _correction, "none, neighbor, all, ... (--correction); empty keeps the default");
            Field("Stos group", _stosGroup, "Correction service stos group (--stos-group)");
            Field("Contour vertex spacing (nm)", _simplifySpacing, "--contour-simplify-spacing-nm");
            Field("Contour tolerance (nm)", _simplifyTolerance, "--contour-simplify-tol-nm");

            _meshButton.Click += (_, _) => StartMeshFromPanel();
            stack.Children.Add(_meshButton);
            stack.Children.Add(_pendingText);

            Heading("View");
            void ApplyInvertZ(object sender, RoutedEventArgs e)
            {
                if (CurrentView is { } v)
                    v.InvertZ = _invertZ.IsChecked == true;
            }
            _invertZ.Checked += ApplyInvertZ;
            _invertZ.Unchecked += ApplyInvertZ;
            stack.Children.Add(_invertZ);
            _resetCameraButton.ToolTip = "Bring the whole mesh back into view (F)";
            _resetCameraButton.Click += (_, _) => ResetCamera();
            stack.Children.Add(_resetCameraButton);

            Heading("Legend");
            stack.Children.Add(_legend);

            return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        }

        #endregion

        #region Volumes

        /// <summary>Sign in to Identity, or go in as Anonymous, and list the volumes that account can see.</summary>
        void SignIn()
        {
            HamrLoginWindow login = new(this);
            if (login.ShowDialog() == true)
                ListVolumes(login.Login);
        }

        void ListVolumes(LoginViewModel login)
        {
            _signedInAs.Text = login.IsAnonymous ? "Anonymous" : $"Signed in as {login.Username}";

            //The view model starts loading in its constructor.  A later sign-in replaces it, and the old answer is dropped.
            VolumeSelectionViewModel source = new(login.BearerToken, login.IdentityServerUrl);
            _volumeSource = source;
            _volumeStatus.Text = source.StatusMessage;
            source.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(VolumeSelectionViewModel.IsLoading) && !source.IsLoading && source == _volumeSource)
                    ShowVolumes(MeshVolume.FromTree(source.OrganizationNodes), source.StatusMessage);
            };
        }

        void ShowVolumes(List<MeshVolume> volumes, string emptyMessage)
        {
            string typed = _volume.Text;
            _volumes = volumes;
            ListCollectionView view = new(volumes);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(MeshVolume.Organization)));
            _volume.ItemsSource = view;
            _volume.SelectedItem = MeshVolume.Find(volumes, typed);
            if (_volume.SelectedItem is null)
                _volume.Text = typed;
            _volumeStatus.Text = volumes.Count > 0 ? $"{volumes.Count} volume(s) available" : emptyMessage;
        }

        /// <summary>Send the run to the volume named in the list, else to a built-in name or OData URL typed there.</summary>
        void ApplyVolume(HamrOptions options)
        {
            string typed = _volume.Text?.Trim();
            if (MeshVolume.Find(_volumes, typed) is { } volume)
            {
                volume.ApplyTo(options);
                return;
            }

            options.EndpointParam = string.IsNullOrEmpty(typed) ? null : typed;
            try
            {
                _ = options.EndpointUri;
            }
            catch (UriFormatException)
            {
                throw new ArgumentException($"'{typed}' is not a volume in the list or an OData URL. Sign in to list the volumes you can see.");
            }
        }

        #endregion

        #region Meshing

        void ResetCamera()
        {
            CurrentView?.FrameCamera();
            _sceneHost.FocusView();
        }

        /// <summary>
        /// Mesh what the panel describes.  The other options (output folder, correction radius, ...) come from the
        /// command line Hamr started with.
        /// </summary>
        void StartMeshFromPanel()
        {
            HamrOptions options = Program.ParseStartupOptions();
            try
            {
                ApplyVolume(options);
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

        /// <summary>Everything in the panel that only a new mesh can apply.</summary>
        string MeshSettings() => string.Join('\n', _volume.Text, _structures.Text, _excludeChildren.IsChecked, _correction.Text,
            _stosGroup.Text, _simplifySpacing.Text, _simplifyTolerance.Text);

        void StartMesh(HamrOptions options)
        {
            if (_meshTask is { IsCompleted: false })
            {
                MessageBox.Show(this, "Meshing is still running.", Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }

            Program.UseOptions(options);
            _meshedSettings = MeshSettings();
            BajajMultiAssignmentTest view = new();
            //Raised while a frame is drawn; the dialogs wait until it is done.
            view.SaveRequested += () => Dispatcher.BeginInvoke(SaveMesh);
            view.SaveFailed += message => Dispatcher.BeginInvoke(() => Ask(message, MessageBoxImage.Error));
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
                //The not-found message is already a whole sentence for the person at the window.
                string text = ex is StructuresNotFoundException ? ex.Message : $"Meshing failed: {ex.Message}";
                if (!view.Initialized && CurrentView == view)
                {
                    _sceneHost.View = null; //It would go on saying it is loading.
                    _meshedSettings = null;
                }
                MessageBox.Show(this, text, Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                _meshButton.IsEnabled = true;
            }
        }

        #endregion

        #region Saving

        /// <summary>Ask where and as what to save, and write the file without holding up the window.</summary>
        async void SaveMesh()
        {
            if (_saveOpen) //Ctrl+S reaches both the window and the 3D view.
                return;

            _saveOpen = true;
            string path = null;
            try
            {
                if (AskWhereToSave() is not var (view, file, fileType))
                    return;

                path = file;
                _savingText = $"Saving {System.IO.Path.GetFileName(path)}...";
                await view.SaveAsync(path, fileType);
                _savingText = null;
                if (Ask($"Saved to\n{path}\n\nOpen the folder?", MessageBoxImage.Information, MessageBoxButton.YesNo) == MessageBoxResult.Yes)
                    ShowInExplorer(path);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Save failed: {ex}");
                _savingText = null;
                Ask(path is null ? $"The mesh was not saved: {ex.Message}" : MeshFileNames.FailureMessage(path, ex), MessageBoxImage.Error);
            }
            finally
            {
                _saveOpen = false;
            }
        }

        static void ShowInExplorer(string path)
        {
            try
            {
                Process.Start("explorer.exe", $"/select,\"{path}\"")?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.WriteLine($"The folder of {path} was not opened: {ex.Message}"); //The file is saved all the same.
            }
        }

        /// <summary>The mesh to save, the file and its type; null when there is nothing to save or the person cancels.</summary>
        (BajajMultiAssignmentTest View, string Path, MeshFileType FileType)? AskWhereToSave()
        {
            BajajMultiAssignmentTest view = CurrentView;
            (int done, int total) = view?.StructureProgress ?? (0, 0);
            if (view is not { CanSave: true })
            {
                Ask(view is null ? "There is no mesh to save yet. Enter structure IDs and press Mesh."
                    : !view.Initialized || done < total ? "No mesh is finished yet. Wait for the first structure, then save."
                    : "None of the structures could be meshed, so there is nothing to save.", MessageBoxImage.Information);
                return null;
            }

            if (done < total && Ask(MeshFileNames.UnfinishedQuestion(done, total), MessageBoxImage.Question, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return null;

            try
            {
                System.IO.Directory.CreateDirectory(_saveFolder);
            }
            catch (Exception ex) when (ex is System.IO.IOException or UnauthorizedAccessException)
            {
                Trace.WriteLine($"{_saveFolder} cannot be used, so the dialog opens where Windows likes: {ex.Message}");
            }

            Microsoft.Win32.SaveFileDialog dialog = new()
            {
                Title = "Save Mesh",
                Filter = MeshFileType.DialogFilter,
                DefaultExt = MeshFileType.All[0].Extension,
                FileName = MeshFileNames.Suggested(view.SaveLabel, MeshFileType.All[0].Extension),
                InitialDirectory = _saveFolder
            };
            if (dialog.ShowDialog(this) != true)
                return null;

            _saveFolder = System.IO.Path.GetDirectoryName(dialog.FileName);
            return (view, dialog.FileName, MeshFileType.For(dialog.FilterIndex - 1, dialog.FileName));
        }

        MessageBoxResult Ask(string message, MessageBoxImage image, MessageBoxButton buttons = MessageBoxButton.OK) =>
            MessageBox.Show(this, message, Program.AppTitle, buttons, image);

        protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
        {
            base.OnClosing(e);
            if (_savingText is null)
                return;

            e.Cancel = true;
            Ask("The mesh is still being saved. Close Hamr when it is done.", MessageBoxImage.Information);
        }

        #endregion

        void RefreshStatus()
        {
            BajajMultiAssignmentTest view = CurrentView;
            _pendingText.Visibility = _meshedSettings is not null && _meshedSettings != MeshSettings() ? Visibility.Visible : Visibility.Collapsed;
            if (_savingText is not null)
            {
                _progress.IsIndeterminate = true;
                _progressText.Text = _savingText;
                return;
            }

            if (view is null)
            {
                _progress.IsIndeterminate = false;
                _progress.Value = 0;
                _progressText.Text = "Enter structure IDs and press Mesh";
                return;
            }

            if (!view.Initialized)
            {
                double? loaded = view.LoadFraction;
                _progress.IsIndeterminate = loaded is null;
                _progress.Maximum = 1;
                _progress.Value = loaded ?? 0;
                _progressText.Text = view.LoadText;
                _failedText.Text = "";
                return;
            }

            _invertZ.IsChecked = view.InvertZ; //The I key and the View menu change it too.
            _progress.IsIndeterminate = false;
            (int done, int total) = view.StructureProgress;
            _progress.Maximum = Math.Max(1, total);
            _progress.Value = done;
            _progressText.Text = done < total ? $"Meshing: {done} of {total} structures" : $"Meshed {total} structures";
            int failed = view.FailedSliceCount;
            string failedText = failed == 0 ? "No failed slices" : $"{failed} failed slice(s)";
            _failedText.Text = view.NotFoundNotice is { } notice ? $"{notice}\n{failedText}" : failedText;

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
            List<HotkeyBinding> rows = [new("Left drag / Right drag", "Pan / orbit around the point under the cursor"),
                                        new("Wheel / Middle click", "Zoom toward the cursor / reset the camera"),
                                        new("W A S D, E C", "Move the camera (Shift is faster)"),
                                        new("Arrow keys", "Orbit (Shift is faster)"),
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
            else if (e.Key == System.Windows.Input.Key.S && System.Windows.Input.Keyboard.Modifiers == System.Windows.Input.ModifierKeys.Control)
            {
                SaveMesh();
                e.Handled = true;
            }
        }
    }
}
