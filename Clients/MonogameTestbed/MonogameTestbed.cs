using Geometry;
using Rectangle = Geometry.Rectangle;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using RoundCurve;
using RoundLineCode;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using VikingXNA;
using VikingXNAGraphics;
using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace MonogameTestbed
{ 
    enum TestMode
    {
        TEXT,
        LABELED_RECTANGLES,
        CURVE_LABEL,
        CURVE,
        CURVE_SIMPLIFICATION,
        LINESTYLES,
        CURVESTYLES,
        CLOSEDCURVE,
        POLYGON2D,
        POLYGONINTERSECTION,
        MESH,
        GEOMETRY,
        MORPHOLOGY,
        TRIANGLEALGORITHM,
        BRANCHPORT,
        POLYWRAPPING,
        BRANCHASSIGNMENT,
        DELAUNAY2D,
        DELAUNAY3D,
        BAJAJTEST,
        CONSTRAINEDDELAUNAY2D
    };

    /// <summary>
    /// This is the main type for your game.
    /// </summary>
    public partial class MonoTestbed : Game, IRenderInfo, IMeshDrawHost
    {
        readonly GraphicsDeviceManager graphics;
        public SpriteBatch spriteBatch;

        public RoundLineManager lineManager = new();
        public CurveManager curveManager = new();
        public VikingXNA.Scene Scene;
        public VikingXNA.Camera Camera;
        public SpriteFont fontArial;
        public BasicEffect basicEffect;
        public OverlayShaderEffect overlayEffect;
        readonly CurveTest curveTest = new();
        readonly CurveViewTest curveViewTest = new();
        readonly LabelViewsTest labelTest = new();
        readonly LineViewStylesTest lineStyleTest = new();
        readonly CurveViewStylesTest curveStyleTest = new();
        readonly CurveSimplificationTest curveSimplificationTest = new();
        readonly ClosedCurveViewTest closedCurveTest = new();
        readonly Polygon2DTest polygon2DTest = new();
        readonly MeshTest meshTest = new MeshTest();
        readonly GeometryTest geometryTest = new();
        readonly MorphologyTest morphologyTest = new MorphologyTest();
        readonly TriangleAlgorithmTest triangleTest = new TriangleAlgorithmTest();
        readonly BranchPointTest branchTest = new();
        readonly BranchAssignmentTest brachAssignmentTest = new();
        readonly Delaunay2DTest delaunay2DTest = new();
        readonly Delaunay3DTest delaunay3DTest = new();
        readonly BajajAssignmentTest bajajTest = new();
        readonly VikingDelaunay2DTest constrainedDelaunay2DTest = new();
        readonly PolygonIntersectionTest polygonIntersectionTest = new();
        readonly LabeledRectangleTests labeledRectangleTests = new();
        readonly PolywrappingTest polywrappingTest = new();
        readonly SortedDictionary<TestMode, IGraphicsTest> listTests = [];

        /// <summary>
        /// Test to run at startup
        /// </summary>
        private TestMode Mode = TestMode.BAJAJTEST;

        private readonly object _initLock = new();
        private readonly HashSet<TestMode> _initStartedModes = [];
        private readonly HashSet<TestMode> _initFailedModes = [];

        TestbedMenuBar _menuBar;
        //Quiet (-q) means "quit when the run finishes"; it must not hide the interactive menu.  Screenshots still
        //suppress it so capture PNGs are not stamped with File/Test/View/Help.
        bool MenuEnabled => Program.options?.Screenshots != true;

        /// <summary>
        /// BAJAJTEST owns its own multi-shot dump. Every other mode dumps one framed view from the host loop.
        /// </summary>
        bool HostOwnsScreenshots =>
            Program.options?.Screenshots == true
            && Mode is not TestMode.BAJAJTEST;

        int _hostScreenshotWarmupFrames;
        bool _hostScreenshotDone;
        bool _hostScreenshotCapturing;

        /// <summary>
        /// Viewport height at which screen-space HUD text and the menu bar draw at their base size. Taller
        /// back buffers (maximised on a 4K display) scale up from here so the text stays legible.
        /// </summary>
        internal const float HudReferenceHeight = 1200f;

        /// <summary>
        /// Uniform factor for pixel-sized HUD elements; never shrinks below 1 so small windows keep the base size.
        /// </summary>
        internal static float HudSizeFactorFor(int viewportHeight) => Math.Max(1f, viewportHeight / HudReferenceHeight);

        /// <summary>
        /// Pixels the menu strip occupies along the top of the viewport, or 0 when the menu is disabled.
        /// Tests that draw screen-space HUD text start below this so the menu does not cover their first line.
        /// </summary>
        internal int MenuBarHeight => MenuEnabled && _menuBar != null ? _menuBar.Height : 0;

        LabelView testLabel = null;

        /// <summary>1x1 white texture for drawing solid color swatches in the legend HUD.</summary>
        private Texture2D _whitePixel = null;

        /// <summary>Shared host rasterizer (CullMode.None); allocated once instead of every Draw.</summary>
        private RasterizerState _noCullRasterizer;

        TestMode _legendCacheMode;
        float _legendCacheWrapWidth = float.NaN;
        float _legendCacheHudScale = float.NaN;
        string _legendCacheDescription;
        string _legendCacheActiveView;
        IReadOnlyList<LegendEntry> _legendCacheEntriesSource;
        List<string> _legendCacheDescriptionLines = [];
        List<string> _legendCacheActiveViewLines = [];

        /// <summary>
        /// 1x1 white texture tests can stretch into solid rectangles (crosshairs, bars) via SpriteBatch.
        /// Null until LoadContent runs.
        /// </summary>
        internal Texture2D WhitePixel => _whitePixel;

        public static uint NumCurveInterpolations = 10;

        /// <summary>
        /// Default scene clear: dark grey at 64/256 per channel.
        /// </summary>
        public static readonly Color DefaultBackground = new Color(64f / 256f, 64f / 256f, 64f / 256f);

        GraphicsDevice IPrimitiveRenderInfo.device => this.GraphicsDevice;

        BasicEffect IPrimitiveRenderInfo.basicEffect => this.basicEffect;

        OverlayShaderEffect IPrimitiveRenderInfo.overlayEffect => this.overlayEffect;

        SpriteBatch ILabelRenderInfo.spriteBatch => this.spriteBatch;

        SpriteFont ILabelRenderInfo.font => this.fontArial;

        VikingXNA.Scene IMeshDrawHost.Scene => Scene;
        BasicEffect IMeshDrawHost.basicEffect => basicEffect;
        RoundLineManager IMeshDrawHost.lineManager => lineManager;
        CurveManager IMeshDrawHost.curveManager => curveManager;
        SpriteBatch IMeshDrawHost.spriteBatch => spriteBatch;
        SpriteFont IMeshDrawHost.fontArial => fontArial;
        int IMeshDrawHost.MenuBarHeight => MenuBarHeight;
        Texture2D IMeshDrawHost.WhitePixel => WhitePixel;

        private const int desired_screen_width = 1600;
        private const int desired_screen_height = 1200;

        public MonoTestbed()
        {
            SqlServerTypesLoader.Loader.LoadNativeAssemblies(AppDomain.CurrentDomain.BaseDirectory);

            // Preload MonoGame native DLLs for Visual Studio debugger
            LoadMonoGameNativeLibraries();

            graphics = new GraphicsDeviceManager(this)
            {
                GraphicsProfile = GraphicsProfile.HiDef
            };

            if (Program.options?.Screenshots == true)
                ConfigureExportFullscreen();

            VikingXNAGraphics.Global.Content = this.Content;
            graphics.PreparingDeviceSettings += graphics_PreparingDeviceSettings;
            Content.RootDirectory = "Content";

            if (Program.options?.StartupTestMode is TestMode startup)
                Mode = startup;
        }

        private static void LoadMonoGameNativeLibraries()
        {
            try
            {
                string baseDir = AppDomain.CurrentDomain.BaseDirectory;
                string sdl2Path = System.IO.Path.Combine(baseDir, "SDL2.dll");
                string openalPath = System.IO.Path.Combine(baseDir, "openal.dll");

                if (System.IO.File.Exists(sdl2Path))
                {
                    System.Runtime.InteropServices.NativeLibrary.Load(sdl2Path);
                }

                if (System.IO.File.Exists(openalPath))
                {
                    System.Runtime.InteropServices.NativeLibrary.Load(openalPath);
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"Warning: Could not preload MonoGame native libraries: {ex.Message}");
            }
        }

        private void graphics_PreparingDeviceSettings(object sender, PreparingDeviceSettingsEventArgs e)
        {
            if (Program.options?.Screenshots != true)
            {
                graphics.PreferredBackBufferWidth = ScaleForDisplayDpi(desired_screen_width);
                graphics.PreferredBackBufferHeight = ScaleForDisplayDpi(desired_screen_height);
            }
            graphics.PreferMultiSampling = true;
            graphics.GraphicsProfile = GraphicsProfile.HiDef;
            graphics.SynchronizeWithVerticalRetrace = true;
            graphics.PreferredDepthStencilFormat = DepthFormat.Depth24Stencil8;
            e.GraphicsDeviceInformation.PresentationParameters.MultiSampleCount = 16;
        }

        /// <summary>
        /// Allows the game to perform any initialization it needs to before starting to run.
        /// This is where it can query for any required services and load any non-graphic
        /// related content.  Calling base.Initialize will enumerate through any components
        /// and initialize them as well.
        /// </summary>
        protected override void Initialize()
        {
            // TODO: Add your initialization logic here

            base.Initialize();

            Window.AllowUserResizing = true;
            this.Window.Title = WindowTitleForMode(Mode);
            this.Window.AllowUserResizing = true;
            if (Program.options?.Screenshots == true)
                EnsureExportFullscreen();
            else
                PositionWindowFullyOnScreen();

            this.IsMouseVisible = true;

            // Initialize GPU synchronization after the window and graphics device are set up
            GpuSynchronizationManager.Initialize();
        }

        /// <summary>
        /// Window caption is the testbed name plus the active <see cref="TestMode"/> (BAJAJTEST, …),
        /// not the IGraphicsTest class name. Called from Initialize and each Update so keyboard mode switches stay in sync.
        /// </summary>
        static string WindowTitleForMode(TestMode mode, string status = null)
        {
            string title = $"Monogame testbed - {mode}";
            return string.IsNullOrEmpty(status) ? title : title + status;
        }

        /// <summary>
        /// LoadContent will be called once per game and is the place to load
        /// all of your content.
        /// </summary>
        protected override void LoadContent()
        {
            // Create a new SpriteBatch, which can be used to draw textures.
            spriteBatch = new SpriteBatch(GraphicsDevice);

            // 1x1 white texture used to draw solid color swatches in the legend HUD.
            _whitePixel = new Texture2D(GraphicsDevice, 1, 1);
            _whitePixel.SetData([Color.White]);

            fontArial = Content.Load<SpriteFont>("Arial");

            //Load the default font
            var fontData = DeviceFontStore.GetOrCreateForDevice(GraphicsDevice, Content);

            Camera = new VikingXNA.Camera { Downsample = 0.5, LookAt = new Vector2(0, 0) };
            Scene = new VikingXNA.Scene(graphics.GraphicsDevice.Viewport, Camera);

            lineManager.Init(GraphicsDevice, Content);
            curveManager.Init(GraphicsDevice, Content);

            _noCullRasterizer = new RasterizerState
            {
                CullMode = CullMode.None
            };
            //state.FillMode = FillMode.WireFrame;

            GraphicsDevice.RasterizerState = _noCullRasterizer;

            InitializeEffects();

            listTests.Add(TestMode.TEXT, labelTest);
            listTests.Add(TestMode.LABELED_RECTANGLES, labeledRectangleTests);
            listTests.Add(TestMode.CURVE, curveTest);
            listTests.Add(TestMode.CURVE_LABEL, curveViewTest);
            listTests.Add(TestMode.CURVE_SIMPLIFICATION, curveSimplificationTest);
            listTests.Add(TestMode.LINESTYLES, lineStyleTest);
            listTests.Add(TestMode.CURVESTYLES, curveStyleTest);
            listTests.Add(TestMode.CLOSEDCURVE, closedCurveTest);
            listTests.Add(TestMode.POLYGON2D, polygon2DTest);
            listTests.Add(TestMode.MESH, meshTest);
            listTests.Add(TestMode.POLYWRAPPING, polywrappingTest);
            listTests.Add(TestMode.GEOMETRY, geometryTest);
            listTests.Add(TestMode.MORPHOLOGY, morphologyTest);
            listTests.Add(TestMode.TRIANGLEALGORITHM, triangleTest);
            listTests.Add(TestMode.BRANCHPORT, branchTest);
            listTests.Add(TestMode.BRANCHASSIGNMENT, brachAssignmentTest);
            listTests.Add(TestMode.DELAUNAY2D, delaunay2DTest);
            listTests.Add(TestMode.DELAUNAY3D, delaunay3DTest);
            listTests.Add(TestMode.BAJAJTEST, bajajTest);
            listTests.Add(TestMode.CONSTRAINEDDELAUNAY2D, constrainedDelaunay2DTest);
            listTests.Add(TestMode.POLYGONINTERSECTION, polygonIntersectionTest);

            if (MenuEnabled)
                _menuBar = new TestbedMenuBar(this);
        }

        /// <summary>
        /// Initializes the basic effect (parameter setting and technique selection)
        /// used for the 3D model.
        /// </summary>
        private void InitializeEffects()
        {
            basicEffect = new BasicEffect(this.GraphicsDevice)
            {
                //   basicEffect.DiffuseColor = new Vector3(0.1f, 0.1f, 0.1f);
                //   basicEffect.SpecularColor = new Vector3(0.25f, 0.25f, 0.25f);
                //   basicEffect.SpecularPower = 5.0f;
                AmbientLightColor = new Vector3(1f, 1f, 1f)
            };
            /*
            basicEffect.Projection = projectionMatrix;
            basicEffect.World = worldMatrix;
            basicEffect.View = camera.View;
            basicEffect.Projection = projectionMatrix;
            */

            Matrix WorldViewProj = Scene.WorldViewProj;

            PolygonOverlayEffect polyEffect = DeviceEffectsStore<PolygonOverlayEffect>.GetOrCreateForDevice(this.GraphicsDevice, Content);
            polyEffect.WorldViewProjMatrix = WorldViewProj;

            this.overlayEffect = DeviceEffectsStore<OverlayShaderEffect>.GetOrCreateForDevice(this.GraphicsDevice, Content);
            this.overlayEffect.WorldViewProjMatrix = WorldViewProj;

            DeviceEffectsStore<RoundLineManager>.GetOrCreateForDevice(GraphicsDevice, Content);
            DeviceEffectsStore<LumaOverlayRoundLineManager>.GetOrCreateForDevice(GraphicsDevice, Content);
            DeviceEffectsStore<CurveManager>.GetOrCreateForDevice(GraphicsDevice, Content);
            DeviceEffectsStore<CurveManagerHSV>.GetOrCreateForDevice(GraphicsDevice, Content);

            //this.channelEffect.WorldMatrix = worldMatrix;
            //this.channelEffect.ProjectionMatrix = projectionMatrix;
            //this.channelEffect.ViewMatrix = viewMatrix;
        }

        /// <summary>
        /// Activates a registered test mode. Shared by F-key switching and the Test menu.
        /// </summary>
        internal void SwitchToTest(TestMode mode)
        {
            if (!listTests.ContainsKey(mode))
            {
                Console.WriteLine("Test not found: " + mode);
                return;
            }

            if (Mode == mode)
                return;

            Mode = mode;
            AllowInitRetry(Mode);
            testLabel = new LabelView(listTests[Mode].Title, this.Scene.VisibleWorldBounds.UpperRight, anchor: Anchor.TopRight, scaleFontWithScene: true);
            Window.Title = WindowTitleForMode(Mode);
            BeginTestInit(Mode);
        }

        /// <summary>
        /// Opens the WPF Help dialog for the active test. No-op in quiet/screenshot runs.
        /// </summary>
        internal void ShowHotkeyHelp()
        {
            if (!MenuEnabled || !listTests.TryGetValue(Mode, out IGraphicsTest test))
                return;

            var sections = TestHotkeyRegistry.ForTest(Mode, test);
            WpfDialogHost.ShowHotkeyHelp(test.Title, sections);
        }

        private void ProcessKeyboard()
        {
            KeyboardState keyboardState = Keyboard.GetState();
            Keys[] pressedKeys = keyboardState.GetPressedKeys();
            if (pressedKeys.Length == 0)
                return;

            //Shift+F1 is Help; plain F1 still switches to the Curve test.
            bool shift = keyboardState.IsKeyDown(Keys.LeftShift) || keyboardState.IsKeyDown(Keys.RightShift);
            TestMode? requested = null;
            if (keyboardState.IsKeyDown(Keys.F1) && !shift)
                requested = TestMode.CURVE;
            if (keyboardState.IsKeyDown(Keys.F2))
                requested = TestMode.CURVE_LABEL;
            if (keyboardState.IsKeyDown(Keys.F3))
                requested = TestMode.TEXT;
            if (keyboardState.IsKeyDown(Keys.F4))
                requested = TestMode.LINESTYLES;
            if (keyboardState.IsKeyDown(Keys.F5))
                requested = TestMode.CURVESTYLES;
            if (keyboardState.IsKeyDown(Keys.F6))
                requested = TestMode.CLOSEDCURVE;
            if (keyboardState.IsKeyDown(Keys.F7))
                requested = TestMode.POLYGON2D;
            if (keyboardState.IsKeyDown(Keys.F8))
                requested = TestMode.MESH;
            if (keyboardState.IsKeyDown(Keys.F9))
                requested = TestMode.GEOMETRY;
            if (keyboardState.IsKeyDown(Keys.F10))
                requested = TestMode.MORPHOLOGY;
            if (keyboardState.IsKeyDown(Keys.F11))
                requested = TestMode.TRIANGLEALGORITHM;
            if (keyboardState.IsKeyDown(Keys.F12))
                requested = TestMode.BRANCHPORT;
            if (keyboardState.IsKeyDown(Keys.NumPad1) || keyboardState.IsKeyDown(Keys.D1))
                requested = TestMode.POLYWRAPPING;
            if (keyboardState.IsKeyDown(Keys.NumPad2) || keyboardState.IsKeyDown(Keys.D2))
                requested = TestMode.BRANCHASSIGNMENT;
            if (keyboardState.IsKeyDown(Keys.NumPad3) || keyboardState.IsKeyDown(Keys.D3))
                requested = TestMode.DELAUNAY3D;
            if (keyboardState.IsKeyDown(Keys.NumPad4) || keyboardState.IsKeyDown(Keys.D4))
                requested = TestMode.BAJAJTEST;
            if (keyboardState.IsKeyDown(Keys.NumPad5) || keyboardState.IsKeyDown(Keys.D5))
                requested = TestMode.DELAUNAY2D;
            if (keyboardState.IsKeyDown(Keys.NumPad6) || keyboardState.IsKeyDown(Keys.D6))
                requested = TestMode.CURVE_SIMPLIFICATION;
            if (keyboardState.IsKeyDown(Keys.NumPad8) || keyboardState.IsKeyDown(Keys.D8))
                requested = TestMode.CONSTRAINEDDELAUNAY2D;
            if (keyboardState.IsKeyDown(Keys.NumPad9) || keyboardState.IsKeyDown(Keys.D9))
                requested = TestMode.POLYGONINTERSECTION;
            if (keyboardState.IsKeyDown(Keys.NumPad0) || keyboardState.IsKeyDown(Keys.D0))
                requested = TestMode.LABELED_RECTANGLES;

            if (requested.HasValue)
                SwitchToTest(requested.Value);
        }

        /// <summary>
        /// Starts Init once per mode. Faults are logged and the mode can be retried after switching away and back.
        /// Synchronous throws from Init are caught so the game loop is not aborted.
        /// </summary>
        private void BeginTestInit(TestMode mode)
        {
            IGraphicsTest test;
            lock (_initLock)
            {
                if (!listTests.TryGetValue(mode, out test) || test.Initialized)
                    return;
                if (_initStartedModes.Contains(mode) || _initFailedModes.Contains(mode))
                    return;
                _initStartedModes.Add(mode);
            }

            try
            {
                Task initTask = test.Init(this);
                _ = initTask.ContinueWith(t =>
                {
                    lock (_initLock)
                    {
                        _initStartedModes.Remove(mode);
                        _initFailedModes.Add(mode);
                    }

                    Exception ex = t.Exception?.GetBaseException() ?? t.Exception;
                    string msg = $"Init failed for {mode}: {ex}";
                    Console.WriteLine(msg);
                    Trace.WriteLine(msg);
                }, CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
            }
            catch (Exception ex)
            {
                lock (_initLock)
                {
                    _initStartedModes.Remove(mode);
                    _initFailedModes.Add(mode);
                }

                string msg = $"Init failed for {mode}: {ex}";
                Console.WriteLine(msg);
                Trace.WriteLine(msg);
            }
        }

        private bool IsInitFailed(TestMode mode)
        {
            lock (_initLock)
                return _initFailedModes.Contains(mode);
        }

        private void AllowInitRetry(TestMode mode)
        {
            lock (_initLock)
                _initFailedModes.Remove(mode);
        }

        private void UpdateEffectMatricies(Scene drawnScene)
        {
            basicEffect.Projection = drawnScene.Projection;
            basicEffect.View = drawnScene.Camera.View;
            basicEffect.World = drawnScene.World;

            overlayEffect.WorldViewProjMatrix = drawnScene.WorldViewProj;
        }

        /// <summary>
        /// UnloadContent will be called once per game and is the place to unload
        /// game-specific content.
        /// </summary>
        protected override void UnloadContent()
        {
            // TODO: Unload any non ContentManager content here
            foreach (var test in listTests.Values)
            {
                test.UnloadContent(this);
            }

            Properties.Settings.Default.Save();
        }

        /// <summary>
        /// Allows the game to run logic such as updating the world,
        /// checking for collisions, gathering input, and playing audio.
        /// </summary>
        /// <param name="gameTime">Provides a snapshot of timing values.</param>
        protected override void Update(GameTime gameTime)
        {
            if (MenuEnabled)
            {
                _menuBar ??= new TestbedMenuBar(this);
                _menuBar.Update(listTests, Mode);
            }

            bool menuCaptures = MenuEnabled && _menuBar != null && _menuBar.CapturesInput;

            if (!listTests[Mode].Initialized)
            {
                BeginTestInit(Mode);
            }
            else if (!menuCaptures)
            {
                listTests[Mode].Update();
            }

            IGraphicsTest current = listTests[Mode];
            string status = current.Initialized
                ? null
                : IsInitFailed(Mode) ? " (init failed)" : " (loading...)";
            Window.Title = WindowTitleForMode(Mode, status);

            //A batch run has no interactive user to notice the "(init failed)" title, and nothing retries a failed
            //Init, so continuing to pump the loop means the process never exits.  A whole-cell run whose OData fetch
            //failed would sit here indefinitely instead of reporting the failure to its caller.
            if (Program.options.Quiet && IsInitFailed(Mode))
            {
                Console.WriteLine($"Exiting: initialization of {Mode} failed and -q was requested.");
                Console.Out.Flush();

                //Game.Exit() is not reliable here: the OData fetch leaves foreground work outstanding, so the
                //process can outlive the window and hang a caller waiting on it.
                Environment.Exit(1);
            }

            //Escape closes an open Test dropdown first; otherwise it exits the app.
            if (GamePad.GetState(PlayerIndex.One).Buttons.Back == ButtonState.Pressed
                || (Microsoft.Xna.Framework.Input.Keyboard.GetState().IsKeyDown(Keys.Escape) && !menuCaptures))
            {
                base.Exit();
            }

            ProcessKeyboard();

            base.Update(gameTime);
        }

        /// <summary>
        /// This is called when the game should draw itself.
        /// </summary>
        /// <param name="gameTime">Provides a snapshot of timing values.</param>
        protected override void Draw(GameTime gameTime)
        {
            GraphicsDevice.Clear(DefaultBackground);

            //GraphicsDevice.SetRenderTarget(renderTarget);
            //meshView.Draw(GraphicsDevice);
            GraphicsDevice.SetRenderTarget(null);
            /*
            using (RenderTarget2D rt = DrawToRenderTarget(GraphicsDevice, meshView.Draw))
            {
                rtViewModel.RenderTargetSource.Texture = Engine.Instance.Renderer.CreateTexture(rt);
            }
            */

            // TODO: Add your drawing code here

            _noCullRasterizer ??= new RasterizerState { CullMode = CullMode.None };

            //The window is resizable, so the shared scene has to follow the back buffer or its projection and any
            //screen-space label placement drift from what is actually being drawn.
            SyncSceneViewport();

            UpdateEffectMatricies(this.Scene);

            //SamplerState sampler = new SamplerState();
            GraphicsDevice.RasterizerState = _noCullRasterizer;

            // spriteBatch.Begin();
            if (!listTests[Mode].Initialized)
            {
                BeginTestInit(Mode);
            }
            else
            {
                if (testLabel == null)
                    testLabel = new LabelView(listTests[Mode].Title, this.Scene.VisibleWorldBounds.UpperLeft, anchor: Anchor.CenterRight, scaleFontWithScene: false);
                listTests[Mode].Draw(this);

                DrawLegendHUD();
            }

            if (MenuEnabled && _menuBar != null)
                _menuBar.Draw(spriteBatch, fontArial, _whitePixel, listTests, Mode);

            MaybeCaptureHostScreenshot();

            /*
            testLabel.Position = this.Scene.VisibleWorldBounds.UpperRight - new Geometry.Vector2(testLabel.BoundingRect.Width/2.0, 0);//testLabel.BoundingRect.Height);
            testLabel.ScaleFontWithScene = false;
            		testLabel.HorzAlign = Monographics.HorizontalAlignment.LEFT;
		testLabel.VertAlign = Monographics.VerticalAlignment.BOTTOM;
            LabelView.Draw(this.spriteBatch, this.fontArial, this.Scene, new LabelView[] { testLabel });
            */
            //  spriteBatch.End();

            base.Draw(gameTime);
        }

        /// <summary>
        /// Point the 2D camera at <paramref name="bounds"/> so a catalog of origin-scale geometry is on screen.
        /// Tests that do not restore a saved camera must call this from Init; otherwise the Bajaj camera
        /// (volume coordinates, large downsample) is still in effect and the frame looks empty.
        /// </summary>
        internal void FrameCameraOnWorldBounds(Rectangle bounds)
        {
            if (Scene is null || Scene.Viewport.Width <= 0 || Scene.Viewport.Height <= 0)
                return;

            if (bounds.Width <= 0 || bounds.Height <= 0)
                return;

            //Fit both axes independently. Scene.VisibleWorldBounds uses max(world)/min(viewport), which on a
            //widescreen display zooms out until the catalog is a small island in the centre of the frame.
            Scene.Camera.LookAt = bounds.Center.ToXNAVector2();
            double downsample = Math.Max(bounds.Width / Scene.Viewport.Width, bounds.Height / Scene.Viewport.Height);
            Scene.Camera.Downsample = downsample * 1.08;
        }

        /// <summary>
        /// Single-frame dump for tests that have no Bajaj-style shot list. Waits a few draws so fullscreen
        /// viewport and Init have taken effect, then writes <c>{out}/{Mode}/view.png</c> and a tiny manifest.
        /// </summary>
        void MaybeCaptureHostScreenshot()
        {
            if (!HostOwnsScreenshots || _hostScreenshotDone || _hostScreenshotCapturing)
                return;

            if (!listTests[Mode].Initialized)
                return;

            _hostScreenshotWarmupFrames++;
            if (_hostScreenshotWarmupFrames < 3)
                return;

            EnsureExportFullscreen();
            SyncSceneViewport();
            UpdateEffectMatricies(Scene);

            string root = ScreenshotCapture.OutputRoot(Mode.ToString());
            System.IO.Directory.CreateDirectory(root);
            string relative = "view.png";
            string path = System.IO.Path.Combine(root, relative);

            _hostScreenshotCapturing = true;
            try
            {
                ScreenshotCapture.SavePng(GraphicsDevice, path, () =>
                {
                    UpdateEffectMatricies(Scene);
                    GraphicsDevice.RasterizerState = _noCullRasterizer;
                    listTests[Mode].Draw(this);
                    DrawLegendHUD();
                });
            }
            finally
            {
                _hostScreenshotCapturing = false;
            }

            var manifest = new CaptureManifest
            {
                Cases =
                [
                    new CaptureManifestCase
                    {
                        Index = 0,
                        Description = listTests[Mode].Title,
                        Folder = Mode.ToString(),
                        Shots =
                        [
                            new CaptureManifestShot
                            {
                                Stage = "view",
                                View = "2d",
                                RelativePath = relative,
                                LookAtX = Scene.Camera.LookAt.X,
                                LookAtY = Scene.Camera.LookAt.Y,
                                Downsample = Scene.Camera.Downsample
                            }
                        ]
                    }
                ]
            };
            ScreenshotCapture.WriteManifest(root, manifest);

            Console.WriteLine($"Wrote {path} (LookAt {Scene.Camera.LookAt.X:F1},{Scene.Camera.LookAt.Y:F1} downsample {Scene.Camera.Downsample:F3})");
            _hostScreenshotDone = true;

            if (Program.options?.Quiet == true)
                Exit();
        }

        /// <summary>
        /// Draws an on-screen HUD for the active test (if it implements <see cref="ITestLegend"/>) showing a
        /// static description, the live enabled sub-views, and a color legend. Rendered in pixel coordinates so
        /// it is independent of the camera zoom. Description and active-view text sit at the top of the
        /// render target; the Legend block sits on the bottom edge.
        /// </summary>
        internal void DrawLegendHUD()
        {
            if (listTests[Mode] is not ITestLegend legend)
                return;

            if (spriteBatch is null || fontArial is null || _whitePixel is null)
                return;

            // Arial.spritefont is 56pt. 0.125 ≈ 7pt on a 1200px-tall window.
            const float BaseHudScale = 0.125f;
            const float ReferenceHeight = HudReferenceHeight;

            //Screenshots are captured borderless-fullscreen at the monitor's native resolution, so a fixed pixel
            //scale keeps the same absolute text height and shrinks to an unreadable fraction of a large frame.
            //Scaling with height holds the text at a constant proportion of the image instead.
            //A capture is read back as an image file, usually rescaled to around a thousand pixels wide, so it gets
            //a smaller reference height to survive that reduction.
            const float CaptureReferenceHeight = 576f;
            float reference = Program.options?.Screenshots == true ? CaptureReferenceHeight : ReferenceHeight;
            float hudSizeFactor = Math.Max(1f, GraphicsDevice.Viewport.Height / reference);
            float HudScale = BaseHudScale * hudSizeFactor;
            float Margin = 8f * hudSizeFactor;
            float LineSpacing = 2f * hudSizeFactor;
            float SwatchTextGap = 6f * hudSizeFactor;
            float SectionGap = 8f * hudSizeFactor;
            float WrapWidth = Math.Max(200f, (GraphicsDevice.Viewport.Width / 2.0f));

            Color textColor = Color.White;
            float scaledLineHeight = fontArial.LineSpacing * HudScale;
            float lineHeight = scaledLineHeight + LineSpacing;
            float swatchSize = scaledLineHeight * 0.9f;

            string description = legend.ModeDescription ?? string.Empty;
            string activeView = legend.ActiveViewDescription ?? string.Empty;
            IReadOnlyList<LegendEntry> entries = legend.LegendEntries ?? [];

            bool legendCacheValid = Mode == _legendCacheMode
                && WrapWidth == _legendCacheWrapWidth
                && HudScale == _legendCacheHudScale
                && description == _legendCacheDescription
                && activeView == _legendCacheActiveView
                && ReferenceEquals(entries, _legendCacheEntriesSource);

            if (!legendCacheValid)
            {
                _legendCacheDescriptionLines = WrapCached(description, WrapWidth, HudScale);
                _legendCacheActiveViewLines = [];
                if (!string.IsNullOrWhiteSpace(activeView))
                {
                    _legendCacheActiveViewLines.Add("Active views:");
                    foreach (string rawLine in activeView.Replace("\r\n", "\n").Split('\n'))
                    {
                        if (rawLine.Length == 0)
                            continue;
                        foreach (string wrapped in WrapText(rawLine, WrapWidth, HudScale))
                            _legendCacheActiveViewLines.Add("  " + wrapped);
                    }
                }

                _legendCacheMode = Mode;
                _legendCacheWrapWidth = WrapWidth;
                _legendCacheHudScale = HudScale;
                _legendCacheDescription = description;
                _legendCacheActiveView = activeView;
                _legendCacheEntriesSource = entries;
            }

            List<string> descriptionLines = _legendCacheDescriptionLines;
            List<string> activeViewLines = _legendCacheActiveViewLines;
            int legendLineCount = entries.Count > 0 ? 1 + entries.Count : 0;

            static float SectionHeight(int lineCount, float scaled, float spacing) =>
                lineCount <= 0 ? 0 : lineCount * scaled + (lineCount - 1) * spacing;

            float x = Margin;

            void DrawText(string text, float px, float py) =>
                spriteBatch.DrawString(fontArial, text, new Vector2(px, py), textColor, 0f, Vector2.Zero, HudScale, SpriteEffects.None, 0f);

            void DrawTextSection(IReadOnlyList<string> lines, ref float y)
            {
                for (int i = 0; i < lines.Count; i++)
                {
                    DrawText(lines[i], x, y);
                    y += i == lines.Count - 1 ? scaledLineHeight : lineHeight;
                }
            }

            spriteBatch.Begin();
            try
            {
                float y = MenuBarHeight + Margin;
                if (descriptionLines.Count > 0)
                    DrawTextSection(descriptionLines, ref y);

                if (activeViewLines.Count > 0)
                {
                    if (descriptionLines.Count > 0)
                        y += SectionGap;
                    DrawTextSection(activeViewLines, ref y);
                }

                if (legendLineCount > 0)
                {
                    float legendHeight = SectionHeight(legendLineCount, scaledLineHeight, LineSpacing);
                    y = GraphicsDevice.Viewport.Height - legendHeight;

                    DrawText("Legend:", x, y);
                    y += lineHeight;

                    for (int i = 0; i < entries.Count; i++)
                    {
                        LegendEntry entry = entries[i];
                        float swatchY = y + ((scaledLineHeight - swatchSize) / 2.0f);
                        Microsoft.Xna.Framework.Rectangle swatchRect = new((int)(x + 2), (int)swatchY, (int)swatchSize, (int)swatchSize);
                        spriteBatch.Draw(_whitePixel, swatchRect, entry.Color);

                        string entryText = entry.Style.HasValue ? $"{entry.Text} ({entry.Style.Value} line)" : entry.Text;
                        DrawText(entryText, x + 2 + swatchSize + SwatchTextGap, y);
                        y += i == entries.Count - 1 ? scaledLineHeight : lineHeight;
                    }
                }
            }
            finally
            {
                spriteBatch.End();
            }
        }

        List<string> WrapCached(string text, float wrapWidth, float hudScale)
        {
            if (string.IsNullOrWhiteSpace(text))
                return [];

            List<string> lines = [];
            foreach (string rawLine in text.Replace("\r\n", "\n").Split('\n'))
            {
                if (rawLine.Length == 0)
                    continue;
                lines.AddRange(WrapText(rawLine, wrapWidth, hudScale));
            }
            return lines;
        }

        /// <summary>
        /// Splits <paramref name="text"/> into lines no wider than <paramref name="maxWidth"/> pixels using the HUD font at the given scale.
        /// </summary>
        private IEnumerable<string> WrapText(string text, float maxWidth, float scale)
        {
            string[] words = text.Split(' ');
            System.Text.StringBuilder line = new();

            foreach (string word in words)
            {
                string candidate = line.Length == 0 ? word : line + " " + word;
                if (fontArial.MeasureString(candidate).X * scale > maxWidth && line.Length > 0)
                {
                    yield return line.ToString();
                    line.Clear();
                    line.Append(word);
                }
                else
                {
                    if (line.Length > 0)
                        line.Append(' ');
                    line.Append(word);
                }
            }

            if (line.Length > 0)
                yield return line.ToString();
        }

        protected static RenderTarget2D DrawToRenderTarget(GraphicsDevice device, Action<GraphicsDevice> drawAction)
        {
            RenderTarget2D target = new(device, device.Viewport.Width, device.Viewport.Height);

            RenderTargetBinding[] oldRenderTargets = device.GetRenderTargets();
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);

            drawAction(device);

            device.SetRenderTargets(oldRenderTargets);

            return target;
        }
    }


    public class CurveTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;
        public Texture2D labelTexture;

        double CurveAngle = 3.14159 / 4.0;


        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;
            labelTexture = CreateTextureForLabel("The quick brown fox jumps over the lazy dog", window.GraphicsDevice, window.spriteBatch, window.fontArial);

            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window)
        {
        }

        public void Update() => CurveAngle += GamePad.GetState(PlayerIndex.One).ThumbSticks.Right.X;

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            string TechniqueName = "AnimatedLinear";
            float time = DateTime.Now.Millisecond / 1000.0f;

            RoundLine line = new(new Vector2((float)(-50.0f * Math.Cos(CurveAngle)), (float)(-50.0f * Math.Sin(CurveAngle)) + 50.0f),
                                           new Vector2((float)(50.0f * Math.Cos(CurveAngle)), (float)(50.0f * Math.Sin(CurveAngle)) + 50.0f));
            window.lineManager.Draw(new RoundLine[] { line }, 16, Color.Red, ViewProjMatrix, time, labelTexture);

            Geometry.Vector2[] cps = CreateTestCurveLagrange(CurveAngle, 100, new Geometry.Vector2(-150, 0));
            RoundCurve.RoundCurve curve = new(cps, false);
            window.curveManager.Draw(new RoundCurve.RoundCurve[] { curve }, 16, Color.Blue, ViewProjMatrix, time, labelTexture);
            window.curveManager.Draw(new RoundCurve.RoundCurve[] { curve }, 16, Color.Blue, ViewProjMatrix, time, TechniqueName);

            Geometry.Vector2[] cpsCatmull = CreateTestCurveCatmull(CurveAngle, 100, new Geometry.Vector2(150, 0));
            RoundCurve.RoundCurve CatmullCurve = new(cpsCatmull, false);
            window.curveManager.Draw(new RoundCurve.RoundCurve[] { CatmullCurve }, 16, Color.Blue, ViewProjMatrix, time, labelTexture);
            window.curveManager.Draw(new RoundCurve.RoundCurve[] { CatmullCurve }, 16, Color.Blue, ViewProjMatrix, time, TechniqueName);

        }

        public static Texture2D CreateTextureForLabel(string label, GraphicsDevice device,
                              SpriteBatch spriteBatch,
                              SpriteFont font)
        {
            Vector2 labelDimensions = font.MeasureString(label);
            RenderTarget2D target = new(device, (int)labelDimensions.X * 2, (int)labelDimensions.Y * 2);

            RenderTargetBinding[] oldRenderTargets = device.GetRenderTargets();
            device.SetRenderTarget(target);
            device.Clear(Color.Transparent);

            spriteBatch.Begin();
            spriteBatch.DrawString(font, label, new Vector2(0, 0), Color.Yellow, 0, new Vector2(0, 0), 2, SpriteEffects.None, 0);
            spriteBatch.End();

            device.SetRenderTargets(oldRenderTargets);

            return target;
        }

        private static Geometry.Vector2[] CreateTestCurve(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(-width,width),
                                                   new(-width * Math.Cos(angle), -width * Math.Sin(angle)),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurveLagrange(double angle, double width, Geometry.Vector2 origin)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];
            Geometry.Vector2[] curvePoints = Geometry.Lagrange.FitCurve(cps, 30);
            return curvePoints.Translate(origin);
        }

        private static Geometry.Vector2[] CreateTestCurveCatmull(double angle, double width, Geometry.Vector2 origin)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];

            Geometry.Vector2[] curvePoints = cps.CalculateCurvePoints(30, true);
            return curvePoints.Translate(origin);
        }
    }


    public class CurveViewTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;
        CurveView curveViewLagrange;
        CurveView curveViewCatmull;
        CurveLabel leftLagrangeCurveLabel;
        CurveLabel rightLagrangeCurveLabel;
        CurveLabel leftCatmullCurveLabel;
        CurveLabel rightCatmullCurveLabel;


        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;

            Geometry.Vector2[] cps = CreateTestCurveLagrange(0, 100, new Geometry.Vector2(-100, 0));
            curveViewLagrange = new CurveView(cps, Color.Red, false);
            leftLagrangeCurveLabel = new CurveLabel("The quick brown fox jumps over the lazy dog", cps, Color.Black, false);
            rightLagrangeCurveLabel = new CurveLabel("C 1485", cps, Color.PaleGoldenrod, false);

            Geometry.Vector2[] cpsCatmull = CreateTestCurveCatmull(0, 100, new Geometry.Vector2(100, 0));
            curveViewCatmull = new CurveView(cpsCatmull, Color.Red, true);
            leftCatmullCurveLabel = new CurveLabel("The quick brown fox jumps over the lazy dog", cpsCatmull, Color.Black, true);
            rightCatmullCurveLabel = new CurveLabel("C 1485", cpsCatmull, Color.PaleGoldenrod, true);
            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window)
        {
        }

        public void Update()
        {
        }

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            float time = DateTime.Now.Millisecond / 1000.0f;

            double totalLabelLength = (double)(leftLagrangeCurveLabel.Text.Length + rightLagrangeCurveLabel.Text.Length);
            leftLagrangeCurveLabel.Alignment = RoundCurve.HorizontalAlignment.Left;
            rightLagrangeCurveLabel.Alignment = RoundCurve.HorizontalAlignment.Right;
            leftLagrangeCurveLabel.Max_Curve_Length_To_Use_Normalized = (float)(leftLagrangeCurveLabel.Text.Length / totalLabelLength);
            rightLagrangeCurveLabel.Max_Curve_Length_To_Use_Normalized = (float)(rightLagrangeCurveLabel.Text.Length / totalLabelLength);

            CurveView.Draw(window.GraphicsDevice, scene, OverlayStyle.Alpha, time, [curveViewLagrange, curveViewCatmull]);
            CurveLabel.Draw(window.GraphicsDevice, scene, window.spriteBatch, window.fontArial, window.curveManager, [leftLagrangeCurveLabel, rightLagrangeCurveLabel, leftCatmullCurveLabel, rightCatmullCurveLabel]);

        }

        private static Geometry.Vector2[] CreateTestCurve(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(-width,width),
                                                   new(-width * Math.Cos(angle), -width * Math.Sin(angle)),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurve2(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurve3(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(-100,100),
                                                   new(-50, 0),
                                                   new(0,100),
                                                   new(100,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurveLagrange(double angle, double width, Geometry.Vector2 origin)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps.Translate(origin);
        }

        private static Geometry.Vector2[] CreateTestCurveCatmull(double angle, double width, Geometry.Vector2 origin)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];

            return cps.Translate(origin);
        }
    }

    public class LabelViewsTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;
        CurveLabel curveLabel;
        LabelView labelView;


        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;

            Geometry.Vector2[] cps = CreateTestCurve3(0, 100);
            curveLabel = new CurveLabel("CurveLabel", cps, Color.Black, false);
            labelView = new LabelView("LabelView", new Geometry.Vector2(0, 0));
            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window)
        {
        }

        public void Update()
        {
        }

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            float time = DateTime.Now.Millisecond / 1000.0f;

            curveLabel.Alignment = RoundCurve.HorizontalAlignment.Left;

            window.spriteBatch.Begin();

            CurveLabel.Draw(window.GraphicsDevice, scene, window.spriteBatch, window.fontArial, window.curveManager, [curveLabel]);
            labelView.Draw(window.spriteBatch, window.fontArial, window.Scene);

            window.spriteBatch.End();

            curveLabel.FontSize = (time * 8f) + 8f;
            labelView.FontSize = (time * 8f) + 8f;
        }

        private static Geometry.Vector2[] CreateTestCurve(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(-width,width),
                                                   new(-width * Math.Cos(angle), -width * Math.Sin(angle)),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurve2(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(width,width),
                                                   new(0, width),
                                                   new(0,0),
                                                   new(width,0) ];
            return cps;
        }

        private static Geometry.Vector2[] CreateTestCurve3(double angle, double width)
        {
            Geometry.Vector2[] cps = [new(-50, 0),
                                                   new(0,0),
                                                   new(100,0) ];
            return cps;
        }
    }

    public class LineViewStylesTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;

        readonly List<LineView> listLineViews = [];
        readonly List<LabelView> listLabelViews = [];

        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;

            double MinX = -100;
            double MaxX = 100;

            double MinY = -100;
            double MaxY = 100;
            double NumLineTypes = (double)Enum.GetValues(typeof(LineStyle)).Length;
            double YStep = (MaxY - MinY) / NumLineTypes;

            double Y = MinY;
            double lineWidth = YStep / 1.5;
            double fontSize = Math.Max(8.0, YStep * 0.55);

            foreach (LineStyle style in Enum.GetValues(typeof(LineStyle)))
            {
                Geometry.Vector2 source = new(MinX, Y);
                Geometry.Vector2 dest = new(MaxX, Y);
                listLineViews.Add(new LineView(source, dest, lineWidth, Color.Blue, style));

                Y += YStep;

                listLabelViews.Add(new LabelView(style.ToString(), source + new Geometry.Vector2(-lineWidth, 0), Color.White, anchor: Anchor.CenterRight, fontSize: fontSize));
            }

            //Labels sit to the left of MinX and can be several line-heights wide.
            double labelGutter = (MaxX - MinX) * 0.85;
            Rectangle bounds = new(MinX - labelGutter, MaxX + lineWidth, MinY - lineWidth, MaxY + lineWidth);
            window.FrameCameraOnWorldBounds(bounds);

            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window)
        {
        }

        public void Update()
        {
        }

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            float time = DateTime.Now.Millisecond / 1000.0f;

            LineView.Draw(window.GraphicsDevice, scene, window.lineManager, [.. listLineViews]);

            window.spriteBatch.Begin();
            listLabelViews.ForEach(lv => lv.Draw(window.spriteBatch, window.fontArial, scene));
            window.spriteBatch.End();
        }
    }


    public class CurveViewStylesTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;

        readonly List<CurveView> listLineViews = [];
        readonly List<LabelView> listLabelViews = [];


        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;

            double MinX = -100;
            double MaxX = 100;

            double MinY = -100;
            double MaxY = 100;
            double NumLineTypes = (double)Enum.GetValues(typeof(LineStyle)).Length;
            double YStep = (MaxY - MinY) / NumLineTypes;

            double Y = MinY;
            double lineWidth = YStep / 1.5;
            double fontSize = Math.Max(8.0, YStep * 0.55);
            double curveDip = YStep * 0.75;

            foreach (LineStyle style in Enum.GetValues(typeof(LineStyle)))
            {
                Geometry.Vector2 source = new(MinX, Y);
                Geometry.Vector2 mid = new(MinX + (MaxX - MinX) / 2.0, Y - curveDip);
                Geometry.Vector2 dest = new(MaxX, Y);

                listLineViews.Add(new CurveView(new Geometry.Vector2[] { source, mid, dest }, Color.Blue, false, MonoTestbed.NumCurveInterpolations, lineWidth: lineWidth, lineStyle: style));

                Y += YStep;

                listLabelViews.Add(new LabelView(style.ToString(), source + new Geometry.Vector2(-lineWidth, 0), Color.White, anchor: Anchor.CenterRight, fontSize: fontSize));
            }

            double labelGutter = (MaxX - MinX) * 0.85;
            Rectangle bounds = new(MinX - labelGutter, MaxX + lineWidth, MinY - curveDip - lineWidth, MaxY + lineWidth);
            window.FrameCameraOnWorldBounds(bounds);

            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window)
        {
        }

        public void Update()
        {
        }

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            float time = DateTime.Now.Millisecond / 1000.0f;



            CurveView.Draw(window.GraphicsDevice, scene, OverlayStyle.Alpha, time, [.. this.listLineViews]);

            window.spriteBatch.Begin();
            listLabelViews.ForEach(lv => lv.Draw(window.spriteBatch, window.fontArial, scene));
            window.spriteBatch.End();
        }
    }

    public class ClosedCurveViewTest : IGraphicsTest
    {
        public string Title => this.GetType().Name;
        CurveView curveView;
        CurveLabel curveLabel;
        bool _initialized = false;
        public bool Initialized => _initialized;

        public Task Init(MonoTestbed window)
        {
            _initialized = true;

            Geometry.Vector2[] cps = CreateTestCurve(90, 190);
            curveView = new CurveView(cps, Color.Red, true, 10, lineWidth: 64, controlPointRadius: 16, lineStyle: LineStyle.HalfTube);
            curveLabel = new CurveLabel("The quick brown fox jumps over the lazy dog", cps, Color.Black, true);

            return Task.CompletedTask;
        }

        public void UnloadContent(MonoTestbed window) => window.Scene.SaveCamera(TestMode.CLOSEDCURVE);

        public void Update()
        {
        }

        public void Draw(MonoTestbed window)
        {
            VikingXNA.Scene scene = window.Scene;
            Matrix ViewProjMatrix = scene.ViewProj;
            float time = DateTime.Now.Millisecond / 1000.0f;

            curveLabel.Alignment = RoundCurve.HorizontalAlignment.Left;

            CurveView.Draw(window.GraphicsDevice, scene, OverlayStyle.Alpha, time, [curveView]);
            CurveLabel.Draw(window.GraphicsDevice, scene, window.spriteBatch, window.fontArial, window.curveManager, [curveLabel]);

        }

        private static Geometry.Vector2[] CreateTestCurve(double height, double width)
        {
            Geometry.Vector2[] cps = [new(-width,0),
                                                   new(-width / 2.0, -height/4),
                                                   new(0,0),
                                                   new(width / 2.0, height),
                                                   new(width,0),
                                                   new(0,-height)];
            return cps;
        }
    }
}
