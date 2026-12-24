using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using System.Windows.Forms.Integration;
using System.Windows.Threading;
using Viking.Common;
using Viking.UI.Commands;
using Viking.UI.Forms;
using Viking.ViewModels;
using Viking.VolumeModel;
using VikingXNA;
using VikingXNAGraphics;
using VikingXNAGraphics.Controls;

using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;


namespace Viking.UI.Controls
{
    public partial class SectionViewerControl : VikingXNAWinForms.ViewerControl, IHelp, IPenEvents, IGestureEvents
    {
        Viking.UI.Commands.Command? _CurrentCommand;

        /// <summary>
        /// F1 lines for <see cref="DefaultCommand"/>. A command that does not implement
        /// <see cref="IObservableHelp"/> binds this instead of leaving the previous command's text on the bar.
        /// </summary>
        private IObservableHelp? _idleHelp;

        public Viking.UI.Commands.Command? CurrentCommand
        {
            get => _CurrentCommand;
            set
            {
                if (_CurrentCommand != value && _CurrentCommand != null)
                {
                    _CurrentCommand.OnCommandCompleteHandler -= this.OnCommandCompleteHandler;
                    _CurrentCommand.UnsubscribeToInterfaceEvents();
                }

                _CurrentCommand = value;
                BindCommandHelp(_CurrentCommand);

                if (_CurrentCommand != null)
                {
                    _CurrentCommand.OnCommandCompleteHandler += OnCommandCompleteHandler;
                    _CurrentCommand.SubscribeToInterfaceEvents();
                    Trace.WriteLine("Set current command: " + _CurrentCommand.GetType().ToString(), "Command");
                    //TODO: Make these consistent with the extension commands. 
                    _CurrentCommand.OnActivate();
                }
                else
                {
                    Trace.WriteLine("Set current command: Null", "Command");
                }
            }
        }

        /// <summary>
        /// Points the help bar and the help window at the active command's help. A command that publishes none shows only its
        /// keys, never the idle catalog: that catalog stops updating once another command starts, so it would keep showing the
        /// annotation that was under the mouse (with its pen and drag gestures) while, say, a circle is being resized. With no
        /// command the idle catalog captured from <see cref="DefaultCommand"/> is shown.
        /// </summary>
        private void BindCommandHelp(Viking.UI.Commands.Command? command)
        {
            if (command is DefaultCommand idle)
                _idleHelp = idle;

            System.Collections.ObjectModel.ObservableCollection<HelpEntry>? entries = command switch
            {
                IObservableHelp observable => observable.ObservableHelp,
                null => _idleHelp?.ObservableHelp,
                _ => new(command.KeyHelp),
            };
            if (entries is null)
                return;

            if (commandHelpText is not null)
                commandHelpText.Entries = entries;

            if (_helpWindow is not null)
            {
                _helpWindow.CommandPurpose = (command ?? _idleHelp as Viking.UI.Commands.Command)?.Purpose;
                _helpWindow.AlwaysActive = HelpForEveryCommand();
                _helpWindow.Entries = entries;
            }
        }

        /// <summary>
        /// The help the help window lists whatever command runs: the viewer's keys and every overlay entry outside the
        /// <see cref="HelpSection.Command"/> section (the overlay's own keys, its annotation shortcuts while they work, and its
        /// status bar items), plus the viewer's own status bar items (<see cref="StatusBarHelp"/>).
        /// </summary>
        private HelpEntry[] HelpForEveryCommand()
        {
            List<HelpEntry> help = [.. Help, .. StatusBarHelp];
            foreach (ISectionOverlayExtension overlay in ExtensionManager.SectionOverlays ?? [])
            {
                if (overlay is IHelp overlayHelp)
                    help.AddRange(overlayHelp.Help.Where(e => e.Section != HelpSection.Command));
            }

            return [.. help];
        }

        /// <summary>The help window (F1, Help > Command Help Window); null while it is closed.</summary>
        private Viking.UI.WPF.HelpWindow? _helpWindow;

        /// <summary>True while the help window is open; the help bar under the viewer is hidden meanwhile.</summary>
        public bool IsHelpWindowOpen => _helpWindow is not null;

        /// <summary>
        /// Opens the help window, which shows the active command's help and follows each command as it starts, and hides the help
        /// bar until the window is closed. If it is already open, brings it to the front.
        /// </summary>
        public void ShowHelpWindow()
        {
            if (_helpWindow is { } open)
            {
                open.Activate();
                return;
            }

            Form? owner = this.FindForm();
            Viking.UI.WPF.HelpWindow window = new(owner?.Handle ?? IntPtr.Zero);

            // Start beside the viewer's bottom right corner, where the help bar was.
            System.Drawing.Point corner = this.PointToScreen(new System.Drawing.Point(this.ClientSize.Width, this.ClientSize.Height));
            double scale = DeviceDpi / 96.0;
            window.Left = Math.Max(0, (corner.X / scale) - window.Width - 16);
            window.Top = Math.Max(0, (corner.Y / scale) - window.Height - 16);

            window.Closed += (_, _) =>
            {
                if (!ReferenceEquals(_helpWindow, window))
                    return;

                _helpWindow = null;
                ShowHelpBarIfWanted();
            };

            _helpWindow = window;
            BindCommandHelp(CurrentCommand);
            ShowHelpBarIfWanted();
            window.Show();
        }

        /// <summary>Opens the help window, or closes it when it is open (F1).</summary>
        private void ToggleHelpWindow()
        {
            if (_helpWindow is { } open)
                open.Close();
            else
                ShowHelpWindow();
        }

        /// <summary>
        /// Shows the help bar when the user wants it (<c>ShowCommandHelp</c>, Show Command Help menu) and the help window is
        /// closed; hides it otherwise. Its timer runs only while it is shown.
        /// </summary>
        private void ShowHelpBarIfWanted()
        {
            if (commandHelpTextScrollerHost is null)
                return;

            bool show = Viking.Properties.Settings.Default.ShowCommandHelp && _helpWindow is null;
            if (!show && commandHelpText is not null)
                commandHelpText.IsDropDownOpen = false;

            commandHelpTextScrollerHost.Visible = show;
            timerHelpTextChange.Enabled = show;
        }

        public Viking.UI.Commands.CommandQueue CommandQueue = new();

        static readonly short[] indicies = [0, 1, 2, 2, 1, 3];

        CommandCompleteEventHandler? OnCommandCompleteHandler;

        ISectionOverlayExtension[] listOverlays = [];

        /// <summary>
        /// Overlay that displays section numbers with smooth scrolling animation
        /// </summary>
        private SectionNumberOverlayView? sectionNumberOverlay;

        public VertexDeclaration VertexPositionColorDeclaration;

        /// <summary>
        /// The tile cache checkpoints aborts unwanted requests, but since we find out if tiles are
        /// wanted during draw calls we don't want to run a checkpoint unless there has been a draw
        /// call since the last checkpoint
        /// </summary>
        private bool DrawCallSinceTileCacheCheckpoint = false;

        /// <summary>
        /// Host form whose WindowState drives paint-timer pause while minimized.
        /// </summary>
        private Form? _hostForm;

        /// <summary>
        /// When set to true Commands and ISectionOverlayExtension draw methods are called
        /// </summary>
        public bool ShowOverlays = true;

        /// <summary>
        /// False while a figure export (<see cref="ExportImage"/>) renders a tile: the viewer's scale bar is sized for one tile,
        /// so the export adds one bar for the whole image itself (<see cref="CaptureScaleBarOptions"/>).
        /// </summary>
        public bool DrawScaleBarOverlay { get; private set; } = true;

        /// <summary>
        /// When true, only the overlays are rendered and section images are hidden
        /// </summary>
        public bool ShowOnlyOverlays = false;


        public bool ColorizeTiles
        {
            get => menuColorizeTiles.Checked;
            set => menuColorizeTiles.Checked = value;
        }


        //A friendlier way of setting camera distance
        public override double Downsample
        {
            get => base.Downsample;
            set
            {
                if (value < ViewerMagnificationSteps.MinDownsample)
                {
                    value = ViewerMagnificationSteps.MinDownsample;
                }
                StatusMagnification = value;
                base.Downsample = value;
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);

            StatusMagnification = base.Downsample;
            //StatusMagnification = ProjectionBounds.Width / (double)ClientSize.Width;
        }

        #region Status Bar
        private readonly System.Windows.Forms.StatusStrip StatusBar;

        protected System.Windows.Forms.ToolStripItem tsPosition;
        protected System.Windows.Forms.ToolStripItem tsSection;
        protected System.Windows.Forms.ToolStripItem tsMagnification;
        protected System.Windows.Forms.ToolStripItem tsChannels;

        /// <summary>
        /// The help window's Status bar section for the viewer's own items that toggle or change state (those right of the
        /// channels); the section, position, magnification and channel readouts need no help. Change it with the
        /// Corrections click (<c>OnCorrectionStatusClicked</c>) and the job Cancel button (<c>OnViewerTaskCancel</c>).
        /// Overlays add their status items' help (the Pen, AutoPoly and Seg chips) in their own <see cref="IHelp"/>.
        /// </summary>
        private static readonly HelpEntry[] StatusBarHelp =
        [
            HelpEntry.For(HelpInput.LeftClick, "Turn section corrections on or off; while the service is in error, show the error", where: "on Corrections").In(HelpSection.StatusBar),
            HelpEntry.For(HelpInput.LeftClick, "Cancel the running job", where: "on Cancel").In(HelpSection.StatusBar),
        ];

        private Geometry.Vector2 _StatusPosition;

        public Geometry.Vector2 StatusPosition
        {
            get => _StatusPosition;
            set
            {
                if (value.Round(0) != _StatusPosition.Round(0))
                    tsPosition.Text = $"X: {value.X:F0} Y: {value.Y:F0}";

                _StatusPosition = value;
            }
        }

        public int StatusSection
        {
            set => tsSection.Text = "Section: " + value.ToString();
        }

        private double _Magnification = 0;

        public double StatusMagnification
        {
            get => _Magnification;

            set
            {
                _Magnification = value;
                tsMagnification?.Text = "Magnification: " + value.ToString("F2");
            }
        }

        private readonly List<ToolStripItem> _StatusChannels = [];
        internal ChannelInfo[] StatusChannels
        {
            set
            {
                if (value is null || value.Length == 0)
                {
                    value = [new()];
                }

                bool itemsAddedOrRemoved = false;

                //Update the channels we have
                for (int i = 0; i < value.Length; i++)
                {
                    string channelName = value[i].ChannelName;
                    if (String.IsNullOrEmpty(channelName))
                    {
                        channelName = this.CurrentChannel;
                    }

                    ToolStripItem? tsChannelItem = null;
                    if (_StatusChannels.Count > i)
                    {
                        tsChannelItem = _StatusChannels[i];
                    }
                    else
                    {
                        tsChannelItem = new ToolStripLabel();
                        // Keep channel values directly after the "Channels:" label, ahead of the Corrections item.
                        StatusBar.Items.Insert(StatusBar.Items.IndexOf(tsChannels) + 1 + _StatusChannels.Count, tsChannelItem);
                        _StatusChannels.Add(tsChannelItem);
                        itemsAddedOrRemoved = true;
                    }

                    tsChannelItem.Text = channelName;
                    System.Drawing.Color color = value[i].FormColor;
                    //If the color is white, draw black
                    tsChannelItem.ForeColor = color.R == 255 &&
                        color.G == 255 &&
                        color.B == 255
                        ? System.Drawing.Color.Black
                        : value[i].FormColor;
                }

                //Remove extra channel labels
                for (int i = _StatusChannels.Count - 1; i >= value.Length; i--)
                {
                    ToolStripItem tsChannelItem = _StatusChannels[i];
                    StatusBar.Items.Remove(tsChannelItem);
                    _StatusChannels.RemoveAt(i);
                    itemsAddedOrRemoved = true;
                }

                // Draw assigns StatusChannels every frame. Re-arranging unconditionally
                // removes/re-adds every status item each frame and starves the bar of repaints.
                if (itemsAddedOrRemoved)
                    ArrangeStatusBarTrailingItems();
            }
        }

        #endregion

        public VolumeViewModel Volume => _Section.VolumeViewModel;

        private SectionViewModel? _Section;

        /// <summary>
        /// The section we are currently viewing
        /// </summary>
        public SectionViewModel Section
        {
            get => _Section;
            set
            {
                if (_Section == value)
                    return;

                SectionViewModel? OldSection = _Section;
                string? oldtransform = null;
                if (_Section != null)
                    oldtransform = this.CurrentTransform;

                if (value != null)
                {
                    Trace.WriteLine("Open Section: " + value.Number.ToString(), "UI");
                    StatusSection = value.Number;
                }

                UnsubscribeSection(OldSection);

                _Section = value;
                UpdateCorrectionShimSnapped();
                if (_Section != null)
                {
                    //NOTE: We have to update the section before we ask for the reference section
                    if (State.UseSectionSpecificTransform == false && oldtransform != null)
                        this.CurrentTransform = oldtransform;

                    this.StatusSection = _Section.Number;

                    this._Section.OnReferenceSectionChanged += this.InternalReferenceSectionChanged;
                    this._Section.VolumeViewModel.TransformChanged += this.OnVolumeTransformChanged;
                    this._Section.TransformChanged += this.OnSectionTransformChanged;
                    this._Section.PropertyChanged += this.OnSectionPropertyChanged;

                    //Figure out if the new section supports the current channel
                    if (_Section.Channels.Contains(this.CurrentChannel) == false)
                        CurrentChannel = _Section.DefaultChannel;
                }

                ///Find the adjacent sections and request them to warp into volume space if they haven't already
                { 
                    SortedList<int, SectionViewModel> sections = UI.State.volume.SectionViewModels;
                    int iSection = sections.IndexOfKey(this._Section.Number);
                    int iSectionAbove = iSection + 1;
                    int iSectionBelow = iSection - 1;
                    if (State.UseSectionSpecificTransform == false && oldtransform != null)
                    {
                   

                        if (iSectionAbove < sections.Count)
                        {
                            _ = sections.Values[iSectionAbove].PrepareTransform(oldtransform);
                        }

                        if (iSectionBelow >= 0)
                        {
                            _ = sections.Values[iSectionBelow].PrepareTransform(oldtransform);
                        }

                    }

                    if (Viking.Properties.Settings.Default.LoadAdjacentSectionTextures &&
                        this.Scene != null && this.graphicsDeviceService?.GraphicsDevice != null && State.volume != null)
                    {
                        var scene = this.Scene;
                        var token = CancellationToken.None;
                        _ = Task.Run(async () =>
                        {
                            // Each section's preload goes through TaskChaining.TryAsync so a fault in one
                            // (missing volume data, cancelled token) does not skip the other.
                            if (iSectionAbove < sections.Count)
                            {
                                var secAbove = sections.Values[iSectionAbove];
                                await TaskChaining.TryAsync(
                                    () => QueueTextureLoadsForSectionAsync(scene, secAbove.Number, highestResolutionOnly: true, token),
                                    ex => Trace.WriteLine($"Adjacent section preload failed for section {secAbove.Number}: {ex.GetBaseException().Message}"));
                            }
                            if (iSectionBelow >= 0)
                            {
                                var secBelow = sections.Values[iSectionBelow];
                                await TaskChaining.TryAsync(
                                    () => QueueTextureLoadsForSectionAsync(scene, secBelow.Number, highestResolutionOnly: true, token),
                                    ex => Trace.WriteLine($"Adjacent section preload failed for section {secBelow.Number}: {ex.GetBaseException().Message}"));
                            }
                        });
                    }
                }

                this.Invalidate();

                // Update the section number overlay with the new section
                UpdateSectionNumberOverlay();
                UpdateContrastWindow();

                // Cancel in-flight mapping initializations only for sections that are not the current section or adjacent to it (so adjacent sections keep loading)
                int currentSectionNumber = _Section.Number;
                int[] adjacentSectionNumbers = GetAdjacentSectionNumbers(currentSectionNumber);
                lock (_sectionMappingInitLock)
                {
                    List<int> toRemove = new();
                    foreach (var kv in _sectionMappingInitBySection)
                    {
                        if (Array.IndexOf(adjacentSectionNumbers, kv.Key) < 0)
                        {
                            kv.Value.Cancel();
                            kv.Value.Dispose();
                            toRemove.Add(kv.Key);
                        }
                    }
                    int cachedSection = Interlocked.CompareExchange(ref _lastInitSectionNumber, -1, -1);
                    foreach (int key in toRemove)
                    {
                        _sectionMappingInitBySection.Remove(key);
                        _sectionMappingInitTasks.Remove(key);
                        if (key == cachedSection)
                        {
                            Interlocked.Exchange(ref _lastInitSectionNumber, -1);
                            Interlocked.Exchange(ref _lastInitTask, null);
                        }
                    }

                    // Cancel texture-load tokens for sections not current or adjacent (semaphore waiters will be cancelled; in-flight loads continue)
                    List<int> textureLoadToRemove = new();
                    foreach (var kv in _sectionTextureLoadCts)
                    {
                        if (Array.IndexOf(adjacentSectionNumbers, kv.Key) < 0)
                        {
                            kv.Value.Cancel();
                            kv.Value.Dispose();
                            textureLoadToRemove.Add(kv.Key);
                        }
                    }
                    foreach (int key in textureLoadToRemove)
                        _sectionTextureLoadCts.Remove(key);

                    // Start initializing the new section's tile mapping immediately so the first draw has a chance to show content instead of staying black
                    if (State.volume != null)
                    {
                        MappingBase mapping = State.volume.GetTileMapping(_Section.Number, this.CurrentChannel, this.CurrentTransform);
                        if (mapping != null && !mapping.Initialized)
                        {
                            StartMappingInitIfNeeded(currentSectionNumber, mapping);
                        }
                    }
                }

                //Let listeners know if we changed sections
                if (OnSectionChangedEventInvokeTask is not null && !(OnSectionChangedEventInvokeTask.IsCompleted || OnSectionChangedEventInvokeTask.IsFaulted))
                {
                    OnSectionChangedEventCancellationTokenSource.Cancel();
                }

                OnSectionChangedEventCancellationTokenSource = new CancellationTokenSource();

                OnSectionChangedEventInvokeTask = Task.Run(() => OnSectionChanged?.Invoke(this, new SectionChangedEventArgs(_Section, OldSection), OnSectionChangedEventCancellationTokenSource.Token), OnSectionChangedEventCancellationTokenSource.Token);
                //OnSectionChanged?.(this, new SectionChangedEventArgs(_Section, OldSection));

                if (this.Scene != null && _Section != null)
                {
                    TextureRequestQueue.SortByPriority(this.Scene.VisibleWorldBounds, _Section.Number);
                    PendingTextureQueue.SortByVisibility(this.Scene.VisibleWorldBounds, _Section.Number);
                }
            }
        }

        /// <summary>
        /// Currently selected tileset 
        /// </summary>
        [System.ComponentModel.Browsable(false)]
        public string CurrentChannel
        {
            get => Section?.ActiveChannel;
            set => Section.ActiveChannel = value;
        }

        [System.ComponentModel.Browsable(false)]
        public string CurrentTransform
        {
            get => Section?.ActiveTileTransform;
            set => Section.ActiveTileTransform = value;
        }

        public ChannelInfo[] CurrentChannelset
        {
            get
            {
                if (Section is null)
                    return [];

                return Section.ChannelInfoArray; // falls back to the volume's default channels itself
            }
        }

        /// <summary>
        /// What a capture of this view draws besides its section, transform and position: the current channel, the
        /// colour a single coloured channel is drawn in, each blended channel's name, colour and source section, and the
        /// view options that draw into a capture. Two captures with the same key at the same place are the same picture,
        /// so a cache shared between viewers can key tiles on it. A plain greyscale view is just the channel name.
        /// Read on the UI thread.
        /// </summary>
        [System.ComponentModel.Browsable(false)]
        public string CaptureChannelKey => CaptureChannelKeyFor(
            CurrentChannel, CurrentChannelset, ColorizeTiles, Viking.UI.State.ShowTileMesh,
            Viking.UI.State.ShowStosSourceMesh, Viking.UI.State.ShowStosTargetMesh);

        /// <summary>
        /// True when a capture draws only the viewed section's own image, the channel <see cref="CaptureChannelKey"/> names: one
        /// channel-set entry, taken from the selected section (not above, below or a fixed section), drawing the current
        /// channel. Only then is the section's mosaic tileset the same picture, so a segmentation request may go in mosaic space.
        /// </summary>
        public bool CaptureDrawsViewedSectionOnly
        {
            get
            {
                ChannelInfo[] channelset = CurrentChannelset;
                return channelset.Length == 1 &&
                       channelset[0].SectionSource == ChannelInfo.SectionInfo.SELECTED &&
                       this.Section is not null &&
                       ChannelToDraw(channelset[0], this.Section) == CurrentChannel;
            }
        }

        /// <summary><see cref="CaptureChannelKey"/> for the given view state.</summary>
        internal static string CaptureChannelKeyFor(
            string? channel, ChannelInfo[] channelset, bool colorizeTiles, bool showTileMesh,
            bool showStosSourceMesh, bool showStosTargetMesh)
        {
            List<string> parts = [];
            if (channelset.Length == 1)
            {
                // DrawSection draws the current channel in the single channel's colour.
                if (!channelset[0].Greyscale)
                    parts.Add("color=" + Rgba(channelset[0]));
            }
            else if (channelset.Length > 1)
            {
                parts.Add("blend=" + string.Join("|", channelset.Select(c =>
                    $"{c.ChannelName}:{Rgba(c)}@{c.SectionSource}{c.FixedSectionNumber}")));
            }

            if (colorizeTiles)
                parts.Add("colorize");
            if (showTileMesh)
                parts.Add("tilemesh");
            if (showStosSourceMesh)
                parts.Add("stossourcemesh");
            if (showStosTargetMesh)
                parts.Add("stostargetmesh");
            return parts.Count == 0 ? channel ?? "" : $"{channel}[{string.Join(";", parts)}]";

            static string Rgba(ChannelInfo c) => $"{c.Color.R},{c.Color.G},{c.Color.B},{c.Color.A}";
        }

        private ElementHost commandHelpTextScrollerHost;
        private Viking.UI.WPF.HelpBar commandHelpText;

        private PenEventManager penEventManager;
        private GestureEventManager gestureEventManager;

