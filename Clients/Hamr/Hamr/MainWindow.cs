using AnnotationVizLib;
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
        readonly TextBlock _volumeStatus = new() { Text = "Sign in to list your volumes.", Foreground = Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        readonly TextBox _structures = new();
        readonly CheckBox _excludeChildren = new()
        {
            Content = "Exclude child structures",
            ToolTip = "Mesh only the structure IDs you typed. By default each structure is meshed together with its child structures, such as synapses."
        };
        readonly CheckBox _invertZ = new() { Content = "Invert Z axis", ToolTip = InvertZTip };
        const string InvertZTip = "Turn the view upside down along the section axis (key I). Saved meshes keep the volume's own Z.";
        readonly ComboBox _correction = new() { ItemsSource = HamrText.Corrections, DisplayMemberPath = "Value", SelectedValuePath = "Key" };
        readonly ComboBox _stosGroup = new();
        string _stosGroupsOf;
        readonly TextBox _simplifySpacing = new();
        readonly TextBox _simplifyTolerance = new();
        readonly Button _meshButton = new() { Content = "Mesh", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        readonly TextBlock _pendingText = new() { Text = "Press Mesh to apply the changed settings.", Foreground = Brushes.DarkOrange, TextWrapping = TextWrapping.Wrap, Visibility = Visibility.Collapsed };
        readonly Button _resetCameraButton = new() { Content = "Reset Camera", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0) };
        readonly ItemsControl _legend = new();
        readonly TextBox _readout = new() { IsReadOnly = true, TextWrapping = TextWrapping.Wrap };
        readonly TextBlock _hoverText = new();
        readonly Border _updateBar = new() { Visibility = Visibility.Collapsed };
        readonly TextBlock _progressText = new();
        readonly ProgressBar _progress = new() { Width = 200, Height = 14, Minimum = 0, Maximum = 1 };
        readonly TextBlock _failedText = new()
        {
            TextWrapping = TextWrapping.Wrap,
            ToolTip = "Failed slices: places between two neighbouring sections where Hamr could not build a valid surface. Each one is listed, with its LocationIDs, in the report file."
        };

        readonly List<(MenuItem Item, Func<BajajMultiAssignmentTest, bool> Get, Action<BajajMultiAssignmentTest, bool> Set)> _checkItems = [];
        List<MeshVolume> _volumes = [];
        VolumeSelectionViewModel _volumeSource;
        Task _meshTask;

        /// <summary>
        /// How long a press on the button still means Stop after the run ended by itself and the button turned back into Mesh.
        /// People take about a quarter of a second to react to what they see (simple visual reaction time); this is twice
        /// that, so a new mesh does not replace the finished one by accident.
        /// </summary>
        static readonly TimeSpan LateStop = TimeSpan.FromMilliseconds(500);
        readonly Stopwatch _sinceRunEnded = new();
        bool MeshRunning => _meshTask is { IsCompleted: false };
        int _legendCount = -1;

        /// <summary>Where the save dialog opens: the last folder saved to since Hamr started.</summary>
        string _saveFolder = MeshExporter.DefaultOutputPath;
        bool _saveOpen;

        /// <summary>Status bar text while a file is being written; null otherwise.</summary>
        string _savingText;

        /// <summary>Status bar text while the volume's labels are searched; null otherwise.</summary>
        string _searchingText;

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

            DockPanel.SetDock(_updateBar, Dock.Top);
            root.Children.Add(_updateBar);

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
                HamrChangelog.ShowIfFirstRunOfVersion(); //After the sign-in, which would lock it while it is open.
                await HamrUpdates.CheckAsync(_updateBar, () => _savingText is null);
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
            file.Items.Add(Item(HamrText.SaveMesh, SaveMesh, "Ctrl+S"));
            file.Items.Add(Item(HamrText.SaveEachStructure, SaveEachStructure, "Print Screen"));
            file.Items.Add(new Separator());
            file.Items.Add(Item("Se_ttings...", () => PropertySheetService.ShowDialog(HamrSettings.Current, this)));
            file.Items.Add(new Separator());
            file.Items.Add(Item("E_xit", Close));
            menu.Items.Add(file);

            MenuItem view = new() { Header = "_View" };
            MenuItem sliceStatus = new()
            {
                Header = "_Problem highlighting",
                ToolTip = $"Slice status: colours that show how far each slice is and what is wrong with it. In Hamr, {HamrText.SliceDefinition}."
            };
            sliceStatus.Items.Add(Check("Being built (gray)", v => v.ShowInProgressSliceStatus, (v, b) => v.ShowInProgressSliceStatus = b,
                tip: "In progress: outlines of a slice whose surface is not built yet."));
            sliceStatus.Items.Add(Check("Waiting to be joined (blue)", v => v.ShowSectionReadySliceStatus, (v, b) => v.ShowSectionReadySliceStatus = b,
                tip: "Section ready: a group of slices that is finished but not yet joined to the rest of the mesh."));
            sliceStatus.Items.Add(Check("Small flaw (yellow)", v => v.ShowMinorIssueSliceStatus, (v, b) => v.ShowMinorIssueSliceStatus = b,
                tip: "Minor issues: a flaw was found in this slice, but it has no open, shared or inconsistent edges."));
            sliceStatus.Items.Add(Check("Holes or inside-out faces (orange)", v => v.ShowWarningSliceStatus, (v, b) => v.ShowWarningSliceStatus = b,
                tip: "Holes / winding: the slice has open edges or faces that point the wrong way. The mesh shows a hole there."));
            sliceStatus.Items.Add(Check(HamrText.BrokenSurface, v => v.ShowCriticalSliceStatus, (v, b) => v.ShowCriticalSliceStatus = b,
                tip: "Non-manifold: three or more faces meet at one edge, or the surface could not be checked."));
            sliceStatus.Items.Add(Check("Missing surface between linked outlines (magenta)", v => v.ShowUntiledLinkedPairStatus, (v, b) => v.ShowUntiledLinkedPairStatus = b,
                tip: "Untiled linked pairs: two outlines are linked in the annotations, but Hamr built no surface between them."));
            view.Items.Add(sliceStatus);
            view.Items.Add(Check(HamrText.ProgressBoxes, v => v.ShowAssemblyBoundingBoxes, (v, b) => v.ShowAssemblyBoundingBoxes = b, "B",
                "Assembly bounding boxes: draw a box around each part of the mesh that is still being assembled."));
            view.Items.Add(Check(HamrText.HideInnerFaces, v => v.BackfaceCulling, (v, b) => v.BackfaceCulling = b, "K",
                "Backface culling: do not draw the inside of the cell's surface, so you see it from outside only."));
            view.Items.Add(Check(HamrText.InvertZAxis, v => v.InvertZ, (v, b) => v.InvertZ = b, "I", InvertZTip));
            view.Items.Add(new Separator());
            view.Items.Add(Item(HamrText.ResetCamera, ResetCamera, "F"));
            view.SubmenuOpened += (_, _) => RefreshChecks();
            menu.Items.Add(view);

            MenuItem help = new() { Header = "_Help" };
            help.Items.Add(Item("_Getting started", OpenGettingStarted));
            help.Items.Add(Item("_Hotkeys", ShowHotkeys, "F1"));
            help.Items.Add(Item("_Change Log", HamrChangelog.Show));
            help.Items.Add(new Separator());
            help.Items.Add(Item("_About Hamr", () => Ask(HamrText.About(HamrText.Version), MessageBoxImage.Information)));
            menu.Items.Add(help);

            return menu;
        }

        /// <summary>Open the how-to page in the browser; say where it is when no browser starts.</summary>
        void OpenGettingStarted()
        {
            try
            {
                Process.Start(new ProcessStartInfo(HamrText.GettingStartedUrl) { UseShellExecute = true })?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.WriteLine($"The getting-started page was not opened: {ex.Message}");
                Ask($"Hamr could not open a browser. The page is at\n{HamrText.GettingStartedUrl}", MessageBoxImage.Information);
            }
        }

        static MenuItem Item(string header, Action action, string gesture = null)
        {
            MenuItem item = new() { Header = header, InputGestureText = gesture };
            item.Click += (_, _) => action();
            return item;
        }

        MenuItem Check(string header, Func<BajajMultiAssignmentTest, bool> get, Action<BajajMultiAssignmentTest, bool> set, string gesture = null, string tip = null)
        {
            MenuItem item = new() { Header = header, IsCheckable = true, InputGestureText = gesture, ToolTip = tip };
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
            bar.Items.Add(new StatusBarItem { Content = _hoverText });
            bar.Items.Add(new Separator());
            bar.Items.Add(new StatusBarItem { Content = _failedText });
            return bar;
        }

        ScrollViewer BuildPanel(HamrOptions options)
        {
            StackPanel stack = new() { Margin = new Thickness(8), Width = 240 };

            void Field(string label, Control input, string tip, Panel into = null)
            {
                into ??= stack;
                into.Children.Add(new TextBlock { Text = label, Margin = new Thickness(0, 6, 0, 2) });
                input.ToolTip = tip;
                into.Children.Add(input);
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
            _correction.SelectedValue = options.Correction;
            _stosGroup.DropDownOpened += (_, _) => ListStosGroups();
            _volume.SelectionChanged += (_, _) => Dispatcher.BeginInvoke(() => ListStosGroups());
            _volume.LostKeyboardFocus += (_, _) => ListStosGroups();
            ListStosGroups(options.CorrectionStosGroup);
            _simplifySpacing.Text = options.ContourSimplifySpacingNm.ToString(CultureInfo.InvariantCulture);
            _simplifyTolerance.Text = options.ContourSimplifyTolNm.ToString(CultureInfo.InvariantCulture);

            void Heading(string text) =>
                stack.Children.Add(new TextBlock { Text = text, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });

            Heading("Mesh");
            Field("Volume", _volume, "The dataset to mesh. Pick a volume from the list (sign in to see more), or type its name, for example RC1. A web address of an OData service also works.");
            stack.Children.Add(_volumeStatus);
            Field("Structure IDs or labels", _structures, HamrText.StructureHelp);
            _structures.KeyDown += (_, e) =>
            {
                if (e.Key == System.Windows.Input.Key.Enter && _meshButton.IsEnabled && !MeshRunning)
                {
                    e.Handled = true;
                    StartMeshFromPanel();
                }
            };
            stack.Children.Add(new Border { Height = 6 });
            stack.Children.Add(_excludeChildren);

            //Settings most people never change; their values and effect are the same as when they sat in the panel.
            StackPanel advancedPanel = new() { Margin = new Thickness(0, 0, 0, 4) };
            Field("Registration correction", _correction,
                "How the alignment correction between sections is applied to the outlines, so they line up from section to section. Neighbor is the correction Viking applies; it comes from the correction service. Curve fit moves outlines that lie far off their own process. None meshes the outlines as annotated. Change it only to compare results.", advancedPanel);
            Field("Stos group", _stosGroup,
                "The corrections the correction service publishes for this volume. Hamr picks the one that belongs to the volume's own alignment; another one only fits if the positions were made with it. None turns the correction off.", advancedPanel);
            Field($"{HamrText.ContourSpacing} (nm)", _simplifySpacing,
                "How far apart, at most, the points of a simplified outline are, in nm. A larger value gives a lighter, coarser mesh and a smaller value follows the outline more closely and takes longer. 0 or less turns simplification off. The default is 50.", advancedPanel);
            Field($"{HamrText.ContourTolerance} (nm)", _simplifyTolerance,
                "How far a simplified outline may stray from the traced one, in nm. A smaller value keeps the mesh closer to the annotations. 0 or less turns simplification off. The default is 10.", advancedPanel);
            stack.Children.Add(new Expander { Header = "Advanced", Margin = new Thickness(0, 8, 0, 0), IsExpanded = false, Content = advancedPanel });

            _meshButton.Click += (_, _) =>
            {
                if (MeshRunning)
                    StopMesh();
                else if (!_sinceRunEnded.IsRunning || _sinceRunEnded.Elapsed > LateStop)
                    StartMeshFromPanel();
            };
            //The second click of a double click on Mesh would land on Stop.
            _meshButton.PreviewMouseLeftButtonDown += (_, e) => e.Handled = e.ClickCount > 1;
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
            _resetCameraButton.ToolTip = "Bring the whole mesh back into view (key F)";
            _resetCameraButton.Click += (_, _) => ResetCamera();
            stack.Children.Add(_resetCameraButton);

            Heading("Details");
            _readout.ToolTip = "The camera, the slice you clicked and any problems. Select text to copy it.";
            stack.Children.Add(_readout);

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

        /// <summary>Fill the group list from the correction service when the volume changed, and pick the volume's own group.</summary>
        /// <param name="wanted">A group to pick instead, from the command line.</param>
        async void ListStosGroups(string wanted = null)
        {
            string volume = _volume.Text?.Trim();
            if (volume == _stosGroupsOf)
                return;

            _stosGroupsOf = volume;
            _stosGroup.ItemsSource = new[] { CorrectionGroup.None };
            try
            {
                HamrOptions options = Program.ParseStartupOptions();
                ApplyVolume(options);
                CorrectionGroups found = await CorrectionGroups.LoadAsync(options);
                if (volume != _stosGroupsOf) //Another volume was picked meanwhile.
                    return;

                _stosGroup.ItemsSource = found.Groups.Prepend(CorrectionGroup.None).ToList();
                _stosGroup.SelectedItem = found.Groups.FirstOrDefault(g => string.Equals(g.Name, wanted, StringComparison.OrdinalIgnoreCase)) ?? found.Default ?? CorrectionGroup.None;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"The correction groups of {volume} were not listed: {ex.Message}");
                if (volume == _stosGroupsOf)
                    _stosGroupsOf = null; //Opening the list asks again.
            }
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
            catch (ArgumentException)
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
        async void StartMeshFromPanel()
        {
            if (RefuseWhileMeshing())
                return;

            HamrOptions options = Program.ParseStartupOptions();
            try
            {
                ApplyVolume(options);
                options.ContourSimplifySpacingNm = MeshingOptions.ParseNanometres(_simplifySpacing.Text, HamrText.ContourSpacing);
                options.ContourSimplifyTolNm = MeshingOptions.ParseNanometres(_simplifyTolerance.Text, HamrText.ContourTolerance);
                if (await FindStructuresAsync(options) is not { } ids)
                    return;
                options.StructureIDParams = [.. ids.Select(id => id.ToString(CultureInfo.InvariantCulture))];
                options.ExcludeChildren = _excludeChildren.IsChecked == true;
                options.InvertZ = _invertZ.IsChecked == true;
                CorrectionGroup group = _stosGroupsOf == _volume.Text?.Trim() ? _stosGroup.SelectedItem as CorrectionGroup : null;
                CorrectionMode correction = (CorrectionMode)_correction.SelectedValue;
                if (group == CorrectionGroup.None)
                    correction &= ~CorrectionMode.Neighbor;
                options.CorrectionParam = correction.ToString();
                //Without a choice, or with one made for another volume, the run asks the service itself.
                options.CorrectionStosGroup = group == CorrectionGroup.None ? null : group?.Name;
                options.ProcessStrings();
                options.RequireCell();
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"The panel's settings cannot be meshed: {ex}");
                Ask(ex.Message, MessageBoxImage.Warning);
                return;
            }

            StartMesh(options);
        }

        /// <summary>
        /// The structure IDs the panel asks for.  Labels are looked up in the volume; when they fit several structures the
        /// person chooses, and the box then shows the chosen IDs.  Null when nothing is to be meshed.
        /// </summary>
        async Task<List<ulong>> FindStructuresAsync(HamrOptions options)
        {
            StructureSearch search = StructureSearch.Parse(_structures.Text);
            if (!search.HasLabels)
                return search.IDs;

            if (options.EndpointUri is null)
                throw new ArgumentException("Choose a volume first.");

            string volume = MeshFileNames.Volume(options, options.VolumeName);
            List<LabelledStructure> matches;
            _searchingText = $"Searching the labels of {volume}...";
            _meshButton.IsEnabled = false;
            RefreshStatus();
            try
            {
                matches = search.Match(await StructureSearch.LoadLabelsAsync(options.EndpointUri));
            }
            catch (Exception ex) when (ex is not ArgumentException)
            {
                throw new InvalidOperationException(VolumeReadFailure.Message(ex, volume) ?? $"The labels of {volume} could not be read: {ex.GetBaseException().Message}", ex);
            }
            finally
            {
                _searchingText = null;
                _meshButton.IsEnabled = true;
            }

            if (search.Unmatched(matches) is { Count: > 0 } unmatched)
            {
                Ask($"No label in {volume} fits {string.Join(", ", unmatched)}.\n\n{HamrText.StructureHelp}", MessageBoxImage.Information);
                return null;
            }

            if (matches.Count > 1)
            {
                StructurePicker picker = new(this, matches, string.Join(", ", search.LabelTexts));
                if (picker.ShowDialog() != true)
                    return null;
                matches = picker.Chosen;
            }

            List<ulong> ids = [.. search.IDs.Concat(matches.Select(m => m.ID)).Distinct()];
            _structures.Text = string.Join(' ', ids);
            return ids;
        }

        /// <summary>Everything in the panel that only a new mesh can apply.</summary>
        string MeshSettings() => string.Join('\n', _volume.Text, _structures.Text, _excludeChildren.IsChecked, _correction.SelectedValue,
            _stosGroup.SelectedItem, _simplifySpacing.Text, _simplifyTolerance.Text);

        /// <summary>True, after saying so, when a mesh is still being built.</summary>
        bool RefuseWhileMeshing()
        {
            if (MeshRunning)
                Ask("Meshing is still running. Press Stop first to mesh something else.", MessageBoxImage.Information);
            return MeshRunning;
        }

        void StartMesh(HamrOptions options)
        {
            if (RefuseWhileMeshing()) //A second label search can end while the first one's mesh runs.
                return;

            Program.UseOptions(options);
            _meshedSettings = MeshSettings();
            BajajMultiAssignmentTest view = new();
            //Raised while a frame is drawn; the dialogs wait until it is done.
            view.SaveRequested += () => Dispatcher.BeginInvoke(SaveMesh);
            view.ExportFailed += message => Dispatcher.BeginInvoke(() => Ask(message, MessageBoxImage.Error));
            view.SaveEachRequested += () => Dispatcher.BeginInvoke(SaveEachStructure);
            _sceneHost.View = view;
            _legendCount = -1;
            _meshButton.Content = "Stop";
            _meshTask = RunMeshAsync(view);
        }

        /// <summary>End the run at once.  Finished structures stay; without any, the window is as it was before the first mesh.</summary>
        void StopMesh()
        {
            _meshButton.IsEnabled = false; //RunMeshAsync turns it back into Mesh.
            if (!CurrentView.Stop())
                DropView();
            _legendCount = -1;
        }

        void DropView()
        {
            _sceneHost.View = null; //It would go on saying it is loading.
            _meshedSettings = null;
        }

        async Task RunMeshAsync(BajajMultiAssignmentTest view)
        {
            try
            {
                //Init loads and meshes on worker threads; the device is created once the window shows.
                while (_sceneHost.GraphicsDevice is null)
                    await Task.Delay(50);
                //After a stop, Init still needs a pool thread to end, and slices being tiled can hold all of them for a while.
                await Task.Run(() => view.Init(_sceneHost)).WaitAsync(view.StopToken);
            }
            catch (Exception ex) when (view.IsStopped)
            {
                Trace.WriteLine($"Meshing was stopped: {ex.Message}");
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Meshing failed: {ex}");
                string text = Program.ReadFailure(ex, Program.options) ?? $"Meshing failed: {ex.Message}";
                if (!view.Initialized && CurrentView == view)
                    DropView();
                MessageBox.Show(this, text, Program.AppTitle, MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally
            {
                if (!view.IsStopped)
                    _sinceRunEnded.Restart();
                _meshButton.Content = "Mesh";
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

        /// <summary>
        /// Write one file per structure, after asking: the Print Screen key does this too, and it is often pressed to take
        /// a screenshot.
        /// </summary>
        async void SaveEachStructure()
        {
            if (_saveOpen)
                return;

            _saveOpen = true;
            try
            {
                string folder = _saveFolder;
                if (SavableView() is not { } view
                    || Ask(MeshFileNames.SaveEachQuestion(view.SavableCount, folder), MessageBoxImage.Question, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                    return;

                _savingText = $"Saving {HamrText.Structures(view.SavableCount)}...";
                (int saved, List<string> failures) = await view.SaveEachAsync(folder);
                _savingText = null;
                Ask(MeshFileNames.SavedEach(saved, folder, failures), failures.Count > 0 ? MessageBoxImage.Error : MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Saving each structure failed: {ex}");
                _savingText = null;
                Ask($"The structures were not saved: {ex.Message}", MessageBoxImage.Error);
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
                if (MeshFileNames.ExplorerArguments(path) is not { } arguments)
            {
                Trace.WriteLine($"Neither {path} nor its folder exists, so nothing was opened.");
                return;
            }

            Process.Start("explorer.exe", arguments)?.Dispose();
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                Trace.WriteLine($"The folder of {path} was not opened: {ex.Message}"); //The file is saved all the same.
            }
        }

        /// <summary>The mesh to save; null, after saying why, when there is none yet or the person would rather wait for the rest.</summary>
        BajajMultiAssignmentTest SavableView()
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

            if (done < total && Ask(MeshFileNames.UnfinishedQuestion(done, total, view.IsStopped), MessageBoxImage.Question, MessageBoxButton.YesNo) != MessageBoxResult.Yes)
                return null;

            return view;
        }

        /// <summary>The mesh to save, the file and its type; null when there is nothing to save or the person cancels.</summary>
        (BajajMultiAssignmentTest View, string Path, MeshFileType FileType)? AskWhereToSave()
        {
            if (SavableView() is not { } view)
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

            if (_searchingText is not null)
            {
                _progress.IsIndeterminate = true;
                _progressText.Text = _searchingText;
                return;
            }

            if (view is null)
            {
                _progress.IsIndeterminate = false;
                _progress.Value = 0;
                _progressText.Text = "Enter structure IDs and press Mesh";
                ClearDetails();
                return;
            }

            if (!view.Initialized)
            {
                double? loaded = view.LoadFraction;
                _progress.IsIndeterminate = loaded is null;
                _progress.Maximum = 1;
                _progress.Value = loaded ?? 0;
                _progressText.Text = view.LoadText;
                ClearDetails();
                return;
            }

            _hoverText.Text = view.HoverText;
            //Leave the text alone while some of it is selected, or it could not be copied.
            if (_readout.Text != view.Readout && !(_readout.IsKeyboardFocusWithin && _readout.SelectionLength > 0))
                _readout.Text = view.Readout;

            _invertZ.IsChecked = view.InvertZ; //The I key and the View menu change it too.
            _progress.IsIndeterminate = false;
            (int done, int total) = view.StructureProgress;
            _progress.Maximum = Math.Max(1, total);
            _progress.Value = done;
            _progressText.Text = HamrText.Progress(done, total, view.IsStopped, view.RequestedCount, view.ChildrenIncluded);
            int failed = view.FailedSliceCount;
            string reportPath = failed == 0 ? null : view.FailedSliceReportPath;
            ShowFailedSlices(view.MissingNotice, HamrText.FailedSlices(failed, reportPath, view.FailedSliceReportProblem), reportPath);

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

        (string Notice, HamrText.FailedSlicesText Failed, string Path)? _shownFailed;

        /// <summary>
        /// The status bar's failed-slice text, with the report's file name as a link that opens its folder.  It is rebuilt
        /// only when it changes, so a click is not lost to the next frame.
        /// </summary>
        void ShowFailedSlices(string notice, HamrText.FailedSlicesText failed, string reportPath)
        {
            if (_shownFailed == (notice, failed, reportPath))
                return;

            _shownFailed = (notice, failed, reportPath);
            string text = failed.Link is null ? failed.Text : failed.Text[..^failed.Link.Length];
            _failedText.Inlines.Clear();
            _failedText.Inlines.Add(new System.Windows.Documents.Run(notice is null ? text : $"{notice}\n{text}"));
            if (failed.Link is null)
                return;

            System.Windows.Documents.Hyperlink link = new(new System.Windows.Documents.Run(failed.Link)) { ToolTip = "Open the folder with this file selected" };
            link.Click += (_, _) => ShowInExplorer(reportPath);
            _failedText.Inlines.Add(link);
        }

        /// <summary>Take away what the last mesh said about itself.</summary>
        void ClearDetails()
        {
            _shownFailed = null;
            _failedText.Text = _hoverText.Text = _readout.Text = "";
            _legend.Items.Clear();
            _legendCount = -1;
        }

        void ShowHotkeys()
        {
            IReadOnlyList<HotkeyBinding> bindings = CurrentView?.GetHotkeyBindings() ?? new BajajMultiAssignmentTest().GetHotkeyBindings();
            Grid grid = new() { Margin = new Thickness(12) };
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            List<HotkeyBinding> rows = [new("Left drag", "Turn the mesh"),
                                        new("Middle or right drag", "Pan"),
                                        new("Left click", "Select a slice"),
                                        new("Shift, Ctrl, Alt + left drag", "Roll / tip up and down only / turn left and right only"),
                                        new("Wheel", "Zoom toward the cursor"),
                                        new("W A S D, E C", "Move the camera (Shift is faster)"),
                                        new("Arrow keys", "Orbit (Shift is faster)"),
                                        new("P", "Turn about the point under the cursor; P again or Esc lets it go"),
                                        new("Right click", "On a slice: copy its location ID or open it in Viking"),
                                        .. bindings.OrderBy(b => b.Keys.StartsWith(HamrText.Gamepad))]; //A stable sort: keys first.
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