        public SectionViewerControl()
        {
            InitializeComponent();

            CreateWPFControls();

            StatusBar = new System.Windows.Forms.StatusStrip
            {
                Parent = this,
                Dock = System.Windows.Forms.DockStyle.Bottom
            };
            // The Pen/AutoPoly/Seg chips and service-error text rely on item tooltips, shown above the strip so they do not flash.
            InitializeStatusBarToolTips();

            tsSection = new System.Windows.Forms.ToolStripLabel("Section: ");
            tsPosition = new System.Windows.Forms.ToolStripLabel("Position: ");
            tsMagnification = new System.Windows.Forms.ToolStripLabel("Zoom: ");
            tsChannels = new System.Windows.Forms.ToolStripLabel("Channels: ");

            StatusBar.Items.Add(tsSection);
            StatusBar.Items.Add(tsPosition);
            StatusBar.Items.Add(tsMagnification);
            StatusBar.Items.Add(tsChannels);
            InitializeCorrectionStatus(StatusBar);
            ObjectSelectedHandler = new Viking.Common.ObjectSelectedEventHandler(this.OnSelectedItemChanged);
            InternalReferenceSectionChanged = new ReferenceSectionChangedEventHandler(this.OnInternalReferenceSectionChanged);
            State.ItemSelected += ObjectSelectedHandler;

            this.menuStrip.Items.Insert(0, CreateFileMenu());
            ExtensionManager.AddMenuItems(this.menuStrip);
            CommandQueue.OnCommandInjected += this.OnCommandInjected;
            CommandQueue.OnQueueChanged += this.OnCommandQueueChanged;
            PendingTextureQueue.QueueBecameEmpty += this.OnPendingTextureQueueBecameEmpty;
            PendingTextureQueue.TexturesArrived += this.OnPendingTextureQueueBecameEmpty;

            this.Disposed += (_, _) =>
            {
                ReleaseSectionRenderTarget();
                UnsubscribeLongLivedEvents();
            };
        }

        /// <summary>
        /// Removes this control's handlers from publishers that outlive it: the static
        /// <see cref="State.ItemSelected"/> and <see cref="PendingTextureQueue.QueueBecameEmpty"/> events and the
        /// current section and volume view models. Without this, every viewer window the user closes stays rooted
        /// and keeps receiving Invalidate calls.
        /// </summary>
        private void UnsubscribeLongLivedEvents()
        {
            State.ItemSelected -= ObjectSelectedHandler;
            PendingTextureQueue.QueueBecameEmpty -= this.OnPendingTextureQueueBecameEmpty;
            PendingTextureQueue.TexturesArrived -= this.OnPendingTextureQueueBecameEmpty;
            UnsubscribeSection(_Section);
        }

        /// <summary>
        /// Removes the handlers the <see cref="Section"/> setter adds to <paramref name="section"/> and its volume view model.
        /// </summary>
        /// <param name="section">Section previously shown by this control; null does nothing.</param>
        private void UnsubscribeSection(SectionViewModel? section)
        {
            if (section is null)
                return;

            section.OnReferenceSectionChanged -= this.InternalReferenceSectionChanged;
            section.VolumeViewModel.TransformChanged -= this.OnVolumeTransformChanged;
            section.TransformChanged -= this.OnSectionTransformChanged;
            section.PropertyChanged -= this.OnSectionPropertyChanged;
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            SubscribeHostForm();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            UnsubscribeHostForm();
            base.OnHandleDestroyed(e);
        }

        protected override void OnParentChanged(EventArgs e)
        {
            base.OnParentChanged(e);
            SubscribeHostForm();
        }

        private void SubscribeHostForm()
        {
            Form? form = FindForm();
            if (form == _hostForm)
                return;

            UnsubscribeHostForm();
            _hostForm = form;
            if (_hostForm != null)
                _hostForm.Resize += OnHostFormResize;

            UpdatePaintTimerForWindowState();
        }

        private void UnsubscribeHostForm()
        {
            if (_hostForm is null)
                return;

            _hostForm.Resize -= OnHostFormResize;
            _hostForm = null;
        }

        private void OnHostFormResize(object? sender, EventArgs e) => UpdatePaintTimerForWindowState();

        /// <summary>
        /// Pause continuous repaint while minimized; resume and invalidate when restored.
        /// </summary>
        private void UpdatePaintTimerForWindowState()
        {
            Form? form = _hostForm ?? FindForm();
            if (form is null)
                return;

            if (form.WindowState == FormWindowState.Minimized)
            {
                timer.Enabled = false;
                return;
            }

            if (!timer.Enabled)
            {
                timer.Enabled = true;
                Invalidate();
            }
        }

        /// <summary>
        /// Pixels of the client area covered by visible docked child controls (the viewer toolstrip, the status bar and
        /// the F1 help bar). The render surface runs underneath them, so on-screen buttons drawn into the scene must stay
        /// clear of these insets or they are hidden.
        /// </summary>
        public Padding DockedChromeInsets
        {
            get
            {
                int left = 0, top = 0, right = 0, bottom = 0;
                foreach (Control child in Controls)
                {
                    if (!child.Visible)
                        continue;

                    switch (child.Dock)
                    {
                        case DockStyle.Left: left += child.Width; break;
                        case DockStyle.Top: top += child.Height; break;
                        case DockStyle.Right: right += child.Width; break;
                        case DockStyle.Bottom: bottom += child.Height; break;
                    }
                }

                return new Padding(left, top, right, bottom);
            }
        }

        private void CreateWPFControls()
        {
            commandHelpTextScrollerHost = new ElementHost
            {
                TabStop = false,
                Dock = DockStyle.Bottom,
                Visible = Viking.Properties.Settings.Default.ShowCommandHelp && _helpWindow is null,
                Parent = this
            };
            menuShowCommandHelp.Checked = Viking.Properties.Settings.Default.ShowCommandHelp;
            timerHelpTextChange.Enabled = commandHelpTextScrollerHost.Visible;

            this.Controls.Add(commandHelpTextScrollerHost);

            try
            {
                commandHelpText = new Viking.UI.WPF.HelpBar();
                commandHelpTextScrollerHost.Child = commandHelpText;
                BindCommandHelp(CurrentCommand);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Could not create command help text control: " + ex.Message, "UI");
            }

            // One row high: the height the bar needs to draw a row (keycaps and mouse icons) in this control's pixels.
            commandHelpTextScrollerHost.Height = (int)Math.Ceiling(Viking.UI.WPF.HelpBar.OneRowHeight() * DeviceDpi / 96.0);
        }
        /*
        public override bool PreProcessMessage(ref Message msg)
        {

            return base.PreProcessMessage(ref msg);
        }
        */

        /// <summary>
        /// The sideways (tilt) mouse wheel moved. <see cref="MouseEventArgs.Delta"/> is positive for a tilt to the right, in
        /// multiples of 120; the position is in client coordinates. WinForms has no event for this wheel.
        /// </summary>
        public event MouseEventHandler MouseHWheel;

        protected override void WndProc(ref Message msg)
        {
            if (IsUserInputMessage(msg.Msg))
                Invalidate();

            /*
            switch (msg.Msg)
            {
                case Touch.WM_TOUCHHITTESTING:
                    Touch.LogPenData(msg, "TouchHitTesting");
                    break;
                case Touch.WM_POINTERDEVICEINRANGE:
                    Touch.LogPenData(msg, "PointerDeviceInRange");
                    break;
                case Touch.WM_POINTERDEVICEOUTOFRANGE:
                    Touch.LogPenData(msg, "PointerDeviceOutOfRange");
                    break;
                case Touch.WM_POINTERUPDATE:
                    Touch.LogPenData(msg, "PointerUpdate");
                    break;
                case Touch.WM_POINTERDOWN:
                    Touch.LogPenData(msg, "PointerDown");
                    break;
                case Touch.WM_POINTERUP:
                    Touch.LogPenData(msg, "PointerUp");
                    break; 
                default:
                    break;
            }
            */

            if (HorizontalWheelMessage.IsHorizontalWheel(msg.Msg))
            {
                System.Drawing.Point client = PointToClient(HorizontalWheelMessage.ScreenPosition(msg.LParam));
                MouseHWheel?.Invoke(this, new MouseEventArgs(MouseButtons.None, 0, client.X, client.Y, HorizontalWheelMessage.Delta(msg.WParam)));
                return;
            }

            if (HandleSectionNumberOverlayPen(ref msg))
                return;

            if (penEventManager != null && penEventManager.ProcessPenMessages(ref msg))
            {
                uint pointerID = WinMsgInput.GetPointerID(msg.WParam);
                PointerMessageData pointerState = new(msg);
                WinMsgInput.GetPointerType((uint)pointerID, out PointerType type);
                //bool isPen = Touch.IsPenEvent(out uint pointerID);
                //if(isPen)
                if (type == PointerType.Pen)
                {
                    //Trace.WriteLine(string.Format("Pen Input {0}", pointerID));
                    return;
                }
                else
                {
                    //Trace.WriteLine(string.Format("Mouse Input {0}", pointerID));
                }
                //Returning here prevents mouse events being sent for pen actions... this is double edged.  Windows will still 
                //sends the events but they always appear to come from the mouse.  However duplicate events are not sent.      
                //return;
            }
            else
            {
                //Trace.WriteLine(string.Format("{0}", msg.Msg));
            }

            if (gestureEventManager != null && gestureEventManager.ProcessGestureMessages(ref msg)) // || msg.Msg == WinMsgInput.WM_GESTURENOTIFY)
            {
                return; //Message is handled
                /*
                GestureSupport.ProcessGestureMessage(ref msg, out GestureInfo info);
                if(info.Gesture == Gesture.Zoom)
                {

                }
                */
            }

            if (msg.Msg == WinMsgInput.WM_LBUTTONDOWN || msg.Msg == WinMsgInput.WM_RBUTTONDOWN)
            {
                //bool isPen = Touch.IsPenEvent(out uint pointerID);
                if (WinMsgInput.IsPenEvent(out uint PointerID))
                {
                    Trace.WriteLine($"Pen button down {PointerID}");
                }
                else
                {
                    Trace.WriteLine($"Mouse button down {PointerID}");
                }
            }

            /*if (msg.Msg == Touch.WM_MOUSEMOVE)
            {
                bool isPen = Touch.IsPenEvent(out uint pointerID);
                if (Touch.IsPenEvent(out uint PointerID))
                {
                    Trace.WriteLine(string.Format("Pen move {0}", PointerID));
                }
                else
                {
                    Trace.WriteLine(string.Format("Mouse move {0}", PointerID));
                }
            }*/


            base.WndProc(ref msg);
            return;
        }


        protected override void Initialize()
        {
            if (!DesignMode)
            {
                this.menuStrip.Parent = this.Parent;
                if (this.Parent is Form hostForm)
                    hostForm.MainMenuStrip = this.menuStrip;

                // Zoom / Home live on the viewer tool strip; create it before overlays so
                // annotation toggles append after the magnification buttons.
                EnsureViewerToolStrip();

                // Re-home a tool strip created before Parent existed (overlay attach race).
                if (_viewerToolStrip is not null && this.Parent is not null &&
                    _viewerToolStrip.Parent != this.Parent)
                {
                    _viewerToolStrip.Parent = this.Parent;
                }

                EnsureViewerChromeZOrder();

                penEventManager = new PenEventManager(this);
                HookPenEventsThroughButtonLayer(penEventManager);
                gestureEventManager = new GestureEventManager(this);

                OnCommandCompleteHandler = new Viking.Common.CommandCompleteEventHandler(this.OnCommandCompleted);

                ActivateNextCommandFromQueue();

                this.CurrentChannel = Section.DefaultChannel;

                this.listOverlays = ExtensionManager.CreateSectionOverlays(this);

                // Initialize the section number overlay
                InitializeSectionNumberOverlay();
            }

            base.Initialize();
        }


        #region Event Handlers

        /// <summary>
        /// Fired when an object is selected in the UI
        /// </summary>
        readonly Viking.Common.ObjectSelectedEventHandler ObjectSelectedHandler;

        /// <summary>
        /// Fires when a different section is displayed
        /// </summary>
        public event SectionChangedEventHandler OnSectionChanged;

        /// <summary>
        /// This token is used to cancel a previous section change notification if we change sections again before the first is done processing
        /// </summary>
        private CancellationTokenSource? OnSectionChangedEventCancellationTokenSource = null;

        private Task? OnSectionChangedEventInvokeTask = null;

        /// <summary>
        /// Per-section cancellation for tile mapping initialization. When Section changes we cancel only initializations for sections that are not the current section or adjacent to it.
        /// </summary>
        private readonly Dictionary<int, CancellationTokenSource> _sectionMappingInitBySection = new();
        private readonly object _sectionMappingInitLock = new();
        private readonly Dictionary<int, Task> _sectionMappingInitTasks = new();
        private int _lastInitSectionNumber = -1;
        private Task? _lastInitTask;

        /// <summary>
        /// Per-section cancellation for texture loading. When Section changes we cancel only texture-load tokens for sections that are not the current section or adjacent to it. Semaphore waiters are cancelled; in-flight loads continue.
        /// </summary>
        private readonly Dictionary<int, CancellationTokenSource> _sectionTextureLoadCts = new();

        /// <summary>
        /// Returns the section numbers for the current section and up to two sections above and below in list order.
        /// Uses the volume's section list so adjacent sections are correct when section numbers have gaps.
        /// </summary>
        private int[] GetAdjacentSectionNumbers(int currentSectionNumber)
        {
            if (State.volume == null)
                return [currentSectionNumber];

            SortedList<int, SectionViewModel> sections = State.volume.SectionViewModels;
            int iSection = sections.IndexOfKey(currentSectionNumber);
            if (iSection < 0)
                return [currentSectionNumber];

            int iMin = Math.Max(0, iSection - 2);
            int iMax = Math.Min(sections.Count - 1, iSection + 2);
            int count = iMax - iMin + 1;
            int[] result = new int[count];
            for (int i = 0; i < count; i++)
                result[i] = sections.Keys[iMin + i];
            return result;
        }

        /// <summary>
        /// Gets or creates a cancellation token for the given section's texture loading. Used from draw path; only non-adjacent section tokens are cancelled when Section changes.
        /// </summary>
        private CancellationToken GetOrCreateSectionTextureLoadToken(int sectionNumber)
        {
            lock (_sectionMappingInitLock)
            {
                if (_sectionTextureLoadCts.TryGetValue(sectionNumber, out var cts) && !cts.IsCancellationRequested)
                    return cts.Token;
                cts?.Dispose();
                var newCts = new CancellationTokenSource();
                _sectionTextureLoadCts[sectionNumber] = newCts;
                return newCts.Token;
            }
        }

        /// <summary>
        /// Gets or creates a cancellation token for the given section's mapping initialization. Used from draw path when starting init; only non-adjacent in-flight inits are cancelled when Section changes.
        /// </summary>
        private CancellationToken GetOrCreateSectionMappingInitToken(int sectionNumber)
        {
            lock (_sectionMappingInitLock)
            {
                if (_sectionMappingInitBySection.TryGetValue(sectionNumber, out var cts) && !cts.IsCancellationRequested)
                    return cts.Token;
                cts?.Dispose();
                var newCts = new CancellationTokenSource();
                _sectionMappingInitBySection[sectionNumber] = newCts;
                return newCts.Token;
            }
        }

        /// <summary>
        /// Starts mapping initialization for the given section if one is not already running.
        /// Uses the existing per-section CTS for cancellation.
        /// </summary>
        private void StartMappingInitIfNeeded(int sectionNumber, MappingBase mapping)
        {
            // Lock-free fast path: if init already in flight for this section, skip the lock.
            int cachedSection = Interlocked.CompareExchange(ref _lastInitSectionNumber, -1, -1);
            Task? cachedTask = Interlocked.CompareExchange(ref _lastInitTask, null, null);
            if (sectionNumber == cachedSection && cachedTask != null && !cachedTask.IsCompleted)
                return;

            lock (_sectionMappingInitLock)
            {
                if (_sectionMappingInitTasks.TryGetValue(sectionNumber, out var existing)
                    && !existing.IsCompleted)
                    return; // Already in flight

                var token = GetOrCreateSectionMappingInitToken(sectionNumber);
                Task task = Task.Run(() => mapping.Initialize(token), token);
                // The section draws nothing until its mapping is ready, so draw again when it is.
                task.ContinueWith(_ => RequestRedraw(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
                _sectionMappingInitTasks[sectionNumber] = task;
                Interlocked.Exchange(ref _lastInitSectionNumber, sectionNumber);
                Interlocked.Exchange(ref _lastInitTask, task);
            }
        }

        /// <summary>
        /// Fires when one of the reference sections has changed
        /// </summary>
        public event ReferenceSectionChangedEventHandler? OnReferenceSectionChanged;

        #region IPenEvents 
        public event PenEventHandler OnPenEnterRange
        {
            add => penEventManager.OnPenEnterRange += value;
            remove => penEventManager.OnPenEnterRange -= value;
        }
        public event PenEventHandler OnPenLeaveRange
        {
            add => penEventManager.OnPenLeaveRange += value;
            remove => penEventManager.OnPenLeaveRange -= value;
        }
        /// <summary>Pen contact, raised after <see cref="ButtonLayer"/> had its chance to take it (see SectionViewerControl.ButtonLayer.cs).</summary>
        public event PenEventHandler OnPenContact
        {
            add => _penContact += value;
            remove => _penContact -= value;
        }
        /// <summary>Pen lift, swallowed when it ends a canvas button gesture.</summary>
        public event PenEventHandler OnPenLeaveContact
        {
            add => _penLeaveContact += value;
            remove => _penLeaveContact -= value;
        }
        /// <summary>Pen move, swallowed while a canvas button gesture is held.</summary>
        public event PenEventHandler OnPenMove
        {
            add => _penMove += value;
            remove => _penMove -= value;
        }
        #endregion

        #region IGestureEvents
        public event PanGestureEventHandler OnGesturePan
        {
            add => gestureEventManager.OnGesturePan += value;
            remove => gestureEventManager.OnGesturePan -= value;
        }
        public event ZoomGestureEventHandler OnGestureZoom
        {
            add => gestureEventManager.OnGestureZoom += value;
            remove => gestureEventManager.OnGestureZoom -= value;
        }
        public event BeginGestureEventHandler OnGestureBegin
        {
            add => gestureEventManager.OnGestureBegin += value;
            remove => gestureEventManager.OnGestureBegin -= value;
        }
        public event EndGestureEventHandler OnGestureEnd
        {
            add => gestureEventManager.OnGestureEnd += value;
            remove => gestureEventManager.OnGestureEnd -= value;
        }

        public event PenEventHandler OnPenButtonDown
        {
            add => ((IPenEvents)penEventManager).OnPenButtonDown += value;

            remove => ((IPenEvents)penEventManager).OnPenButtonDown -= value;
        }

        public event PenEventHandler OnPenButtonUp
        {
            add => ((IPenEvents)penEventManager).OnPenButtonUp += value;

            remove => ((IPenEvents)penEventManager).OnPenButtonUp -= value;
        }
        #endregion

        /// <summary>
        /// Called when the reference section for the current section has changed. 
        /// Fires our public ReferenceSectionChanged event
        /// </summary>
        private readonly ReferenceSectionChangedEventHandler InternalReferenceSectionChanged;

        private void OnSelectedItemChanged(object sender, Viking.Common.ObjectSelectedEventArgs e)
        {
            CurrentCommand?.Deactivated = true;

            this.Invalidate();
        }

        /// <summary>
        /// Receives the event from the section when the reference has changed and fires an event to any listeners
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OnInternalReferenceSectionChanged(object sender, ReferenceSectionChangedEventArgs e) => OnReferenceSectionChanged?.Invoke(sender, e);

        /*
        private void OnSelectedDesignItemChanged(object sender, PlantMap.Common.ObjectSelectedEventArgs e)
        {
            //Reset our color mapped cursor
            if (CurrentCommand != null)
                CurrentCommand.Deactivated = true;

            this.Invalidate();
        }
        */

        private void OnCommandCompleted(object sender, System.EventArgs e)
        {
            this.Cursor = Cursors.Default;
            this.CurrentCommand = null;
            this.ActivateNextCommandFromQueue();
            this.Invalidate();
        }

        /// <summary>
        /// Textures arrived (<see cref="PendingTextureQueue.TexturesArrived"/>) or the queue emptied: draw them, and let the
        /// draw request any visible tile that is still missing.
        /// </summary>
        private void OnPendingTextureQueueBecameEmpty()
        {
            this.Invalidate();
        }

        private void OnCommandQueueChanged(object sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Add)
            {
                if (this.CurrentCommand is null || this.CurrentCommand is DefaultCommand)
                {
                    this.ActivateNextCommandFromQueue();
                }
            }
        }

        /// <summary>
        /// Activates when the user injects a new command to the front of the command queue
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        private void OnCommandInjected(object sender, CommandInjectedEventHandler e)
        {
            Command? ActiveCommand = this.CurrentCommand;
            CurrentCommand = e.injectedCommand;

            if (e.SaveCurrentCommand == true && ActiveCommand is not DefaultCommand && ActiveCommand != null)
            {
                CommandQueue.Push(ActiveCommand);
            }
        }

        private void ActivateNextCommandFromQueue() => this.CurrentCommand = this.CommandQueue.Pop() ?? new DefaultCommand(this);

        #endregion

        /// <summary>
        /// Arrow keys pan the view. Tab starts segmentation, so it must not move focus.
        /// </summary>
        /// <param name="keyData"></param>
        /// <returns></returns>
        protected override bool IsInputKey(Keys keyData)
        {
            return keyData switch
            {
                Keys.Right or Keys.Left or Keys.Up or Keys.Down or Keys.Tab => true,
                Keys.Shift | Keys.Right or Keys.Shift | Keys.Left or Keys.Shift | Keys.Up or Keys.Shift | Keys.Down => true,
                _ => base.IsInputKey(keyData),
            };
        }

        public string[] ExtensionOverlayTitles()
        {
            if (this.listOverlays.Length == 0)
                return [];

            List<string> names = new(this.listOverlays.Length);

            foreach (ISectionOverlayExtension IOverlay in this.listOverlays)
            {
                string name = IOverlay.Name();
                if (name is null)
                    continue;
                if (name.Length == 0)
                    continue;

                names.Add(name);
            }

            return [.. names];
        }

        /// <summary>
        /// Moves up <paramref name="nSections"/> sections, skipping missing section numbers, and stops at the last
        /// section when fewer than <paramref name="nSections"/> remain. See <see cref="SectionStepper.Target"/>.
        /// </summary>
        public void StepUpNSections(int nSections) => StepNSections(nSections);

        /// <summary>
        /// Moves down <paramref name="nSections"/> sections, skipping missing section numbers, and stops at the first
        /// section when fewer than <paramref name="nSections"/> remain. See <see cref="SectionStepper.Target"/>.
        /// </summary>
        public void StepDownNSections(int nSections) => StepNSections(-nSections);

        /// <summary>Shows the section <see cref="SectionStepper.Target"/> picks for a signed step from the current section.</summary>
        private void StepNSections(int signedSteps)
        {
            SortedList<int, SectionViewModel> sections = UI.State.volume.SectionViewModels;
            int current = this.Section.Number;

            int target = SectionStepper.Target(sections.Keys, current, signedSteps);
            if (target != current)
                this.Section = sections[target];
        }

        /// <summary>Largest texture side of the XNA/MonoGame HiDef graphics profile (the profile's documented limit).</summary>
        internal const int HiDefMaxTextureSide = 4096;

        /// <summary>Largest texture side of the XNA/MonoGame Reach graphics profile (the profile's documented limit).</summary>
        internal const int ReachMaxTextureSide = 2048;

        /// <summary>
        /// The largest texture side this viewer's graphics device can create: <see cref="HiDefMaxTextureSide"/> for the HiDef
        /// profile, <see cref="ReachMaxTextureSide"/> for Reach. Anything drawn as one texture, such as a mask being edited, is
        /// downsampled to fit.
        /// </summary>
        public int MaxTextureSide =>
            graphicsDeviceService?.GraphicsDevice?.GraphicsProfile == GraphicsProfile.HiDef ? HiDefMaxTextureSide : ReachMaxTextureSide;

        /// <summary>
        /// Exports the volume-space rectangle <paramref name="MyRect"/> of section <paramref name="Z"/> as an image named
        /// <paramref name="Filename"/> (PNG, or TIFF for .tif/.tiff), rendered with <see cref="Viking.Common.FrameExportPlan"/>: one tile when the
        /// frame fits, otherwise a grid whose tile size is capped at 4096 pixels on HiDef devices and 2048 otherwise. A grid is stitched into
        /// one image when it fits <see cref="CaptureFiles.SingleImageMaxPixels"/> or <paramref name="SingleImage"/> is set
        /// (<see cref="CaptureFiles.WritesSingleImage"/>): its tiles are spooled to disk (<see cref="CaptureTileSpool"/>) and written by
        /// <see cref="TiledTiffWriter"/> or <see cref="StreamingPngWriter"/>, so memory stays bounded. Otherwise each tile is its own file,
        /// _r&lt;row&gt;c&lt;column&gt; added to the name. <c>name.txt</c> beside it describes where it came from (<see cref="CaptureFiles"/>).
        /// A file that already exists is rendered again and replaced. At most two tiles render and
        /// save at a time. Leaves the viewer on section <paramref name="Z"/>, as <see cref="RenderSceneToTexture"/> switches it per tile;
        /// the frame capture export, its caller, restores the viewed section once all frames are written.
        /// </summary>
        /// <param name="Filename">Base file name that each tile name is built from.</param>
        /// <param name="MyRect">Volume-space rectangle to export.</param>
        /// <param name="Z">Section number to export.</param>
        /// <param name="Downsample">Volume-space pixels per output pixel.</param>
        /// <param name="IncludeOverlays">True to draw annotation overlays on each tile (never the viewer's per-tile scale bar).</param>
        /// <param name="ScaleBar">Where the whole image's scale bar goes; see <see cref="CaptureScaleBarOptions"/>.</param>
        /// <param name="SingleImage">"Save as a single image", offered when the capture is larger than <see cref="CaptureFiles.SingleImageMaxPixels"/>.</param>
        public async Task ExportImage(string Filename, Geometry.Rectangle MyRect, int Z, double Downsample, bool IncludeOverlays,
            CaptureScaleBarOptions ScaleBar = CaptureScaleBarOptions.None, bool SingleImage = false)
        {
            Debug.Assert(MyRect.Left < MyRect.Right);
            Debug.Assert(MyRect.Bottom < MyRect.Top);

            int TileCaptureMaxSize = Device.Adapter.IsProfileSupported(GraphicsProfile.HiDef) ? HiDefMaxTextureSide : ReachMaxTextureSide;
            FrameExportPlan plan = new(MyRect.Center.X, MyRect.Center.Y, MyRect.Width, MyRect.Height, Downsample, TileCaptureMaxSize);
            bool singleImage = CaptureFiles.WritesSingleImage(plan, SingleImage);
            System.Drawing.Imaging.ImageFormat tileFormat = CaptureFiles.IsTiff(Filename)
                ? System.Drawing.Imaging.ImageFormat.Tiff
                : System.Drawing.Imaging.ImageFormat.Png;
            (double Length, string Unit)? volumePixelSize = State.VolumePixelSize?.Invoke();

            Camera camera = new()
            {
                Downsample = Downsample
            };

            using CaptureTileSpool? spool = singleImage && (plan.NumTilesX > 1 || plan.NumTilesY > 1) ? new CaptureTileSpool(Filename, plan) : null;
            List<Task> listTasks = [];
            int MaxActiveExports = 2;
            string? bottomRightFile = null;
            {
                GraphicsDevice? graphicsDevice = this.graphicsDeviceService.GraphicsDevice;

                //Figure out how to cut the rectangle into 512x512 cells and take the screenshots
                for (int iRow = 0; iRow < plan.NumTilesY; iRow++)
                {
                    for (int iCol = 0; iCol < plan.NumTilesX; iCol++)
                    {
                        //Figure out the rectangle we need to capture at this location
                        (double X, double Y) = plan.TileCenter(iCol, iRow);

                        VikingXNA.Scene TileScene = new(new Viewport(0, 0, plan.CapturedTileSizeX, plan.CapturedTileSizeY), camera);
                        TileScene.Camera.LookAt = new Vector2((float)X, (float)Y);
                        string tile_filename = CaptureFiles.TileFileName(Filename, plan, iCol, iRow);

                        // Always rendered: a file of the same name may hold an older picture (taken with overlays, or before
                        // an edit), and its name does not record the overlay setting.
                        if (iCol == plan.NumTilesX - 1 && iRow == 0)
                            bottomRightFile = tile_filename; // row 0 is the lowest Y, the bottom of the image

                        int col = iCol, row = iRow;
                        listTasks.Add(RenderSceneToTexture(TileScene, (float)X, (float)Y, Z, IncludeOverlays, false, CancellationToken.None, drawScaleBarOverlay: false).ThenAsync(
                            texture =>
                            {
                                if (spool is null)
                                    return texture.SaveAsync(tile_filename, tileFormat);

                                byte[] bgra = texture.ToRgbBytes();
                                return Task.Run(() => spool.WriteTile(col, row, bgra));
                            }));

                        await TaskChaining.DrainToAsync(listTasks, MaxActiveExports);


                    }

                    System.GC.Collect();
                }

                await TaskChaining.DrainToAsync(listTasks, 0);
            }

            if (ScaleBar != CaptureScaleBarOptions.None)
                AddScaleBar(Filename, bottomRightFile, spool, plan, Downsample, ScaleBar, tileFormat);

            if (spool is not null)
            {
                string imageFile = CaptureFiles.SingleImageFileName(Filename);
                double? pixelsPerMetre = CaptureResolution.PixelsPerMetre(volumePixelSize, Downsample);
                bool tiff = CaptureFiles.IsTiff(Filename);
                await Task.Run(() =>
                {
                    if (tiff)
                        TiledTiffWriter.Write(imageFile, spool, pixelsPerMetre);
                    else
                        StreamingPngWriter.Write(imageFile, spool, pixelsPerMetre);
                });
            }

            System.IO.File.WriteAllText(CaptureFiles.DescriptionFileName(Filename),
                CaptureFiles.Description(Filename, plan, MyRect.Center.X, MyRect.Center.Y, MyRect.Width, MyRect.Height, Z, Downsample,
                    volumePixelSize, singleImage));
        }

        /// <summary>
        /// Adds the whole image's scale bar after an export: stamped into the lower-right corner of the bottom-right tile
        /// (<paramref name="bottomRightFile"/>, or that tile in <paramref name="spool"/> when the capture becomes one image), at the
        /// viewer's corner margins (<see cref="ScaleBarCornerFractions"/>) of the whole image, and/or saved beside
        /// <paramref name="filename"/> as <c>&lt;name&gt;_scalebar.png</c>. Traced and skipped when the volume's scale is unknown.
        /// </summary>
        private static void AddScaleBar(string filename, string? bottomRightFile, CaptureTileSpool? spool, FrameExportPlan plan, double downsample,
            CaptureScaleBarOptions options, System.Drawing.Imaging.ImageFormat tileFormat)
        {
            using System.Drawing.Bitmap? bar = State.CaptureScaleBar?.Invoke(plan.FinalImageWidth, plan.FinalImageHeight, downsample);
            if (bar is null)
            {
                Trace.WriteLine("No scale bar added to the capture: the volume's scale is unknown (Measurement > Set Scale)", "Capture");
                return;
            }

            if (options.HasFlag(CaptureScaleBarOptions.SeparateFile))
            {
                string barFile = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(filename) ?? "",
                    System.IO.Path.GetFileNameWithoutExtension(filename) + "_scalebar.png");
                bar.Save(barFile, System.Drawing.Imaging.ImageFormat.Png);
            }

            if (!options.HasFlag(CaptureScaleBarOptions.OnImage))
                return;

            if (spool is not null)
            {
                spool.UpdateTile(plan.NumTilesX - 1, 0, bytes =>
                {
                    using System.Drawing.Bitmap tile = bytes.ToBmp(plan.CapturedTileSizeX, plan.CapturedTileSizeY);
                    StampScaleBar(tile, bar, plan);
                    return tile.ToBgraBytes();
                });
            }
            else if (bottomRightFile is not null)
            {
                // Read into memory first: a Bitmap opened from a file keeps it locked, and the file is overwritten here.
                using System.IO.MemoryStream stream = new(System.IO.File.ReadAllBytes(bottomRightFile));
                using System.Drawing.Image saved = System.Drawing.Image.FromStream(stream);
                using System.Drawing.Bitmap tile = new(saved);
                StampScaleBar(tile, bar, plan);
                tile.Save(bottomRightFile, tileFormat);
            }
        }

        /// <summary>Draws <paramref name="bar"/> into the bottom-right tile of <paramref name="plan"/> at the whole image's corner margins.</summary>
        private static void StampScaleBar(System.Drawing.Bitmap tile, System.Drawing.Bitmap bar, FrameExportPlan plan)
        {
            using System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(tile);
            int x = (int)Math.Round(tile.Width - (plan.FinalImageWidth * ScaleBarCornerFractions.X) - bar.Width);
            int y = (int)Math.Round(tile.Height - (plan.FinalImageHeight * ScaleBarCornerFractions.Y) - bar.Height);
            g.DrawImage(bar, Math.Max(0, x), Math.Max(0, y), bar.Width, bar.Height);
        }

        /// <summary>A captured figure's scale-bar margins from its right and bottom edges, as fractions of the image (the viewer's).</summary>
        public static readonly (double X, double Y) ScaleBarCornerFractions = (0.01, 0.05);


        /// <summary>
        /// Writes sections <paramref name="FirstSection"/> to <paramref name="LastSection"/> as a 512-pixel PNG tile pyramid level
        /// under <paramref name="ExportPath"/>, with one index XML per section written after all of that section's tiles. Tiles already
        /// on disk are kept. A tile that cannot be rendered or saved stops the export once the tiles in flight finish, and its exception
        /// reaches the caller; that section gets no index XML. Reports to <paramref name="progressForm"/>, which the caller owns,
        /// and stops when its Cancel button is pressed (the section in progress still gets its index XML).
        /// </summary>
        private async Task ExportTiles(string ExportPath, int FirstSection, int LastSection, int Downsample, GenericProgressForm progressForm, CancellationToken token)
        {
            //Make sure sections are in order
            if (FirstSection > LastSection)
            {
                (FirstSection, LastSection) = (LastSection, FirstSection);
            }

            ExportPath += "/";

            //long OldCacheSize = Global.TextureCache.MaxCacheSize; 
            //Global.TextureCache.MaxCacheSize = (1 << 30);

            //            string OldVolumeTransform = this.CurrentVolumeTransform;

            //            this.CurrentVolumeTransform = null; 

            foreach (SectionViewModel S in State.volume.SectionViewModels.Values.Where(S => S.Number >= FirstSection && S.Number <= LastSection))
            {
                string path = ExportPath + S.VolumeViewModel.Name + "/" + S.Number.ToString("D3") + "/Tiles/" + Downsample.ToString("D3") + "/";

                System.IO.DirectoryInfo dirInfo = System.IO.Directory.CreateDirectory(path);
                dirInfo.Attributes &= ~System.IO.FileAttributes.ReadOnly;

                //Get the boundaries of the exported section S, not the section on screen; this runs off the UI thread,
                //so this.Section is not switched here (RenderSceneToTexture switches it per tile; menuExportTiles_Click restores it).
                MappingBase mapping = S.VolumeViewModel.GetTileMapping(Volume.ActiveVolumeTransform, S.Number, this.CurrentChannel, this.CurrentTransform);

                //A section without this channel or transform has nothing to export
                if (mapping is null)
                    continue;

                //Figure out how much we need to capture
                Size TileImageSize = new(512, 512);

                Size TileWorldSize = new(TileImageSize.Width * Downsample,
                                                TileImageSize.Height * Downsample);

                //Figure out how many tiles to expect
                Size TileDim = new((int)Math.Ceiling(mapping.ControlBounds.Width / (TileImageSize.Width * Downsample)),
                                        (int)Math.Ceiling(mapping.ControlBounds.Height / (TileImageSize.Height * Downsample)));

                Scene TileScene = new(new Viewport(0, 0, TileImageSize.Width, TileImageSize.Height), new Camera());
                TileScene.Camera.Downsample = Downsample;

                int numTiles = TileDim.Width * TileDim.Height;
                int iTile = 0;
                int MemoryFreeInterval = 1000;
                int EventInterval = (int)Math.Pow(TileDim.Width * TileDim.Height, 1 / 3.0);
                int ExistingTileUpdateInterval = 10000;
                int LoopCounter = 0;
                int MaxTilesQueued = 256;

                List<Task> listTasks = new(MaxTilesQueued);

                for (int iX = 0; iX < TileDim.Width; iX++)
                {
                    double X = (iX * TileWorldSize.Width) + (TileWorldSize.Width / 2);

                    for (int iY = 0; iY < TileDim.Height; iY++, iTile++)
                    {
                        LoopCounter++;
                        double Y = (iY * TileWorldSize.Height) + (TileWorldSize.Height / 2);

                        string Filename = path + $"X{iX:D3}_Y{iY:D3}.png";

                        //Assume images already on disk are good
                        if (System.IO.File.Exists(Filename))
                        {
                            if (LoopCounter % ExistingTileUpdateInterval == 0)
                            {
                                //Todo: Switch this to use IProgressReporter
                                progressForm.ShowProgress("Section " + S.Name + "\nFrame ID: " + Filename, (double)iTile / (double)numTiles);
                                //Application.DoEvents();
                            }

                            continue;
                        }

                        TileScene.Camera.LookAt = new Vector2((float)X, (float)Y);

                        if (false == await SceneHasTextures(TileScene, S.Number, token))
                            continue;

                        Task T = RenderSceneToTexture(TileScene, (float)X, (float)Y, S.Number, false, false, token).ThenAsync(texture => texture.SaveAsync(Filename, System.Drawing.Imaging.ImageFormat.Png));
                        listTasks.Add(T);

                        //Throttle tile creation so we don't exceed our memory limits; a tile that could not be rendered or saved stops the export
                        await TaskChaining.DrainToAsync(listTasks, MaxTilesQueued);

                        Application.DoEvents();

                        if (progressForm.DialogResult == DialogResult.Cancel)
                            break;

                        //Do events once in a while
                        if (LoopCounter % EventInterval == 0)
                        {
                            Parent.BeginInvoke(new Action(() =>
                            {
                                progressForm.ShowProgress("Section " + S.Name + "\nFrame ID: " + Filename, (double)iTile / (double)numTiles);
                                Parent.Invalidate();
                            }));

                            Application.DoEvents();


                            //System.Windows.Forms.Application.DoEvents();
                            if (progressForm.DialogResult == DialogResult.Cancel)
                                break;
                        }

                        if (LoopCounter >= MemoryFreeInterval)
                        {
                            Trace.WriteLine(Filename);

                            //Global.TextureCache.Checkpoint();
                            // Global.TileViewModelCache.Checkpoint();

                            // Viking.VolumeModel.Global.TileCache.Checkpoint();

                            Global.TextureCache.ReduceCacheFootprint(null);
                            Global.TileViewModelCache.ReduceCacheFootprint(null);
                            Viking.VolumeModel.Global.TileCache.ReduceCacheFootprint(null);

                            //                            GC.Collect();
                            LoopCounter = -1;
                        }
                    }

                    if (progressForm.DialogResult == DialogResult.Cancel)
                        break;

                }

                //Drain this section's tiles, or one still rendering switches this.Section back after the next section or the restore.
                //A failed tile throws here, so no index XML claims a section whose tiles are incomplete.
                await TaskChaining.DrainToAsync(listTasks, 0);

                System.IO.StreamWriter? stream = null;

                string XMLString =
                    $"<?xml version=\"1.0\"?>\n<Level FilePostfix=\".png\" FilePrefix=\"\" Downsample=\"{Downsample}\" TileYDim=\"{TileImageSize.Width}\" TileXDim=\"{TileImageSize.Height}\" GridDimY=\"{TileDim.Height}\" GridDimX=\"{TileDim.Width}\"/>";
                string XMLPath = path + $"{S.Number:D4}.xml";
                using (stream = System.IO.File.CreateText(XMLPath))
                    await stream.WriteAsync(XMLString);

                if (progressForm.DialogResult == DialogResult.Cancel)
                    break;
            }
        }

        /// <summary>
        /// True only while <see cref="RenderSceneToTexture"/> draws a capture in the section's own mosaic space. Set and reset
        /// on the UI thread around one synchronous <see cref="Draw"/>, so the live view never draws with it.
        /// </summary>
        private bool drawInMosaicSpace;

        /// <summary>
        /// The tile mapping that draws <paramref name="sectionNumber"/>'s <paramref name="channel"/>: through the active volume
        /// transform, or, with <paramref name="mosaicSpace"/>, in the section's own mosaic (no volume transform), the space
        /// the segmentation server reads tiles in.
        /// </summary>
        private MappingBase TileMappingFor(int sectionNumber, string channel, bool mosaicSpace) => mosaicSpace
            ? Viking.UI.State.volume.GetTileMapping(VolumeTransformName: null, sectionNumber, channel, this.CurrentTransform)
            : Viking.UI.State.volume.GetTileMapping(sectionNumber, channel, this.CurrentTransform);

        /// <param name="mosaicSpace">
        /// Draw section <paramref name="Z"/> in its own mosaic space, whatever volume transform the view uses; the scene's
        /// camera is then in mosaic coordinates. Segmentation tile capture uses it.
        /// </param>
        public async Task<RenderTarget2D> RenderSceneToTexture(VikingXNA.Scene TileScene, float CenterX, float CenterY, int Z, bool showOverlays, bool asyncTextureLoad, CancellationToken token, bool drawScaleBarOverlay = true, bool mosaicSpace = false)
        {
            if (token.IsCancellationRequested)
                return null;

            // LookAt must be set before preload; otherwise QueueTextureLoads uses the default
            // camera position and tile capture hangs or loads the wrong cells.
            TileScene.Camera.LookAt = new Vector2(CenterX, CenterY);

            if (!asyncTextureLoad)
                await PreloadSceneTexturesAsync(TileScene, Z, asyncTextureLoad, token, mosaicSpace);
            else
                _ = PreloadSceneTexturesAsync(TileScene, Z, asyncTextureLoad, token, mosaicSpace);
            /*
            Task preloadTask = await PreloadSceneTexturesAsync(TileScene, Z, false);
            do
            { 
                Application.DoEvents();
            }
            while (preloadTask.IsCompleted == false && preloadTask.IsFaulted == false && preloadTask.IsCanceled == false);
            */
            if (token.IsCancellationRequested)
                return null;

            this.Section = State.volume.SectionViewModels[Z];

            GraphicsDevice? graphicsDevice = this.graphicsDeviceService.GraphicsDevice;

            RenderTarget2D renderTargetTile = new(graphicsDevice, TileScene.Viewport.Width, TileScene.Viewport.Height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8, 0, RenderTargetUsage.PreserveContents);

            // Use TaskCompletionSource to handle the asynchronous operation
            TaskCompletionSource<bool> taskCompletionSource = new();
            // Every exit path must complete the source. Returning early on cancel used to leave the await below
            // pending forever, which kept the auto-segment batch gate closed until Viking restarted.
            using CancellationTokenRegistration cancelRegistration = token.Register(() => taskCompletionSource.TrySetCanceled());
            var result = this.BeginInvoke(new Action(() =>
            {

                if (token.IsCancellationRequested)
                {
                    taskCompletionSource.TrySetCanceled();
                    return;
                }

                var originalScene = this.Scene;
                var originalShowOverlays = this.ShowOverlays;
                try
                {
                    this.ShowOverlays = showOverlays;
                    this.DrawScaleBarOverlay = drawScaleBarOverlay;
                    this.drawInMosaicSpace = mosaicSpace;
                    Draw(TileScene, renderTargetTile);
                    //Obtain texture from renderTarget
                    graphicsDevice.SetRenderTarget(null);
                    taskCompletionSource.TrySetResult(true);
                }
                catch (Exception ex)
                {
                    // Mark the task as faulted if an exception occurs
                    taskCompletionSource.TrySetException(ex);
                }
                finally
                {
                    this.ShowOverlays = originalShowOverlays;
                    this.DrawScaleBarOverlay = true;
                    this.drawInMosaicSpace = false;
                    this.Scene = originalScene;
                }
            }));

            try
            {
                await taskCompletionSource.Task;
            }
            catch (OperationCanceledException)
            {
                // GL resources are released on the UI thread.
                this.BeginInvoke(new Action(renderTargetTile.Dispose));
                return null;
            }

            if (token.IsCancellationRequested)
                return null;

            return renderTargetTile;

        }

        protected void InitGraphicsDeviceForDraw(GraphicsDevice graphicsDevice)
        {

        }

        private DepthStencilState? _defaultDepthState = null;
        public DepthStencilState defaultDepthState
        {
            get
            {
                if (_defaultDepthState is null || _defaultDepthState.IsDisposed)
                {
                    _defaultDepthState = new DepthStencilState
                    {
                        DepthBufferEnable = true,
                        DepthBufferFunction = CompareFunction.LessEqual,
                        DepthBufferWriteEnable = true,
                        StencilEnable = false
                    };
                }

                return _defaultDepthState;
            }
        }

        private DepthStencilState? _OverlayBackgroundDepthState = null;
        public DepthStencilState OverlayBackgroundDepthState
        {
            get
            {
                if (_OverlayBackgroundDepthState is null || _OverlayBackgroundDepthState.IsDisposed)
                {
                    _OverlayBackgroundDepthState = new DepthStencilState
                    {
                        DepthBufferEnable = false,
                        DepthBufferWriteEnable = true,
                        DepthBufferFunction = CompareFunction.LessEqual,

                        StencilEnable = true,
                        StencilFunction = CompareFunction.Greater,
                        ReferenceStencil = 1
                    };
                }

                return _OverlayBackgroundDepthState;
            }
        }

        private DepthStencilState? _OverlayDepthState = null;

        protected DepthStencilState CreateDepthStateForOverlay(int StencilValue, bool DepthEnabled = true)
        {
            if (_OverlayDepthState != null && !_OverlayDepthState.IsDisposed)
            {
                _OverlayDepthState.Dispose();
                _OverlayDepthState = null;
            }

            _OverlayDepthState ??= new DepthStencilState
            {
                DepthBufferEnable = DepthEnabled,
                DepthBufferWriteEnable = true,
                DepthBufferFunction = CompareFunction.LessEqual,

                StencilEnable = true,
                StencilFunction = CompareFunction.Greater,
                ReferenceStencil = StencilValue,
                StencilPass = StencilOperation.Replace
            };

            return _OverlayDepthState;
        }

        private DepthStencilState? _DrawSectionDepthState = null;
        protected DepthStencilState CreateDepthStateForDownsampleLevel(int StencilValue)
        {
            if (_DrawSectionDepthState != null && !_DrawSectionDepthState.IsDisposed)
            {
                _DrawSectionDepthState.Dispose();
                _DrawSectionDepthState = null;
            }

            _DrawSectionDepthState ??= new DepthStencilState
            {
                DepthBufferEnable = true,
                DepthBufferWriteEnable = true,
                DepthBufferFunction = CompareFunction.LessEqual,

                StencilEnable = true,
                StencilFunction = CompareFunction.GreaterEqual,
                ReferenceStencil = StencilValue,
                StencilPass = StencilOperation.Replace
            };

            return _DrawSectionDepthState;
        }

        private DepthStencilState? _DepthDisabledState = null;
        protected DepthStencilState DepthDisabledState
        {
            get
            {
                if (_DepthDisabledState is null || _DepthDisabledState.IsDisposed)
                {
                    _DepthDisabledState = new DepthStencilState
                    {
                        DepthBufferEnable = false
                    };
                }
                return _DepthDisabledState;
            }
        }


        private KeyBinding[]? _keyTable;

        /// <summary>
        /// The keys the viewer handles whatever command is active. <see cref="OnKeyDown"/> dispatches through this table and the
        /// help lists it, so the two cannot disagree. Holding Ctrl alone (to reveal annotations while Space is held) is handled
        /// beside it, since it is part of Ctrl+Space rather than a key of its own.
        /// </summary>
        public IReadOnlyList<KeyBinding> KeyTable => _keyTable ??= new KeyBinding[]
        {
            KeyBinding.Do(HelpEntry.For(HelpInput.F1, "Open or close the help window"), _ => ToggleHelpWindow()),
            KeyBinding.Do(HelpEntry.For(HelpInput.G, "Open goto position dialog", HelpModifiers.Ctrl), _ => ShowGoToLocationForm()),
            KeyBinding.Do(HelpEntry.For(HelpInput.C, "Copy the position under the mouse", HelpModifiers.Ctrl), _ => CopyPositionToClipboard()),
            KeyBinding.Do(HelpEntry.For(HelpInput.C, "Copy the view as an image", HelpModifiers.Ctrl | HelpModifiers.Shift), e => { _ = CopyViewToClipboardAsync(); }),
            KeyBinding.Do(HelpEntry.For(HelpInput.Space, "Hide annotations while held"), _ => { SetOverlayVisiblity(false, true); Invalidate(); }),
            KeyBinding.Do(HelpEntry.For(HelpInput.Space, "Show only annotations while held", HelpModifiers.Ctrl), _ => { SetOverlayVisiblity(true, true); Invalidate(); }),
            KeyBinding.Do(HelpEntry.For(HelpInput.Plus, "Brighten quantized sections one step (x1.19, up to 16x)", HelpModifiers.Ctrl | HelpModifiers.Shift),
                e => AdjustCrushContrast(e.KeyCode)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Minus, "Darken quantized sections one step (/1.19, down to 1/4)", HelpModifiers.Ctrl | HelpModifiers.Shift),
                e => AdjustCrushContrast(e.KeyCode)),
            KeyBinding.Do(HelpEntry.For(HelpInput.D0, "Reset quantized section brightness", HelpModifiers.Ctrl | HelpModifiers.Shift),
                e => AdjustCrushContrast(e.KeyCode)),
            KeyBinding.Do(HelpEntry.For(HelpInput.Z, "Capture a screenshot"), _ => StartScreenCapture()),
        }.InSection(HelpSection.AlwaysActive);

        /// <summary>The viewer's own keys, listed in every command's idle help.</summary>
        public HelpEntry[] Help => [.. KeyBindings.Help(KeyTable)];

        /// <summary>Ends the active command, as Z always has, and starts a screen capture.</summary>
        private void StartScreenCapture()
        {
            if (CurrentCommand is { } active)
                active.CommandActive = false;

            CurrentCommand = new Viking.UI.Commands.ScreenCaptureCommand(this);
        }

        private void CopyPositionToClipboard()
        {
            if (Section is null)
                return;

            Geometry.Vector2 pos = StatusPosition;
            Clipboard.SetText(Util.CoordinatesToCopyPaste(pos.X, pos.Y, Section.Number, Downsample));
        }

        /// <summary>
        /// Puts the view, as shown (overlays and scale bar included), on the clipboard as an image (James, q000954,
        /// 2026-12-06: Ctrl+Shift+C). Renders off screen at the window's size, as a recorded clip frame is.
        /// </summary>
        private async Task CopyViewToClipboardAsync()
        {
            if (Section is null || ClientSize.Width <= 0 || ClientSize.Height <= 0)
                return;

            VikingXNA.Camera camera = new()
            {
                Downsample = Camera.Downsample,
                Rotation = Camera.Rotation,
            };
            camera.LookAt = Camera.LookAt;
            VikingXNA.Scene scene = new(new Viewport(0, 0, ClientSize.Width, ClientSize.Height), camera);
            string path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"viking-view-{Guid.NewGuid():N}.png");
            try
            {
                using RenderTarget2D? target = await RenderSceneToTexture(scene, camera.LookAt.X, camera.LookAt.Y, Section.Number,
                    ShowOverlays, asyncTextureLoad: false, CancellationToken.None);
                if (target is null)
                    return;

                await target.SaveAsync(path, System.Drawing.Imaging.ImageFormat.Png);
                using System.IO.MemoryStream stream = new(System.IO.File.ReadAllBytes(path));
                using System.Drawing.Image image = System.Drawing.Image.FromStream(stream);
                using System.Drawing.Bitmap copy = new(image);
                Clipboard.SetImage(copy);
            }
            catch (Exception ex)
            {
                Trace.WriteLine("Could not copy the view to the clipboard: " + ex.Message, "Capture");
            }
            finally
            {
                try { System.IO.File.Delete(path); } catch (System.IO.IOException) { }
            }
        }

        VikingXNAGraphics.Controls.CircularButton upSectionButton;
        VikingXNAGraphics.Controls.CircularButton downSectionButton;

        protected void CreateSectionButtons()
        {
            if (upSectionButton is null)
            {
                TextureCircleView plusView = TextureCircleView.CreatePlusCircle(new Circle(Geometry.Vector2.Zero, 1.0),
                                                Microsoft.Xna.Framework.Color.Goldenrod);

                upSectionButton = new VikingXNAGraphics.Controls.CircularButton(plusView, this.OnUpSectionButtonClicked)
                {
                    OnClick = this.OnUpSectionButtonClicked
                };
            }

            if (downSectionButton is null)
            {
                TextureCircleView minusView = TextureCircleView.CreateMinusCircle(new Circle(Geometry.Vector2.Zero, 1.0),
                                                Microsoft.Xna.Framework.Color.Goldenrod);

                downSectionButton = new VikingXNAGraphics.Controls.CircularButton(minusView)
                {
                    OnClick = this.OnDownSectionButtonClicked
                };
                //                downSectionButton.OnClick += th
            }
        }

        protected void DrawXNAControls(Scene scene)
        {
            CreateSectionButtons();

            //TODO: Position the buttons
            /*
            Camera C = new Camera();

            Scene SimpleScene = new Scene()
            
            GraphicsDevice graphicsDevice = Device;
            */

            //TODO: These coordinates on the screen should be from 0 to 1 with a separate worldviewproj matrix.  However to get this running I'm just
            //calculating in volume spce. 

            Geometry.Vector2 TopLeft = scene.ScreenToWorld(0, scene.Viewport.Height);
            Geometry.Vector2 BottomRight = scene.ScreenToWorld(scene.Viewport.Width, 0);
            Geometry.Vector2 BottomLeft = scene.ScreenToWorld(0, 0);

            Geometry.Vector2 Tenth = new(scene.VisibleWorldBounds.Width / 15.0, -scene.VisibleWorldBounds.Height / 15.0);

            double radius = Math.Min(Tenth.X, -Tenth.Y);
            upSectionButton.Circle = new Circle(BottomLeft + Tenth, radius);
            downSectionButton.Circle = new Circle((BottomLeft + Tenth) + new Geometry.Vector2(0, Tenth.Y * 2.5), radius);

            OverlayShaderEffect overlayEffect = VikingXNAGraphics.DeviceEffectsStore<OverlayShaderEffect>.TryGet(Device);
            overlayEffect.Technique = OverlayShaderEffect.Techniques.CircleSingleColorTextureAlphaOverlayEffect;
            VikingXNAGraphics.TextureCircleView.Draw(Device, scene, overlayEffect,
                [upSectionButton.circleView, downSectionButton.circleView]);
        }

        protected override void Draw(Scene scene)
        {
            //graphicsDevice.Clear(Microsoft.Xna.Framework.Color.Black);
            if (Section is null)
                return;

            // Buttons may have moved under a still pointer (a pan, a command starting or ending).
            ButtonLayer.RefreshHover();

            GraphicsDevice? graphicsDevice = Device;
            RenderTargetBinding[] originalRenderTargets = Device.GetRenderTargets();
            Geometry.Rectangle Bounds = scene.VisibleWorldBounds;

            basicEffect.Alpha = 1.0f;
            basicEffect.AmbientLightColor = new Microsoft.Xna.Framework.Vector3(1, 1, 1);

            graphicsDevice.DepthStencilState = defaultDepthState;

            BlendState OriginalBlendState = graphicsDevice.BlendState;

            double HalfWidth = Bounds.Width / 2;
            double HalfHeight = Bounds.Height / 2;
            Geometry.Vector2 BotLeft = new(Bounds.Center.X - HalfWidth, Bounds.Center.Y + HalfHeight);
            Geometry.Vector2 TopRight = new(Bounds.Center.X + HalfWidth, Bounds.Center.Y - HalfHeight);

            VertexPositionNormalTexture[] visibleAreaMesh = [
                new( new Vector3((float)BotLeft.X, (float)BotLeft.Y, 0), Vector3.UnitZ, new Vector2(0,0)),
                new( new Vector3((float)TopRight.X, (float)BotLeft.Y, 0), Vector3.UnitZ,  new Vector2(1,0)),
                new( new Vector3((float)BotLeft.X, (float)TopRight.Y, 0), Vector3.UnitZ,   new Vector2(0,1)),
                new( new Vector3((float)TopRight.X, (float)TopRight.Y, 0), Vector3.UnitZ, new Vector2(1,1))];

            //OK, figure out if we are rendering channels or not.
            //The section channel settings are checked first.  If they
            //are not found we use the global channel settings.
            ChannelInfo[] Channelset = CurrentChannelset;

            StatusChannels = Channelset;
            State.CurrentMode = this.CurrentChannel;

            Texture? backgroundSectionTexture = null;
            Texture? ChannelOverlay = null;
            if (Channelset.Length == 1)
            {
                ChannelInfo singleChannel = Channelset[0];

                // If the single channel is greyscale, render as greyscale
                // If it's a color channel, apply the channel's color
                if (singleChannel.Greyscale)
                {
                    tileLayoutEffect.TileColor = new Microsoft.Xna.Framework.Color(1f, 1f, 1f, 1);
                }
                else
                {
                    // Apply the channel's color for single color channel rendering
                    tileLayoutEffect.TileColor = new Microsoft.Xna.Framework.Color(
                        (float)singleChannel.Color.R / 255f,
                        (float)singleChannel.Color.G / 255f,
                        (float)singleChannel.Color.B / 255f,
                        (float)singleChannel.Color.A / 255f);
                }

                tileLayoutEffect.RenderToGreyscale();

                // The channel's own name when it has one (a default or recorded set naming GABA), as the texture preload
                // already asked for; the active channel otherwise.
                backgroundSectionTexture = DrawSection(graphicsDevice, this.Section.section, ChannelToDraw(singleChannel, this.Section), scene, reuseRenderTarget: true);
            }
            else
            {
                //Walk through each channel and draw the section
                backgroundSectionTexture = DrawSectionsWithChannels(graphicsDevice, Channelset, scene, out ChannelOverlay);
            }

            //Save the rendering of the background texture  in case an overlay like auto-segmentation needs it OR we get a draw call with no change in scene and no textures were loaded in between since the last Draw call



            //Enable stencil buffer.  
            graphicsDevice.SetRenderTargets(originalRenderTargets);

            this.channelOverlayEffect.SetEffectTextures(backgroundSectionTexture, ChannelOverlay);

            //this.channelOverlayEffect.BackgroundTexture = backgroundSection;
            //this.channelOverlayEffect.OverlayTexture = ChannelOverlay;

            int NextStencilValue = 0;

            graphicsDevice.Clear(ClearOptions.DepthBuffer | ClearOptions.Stencil | ClearOptions.Target, Microsoft.Xna.Framework.Color.Black, 1, NextStencilValue++);

            //Set a standard starting state for all overlay modules
            graphicsDevice.DepthStencilState = OverlayBackgroundDepthState;
            VikingXNAGraphics.DeviceStateManager.SetDepthStencilValue(graphicsDevice, 1);

            if (!ShowOnlyOverlays)
            {
                //OK, blend the overlay with the underlying greyscale image
                foreach (EffectPass pass in channelOverlayEffect.effect.CurrentTechnique.Passes)
                {
                    pass.Apply();
                    graphicsDevice.DrawUserIndexedPrimitives<VertexPositionNormalTexture>(PrimitiveType.TriangleList,
                                                                                      visibleAreaMesh, 0, visibleAreaMesh.Length,
                                                                                      indicies, 0, indicies.Length / 3);
                }
            }

            //Draw the tiles without annotations, allow them to overwrite existing data
            //            List<RenderTarget2D> OverlayList = new List<RenderTarget2D>(listOverlays.Length);
            if (ShowOverlays)
            {
                UpdateLumaTextureForOverlayEffects(backgroundSectionTexture);

                for (int i = 0; i < listOverlays.Length; i++)
                {
                    ++NextStencilValue;
                    graphicsDevice.DepthStencilState = CreateDepthStateForOverlay(++NextStencilValue);
                    VikingXNAGraphics.DeviceStateManager.SetDepthStencilValue(graphicsDevice, NextStencilValue);

                    graphicsDevice.Clear(ClearOptions.DepthBuffer, Microsoft.Xna.Framework.Color.Black, 1, 0);

                    ISectionOverlayExtension overlayObj = listOverlays[i];
#if DEBUG
                    BlendState startingBlendState = graphicsDevice.BlendState;
                    DepthStencilState startingDepthState = graphicsDevice.DepthStencilState;
#endif
                    overlayObj.Draw(graphicsDevice, scene, backgroundSectionTexture, ChannelOverlay, ref NextStencilValue);
#if DEBUG
                    System.Diagnostics.Debug.Assert(startingBlendState == graphicsDevice.BlendState,
                        $"Blend state changed by overlay extension draw method {overlayObj}");
                    //Stencil reference can change on depthstate, so ignore check for now
                    //System.Diagnostics.Debug.Assert(startingDepthState == graphicsDevice.DepthStencilState, string.Format("Depth state changed by overlay extension draw method {0}", overlayObj.ToString()));
#endif
                }

                //DrawXNAControls(scene);
            }

            // The active command is drawn on screen (AsynchTextureLoad is a bad way to know a capture is not being taken, but works
            // for now), and in a clip frame while a segment step holds its proposal, even with the clip's overlays off.
            if (CurrentCommand != null && ((ShowOverlays && AsynchTextureLoad) || Demo.RecordingOverrides.DrawActiveCommand))
            {
                ++NextStencilValue;
                graphicsDevice.DepthStencilState = CreateDepthStateForOverlay(++NextStencilValue, true);
                VikingXNAGraphics.DeviceStateManager.SetDepthStencilValue(graphicsDevice, NextStencilValue);

                graphicsDevice.Clear(ClearOptions.DepthBuffer, Microsoft.Xna.Framework.Color.Black, 1, 0);

                // Do not catch InvalidOperationException here: SpriteBatch Begin/End mistakes must
                // surface. Swallowing them leaves Begin open and the next overlay draw fails obscurely.
                CurrentCommand.OnDraw(graphicsDevice, scene, basicEffect);
            }

            // The section number is an overlay: hidden with the spacebar, and never drawn into a capture
            // (RenderSceneToTexture clears ShowOverlays), where a number at a fixed spot is text SAM2 would segment.
            if (ShowOverlays)
                DrawSectionNumberOverlay(graphicsDevice, scene);

            graphicsDevice.Textures[0] = null;
            graphicsDevice.Textures[1] = null;
            graphicsDevice.Textures[2] = null;
            graphicsDevice.Textures[3] = null;
            graphicsDevice.Textures[4] = null;
            graphicsDevice.Textures[5] = null;
            graphicsDevice.Textures[6] = null;
            graphicsDevice.Textures[7] = null;
            //The single channel path draws into the control's cached render target, which lives until the next resize; the
            //multi-channel path draws into pooled targets, reused next frame
            if (!ReferenceEquals(backgroundSectionTexture, _sectionRenderTarget) && !channelRenderTargets.Owns(backgroundSectionTexture))
                backgroundSectionTexture?.Dispose();
            backgroundSectionTexture = null;
            if (!channelRenderTargets.Owns(ChannelOverlay))
                ChannelOverlay?.Dispose();
            ChannelOverlay = null;

            graphicsDevice.BlendState = OriginalBlendState;
            DrawCallSinceTileCacheCheckpoint = true;
        }

        private void UpdateLumaTextureForOverlayEffects(Texture BackgroundLuma)
        {
            this.LumaOverlayCurveManager.LumaTexture = BackgroundLuma;
            this.LumaOverlayCurveManager.RenderTargetSize = Device.Viewport;

            this.LumaOverlayLineManager.LumaTexture = BackgroundLuma;
            this.LumaOverlayLineManager.RenderTargetSize = Device.Viewport;

            this.PolygonOverlayEffect.LumaTexture = BackgroundLuma;
            this.PolygonOverlayEffect.RenderTargetSize = Device.Viewport;

            this.AnnotationOverlayEffect.LumaTexture = BackgroundLuma;
            this.AnnotationOverlayEffect.RenderTargetSize = Device.Viewport;
        }

        public static string TileCacheFullPath(Section section, string TextureFileName) => System.IO.Path.Combine([State.TextureCachePath, section.SectionSubPath, TextureFileName]);

        /// <summary>
        /// Resolves the full path for a tile texture (local path or HTTP(S) URL).
        /// </summary>
        private static string ResolveTileFullPath(TileViewModel t, Section section)
        {
            if (t.TextureFullPath.StartsWith(System.Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ||
                t.TextureFullPath.StartsWith(System.Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
            {
                return t.TextureFullPath;
            }
            return VolumePath.Combine(section.Path, t.TextureFullPath);
        }

        /// <summary>
        /// Fetches or constructs a TileView for the given tile model and section.
        /// </summary>
        private static TileView FetchOrConstructTileForSection(TileViewModel t, Section section, string mappingName)
        {
            string tileFileName = ResolveTileFullPath(t, section);
            return Global.TileViewModelCache.FetchOrConstructTile(t, tileFileName,
                TileCacheFullPath(section, t.TextureCacheFilePath), mappingName, 0);
        }

        /*
        protected override void OnSceneChanged(object sender, PropertyChangedEventArgs e)
        {
            PreloadSceneTextures(this.Scene, this.Section.section.Number);
        }
        */

        /// <summary>
        /// Return true if any channel in the scene has a visible tile texture
        /// </summary>
        /// <param name="scene"></param>
        /// <param name="Z"></param>
        /// <param name="token">Cancels the check.</param>
        /// <returns></returns>
        protected async Task<bool> SceneHasTextures(Scene scene, int Z, CancellationToken token)
        {
            if (false == Volume.SectionViewModels.ContainsKey(Z))
                return false;

            SectionViewModel visibleSection = Volume.SectionViewModels[Z];
            foreach ((ChannelInfo channel, Section section) in visibleSection.ChannelSectionsToDraw())
            {
                MappingBase Mapping = Viking.UI.State.volume.GetTileMapping(section.Number, ChannelToDraw(channel, visibleSection), this.CurrentTransform);
                // A channel absent from this section (e.g., ABOVE on the first section of a multi-channel volume)
                // has no tile mapping; skip it rather than dereferencing null, matching the sibling loops in
                // QueueTextureLoadsForSectionAsync, CollectVisibleTilesForCaptureAsync, and DrawSection.
                if (Mapping is null)
                    continue;

                await Mapping.Initialize(token);
                if (token.IsCancellationRequested)
                    return false;

                int[] DownsamplesToRender = CalculateDownsamplesToRender(Mapping, scene.Camera.Downsample);

                DownsamplesToRender = [DownsamplesToRender.Last()];

                //Get all of the visible tiles
                TilePyramid visibleTiles = await Mapping.VisibleTilesAsync(scene.VisibleWorldBounds, scene.Camera.Downsample);
                for (int iLevel = 0; iLevel < DownsamplesToRender.Length; iLevel++)
                {
                    int level = Mapping.AvailableLevels[DownsamplesToRender[iLevel]];
                    SortedDictionary<TileUniqueKey, TileViewModel> tileList = visibleTiles.GetTilesForLevel(level);
                    if (tileList.Count > 0)
                        return true;
                }
            }

            return false;
        }

        /// <summary>
        /// Queues texture loads for a single section and returns the list of load tasks.
        /// Used by PreloadSceneTexturesAsync and for adjacent-section preloading on section change.
        /// </summary>
        /// <param name="mosaicSpace">Load the tiles of the section's own mosaic, as <see cref="TileMappingFor"/> says.</param>
        private async Task<List<Task<Texture2D>>> QueueTextureLoadsForSectionAsync(Scene scene, int sectionZ, bool highestResolutionOnly, CancellationToken token, bool mosaicSpace = false)
        {
            List<Task<Texture2D>> listGetTextureTasks = [];

            if (false == Volume.SectionViewModels.ContainsKey(sectionZ))
                return listGetTextureTasks;

            SectionViewModel visibleSection = Volume.SectionViewModels[sectionZ];
            foreach ((ChannelInfo channel, Section section) in visibleSection.ChannelSectionsToDraw())
            {
                MappingBase Mapping = TileMappingFor(section.Number, ChannelToDraw(channel, visibleSection), mosaicSpace);
                if (Mapping is null)
                    continue;

                await Mapping.Initialize(token);
                if (token.IsCancellationRequested)
                    return listGetTextureTasks;

                CancellationToken sectionTextureLoadToken = GetOrCreateSectionTextureLoadToken(section.Number);
                int[] DownsamplesToRender = CalculateDownsamplesToRender(Mapping, scene.Camera.Downsample);

                if (highestResolutionOnly)
                    DownsamplesToRender = [DownsamplesToRender.Last()];

                var visibleTiles = await Mapping.VisibleTilesAsync(scene.VisibleWorldBounds, scene.Camera.Downsample);

                for (int iLevel = 0; iLevel < DownsamplesToRender.Length; iLevel++)
                {
                    int level = Mapping.AvailableLevels[DownsamplesToRender[iLevel]];

                    SortedDictionary<TileUniqueKey, TileViewModel> tileList = visibleTiles.GetTilesForLevel(level);

                    foreach (TileViewModel t in tileList.Values)
                    {
                        TileView tileView = FetchOrConstructTileForSection(t, section, Mapping.Name);
                        if (tileView is null)
                            continue;

                        //Don't request and draw a bunch of levels that cover the entire screen.  Saves time if we are at high magnification
                        if (tileView.HasTexture == false && tileView.Downsample > Downsample * 8 && iLevel < DownsamplesToRender.Length - 1)
                            continue;

                        if (tileView.TextureNeedsLoading)
                        {
                            listGetTextureTasks.Add(tileView.GetOrLoadTextureAsync(this.graphicsDeviceService.GraphicsDevice, sectionTextureLoadToken));
                        }
                    }
                }
            }

            return listGetTextureTasks;
        }

        /// <summary>Longest <see cref="PreloadSceneTexturesAsync"/> waits for texture loads before drawing with what it has.</summary>
        private const int PreloadTextureTimeoutMs = 20000;

        /// <summary>
        /// Preloads texture for the visible tiles in the given section, awaiting completion.
        /// Gives up after <see cref="PreloadTextureTimeoutMs"/> or when <paramref name="token"/> is cancelled.
        /// </summary>
        /// <param name="scene"></param>
        /// <param name="Z"></param>
        /// <param name="HighestResolutionOnly">If this is true we only load the high resolution textures.  This is used when the scene should not be drawn until all textures are loaded and there is no reason to load intermediate textures.</param>
        /// <param name="token"></param>
        /// <returns></returns>
        /// <param name="mosaicSpace">Load the tiles of the section's own mosaic, as <see cref="TileMappingFor"/> says.</param>
        protected async Task PreloadSceneTexturesAsync(Scene scene, int Z, bool HighestResolutionOnly, CancellationToken token, bool mosaicSpace = false)
        {
            var listGetTextureTasks = await QueueTextureLoadsForSectionAsync(scene, Z, HighestResolutionOnly, token, mosaicSpace);
            if (listGetTextureTasks.Count == 0)
                return;

            // A texture load that never completes (cancelled section token, stalled request) must not wedge the
            // caller. Auto-segment capture awaits this, and its batch gate then rejects every later batch.
            using CancellationTokenSource stopWaiting = CancellationTokenSource.CreateLinkedTokenSource(token);
            stopWaiting.CancelAfter(PreloadTextureTimeoutMs);
            Task stopWaitingTask = Task.Delay(Timeout.Infinite, stopWaiting.Token);

            while (listGetTextureTasks.Count > 0)
            {
                var waitList = new List<Task>(listGetTextureTasks.Count + 1);
                foreach (Task<Texture2D> pending in listGetTextureTasks)
                    waitList.Add(pending);
                waitList.Add(stopWaitingTask);

                Task finished = await Task.WhenAny(waitList).ConfigureAwait(false);
                if (ReferenceEquals(finished, stopWaitingTask))
                {
                    Trace.WriteLine(
                        $"PreloadSceneTextures gave up on {listGetTextureTasks.Count} texture load(s) " +
                        $"(cancelled={token.IsCancellationRequested})");
                    return;
                }

                var completedTask = (Task<Texture2D>)finished;
                listGetTextureTasks.Remove(completedTask);
                if (completedTask.IsFaulted && completedTask.Exception is AggregateException ex)
                {
                    Trace.WriteLine($"PreloadSceneTextures texture load failed: {ex.GetBaseException().Message}");
                }
            }
        }

        /// <summary>
        /// Waits off the UI thread until every visible tile has a usable texture or a server 404.
        /// Already-queued loads are polled; they are not treated as complete.
        /// </summary>
        public async Task<bool> WaitForVisibleTexturesAsync(Scene scene, int z, CancellationToken token)
        {
            const int pollMs = 150;
            const int timeoutMs = 10000;
            if (scene is null || Volume is null)
                return false;

            Stopwatch wait = Stopwatch.StartNew();
            while (!token.IsCancellationRequested && wait.ElapsedMilliseconds < timeoutMs)
            {
                List<TileView> tiles = await CollectVisibleTilesForCaptureAsync(scene, z, token).ConfigureAwait(false);
                if (token.IsCancellationRequested)
                    return false;

                if (tiles.Count == 0)
                {
                    Trace.WriteLine("[SegmentationProfile] WaitForVisibleTextures: no visible tiles");
                    return false;
                }

                bool allReady = true;
                CancellationToken sectionToken = GetOrCreateSectionTextureLoadToken(z);
                foreach (TileView tile in tiles)
                {
                    if (tile.HasTexture || tile.ServerTextureNotFound)
                        continue;

                    allReady = false;
                    if (!tile.TextureNeedsLoading)
                        continue;

                    TileView toLoad = tile;
                    _ = toLoad.GetOrLoadTextureAsync(graphicsDeviceService.GraphicsDevice, sectionToken)
                        .ContinueWith(t =>
                        {
                            if (t.IsFaulted && t.Exception != null)
                                Trace.WriteLine($"WaitForVisibleTextures load failed: {t.Exception.GetBaseException().Message}");
                        }, TaskContinuationOptions.OnlyOnFaulted);
                }

                if (allReady)
                    return true;

                try
                {
                    await Task.Delay(pollMs, token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    return false;
                }
            }

            Trace.WriteLine("[SegmentationProfile] WaitForVisibleTextures timed out");
            return false;
        }

        /// <summary>
        /// Visible tiles using the same skip rules as <c>QueueTextureLoads</c> so capture wait matches what the viewer would draw.
        /// </summary>
        private async Task<List<TileView>> CollectVisibleTilesForCaptureAsync(Scene scene, int sectionZ, CancellationToken token)
        {
            List<TileView> tiles = [];
            if (false == Volume.SectionViewModels.ContainsKey(sectionZ))
                return tiles;

            SectionViewModel visibleSection = Volume.SectionViewModels[sectionZ];
            foreach ((ChannelInfo channel, Section section) in visibleSection.ChannelSectionsToDraw())
            {
                MappingBase Mapping = Viking.UI.State.volume.GetTileMapping(section.Number, ChannelToDraw(channel, visibleSection), this.CurrentTransform);
                if (Mapping is null)
                    continue;

                await Mapping.Initialize(token);
                if (token.IsCancellationRequested)
                    return tiles;

                int[] DownsamplesToRender = CalculateDownsamplesToRender(Mapping, scene.Camera.Downsample);
                var visibleTiles = await Mapping.VisibleTilesAsync(scene.VisibleWorldBounds, scene.Camera.Downsample);

                for (int iLevel = 0; iLevel < DownsamplesToRender.Length; iLevel++)
                {
                    int level = Mapping.AvailableLevels[DownsamplesToRender[iLevel]];
                    SortedDictionary<TileUniqueKey, TileViewModel> tileList = visibleTiles.GetTilesForLevel(level);
                    foreach (TileViewModel t in tileList.Values)
                    {
                        TileView tileView = FetchOrConstructTileForSection(t, section, Mapping.Name);
                        if (tileView is null)
                            continue;

                        if (tileView.HasTexture == false && tileView.Downsample > Downsample * 8 && iLevel < DownsamplesToRender.Length - 1)
                            continue;

                        tiles.Add(tileView);
                    }
                }
            }

            return tiles;
        }

        /// <summary>
        /// Viewport-sized render target that single channel <see cref="DrawSection"/> calls draw into, kept between frames.
        /// Created and used only on the UI thread. Owned by this control: <see cref="Draw(Scene)"/> must not dispose it,
        /// and it is released by <see cref="ReleaseSectionRenderTarget"/>.
        /// </summary>
        private RenderTarget2D? _sectionRenderTarget;

        /// <summary>
        /// Returns the cached section render target, replacing it when the size or device no longer matches.
        /// </summary>
        /// <remarks>UI thread only. The previous target is disposed when it is replaced, so callers must have finished with it.</remarks>
        private RenderTarget2D AcquireSectionRenderTarget(GraphicsDevice graphicsDevice, int width, int height)
        {
            RenderTarget2D? target = _sectionRenderTarget;
            if (target is not null &&
                !target.IsDisposed &&
                target.Width == width &&
                target.Height == height &&
                ReferenceEquals(target.GraphicsDevice, graphicsDevice))
            {
                return target;
            }

            target?.Dispose();
            target = new RenderTarget2D(graphicsDevice, width, height, false, SurfaceFormat.Color, DepthFormat.Depth24Stencil8);
            _sectionRenderTarget = target;
            return target;
        }

        /// <summary>
        /// Disposes the cached section render target and the channel targets. They are recreated by the next draw.
        /// </summary>
        private void ReleaseSectionRenderTarget()
        {
            _sectionRenderTarget?.Dispose();
            _sectionRenderTarget = null;
            channelRenderTargets.Clear();
        }

        /// <summary>
        /// Viewport-sized render targets for the multi-channel path: one per channel plus the two the merge alternates
        /// between. They were created and disposed every frame; now <see cref="DrawSectionsWithChannels"/> hands the
        /// previous frame's back at its start and rents them again. UI thread only.
        /// </summary>
        private readonly RenderTargetPool channelRenderTargets = new();

        /// <summary>Render targets rented for one frame and reused by later frames of the same size, device and format.</summary>
        private sealed class RenderTargetPool
        {
            private readonly List<RenderTarget2D> free = [];
            private readonly List<RenderTarget2D> rented = [];

            /// <summary>A target of this shape: a free one if there is one, otherwise a new one. Its contents are undefined.</summary>
            public RenderTarget2D Rent(GraphicsDevice device, int width, int height, DepthFormat depth, RenderTargetUsage usage)
            {
                for (int i = 0; i < free.Count; i++)
                {
                    RenderTarget2D candidate = free[i];
                    if (!candidate.IsDisposed && candidate.Width == width && candidate.Height == height &&
                        ReferenceEquals(candidate.GraphicsDevice, device) && candidate.DepthStencilFormat == depth &&
                        candidate.RenderTargetUsage == usage)
                    {
                        free.RemoveAt(i);
                        rented.Add(candidate);
                        return candidate;
                    }
                }

                // Free targets of another size or device are left from before a resize or reset and will not fit again.
                foreach (RenderTarget2D stale in free.FindAll(t => t.IsDisposed || t.Width != width || t.Height != height || !ReferenceEquals(t.GraphicsDevice, device)))
                {
                    stale.Dispose();
                    free.Remove(stale);
                }

                RenderTarget2D target = new(device, width, height, false, SurfaceFormat.Color, depth, 0, usage);
                rented.Add(target);
                return target;
            }

            /// <summary>True when <paramref name="texture"/> belongs to this pool, so its user must not dispose it.</summary>
            public bool Owns(Texture? texture) => texture is RenderTarget2D target && (rented.Contains(target) || free.Contains(target));

            /// <summary>Makes every rented target free again; call when nothing from the previous frame is in use.</summary>
            public void ReturnAll()
            {
                free.AddRange(rented);
                rented.Clear();
            }

            /// <summary>Disposes every target.</summary>
            public void Clear()
            {
                foreach (RenderTarget2D target in free)
                    target.Dispose();
                foreach (RenderTarget2D target in rented)
                    target.Dispose();
                free.Clear();
                rented.Clear();
            }
        }

        protected override void OnDeviceResetting(object sender, EventArgs e)
        {
            ReleaseSectionRenderTarget();
            base.OnDeviceResetting(sender, e);
        }

        /// <summary>
        /// The window of texture samples (0 to 1) that shows a channel from black to white. A crushed channel's tiles hold codes, so
        /// the window is the user's saved one or else the Auto window (<see cref="CrushInfo.DefaultWindow"/>), narrowed by
        /// <see cref="State.CrushContrast"/>. Every other channel, and a crushed
        /// channel in a storage Viking does not decode, uses the whole range, which leaves the tile unchanged.
        /// </summary>
        internal static (float Min, float Max) CrushDisplayWindowFor(Section section, string channel, CrushContrastSetting? user = null)
        {
            (double Min, double Max)? userCodes = user is { } setting ? (setting.Min, setting.Max) : null;
            if (!section.CrushedChannels.TryGetValue(channel, out CrushInfo? crush))
                return (0f, 1f);

            if (!crush.IsSupported)
            {
                Trace.WriteLine($"Section {section.Number} channel {channel} stores {crush.Bits}-bit crushed codes, which Viking cannot display yet; drawing the tiles unscaled.", "Crush");
                return (0f, 1f);
            }

            // The user's window for this section, saved on this computer, replaces the Auto window.
            (float min, float max) = userCodes is { } chosen
                ? ((float)(chosen.Min / CrushInfo.StorageMaximum), (float)(chosen.Max / CrushInfo.StorageMaximum))
                : crush.DefaultWindow();
            double contrast = Math.Min(Math.Max(State.CrushContrast, State.MinCrushContrast), State.MaxCrushContrast);
            return (min, (float)(min + ((max - min) / contrast)));
        }

        /// <summary>
        /// The gamma for a crushed channel: the user's; the Auto gamma of the user's window when they left gamma on Auto; else the
        /// default Auto gamma (<see cref="CrushInfo.DefaultGamma"/>). 1 (linear) for every other channel.
        /// </summary>
        internal static float CrushDisplayGammaFor(Section section, string channel, CrushContrastSetting? user = null)
        {
            if (!section.CrushedChannels.TryGetValue(channel, out CrushInfo? crush) || !crush.IsSupported)
                return 1f;

            double gamma = user switch
            {
                { AutoGamma: true } auto => crush.AutoGamma(Math.Round(auto.Min), Math.Round(auto.Max)),
                { } chosen => chosen.Gamma,
                null => crush.DefaultGamma(),
            };
            return (float)CrushContrastSetting.ClampGamma(gamma);
        }

        /// <summary>
        /// The tileset or pyramid a channel set entry draws: its own, or for a "Selected" entry (ChannelInfo.FromXML stores an
        /// empty name) the channel selected in <paramref name="viewed"/>. Tiles, crush display range and contrast are all
        /// looked up by this name, so the composite draws the selected channel exactly as the single-channel view does.
        /// </summary>
        internal static string ChannelToDraw(ChannelInfo channel, SectionViewModel viewed) =>
            string.IsNullOrEmpty(channel.ChannelName) ? viewed.ActiveChannel : channel.ChannelName;

        /// <summary>
        /// Draws the tiles of one section and channel into a viewport-sized render target.
        /// </summary>
        /// <param name="graphicsDevice">Device that creates and draws the render target.</param>
        /// <param name="section">Section to draw.</param>
        /// <param name="channel">Channel of the section to draw.</param>
        /// <param name="scene">Scene that supplies the viewport and downsample.</param>
        /// <param name="reuseRenderTarget">
        /// True to draw into the control's cached target, which the caller must not dispose. False to draw into a new target
        /// that the caller owns and must dispose. Several channels are live at once while merging, so they need new targets.
        /// </param>
        /// <returns>The render target, or null if the section could not be drawn yet.</returns>
        protected Texture2D DrawSection(GraphicsDevice graphicsDevice, Section section, string channel, Scene scene, bool reuseRenderTarget = false)
        {
            //           Microsoft.Xna.Framework.Color[] ColorWheel = new Microsoft.Xna.Framework.Color[] { new Microsoft.Xna.Framework.Color(1f,0,0), 
            //                                             new Microsoft.Xna.Framework.Color(0,1f,0),
            //                                          new Microsoft.Xna.Framework.Color(0,0,1f)};

            MappingBase mapping = TileMappingFor(section.Number, channel, drawInMosaicSpace);
            if (mapping is null)
                return null;

            if (mapping.Initialized == false)
            {
                StartMappingInitIfNeeded(section.Number, mapping);
                return null;
            }

            CrushInfo? gainCrush = section.CrushedChannels.TryGetValue(channel, out CrushInfo? channelCrush) && channelCrush.IsSupported ? channelCrush : null;
            CrushContrastSetting? userContrast = Viking.Demo.RecordingOverrides.Active
                ? Viking.Demo.RecordingOverrides.Contrast
                : CrushContrastStore.Default.Get(State.volume?.Name, section.Number, channel, gainCrush);
            tileLayoutEffect.DisplayWindow = CrushDisplayWindowFor(section, channel, userContrast);
            tileLayoutEffect.DisplayGamma = CrushDisplayGammaFor(section, channel, userContrast);

            int[] DownsamplesToRender = CalculateDownsamplesToRender(mapping, scene.Camera.Downsample);

            //If we aren't loading asynchronously only load the hi-res textures since we are waiting for completion
            if (!AsynchTextureLoad)
                DownsamplesToRender = [DownsamplesToRender.Last()];

            //Get all of the visible tiles
            var visibleTiles = mapping.VisibleTiles(scene.VisibleWorldBounds, scene.Camera.Downsample);

            RenderTarget2D renderTarget = reuseRenderTarget
                ? AcquireSectionRenderTarget(graphicsDevice, scene.Viewport.Width, scene.Viewport.Height)
                : channelRenderTargets.Rent(graphicsDevice, scene.Viewport.Width, scene.Viewport.Height,
                                            DepthFormat.Depth24Stencil8, RenderTargetUsage.DiscardContents);

            //        Debug.Assert(graphicsDevice.Viewport.Width == ClientRectangle.Width); 

            graphicsDevice.SetRenderTarget(renderTarget);
            //       graphicsDevice.SetRenderTarget(null);

            //Clear the target and stencil before we begin: a reused or pooled target still holds an earlier frame, and a
            //new one starts transparent, so clearing to transparent matches both.
            graphicsDevice.Clear(ClearOptions.Target | ClearOptions.Stencil, Microsoft.Xna.Framework.Color.Transparent, 1f, 0);
            DepthStencilState originalDepthState = graphicsDevice.DepthStencilState;

            for (int iLevel = 0; iLevel < DownsamplesToRender.Length; iLevel++)
            {
                int level = mapping.AvailableLevels[DownsamplesToRender[iLevel]];

                //Clear the depth buffer before we begin this level, we only want to compare to tiles in our level
                graphicsDevice.Clear(ClearOptions.DepthBuffer, Microsoft.Xna.Framework.Color.Black, 1f, 0);

                //Use a stencil buffer to prevent lower-res textures from overwriting higer-res textures
                VikingXNAGraphics.DeviceStateManager.SetDepthStencilValue(graphicsDevice, iLevel);
                graphicsDevice.DepthStencilState = CreateDepthStateForDownsampleLevel(iLevel);

                SortedDictionary<TileUniqueKey, TileViewModel> tileList = visibleTiles.GetTilesForLevel(level);

                List<TileView> tileViewsToDraw = [];

                int iColor = 0;
                CancellationToken sectionTextureLoadToken = GetOrCreateSectionTextureLoadToken(section.Number);
                foreach (TileViewModel t in tileList.Values)
                {
                    TileView tileView = FetchOrConstructTileForSection(t, section, mapping.Name);
                    if (tileView is null)
                        continue;

                    //Don't request and draw a bunch of levels that cover the entire screen.  Saves time if we are at high magnification
                    if (tileView.HasTexture == false && tileView.Downsample > Downsample * 8 && iLevel < DownsamplesToRender.Length - 1)
                        continue;

                    if (tileView.TextureNeedsLoading && !tileView.TextureIsLoading)
                    {
                        var tile = tileView;
                        tile.MarkLoadQueued();
                        _ = Task.Run(async () => await tile.GetOrLoadTextureAsync(graphicsDevice, sectionTextureLoadToken).ConfigureAwait(false))
                            .ContinueWith(tt => { if (tt.IsFaulted && tt.Exception != null) Trace.WriteLine($"DrawSection texture load failed: {tt.Exception.GetBaseException().Message}"); }, TaskContinuationOptions.OnlyOnFaulted);
                    }
                    else if (tileView.TextureReadComplete)
                    {
                        tileViewsToDraw.Add(tileView);
                    }
                }

                foreach (TileView tileViewModel in tileViewsToDraw)
                {
                    tileViewModel.Draw(graphicsDevice, tileLayoutEffect, AsynchTextureLoad, ColorizeTiles, gainCrush);

                    if (iLevel == DownsamplesToRender.Length - 1 && Viking.UI.State.ShowTileMesh)
                    {
                        tileViewModel.DrawMesh(graphicsDevice, basicEffect);

                        //tileViewModel.DrawLabel(this);
                    }

                    iColor++;
                }

                //If this is the highest level resolution then draw levels
                if (Viking.UI.State.ShowTileMesh && iLevel == DownsamplesToRender.Length - 1)
                {
                    var labels = tileViewsToDraw.Select(t => t.TileLabel).ToArray();
                    LabelView.Draw(this.spriteBatch, VikingXNAGraphics.Global.DefaultFont, scene, labels);
                }
                //     if (AllTilesDrawn)
                //         break; 
            }


            bool showSourceMesh = Viking.UI.State.ShowStosSourceMesh;
            bool showTargetMesh = Viking.UI.State.ShowStosTargetMesh;
            if (showSourceMesh || showTargetMesh)
            {
                ITransform? transform = null;

                if (mapping is SectionToVolumeMapping StosMapping)
                {
                    transform = StosMapping.VolumeTransform;
                }
                else
                {
                    if (mapping is TileGridToVolumeMapping TGStosMapping)
                    {
                        transform = TGStosMapping.VolumeTransform;
                    }
                }

                if (transform is Geometry.IControlPointTriangulation triangulation)
                {
                    VikingXNAGraphics.DeviceStateManager.SetDepthStencilValue(graphicsDevice, int.MaxValue);
                    graphicsDevice.DepthStencilState = CreateDepthStateForDownsampleLevel(int.MaxValue);

                    TriangulationViewModel stosMeshViewModel = TriangulationViewModel.For(triangulation);
                    stosMeshViewModel.DrawMesh(graphicsDevice, basicEffect, scene, showSourceMesh, showTargetMesh);
                    stosMeshViewModel.DrawLabels(this, scene, showSourceMesh, showTargetMesh);
                }
            }

            tileLayoutEffect.TileColor = new Microsoft.Xna.Framework.Color(1, 1, 1);
            /*
            //Draw the tiles
            
            foreach (Tile tile in TilesToDraw)
            {
                if (tile.HasTexture)
                    tile.Draw(graphicsDevice, DownSample, channelEffect, AsynchTextureLoad);
                else
                {
                    if (AllowedDownsamplesList.Contains(tile.Downsample))
                        tile.Draw(graphicsDevice, DownSample, channelEffect, AsynchTextureLoad);
                }
            }
            
            */
            /*
            if (Viking.UI.State.ShowMesh)
            {
                SectionToVolumeMapping VolMap = Mapping as SectionToVolumeMapping;

                if (VolMap != null)
                {
                    //       VolMap.VolumeTransform.Draw(graphicsDevice, basicEffect); 
                }

                foreach (Tile tile in TilesToDraw)
                {
                    
//                    tile.DrawMesh(graphicsDevice, basicEffect as BasicEffect);
                }

                
            }
                */

            RenderTargetBinding[] renderedTargets = graphicsDevice.GetRenderTargets();

            graphicsDevice.DepthStencilState = originalDepthState;

            graphicsDevice.Textures[0] = null;
            graphicsDevice.SetRenderTargets(null);

            if (renderedTargets is null)
                return null;

            if (renderedTargets.Length > 0)
                return renderTarget;


            return null;
        }


        protected int[] CalculateDownsamplesToRender(MappingBase Mapping, double downsample)
        {
            if (Mapping is null)
            {
                Trace.WriteLine("CalculateDownsamplesToRender Mapping parameter is null");
                return [];
            }

            int roundedDownsample = Mapping.NearestAvailableLevel(downsample);
            if (roundedDownsample == int.MaxValue)
                return [];

            //Find the index of the requested downsample level
            List<int> DownsamplesToRender = new(Mapping.AvailableLevels.Length);

            //Render every other downsample level starting with the requested level
            //Render downsample levels that require more than one tile to cover the screen;
            //            int ScreenArea = graphicsDevice.Viewport.Width * graphicsDevice.Viewport.Height; 

            //            int iStartingDownsampleLevel = 0;
            for (int i = 0; i < Mapping.AvailableLevels.Length; i++)
            {
                if (roundedDownsample == Mapping.AvailableLevels[i])
                {
                    //   iStartingDownsampleLevel = i;
                    DownsamplesToRender.Add(i);

                }
                else if (roundedDownsample < Mapping.AvailableLevels[i])
                {
                    //Don't bother loading other textures if we are loading them synchronously
                    if (AsynchTextureLoad)
                    {
                        DownsamplesToRender.Add(i);
                    }
                }
            }

            //Textures are fetched in the order they are asked for.  So we should ask for low-res textures before high-res textures.  However if high-res textures are available we shouldn't bother
            //with asking for low res textures.
            DownsamplesToRender.Reverse();

            return [.. DownsamplesToRender];
        }

        private Texture2D DrawSectionsWithChannels(GraphicsDevice graphicsDevice, ChannelInfo[] Channelset, Scene scene, out Texture ChannelOverlay)
        {
            Texture2D? backgroundSection = null;

            List<Texture2D> renderedSections = new(Channelset.Length - 1);
            List<ChannelInfo> renderedChannels = new(Channelset.Length - 1);
            //            List<float> renderedAlphas = new List<float>(Channelset.Length - 1);
            //            List<float> renderedBetas = new List<float>(Channelset.Length - 1);
            List<Vector4> renderedChannelColors = new(Channelset.Length - 1);
            ChannelOverlay = null;

            // The previous frame finished with its channel targets when its Draw returned.
            channelRenderTargets.ReturnAll();
            try
            {
                //            int DisplayWidth = graphicsDevice.Viewport.Width;
                //            int DisplayHeight = graphicsDevice.Viewport.Height;

                //            Viewport oldViewport = graphicsDevice.Viewport;
                //            RenderTargetBinding[] oldRenderTargets = graphicsDevice.GetRenderTargets();


                /*
                BlendState OriginalBlendState = graphicsDevice.BlendState;
                BlendState OverlayBlendState = new BlendState();

                OverlayBlendState.ColorBlendFunction = BlendFunction.Add;
                OverlayBlendState.AlphaBlendFunction = BlendFunction.Add;

                OverlayBlendState.AlphaSourceBlend = Blend.One;
                OverlayBlendState.AlphaDestinationBlend = Blend.Zero;

                OverlayBlendState.ColorSourceBlend = Blend.One;
                OverlayBlendState.ColorDestinationBlend = Blend.Zero;
                */

                string oldMode = State.CurrentMode;

                //Walk through each channel and draw the section
                foreach (ChannelInfo channel in Channelset)
                {
                    //Figure out which section we need to load
                    Section sectionToDraw = this.Section.GetSectionToDrawForChannel(channel);

                    //Can't draw if the section doesn't exist
                    if (sectionToDraw is null)
                        continue;

                    string ChannelName = ChannelToDraw(channel, this.Section);

                    //Find the mapping to use: the mosaic chosen under Section > Channel, as every other draw path uses
                    MappingBase mapping = TileMappingFor(sectionToDraw.Number, ChannelName, drawInMosaicSpace);

                    if (mapping is null)
                        continue;

                    if (mapping.Initialized == false)
                    {
                        StartMappingInitIfNeeded(sectionToDraw.Number, mapping);
                        continue;
                    }

                    //Change the transform if we need to, but restore it when we are done

                    State.CurrentMode = ChannelName;

                    //if (channel.Greyscale)
                    //{
                    tileLayoutEffect.RenderToGreyscale();
                    //}
                    //else
                    //{
                    //    tileLayoutEffect.RenderToHSV();
                    //Set the color to render with
                    //    tileLayoutEffect.TileColor = new Microsoft.Xna.Framework.Color(channel.Color.R,
                    //                                                                            channel.Color.G,
                    //                                                                            channel.Color.B,
                    //                                                                            channel.Color.A);
                    //}

                    //                Geometry.Rectangle renderTargetBounds = scene.VisibleWorldBounds;

                    // The resolved name: a "Selected" channel must get the selected channel's crush display range and contrast
                    var renderTarget = DrawSection(graphicsDevice, sectionToDraw, ChannelName, scene);

                    if (channel.Greyscale)
                    {
                        backgroundSection = renderTarget;
                    }
                    else
                    {
                        renderedSections.Add(renderTarget);
                        renderedChannels.Add(channel);
                        renderedChannelColors.Add(new Vector4((float)channel.Color.R / 255f,
                                                              (float)channel.Color.G / 255f,
                                                              (float)channel.Color.B / 255f,
                                                              (float)channel.Color.A / 255f));

                        //  SaveTexture(renderTarget, "D:\\Temp\\" + ChannelName + ".png");
                    }
                }

                State.CurrentMode = oldMode;

                graphicsDevice.DepthStencilState = DepthDisabledState;

                //Merge the rendered channels to a single RGB image
                //            Trace.WriteLineIf(renderedChannels.Count > this.mergeHSVImagesEffect.MaxChannels, "Too many channels being rendered, only using the first " + renderedChannels.Count.ToString());

                ChannelOverlay = MergeRGBImages(graphicsDevice, scene, backgroundSection, [.. renderedSections], [.. renderedChannelColors]);

            }

            finally
            {
                // The channel targets belong to channelRenderTargets and are reused next frame.
                renderedSections.Clear();
                renderedSections = null;
            }

            /*
            graphicsDevice.BlendState = OriginalBlendState;

            if (OverlayBlendState != null)
            {
                OverlayBlendState.Dispose();
                OverlayBlendState = null; 
            }
            */

            return backgroundSection;
        }

        static BlendState? MergeRGBBlendState = null;

        /// <summary>
        /// This functio n
        /// </summary>
        /// <param name="graphicsDevice"></param>
        /// <param name="scene"></param>
        /// <param name="background"></param>
        /// <param name="channels"></param>
        /// <param name="Colors"></param>
        /// <returns></returns>
        private RenderTarget2D MergeRGBImages(GraphicsDevice graphicsDevice, Scene scene, Texture background, Texture2D[] channels, Microsoft.Xna.Framework.Vector4[] Colors)
        {
            if (channels.Length == 0)
                return null;

            var colorStats = MergeHSVImagesEffect.CalculateChannelTotals(Colors);

            //this.mergeHSVImagesEffect.Textures = renderedSections.ToArray();
            //this.mergeHSVImagesEffect.HueAlpha = renderedAlphas.ToArray();
            //this.mergeHSVImagesEffect.HueBeta = renderedBetas.ToArray();

            //We cannot read from an active render target.  So we alternate which target is being written to so we can merge the textures. 
            RenderTarget2D? activeRenderTarget = null;
            RenderTarget2D? inactiveRenderTarget = null;
            BlendState oldBlendState = graphicsDevice.BlendState;

            try
            {
                if (MergeRGBBlendState is null || MergeRGBBlendState.IsDisposed)
                {
                    MergeRGBBlendState = new BlendState
                    {
                        AlphaBlendFunction = BlendFunction.Add,
                        ColorBlendFunction = BlendFunction.Add,
                        AlphaSourceBlend = Blend.One,
                        AlphaDestinationBlend = Blend.Zero,
                        ColorSourceBlend = Blend.One,
                        ColorDestinationBlend = Blend.Zero,
                        Name = "MergeRGBBlendState"
                    };
                }

                graphicsDevice.BlendState = MergeRGBBlendState;

                //       AfterFirstTextureBlendState.ColorSourceBlend = Blend.One;
                //       AfterFirstTextureBlendState.ColorDestinationBlend = Blend.One;

                try
                {
                    // Every merge pass draws a full-screen quad with One/Zero blending, so a pooled target's old contents never show.
                    activeRenderTarget = channelRenderTargets.Rent(graphicsDevice, graphicsDevice.Viewport.Width, graphicsDevice.Viewport.Height,
                                                                   DepthFormat.None, RenderTargetUsage.PreserveContents);
                    inactiveRenderTarget = channelRenderTargets.Rent(graphicsDevice, graphicsDevice.Viewport.Width, graphicsDevice.Viewport.Height,
                                                                     DepthFormat.None, RenderTargetUsage.PreserveContents);
                }
                catch (InvalidOperationException)
                {
                    Trace.WriteLine("Could not create render target for channels", "UI");

                    return null;
                }

                //            Geometry.Rectangle renderTargetBounds = scene.VisibleWorldBounds;

                //          Debug.Assert(graphicsDevice.Viewport.Width == ClientRectangle.Width); 

                //Create a basic mesh to blend the textures onto the screen

                //  TopRight.X = System.Math.Ceiling(TopRight.X);
                //  TopRight.Y = System.Math.Ceiling(TopRight.Y);
                Geometry.Rectangle Bounds = scene.VisibleWorldBounds;
                double HalfWidth = Bounds.Width / 2;
                double HalfHeight = Bounds.Height / 2;
                Geometry.Vector2 BotLeft = new(Bounds.Center.X - HalfWidth, Bounds.Center.Y + HalfHeight);
                Geometry.Vector2 TopRight = new(Bounds.Center.X + HalfWidth, Bounds.Center.Y - HalfHeight);
                VertexPositionNormalTexture[] mesh = [
                           new( new Vector3((float)BotLeft.X, (float)BotLeft.Y, 0), Vector3.UnitZ, new Vector2(0,0)),
                           new( new Vector3((float)TopRight.X, (float)BotLeft.Y, 0), Vector3.UnitZ,  new Vector2(1,0)),
                           new( new Vector3((float)BotLeft.X, (float)TopRight.Y, 0), Vector3.UnitZ,   new Vector2(0,1)),
                           new( new Vector3((float)TopRight.X, (float)TopRight.Y, 0), Vector3.UnitZ, new Vector2(1,1))];

                graphicsDevice.SetRenderTargets(inactiveRenderTarget);
                graphicsDevice.Clear(new Microsoft.Xna.Framework.Color(0, 0, 0, 0));
                graphicsDevice.SetRenderTargets(activeRenderTarget);
                graphicsDevice.Clear(new Microsoft.Xna.Framework.Color(0, 0, 0, 0));

                mergeHSVImagesEffect.PrepareMergeRGBImage(inactiveRenderTarget, channels[0], new Microsoft.Xna.Framework.Color(Colors[0].X, Colors[0].Y, Colors[0].Z, Colors[0].W));

                for (int i = 0; i < channels.Length; i++)
                {
                    mergeHSVImagesEffect.BaseTexture = inactiveRenderTarget;
                    mergeHSVImagesEffect.OverlayTexture = channels[i] as Texture2D;
                    mergeHSVImagesEffect.OverlayColorScalar = new Microsoft.Xna.Framework.Vector4(Colors[i].X / colorStats.ChannelColorSum[0],
                                                                                                Colors[i].Y / colorStats.ChannelColorSum[1],
                                                                                                Colors[i].Z / colorStats.ChannelColorSum[2],
                                                                                                Colors[i].W / colorStats.ChannelColorSum[3]);
                    mergeHSVImagesEffect.OverlayColor = new Microsoft.Xna.Framework.Color(Colors[i].X,
                        Colors[i].Y,
                        Colors[i].Z,
                        Colors[i].W);

                    foreach (EffectPass pass in mergeHSVImagesEffect.effect.CurrentTechnique.Passes)
                    {
                        pass.Apply();

                        graphicsDevice.DrawUserIndexedPrimitives<VertexPositionNormalTexture>(PrimitiveType.TriangleList,
                                                                                mesh, 0, mesh.Length,
                                                                                indicies, 0, indicies.Length / 3);
                    }

                    //Swap the render targets so we can add the next texture to the running sum 
                    (inactiveRenderTarget, activeRenderTarget) = (activeRenderTarget, inactiveRenderTarget);
                    graphicsDevice.SetRenderTargets(activeRenderTarget);
                }

                //When the loop exits the inactive render target has the sum of each channel and is set as the render target.  We need to normalize the result.


                mergeHSVImagesEffect.PrepareRGBToHCL(inactiveRenderTarget);
                foreach (EffectPass pass in mergeHSVImagesEffect.effect.CurrentTechnique.Passes)
                {
                    pass.Apply();

                    graphicsDevice.DrawUserIndexedPrimitives<VertexPositionNormalTexture>(PrimitiveType.TriangleList,
                        mesh, 0, mesh.Length,
                        indicies, 0, indicies.Length / 3);
                }

                //graphicsDevice.Viewport = oldViewport;
                graphicsDevice.Textures[0] = null;

            }
            finally
            {
                graphicsDevice.BlendState = oldBlendState;
                graphicsDevice.SetRenderTargets(null);
            }

            //       SaveTexture(renderOverlayTarget, "D:\\Temp\\MergeRGB.png");

            return activeRenderTarget;
        }

        private static void SaveTexture(Texture2D texture, string filename)
        {
            try
            {
                using System.IO.FileStream saveFile = System.IO.File.OpenWrite(filename);
                texture?.SaveAsPng(saveFile, texture.Width, texture.Height);
            }
            catch (System.IO.IOException)
            {
            }
        }


        /// <summary>
        /// While idle (nothing animating, no change reported), the viewer still draws this often, so a change whose code
        /// forgot to invalidate shows late instead of never. See <see cref="VikingXNAGraphics.FrameRequests"/>.
        /// </summary>
        private const double IdleBackstopSeconds = 1.0;

        /// <summary>
        /// The animation clock. Ticks every 25 ms and invalidates only when the last frame asked for another (an animation
        /// is running, or the paint failed and is retried), or when nothing has been drawn for
        /// <see cref="IdleBackstopSeconds"/>. Changes (input, store updates, tiles arriving) invalidate on their own, at once.
        /// Repeated invalidates merge into one paint, so no queue check is needed.
        /// </summary>
        private void timer_Tick(object sender, EventArgs e)
        {
            Form? form = _hostForm ?? FindForm();
            if (form?.WindowState == FormWindowState.Minimized)
            {
                timer.Enabled = false;
                return;
            }

            double sinceLastPaint = (Stopwatch.GetTimestamp() - LastPaintTimestamp) / (double)Stopwatch.Frequency;
            if (LastFrameRequestedAnother || sinceLastPaint >= IdleBackstopSeconds)
                this.Invalidate();
        }

        private int redrawPosted;

        /// <summary>
        /// Draw again because something changed. Safe from any thread: off the UI thread it posts one invalidate, however
        /// many calls arrive before it runs. Animations use <see cref="VikingXNAGraphics.FrameRequests.Request"/> instead.
        /// </summary>
        public void RequestRedraw()
        {
            if (IsDisposed)
                return;

            if (!InvokeRequired)
            {
                Invalidate();
                return;
            }

            if (Interlocked.Exchange(ref redrawPosted, 1) == 1)
                return;

            try
            {
                BeginInvoke(new Action(() =>
                {
                    Interlocked.Exchange(ref redrawPosted, 0);
                    Invalidate();
                }));
            }
            catch (Exception ex) when (ex is InvalidOperationException or ObjectDisposedException)
            {
                // No handle yet or any more: the first paint after it is created draws everything anyway.
                Interlocked.Exchange(ref redrawPosted, 0);
            }
        }

        /// <summary>
        /// Window messages from the keyboard, mouse, pen, touch and gestures. Any of them can change what is drawn (hover,
        /// a command's preview, the camera), so each one invalidates; the paint follows once the input is handled.
        /// </summary>
        private static bool IsUserInputMessage(int msg) =>
            (msg >= 0x0100 && msg <= 0x0109) ||   // WM_KEYDOWN .. WM_UNICHAR
            (msg >= 0x0200 && msg <= 0x020E) ||   // WM_MOUSEMOVE .. WM_MOUSEHWHEEL
            msg == 0x02A3 ||                      // WM_MOUSELEAVE
            msg == 0x0119 ||                      // WM_GESTURE
            msg == 0x0240 ||                      // WM_TOUCH
            (msg >= 0x0241 && msg <= 0x0251);     // WM_POINTER* (update, down, up, enter, leave, wheel, ...)

        protected void SetOverlayVisiblity(bool ControlDown, bool SpaceDown)
        {
            if (SpaceDown)
            {
                ShowOnlyOverlays = ControlDown;
                ShowOverlays = ControlDown;
            }
            else
            {
                ShowOnlyOverlays = false;
                ShowOverlays = true;
            }
        }

        /// <summary>
        /// Ctrl+Shift+Plus brightens and Ctrl+Shift+Minus darkens crushed sections by a quarter octave of window width; Ctrl+Shift+0 resets.
        /// Sections that are not crushed do not change.
        /// </summary>
        private void AdjustCrushContrast(Keys key)
        {
            double contrast = key switch
            {
                Keys.Oemplus or Keys.Add => State.CrushContrast * Math.Pow(2, 0.25),
                Keys.OemMinus or Keys.Subtract => State.CrushContrast / Math.Pow(2, 0.25),
                _ => 1.0
            };

            State.CrushContrast = Math.Min(Math.Max(contrast, State.MinCrushContrast), State.MaxCrushContrast);
            this.Invalidate();
        }

        /// <summary>
        /// Runs the viewer's binding for the key (<see cref="KeyTable"/>), then raises KeyDown as before so the command and the
        /// overlays see the key too; the command skips a key the viewer marked handled.
        /// </summary>
        protected override void OnKeyDown(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Control or Keys.ControlKey)
            {
                // Ctrl pressed while Space is held: part of Ctrl+Space (show only annotations).
                SetOverlayVisiblity(true, System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Space));
                this.Invalidate();
            }
            else
            {
                KeyBindings.TryDispatch(KeyTable, e);
            }

            base.OnKeyDown(e);
        }


        protected override void OnKeyUp(KeyEventArgs e)
        {
            if (e.KeyCode is Keys.Control or Keys.ControlKey)
            {
                SetOverlayVisiblity(false, System.Windows.Input.Keyboard.IsKeyDown(System.Windows.Input.Key.Space));
                this.Invalidate();
            }
            else if (HelpInputKeys.Matches(HelpInput.Space, e.KeyCode))
            {
                // The release of the Space and Ctrl+Space bindings in KeyTable (annotations hidden or shown only while held).
                SetOverlayVisiblity(e.Control, false);
                this.Invalidate();
            }

            base.OnKeyUp(e);
        }

        protected override void OnKeyPress(KeyPressEventArgs e)
        {
            // Z (screen capture) is in KeyTable, which suppresses its key press.
            base.OnKeyPress(e);
        }

        /// <summary>The mouse events the clip recorder sends (<see cref="SendMouseForRecording"/>).</summary>
        public enum RecordedMouseEvent { Move, Down, Up, Click, DoubleClick, Wheel }

        /// <summary>
        /// The clip recorder's mouse steps: raises the event as Windows would, so the viewer, the overlays and the current
        /// command handle it as a real mouse. Hold modifiers with <see cref="InputModifiers.Override"/>. UI thread.
        /// </summary>
        public void SendMouseForRecording(RecordedMouseEvent kind, MouseEventArgs e)
        {
            switch (kind)
            {
                case RecordedMouseEvent.Move: OnMouseMove(e); break;
                case RecordedMouseEvent.Down: OnMouseDown(e); break;
                case RecordedMouseEvent.Up: OnMouseUp(e); break;
                case RecordedMouseEvent.Click: OnMouseClick(e); break;
                case RecordedMouseEvent.DoubleClick: OnMouseDoubleClick(e); break;
                case RecordedMouseEvent.Wheel: OnMouseWheel(e); break;
            }
        }


        private void SectionViewerControl_MouseDown(object sender, MouseEventArgs e)
        {
            this.Focus();

            if (e.Button == MouseButtons.Left)
            {
                Geometry.Vector2 worldPosition = this.ScreenToWorld(e.X, e.Y);

                if (upSectionButton != null && upSectionButton.Contains(worldPosition))
                    upSectionButton.OnClick(upSectionButton, worldPosition, VikingXNAGraphics.Controls.InputDevice.Mouse, VikingXNAGraphics.Controls.MouseButton.LEFT);

                if (downSectionButton != null && downSectionButton.Contains(worldPosition))
                    downSectionButton.OnClick(downSectionButton, worldPosition, VikingXNAGraphics.Controls.InputDevice.Mouse, VikingXNAGraphics.Controls.MouseButton.LEFT);
            }
        }

        private bool OnDownSectionButtonClicked(IClickable sender, Geometry.Vector2 position, VikingXNAGraphics.Controls.InputDevice source, object input_state)
        {
            if (source == VikingXNAGraphics.Controls.InputDevice.Mouse)
            {
                VikingXNAGraphics.Controls.MouseButton button = (VikingXNAGraphics.Controls.MouseButton)input_state;
                if (button == MouseButton.LEFT)
                {
                    this.StepDownNSections(1);
                    return true;
                }
            }
            else if (source == VikingXNAGraphics.Controls.InputDevice.Pen)
            {
                this.StepDownNSections(1);
                return true;
            }

            return false;
        }

        private bool OnUpSectionButtonClicked(IClickable sender, Geometry.Vector2 position, VikingXNAGraphics.Controls.InputDevice source, object input_state)
        {
            if (source == VikingXNAGraphics.Controls.InputDevice.Mouse)
            {
                VikingXNAGraphics.Controls.MouseButton button = (VikingXNAGraphics.Controls.MouseButton)input_state;
                if (button == MouseButton.LEFT)
                {
                    this.StepUpNSections(1);
                    return true;
                }
            }
            else if (source == VikingXNAGraphics.Controls.InputDevice.Pen)
            {
                this.StepUpNSections(1);
                return true;
            }

            return false;
        }

        private void timerTileCacheCheckpoint_Tick(object sender, EventArgs e)
        {
            if (DrawCallSinceTileCacheCheckpoint)
            {
                //This needs to run on the main thread, otherwise we could delete valid requests because
                //a draw call is in process
                //PORT: Global.TileCache.Checkpoint();
                //Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate() { Global.TileViewModelCache.Checkpoint(); }), null);
                //Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate() { Viking.VolumeModel.Global.TileCache.Checkpoint(); }), null); 

                Action TileViewModelCacheCheckpointAction = Global.TileViewModelCache.Checkpoint;
                Action TileCacheCheckpointAction = Viking.VolumeModel.Global.TileCache.Checkpoint;

                System.Threading.Tasks.Task.Run(TileViewModelCacheCheckpointAction);
                System.Threading.Tasks.Task.Run(TileCacheCheckpointAction);

                //TileViewModelCacheCheckpointAction.BeginInvoke(null, null);
                //TileCacheCheckpointAction.BeginInvoke(null, null);

                //Global.TileViewModelCache.Checkpoint();
                //Viking.VolumeModel.Global.TileCache.Checkpoint();

                //DrawCallSinceTileCacheCheckpoint = false;

                Dispatcher.CurrentDispatcher.BeginInvoke(new Action(delegate () { DrawCallSinceTileCacheCheckpoint = false; }), DispatcherPriority.Background, null);
            }
        }


        /// <summary>The crush parameters of the channel on screen, or null when it is not a crushed channel.</summary>
        private CrushInfo? CurrentCrushInfo() =>
            Section?.section is { } section && CurrentChannel is { } channel && section.CrushedChannels.TryGetValue(channel, out CrushInfo? crush)
                ? crush
                : null;

        private CrushContrastWindow? _contrastWindow;

        /// <summary>
        /// Points an open Contrast window at the section and channel now on screen, so it never edits a section that is not shown.
        /// A section whose channel cannot be adjusted leaves the window open with its controls disabled.
        /// </summary>
        private void UpdateContrastWindow()
        {
            if (_contrastWindow is null || Section?.section is not { } section)
                return;

            if (InvokeRequired)
            {
                BeginInvoke(new Action(UpdateContrastWindow));
                return;
            }

            _contrastWindow.ShowSection(CurrentCrushInfo(), State.volume?.Name, section.Number, CurrentChannel);
        }

        private void menuSectionContrast_Click(object sender, EventArgs e)
        {
            // One editor at a time: reopening it replaces the one for the section that was on screen before.
            _contrastWindow?.Close();

            if (CurrentCrushInfo() is not { IsSupported: true } crush)
            {
                MessageBox.Show(this, "The channel on screen is not a quantized channel that Viking can adjust. Pick a quantized channel under Section → Channel, then try again.", "Contrast", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            CrushContrastWindow window = new(crush, State.volume?.Name, Section.section.Number, CurrentChannel, Invalidate,
                this.FindForm()?.Handle ?? IntPtr.Zero);
            window.Closed += (_, _) => { if (ReferenceEquals(_contrastWindow, window)) _contrastWindow = null; };
            _contrastWindow = window;
            window.Show();
        }

        private void menuSection_DropDownOpening(object sender, EventArgs e)
        {
            menuSectionUseSpecific.Checked = State.UseSectionSpecificTransform;
            menuSectionShowSourceMesh.Checked = State.ShowStosSourceMesh;
            menuSectionShowTargetMesh.Checked = State.ShowStosTargetMesh;
            menuSectionShowTileMesh.Checked = State.ShowTileMesh;
            // A greyed-out item says why (Docs RC); a dropdown does not show tooltips for disabled items reliably.
            bool canAdjustContrast = CurrentCrushInfo() is { IsSupported: true };
            menuSectionContrast.Enabled = canAdjustContrast;
            menuSectionContrast.Text = canAdjustContrast ? "Contrast..." : "Contrast (needs a quantized channel)";

            if (State.volume is null)
                return;

            List<ToolStripItem> items = [];

            foreach (string t in Section.TilesetNames)
            {
                ToolStripMenuItem menuItem = new(t, null, OnSectionTilesetClick);
                if (t == CurrentTransform)
                    menuItem.Checked = true;

                items.Add(menuItem);
            }

            foreach (string t in Section.ImagePyramids.Keys.ToArray())
            {
                // With two or more mosaics the item opens a submenu of them; with one or none it is chosen directly.
                ToolStripMenuItem menuItem = Section.PyramidTransformNames.Count < 2 ? new(t, null, OnSectionPyramidClick) : new(t);
                if (t == CurrentTransform)
                    menuItem.Checked = true;

                AddTransformsToSectionChannelPyramidMenuItem(menuItem);
                items.Add(menuItem);
            }

            menuSectionChannel.DropDownItems.Clear();
            menuSectionChannel.DropDownItems.AddRange([.. items]);


        }

        private void AddTransformsToSectionChannelPyramidMenuItem(ToolStripMenuItem menuChannelPyramid)
        {
            //List all of the pyramid transforms available
            if (Section.PyramidTransformNames.Count < 2)
            {
                //There are no options, or only the default.  Do nothing
                return;
            }
            else
            {
                Debug.Assert(menuChannelPyramid != null);
                if (menuChannelPyramid is null)
                    return;

                List<ToolStripItem> items = [];
                items.Clear();
                menuChannelPyramid.DropDownItems.Clear();

                foreach (string t in Section.PyramidTransformNames)
                {
                    ToolStripMenuItem menuItem = new(t, null, OnSectionPyramidTransformClick);
                    if (t == CurrentTransform)
                        menuItem.Checked = true;

                    items.Add(menuItem);
                }

                menuChannelPyramid.DropDownItems.AddRange([.. items]);
            }
        }


        private void OnSectionPyramidTransformClick(object sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem menuItem)
                return;

            //Get the parent menu to find the pyramid name
            ToolStripItem menuSectionPyramid = menuItem.OwnerItem;

            CurrentChannel = menuSectionPyramid.Text;
            CurrentTransform = menuItem.Text;
            UI.State.CurrentMode = menuSectionPyramid.Text;

            this.Refresh();
        }

        /// <summary>Chooses a pyramid that has only its default mosaic (no submenu to pick one from).</summary>
        private void OnSectionPyramidClick(object sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem menuItem)
                return;

            CurrentChannel = menuItem.Text;
            CurrentTransform = Section.PyramidTransformNames.FirstOrDefault() ?? Section.DefaultPyramidTransform;
            UI.State.CurrentMode = menuItem.Text;

            this.Refresh();
        }

        private void OnSectionTilesetClick(object sender, EventArgs e)
        {
            if (sender is not ToolStripMenuItem menuItem)
                return;

            CurrentChannel = menuItem.Text;
            CurrentTransform = menuItem.Text;

            this.Refresh();
        }

        private void useSectionSpecificTransformsToolStripMenuItem_Click(object sender, EventArgs e) => State.UseSectionSpecificTransform = !State.UseSectionSpecificTransform;

        private void menuSectionShowSourceMesh_Click(object sender, EventArgs e) => State.ShowStosSourceMesh = !State.ShowStosSourceMesh;

        private void menuSectionShowTargetMesh_Click(object sender, EventArgs e) => State.ShowStosTargetMesh = !State.ShowStosTargetMesh;

        private async void menuExportFrames_Click(object sender, EventArgs e)
        {
            try
            {
                await ExportFramesFromDialogAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not export frames: " + ex.Message, "Export frames", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task ExportFramesFromDialogAsync()
        {
            using Viking.UI.Forms.FrameCapturesForm form = new();
            DialogResult result = form.ShowDialog();
            if (result == DialogResult.Cancel)
                return;

            //Capture each of the requested frames
            using GenericProgressForm progressForm = new();
            progressForm.Show();

            //Request the UI to capture each frame. Each render switches the viewer to the frame's section; go back to the viewed one after.
            await TaskChaining.RestoreAfterAsync(() => this.Section, s => this.Section = s, async () =>
            {
                for (int i = 0; i < form.Frames.Length; i++)
                {
                    FrameCapture frame = form.Frames[i];
                    int Z = (int)Math.Round(frame.Z);
                    if (State.volume.SectionViewModels.ContainsKey(Z) == false)
                        continue;
                    await this.ExportImage(frame.Filename, frame.Rect, Z, frame.downsample, frame.IncludeOverlay, frame.ScaleBar);
                    progressForm.ShowProgress("Exported frame: " + frame.Filename, (double)i / (double)form.Frames.Length);
                    if (progressForm.DialogResult == DialogResult.Cancel)
                        break;
                }
            });

            progressForm.Close();
        }

        private void menuGoToLocation_Click(object sender, EventArgs e) => ShowGoToLocationForm();

        protected void ShowGoToLocationForm()
        {
            Viking.UI.Forms.GoToLocationForm? form = null;
            try
            {
                form = new GoToLocationForm
                {
                    X = Camera.LookAt.X,
                    Y = Camera.LookAt.Y
                };

                if (Section != null)
                    form.Z = Section.Number;

                form.Downsample = Downsample;

                DialogResult result = form.ShowDialog();
                if (result == DialogResult.Cancel)
                    return;

                GoToLocation(new Vector2(form.X, form.Y), form.Z, form.Downsample);
            }
            finally
            {
                form?.Dispose();
                form = null;
            }
        }

        public void GoToLocation(Vector2 location, int Z) => GoToLocation(location, Z, false, this.Downsample);

        public void GoToLocation(Vector2 location, int Z, double newDownsample) => GoToLocation(location, Z, false, newDownsample);

        public void GoToLocation(Vector2 location, int Z, bool InputInSectionSpace) => GoToLocation(location, Z, InputInSectionSpace, this.Camera.Downsample);

        public void GoToLocation(Vector2 location, int Z, bool InputInSectionSpace, double newDownsample)
        {
            if (InvokeRequired)
            {
                BeginInvoke(new Action(() => GoToLocation(location, Z, InputInSectionSpace, newDownsample)));
                return;
            }

            if (UI.State.volume.SectionViewModels.ContainsKey(Z) == false)
            {
                MessageBox.Show("There is no section # " + Z.ToString() + " in the volume.", "Error", MessageBoxButtons.OK);
                return;
            }

            SectionViewModel newSection = UI.State.volume.SectionViewModels[Z];
            this.Section = newSection;

            if (InputInSectionSpace)
            {
                MappingBase map = this.Section.VolumeViewModel.GetTileMapping(Volume.ActiveVolumeTransform, this.Section.Number, this.CurrentChannel, this.CurrentTransform);
                if (map != null)
                {
                    bool Mapped = map.TrySectionToVolume(new Geometry.Vector2(location.X, location.Y), out Geometry.Vector2 TransformedPoint);

                    if (Mapped)
                    {
                        location.X = (float)TransformedPoint.X;
                        location.Y = (float)TransformedPoint.Y;
                    }
                    else
                    {
                        //MessageBox.Show(this,"The requested point could not be mapped with the current transform.");
                        return;
                    }
                }
            }

            // Downsample first: it changes the shim fade, and LookAt must include the shim that will be showing.
            this.Downsample = (float)newDownsample;
            this.Camera.LookAt = new Vector2(location.X, location.Y) + this.Camera.Shim;
            this.StatusPosition = new Geometry.Vector2(location.X, location.Y);
            this.StatusSection = this.Section.Number;
            this.StatusMagnification = newDownsample;

            // Every jump (Ctrl+G, bookmarks, deep links, link partners, location jumps) ends the chain of linked placements.
            JumpedToLocation?.Invoke(this, EventArgs.Empty);

            //Redraw since we are at a new location
            this.Refresh();
        }

        /// <summary>
        /// Raised after <see cref="GoToLocation(Vector2, int, bool, double)"/> moves the view, whoever asked for the jump.
        /// WebAnnotation forgets the last-edited location on it, so Enter or F3 after a jump never links from a location
        /// placed before it.
        /// </summary>
        public static event EventHandler? JumpedToLocation;

        private void menuCaptureScreen_Click(object sender, EventArgs e) => this.CurrentCommand = new Viking.UI.Commands.ScreenCaptureCommand(this);

        private void menuSetupChannels_Click(object sender, EventArgs e)
        {
            using SetupChannelsForm ChannelSetup = new(this.Section.VolumeViewModel.DefaultChannels, this.Section.VolumeViewModel.ChannelNames);
            if (ChannelSetup.ShowDialog() == DialogResult.OK)
            {
                this.Section.VolumeViewModel.DefaultChannels = ChannelSetup.ChannelInfo;
                this.Invalidate();
            }

        }

        private void OnVolumeTransformClicked(object sender, EventArgs e)
        {
            ToolStripMenuItem? menuItem = sender as ToolStripMenuItem;
            if (menuItem is null)
                return;

            Volume.ActiveVolumeTransform = menuItem.Text.ToLower() == "none" ? null : menuItem.Text;
        }

        private void OnVolumeTransformChanged(object sender, TransformChangedEventArgs e)
        {
            CancelCommandOnTransformChange(e);
            UpdateCorrectionShim();
            this.Invalidate();
        }

        private void OnSectionTransformChanged(object sender, TransformChangedEventArgs e)
        {
            CancelCommandOnTransformChange(e);
            this.Invalidate();
        }

        /// <summary>
        /// A command's points were placed under the old registration, so a transform change ends it as Escape would and
        /// the default command takes over (decision D-CancelCommandOnTransformChange, user, 2026-12-05).
        /// </summary>
        private void CancelCommandOnTransformChange(TransformChangedEventArgs e)
        {
            if (ShouldCancelOnTransformChange(CurrentCommand, e))
            {
                Trace.WriteLine($"Transform changed from '{e.OldTransform}' to '{e.NewTransform}': cancelling {CurrentCommand!.GetType().Name}", "Command");
                CurrentCommand.CancelCommand();
            }
        }

        /// <summary>
        /// True when the transform really changed and a non-default command is still running.
        /// </summary>
        internal static bool ShouldCancelOnTransformChange(Command? current, TransformChangedEventArgs e) =>
            current is not null and not DefaultCommand
            && !current.Deactivated
            && !string.Equals(e.OldTransform, e.NewTransform, StringComparison.Ordinal);

        /// <summary>
        /// Fires for ActiveChannel and ChannelInfoArray, which change only what is drawn, so the command keeps running.
        /// </summary>
        private void OnSectionPropertyChanged(object sender, PropertyChangedEventArgs e)
        {
            System.Diagnostics.Trace.WriteLine($"SectionViewerControl: Property '{e.PropertyName}' changed, invalidating", "SectionViewerControl");
            if (e.PropertyName == nameof(SectionViewModel.ActiveChannel))
                UpdateContrastWindow();

            this.Invalidate();
        }

        private void menuVolume_DropDownOpening(object sender, EventArgs e)
        {
            menuVolumeTransforms.DropDownItems.Clear();

            ToolStripMenuItem menuNoneItem = new("None", null, OnVolumeTransformClicked)
            {
                Checked = string.IsNullOrEmpty(Volume.ActiveVolumeTransform)
            };
            menuVolumeTransforms.DropDownItems.Add(menuNoneItem);

            foreach (string VolumeTransform in Viking.UI.State.volume.TransformNames)
            {
                ToolStripMenuItem menuItem = new(VolumeTransform, null, OnVolumeTransformClicked)
                {
                    Checked = Volume.ActiveVolumeTransform == VolumeTransform
                };
                menuVolumeTransforms.DropDownItems.Add(menuItem);
            }
        }

        private void menuColorizeTiles_Click(object sender, EventArgs e) => menuColorizeTiles.Checked = !menuColorizeTiles.Checked;

        private async void menuExportTiles_Click(object sender, EventArgs e)
        {
            try
            {
                await ExportTilesFromDialogAsync();
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Could not export tiles: " + ex.Message, "Export Tiles", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private async Task ExportTilesFromDialogAsync()
        {
            using TileExportForm exportProperties = new();
            if (exportProperties.ShowDialog() != DialogResult.OK)
            {
                return;
            }

            int FirstExportSection;
            int LastExportSection;

            if (exportProperties.ExportAll)
            {
                FirstExportSection = this.Section.VolumeViewModel.SectionViewModels.First().Key;
                LastExportSection = this.Section.VolumeViewModel.SectionViewModels.Last().Key;
            }
            else
            {
                FirstExportSection = exportProperties.FirstSectionInExport;
                LastExportSection = exportProperties.LastSectionInExport;
            }

            //Owned here, on the UI thread, so it is closed however the export ends
            using GenericProgressForm progressForm = new();
            progressForm.Show();

            //Each tile render switches the viewer to the tile's section. Read and restore the viewed section here, on the UI thread,
            //once every tile has been written or the export failed.
            await TaskChaining.RestoreAfterAsync(() => this.Section, s => this.Section = s,
                () => Task.Run(() => ExportTiles(exportProperties.ExportPath, FirstExportSection, LastExportSection, exportProperties.Downsample, progressForm, CancellationToken.None)));
        }

        private void menuSectionShowTileMesh_Click(object sender, EventArgs e) => State.ShowTileMesh = !State.ShowTileMesh;

        /// <summary>
        /// Clears the volume's image cache on a background task, so Viking stays usable while a large cache is deleted.
        /// The menu item is disabled until it finishes; the status bar says when it starts and when it is done, and a failure
        /// is shown in a message box.
        /// </summary>
        private async void menuClearTextureCache_Click(object sender, EventArgs e)
        {
            string cachePath = State.TextureCachePath;
            menuClearCache.Enabled = false;
            ShowTransientStatus("Clearing image cache...", 600_000);

            try
            {
                await Task.Run(() => State.ClearTextureCache(cachePath)).ConfigureAwait(true);
                if (!IsDisposed)
                    ShowTransientStatus("Image cache cleared.", 8000);
            }
            catch (Exception clearException)
            {
                if (IsDisposed)
                    return;
                ShowTransientStatus("Image cache could not be fully cleared.", 8000);
                MessageBox.Show(this, "An exception occurred deleting the cache at\n" + cachePath + "\nYou may continue to use Viking but cached files may remain intact.\n" + clearException.Message, "Exception clearing cache", MessageBoxButtons.OK);
            }
            finally
            {
                if (!IsDisposed)
                    menuClearCache.Enabled = true;
            }
        }

        private void timerHelpTextChange_Tick(object sender, EventArgs e)
        {
            // The list a click on the bar drops down stays put while it is open
            if (this.commandHelpText is null || this.commandHelpText.IsDropDownOpen)
                return;

            this.commandHelpText.ShowNext();
        }

        private void menuShowCommandHelp_Click(object sender, EventArgs e)
        {
            // The setting says whether the bar is wanted; it stays hidden while the help window is open
            bool show = !Viking.Properties.Settings.Default.ShowCommandHelp;
            menuShowCommandHelp.Checked = show;
            Viking.Properties.Settings.Default.ShowCommandHelp = show;
            Viking.Properties.Settings.Default.Save();
            ShowHelpBarIfWanted();
        }

        #region Section Number Overlay

        /// <summary>
        /// Initialize the section number overlay with settings and callbacks
        /// </summary>
        private void InitializeSectionNumberOverlay()
        {
            bool imageStack = OpenVolumeIsImageStack();
            bool enabled = SectionNumberOverlayEnabledSetting(imageStack);
            Trace.WriteLine($"Section number overlay {(enabled ? "shown" : "hidden")}: the volume is {(imageStack ? "a plain image stack (no slice-to-volume transforms, no annotation database)" : "aligned or annotated")}");

            sectionNumberOverlay = new SectionNumberOverlayView
            {
                Enabled = enabled,
                SectionsAboveBelow = Viking.Properties.Settings.Default.SectionNumberOverlayCount,
                Edge = ParseOverlayEdge(Viking.Properties.Settings.Default.SectionNumberOverlayEdge),
                Opacity = Viking.Properties.Settings.Default.SectionNumberOverlayOpacity,
                MinOpacityForNonCenterSections = Viking.Properties.Settings.Default.SectionNumberOverlayMinOpacityNonCenter,
                CenterMagnification = Viking.Properties.Settings.Default.SectionNumberOverlayCenterMagnification,
                SectionExistsFunc = SectionExistsInVolume,
                HasTransformsFunc = VolumeHasTransforms,
                // PID parameters
                /*
                PidProportionalGain = Viking.Properties.Settings.Default.SectionNumberOverlayPidProportionalGain,
                PidDerivativeGain = Viking.Properties.Settings.Default.SectionNumberOverlayPidDerivativeGain,
                PidIntegralGain = Viking.Properties.Settings.Default.SectionNumberOverlayPidIntegralGain,
                PidVelocityThresholdScreenHeights = Viking.Properties.Settings.Default.SectionNumberOverlayPidVelocityThreshold,
                PidPositionThresholdScreenHeights = Viking.Properties.Settings.Default.SectionNumberOverlayPidPositionThreshold
                */
            };

            // Configure the acceleration from settings (in screen-height units)
            //sectionNumberOverlay.AccelerationInScreenHeights = Viking.Properties.Settings.Default.SectionNumberOverlayAcceleration;

            // Update min/max section numbers from volume if available
            if (State.volume != null)
            {
                var sections = State.volume.SectionViewModels;
                if (sections.Count > 0)
                {
                    sectionNumberOverlay.MinSectionNumber = sections.Keys.Min();
                    sectionNumberOverlay.MaxSectionNumber = sections.Keys.Max();
                }
            }

            // Initialize with current section if available
            if (Section != null)
            {
                sectionNumberOverlay.Initialize(Section.Number);
            }
        }

        /// <summary>
        /// True for a plain image stack: a volume with no slice-to-volume transforms and no annotation database
        /// (<see cref="AnnotationEndpointConfig.IsConfigured"/>). The section number overlay has a separate on/off setting
        /// for these (<see cref="SectionNumberOverlayEnabledSetting"/>), off until the user turns it on.
        /// </summary>
        private static bool OpenVolumeIsImageStack() =>
            State.volume is not null &&
            State.volume.TransformNames.Length == 0 &&
            !AnnotationEndpointConfig.IsConfigured(State.volume.VolumeElement);

        /// <summary>
        /// The saved on/off setting of the section number overlay for the open volume's kind: <c>SectionNumberOverlayEnabledImageStacks</c>
        /// for a plain image stack, <c>SectionNumberOverlayEnabled</c> otherwise. Each keeps its default until the user saves it.
        /// </summary>
        private static bool SectionNumberOverlayEnabledSetting(bool imageStack) => imageStack
            ? Viking.Properties.Settings.Default.SectionNumberOverlayEnabledImageStacks
            : Viking.Properties.Settings.Default.SectionNumberOverlayEnabled;

        /// <summary>
        /// Update the section number overlay when section changes
        /// </summary>
        private void UpdateSectionNumberOverlay()
        {
            if (sectionNumberOverlay == null || Section == null)
                return;

            // Update min/max section numbers from volume
            if (State.volume != null)
            {
                var sections = State.volume.SectionViewModels;
                if (sections.Count > 0)
                {
                    sectionNumberOverlay.MinSectionNumber = sections.Keys.Min();
                    sectionNumberOverlay.MaxSectionNumber = sections.Keys.Max();
                }
            }

            // Update the current section (triggers animation)
            sectionNumberOverlay.SetCurrentSection(Section.Number);
        }

        /// <summary>
        /// Draw the section number overlay
        /// </summary>
        private void DrawSectionNumberOverlay(GraphicsDevice graphicsDevice, Scene scene)
        {
            if (spriteBatch == null || fontArial == null || !SectionNumberOverlayShown())
                return;

            // Draw the overlay (animation uses precomputed trajectory sampled in Draw)
            sectionNumberOverlay.Draw(
                spriteBatch,
                fontArial,
                graphicsDevice.Viewport.Width,
                graphicsDevice.Viewport.Height
            );
        }

        /// <summary>
        /// True when the section number overlay is enabled and the volume has more than one section to show.
        /// </summary>
        private bool SectionNumberOverlayShown() =>
            sectionNumberOverlay is not null && sectionNumberOverlay.Enabled &&
            State.volume is not null && State.volume.SectionViewModels.Count > 1;

        /// <summary>
        /// Pointer ID of a pen that touched down on the section number overlay. Its pointer messages are kept from
        /// <see cref="penEventManager"/> until it lifts, so the tap does not also start a pen command's stroke.
        /// </summary>
        private uint? _sectionNumberOverlayPenPointerId;

        /// <summary>
        /// A pen tap on the section number overlay shows the tapped section; a tapped number missing from the volume
        /// goes to the next existing section in the direction of the tap (<see cref="SectionStepper.Target"/>). Ignored
        /// while the current command is drawing with the pen (<see cref="Commands.Command.IsPenDrawing"/>).
        /// Called from <see cref="WndProc"/> before pen messages reach <see cref="penEventManager"/>.
        /// </summary>
        /// <returns>True when the message belongs to such a tap and must not be processed further.</returns>
        private bool HandleSectionNumberOverlayPen(ref Message msg)
        {
            if (msg.Msg != WinMsgInput.WM_POINTERDOWN && msg.Msg != WinMsgInput.WM_POINTERUPDATE && msg.Msg != WinMsgInput.WM_POINTERUP)
                return false;

            PointerMessageData pointer = new(msg);
            if (msg.Msg != WinMsgInput.WM_POINTERDOWN)
            {
                if (_sectionNumberOverlayPenPointerId != pointer.PointerID)
                    return false;

                if (msg.Msg == WinMsgInput.WM_POINTERUP)
                {
                    _sectionNumberOverlayPenPointerId = null;
                    return true;
                }

                if (pointer.Flags.InContact)
                    return true;

                // The up was lost and the pen hovers again: let its messages through
                _sectionNumberOverlayPenPointerId = null;
                return false;
            }

            _sectionNumberOverlayPenPointerId = null;
            if (Section is null || !SectionNumberOverlayShown())
                return false;

            // Lifting the pen only pauses a pen command's stroke, so a touch on the overlay while one draws belongs to it
            if (CurrentCommand?.IsPenDrawing == true)
                return false;

            if (!WinMsgInput.GetPointerType(pointer.PointerID, out PointerType type) || type != PointerType.Pen)
                return false;

            System.Drawing.Point client = PointToClient(new System.Drawing.Point(pointer.X, pointer.Y));
            int? tapped = sectionNumberOverlay!.HitTestSection(client.X, client.Y);
            if (tapped is null)
                return false;

            _sectionNumberOverlayPenPointerId = pointer.PointerID;
            StepNSections(tapped.Value - Section.Number);
            return true;
        }

        /// <summary>
        /// Check if a section number exists in the volume
        /// </summary>
        private bool SectionExistsInVolume(int sectionNumber)
        {
            if (State.volume == null)
                return true;

            return State.volume.SectionViewModels.ContainsKey(sectionNumber);
        }

        /// <summary>
        /// Check if the volume has slice-to-slice transforms
        /// </summary>
        private bool VolumeHasTransforms()
        { 
            // Check if any section has an active tile transform
            if (State.volume == null)
                return false;

            if(!string.IsNullOrEmpty(State.volume.DefaultVolumeTransform))
                return true; 

            // If UseSectionSpecificTransform is enabled, transforms exist
            if (!string.IsNullOrEmpty(State.volume.ActiveVolumeTransform))
                return true;
             
            return false;
        }

        /// <summary>
        /// Parse the overlay edge setting string to enum
        /// </summary>
        private static OverlayEdge ParseOverlayEdge(string edge)
        {
            if (string.Equals(edge, "Right", StringComparison.OrdinalIgnoreCase))
                return OverlayEdge.Right;
            return OverlayEdge.Left;
        }

        /// <summary>
        /// Static reference to the viewer preferences dialog (modeless)
        /// </summary>
        private static Viking.UI.WPF.Forms.ViewerPreferencesDialog? _viewerPreferencesDialog;

        /// <summary>
        /// Open the Viewer Preferences dialog
        /// </summary>
        /// <summary>File menu: Export settings... and Import settings..., to carry Viking to another computer (q000966).</summary>
        private System.Windows.Forms.ToolStripMenuItem CreateFileMenu()
        {
            System.Windows.Forms.ToolStripMenuItem file = new("File") { Name = "menuFile" };
            file.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("Export settings...", null, (_, _) => ExportSettings())
            {
                ToolTipText = "Save preferences, bookmarks, section references and contrast settings to one .zip file"
            });
            file.DropDownItems.Add(new System.Windows.Forms.ToolStripMenuItem("Import settings...", null, (_, _) => ImportSettings())
            {
                ToolTipText = "Replace preferences, bookmarks, section references and contrast settings from an exported .zip, then restart Viking"
            });
            return file;
        }

        private void ExportSettings()
        {
            using System.Windows.Forms.SaveFileDialog dialog = new()
            {
                Title = "Export Viking settings",
                Filter = "Viking settings (*.zip)|*.zip",
                FileName = $"Viking settings {DateTime.Now:yyyy-MM-dd}.zip",
                OverwritePrompt = true
            };
            if (dialog.ShowDialog(this) != System.Windows.Forms.DialogResult.OK)
                return;

            try
            {
                SettingsArchive.Export(dialog.FileName, SettingsArchive.LoadedSettings(), UserDataPaths.Root, System.Windows.Forms.Application.ProductVersion);
                Trace.WriteLine($"Exported settings to {dialog.FileName}", "Viking");
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException)
            {
                System.Windows.Forms.MessageBox.Show(this, "Viking could not export its settings: " + ex.Message, "Export settings",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            }
        }

        private void ImportSettings()
        {
            using System.Windows.Forms.OpenFileDialog dialog = new()
            {
                Title = "Import Viking settings",
                Filter = "Viking settings (*.zip)|*.zip"
            };
            if (dialog.ShowDialog(this) != System.Windows.Forms.DialogResult.OK)
                return;

            bool importing = false;
            try
            {
                SettingsArchive.Manifest manifest = SettingsArchive.ReadManifest(dialog.FileName);
                string from = manifest.Viking is null ? "" : $" by Viking {manifest.Viking}";
                if (System.Windows.Forms.MessageBox.Show(this,
                        $"Replace your preferences, bookmarks, section references and contrast settings with the ones exported{from} on " +
                        $"{manifest.Exported.ToLocalTime():g}?\n\nBookmarks of the same volume are replaced, not merged. Viking restarts afterwards.",
                        "Import settings", System.Windows.Forms.MessageBoxButtons.YesNo, System.Windows.Forms.MessageBoxIcon.Question)
                    != System.Windows.Forms.DialogResult.Yes)
                    return;

                importing = true;
                SettingsArchive.ImportResult result = SettingsArchive.Import(dialog.FileName, SettingsArchive.LoadedSettings(), UserDataPaths.Root);
                Trace.WriteLine($"Imported settings from {dialog.FileName}: {result.SettingsApplied} settings, {result.SettingsSkipped} skipped, {result.UserFiles} files", "Viking");
                System.Windows.Forms.Application.Restart();
            }
            catch (Exception ex) when (ex is System.IO.IOException || ex is UnauthorizedAccessException || ex is Newtonsoft.Json.JsonException
                                       || ex is System.IO.InvalidDataException) // not a zip, or a newer archive format
            {
                System.Windows.Forms.MessageBox.Show(this, $"Viking could not import the settings from {dialog.FileName}: {ex.Message}\n\n" +
                    (importing ? "Some settings may already be imported. Restart Viking to use them, or import the file again."
                               : "Nothing was changed; your current settings stay in use."), "Import settings",
                    System.Windows.Forms.MessageBoxButtons.OK, System.Windows.Forms.MessageBoxIcon.Error);
            }
        }

        private void menuViewerPreferences_Click(object sender, EventArgs e)
        {
            // If dialog already exists and is open, just focus it
            if (_viewerPreferencesDialog != null && !_viewerPreferencesDialog.IsClosed)
            {
                _viewerPreferencesDialog.Focus();
                return;
            }

            // Create ViewModel and load current settings. The overlay checkbox edits the on/off setting of the open volume's kind.
            bool imageStack = OpenVolumeIsImageStack();
            var viewModel = new Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel { OpenVolumeIsImageStack = imageStack };
            viewModel.LoadCurrentSettings(
                SectionNumberOverlayEnabledSetting(imageStack),
                Viking.Properties.Settings.Default.SectionNumberOverlayCount,
                Viking.Properties.Settings.Default.SectionNumberOverlayAcceleration,
                Viking.Properties.Settings.Default.SectionNumberOverlayEdge,
                Viking.Properties.Settings.Default.SectionNumberOverlayOpacity,
                Viking.Properties.Settings.Default.SectionNumberOverlayMinOpacityNonCenter,
                Viking.Properties.Settings.Default.SectionNumberOverlayCenterMagnification,
                Viking.Properties.Settings.Default.SectionNumberOverlayPidProportionalGain,
                Viking.Properties.Settings.Default.SectionNumberOverlayPidDerivativeGain,
                Viking.Properties.Settings.Default.SectionNumberOverlayPidIntegralGain,
                Viking.Properties.Settings.Default.SectionNumberOverlayPidVelocityThreshold,
                Viking.Properties.Settings.Default.SectionNumberOverlayPidPositionThreshold,
                Viking.Properties.Settings.Default.TextureLoadingWindow,
                Viking.Properties.Settings.Default.MinTexturesToLoadFromQueue,
                Viking.Properties.Settings.Default.VisibleTileSortIntervalMs,
                Viking.Properties.Settings.Default.MaxConcurrentTextureRequests,
                Viking.Properties.Settings.Default.LoadAdjacentSectionTextures
            );

            // Wire up real-time preview for settings changes
            viewModel.SectionNumberOverlaySettingsChanged += () =>
            {
                ApplySectionNumberOverlaySettings(viewModel);
            };
            // Also runs on Cancel and Reset: both raise PropertyChanged for every property.
            viewModel.PropertyChanged += (_, e) => ApplyTextureLoadingSettings(viewModel, e.PropertyName);

            _viewerPreferencesDialog = new Viking.UI.WPF.Forms.ViewerPreferencesDialog(viewModel);

            // Wire up event handlers to save settings
            _viewerPreferencesDialog.ApplyClicked += (s, args) => SaveViewerPreferencesFromViewModel(viewModel);
            _viewerPreferencesDialog.OkClicked += (s, args) => SaveViewerPreferencesFromViewModel(viewModel);
            // Cancel has already reverted the view model; push those values back over the live preview.
            _viewerPreferencesDialog.CancelClicked += (s, args) => ApplySectionNumberOverlaySettings(viewModel);

            // Modeless, and given the keyboard: a plain Show() from the Forms loop gets no typed digits or arrow keys
            Viking.UI.WPF.Forms.ModelessWindow.ShowFromWinForms(_viewerPreferencesDialog);
        }

        /// <summary>
        /// Apply section number overlay settings from viewmodel for real-time preview
        /// </summary>
        private void ApplySectionNumberOverlaySettings(Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel viewModel)
        {
            if (sectionNumberOverlay == null)
                return;

            sectionNumberOverlay.Enabled = viewModel.SectionNumberOverlayEnabled;
            sectionNumberOverlay.SectionsAboveBelow = viewModel.SectionNumberOverlayCount;
            sectionNumberOverlay.AccelerationInScreenHeights = viewModel.SectionNumberOverlayAcceleration;
            sectionNumberOverlay.Edge = ParseOverlayEdge(viewModel.SectionNumberOverlayEdge);
            sectionNumberOverlay.Opacity = viewModel.SectionNumberOverlayOpacity;
            sectionNumberOverlay.MinOpacityForNonCenterSections = viewModel.SectionNumberOverlayMinOpacityNonCenter;
            sectionNumberOverlay.CenterMagnification = viewModel.SectionNumberOverlayCenterMagnification;
            
            // PID parameters
            sectionNumberOverlay.PidProportionalGain = viewModel.PidProportionalGain;
            sectionNumberOverlay.PidDerivativeGain = viewModel.PidDerivativeGain;
            sectionNumberOverlay.PidIntegralGain = viewModel.PidIntegralGain;
            sectionNumberOverlay.PidVelocityThresholdScreenHeights = viewModel.PidVelocityThreshold;
            sectionNumberOverlay.PidPositionThresholdScreenHeights = viewModel.PidPositionThreshold;

            this.Invalidate();
        }

        /// <summary>
        /// Copies the texture-loading settings that are read when used into the (unsaved) settings, so they apply while
        /// the dialog is open; Apply/OK saves them. Called per changed property, and with an empty name when the view
        /// model is reverted or reset. MaxConcurrentTextureRequests waits for Apply: each change replaces the request
        /// throttle, so changing it per slider step would let requests already running overshoot the new limit.
        /// </summary>
        private static void ApplyTextureLoadingSettings(Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel viewModel, string? propertyName)
        {
            bool all = string.IsNullOrEmpty(propertyName);
            var settings = Viking.Properties.Settings.Default;

            if (all || propertyName == nameof(viewModel.TextureLoadingWindow))
                settings.TextureLoadingWindow = viewModel.TextureLoadingWindow;
            if (all || propertyName == nameof(viewModel.MinTexturesToLoadFromQueue))
                settings.MinTexturesToLoadFromQueue = viewModel.MinTexturesToLoadFromQueue;
            if (all || propertyName == nameof(viewModel.LoadAdjacentSectionTextures))
                settings.LoadAdjacentSectionTextures = viewModel.LoadAdjacentSectionTextures;
            if (all || propertyName == nameof(viewModel.VisibleTileSortIntervalMs))
            {
                settings.VisibleTileSortIntervalMs = viewModel.VisibleTileSortIntervalMs;
                Viking.PendingTextureQueue.UpdateSortInterval(viewModel.VisibleTileSortIntervalMs);
            }
        }

        /// <summary>
        /// Save viewer preferences from viewmodel to settings. The overlay's on/off checkbox is saved to the setting of the open
        /// volume's kind (<see cref="SectionNumberOverlayEnabledSetting"/>); the other kind's setting is left alone.
        /// </summary>
        private static void SaveViewerPreferencesFromViewModel(Viking.UI.WPF.Forms.ViewerPreferencesDialogViewModel viewModel)
        {
            if (viewModel.OpenVolumeIsImageStack)
                Viking.Properties.Settings.Default.SectionNumberOverlayEnabledImageStacks = viewModel.SectionNumberOverlayEnabled;
            else
                Viking.Properties.Settings.Default.SectionNumberOverlayEnabled = viewModel.SectionNumberOverlayEnabled;

            Viking.Properties.Settings.Default.SectionNumberOverlayCount = viewModel.SectionNumberOverlayCount;
            Viking.Properties.Settings.Default.SectionNumberOverlayAcceleration = viewModel.SectionNumberOverlayAcceleration;
            Viking.Properties.Settings.Default.SectionNumberOverlayEdge = viewModel.SectionNumberOverlayEdge;
            Viking.Properties.Settings.Default.SectionNumberOverlayOpacity = viewModel.SectionNumberOverlayOpacity;
            Viking.Properties.Settings.Default.SectionNumberOverlayMinOpacityNonCenter = viewModel.SectionNumberOverlayMinOpacityNonCenter;
            Viking.Properties.Settings.Default.SectionNumberOverlayCenterMagnification = viewModel.SectionNumberOverlayCenterMagnification;
            Viking.Properties.Settings.Default.SectionNumberOverlayPidProportionalGain = viewModel.PidProportionalGain;
            Viking.Properties.Settings.Default.SectionNumberOverlayPidDerivativeGain = viewModel.PidDerivativeGain;
            Viking.Properties.Settings.Default.SectionNumberOverlayPidIntegralGain = viewModel.PidIntegralGain;
            Viking.Properties.Settings.Default.SectionNumberOverlayPidVelocityThreshold = viewModel.PidVelocityThreshold;
            Viking.Properties.Settings.Default.SectionNumberOverlayPidPositionThreshold = viewModel.PidPositionThreshold;
            Viking.Properties.Settings.Default.TextureLoadingWindow = viewModel.TextureLoadingWindow;
            Viking.Properties.Settings.Default.MinTexturesToLoadFromQueue = viewModel.MinTexturesToLoadFromQueue;
            Viking.Properties.Settings.Default.VisibleTileSortIntervalMs = viewModel.VisibleTileSortIntervalMs;
            Viking.Properties.Settings.Default.MaxConcurrentTextureRequests = viewModel.MaxConcurrentTextureRequests;
            Viking.Properties.Settings.Default.LoadAdjacentSectionTextures = viewModel.LoadAdjacentSectionTextures;
            Viking.Properties.Settings.Default.Save();
            Viking.PendingTextureQueue.UpdateSortInterval(viewModel.VisibleTileSortIntervalMs);
            Viking.TextureReaderV2.ApplyMaxConcurrentRequestPreference(
                viewModel.MaxConcurrentTextureRequests,
                UI.State.volume?.DefaultTileWidth);
        }

        #endregion
    }
}
