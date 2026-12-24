using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Microsoft.Xna.Framework.Input;
using MonogameTestbed;
using RoundCurve;
using RoundLineCode;
using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using Viking.Rendering;
using VikingXNA;
using VikingXNAGraphics;

namespace Hamr
{
    /// <summary>
    /// The 3D view: a MonoGame (WindowsDX) device in a WPF HwndHost that draws the current
    /// <see cref="BajajMultiAssignmentTest"/> every frame and feeds it XNA input states.
    ///
    /// The view was written for a MonoGame Game loop that polls <c>Keyboard.GetState</c> and <c>Mouse.GetState</c>.
    /// Without a Game window those report nothing, so this host builds the same states from Win32: keys from
    /// GetAsyncKeyState (XNA <see cref="Keys"/> values are Windows virtual-key codes), the cursor relative to this
    /// control, and the wheel from WM_MOUSEWHEEL.
    /// </summary>
    internal sealed partial class HamrSceneHost : MonoGameHwndHost, IMeshDrawHost
    {
        const int WmMouseWheel = 0x020A;
        const int WmNcHitTest = 0x0084;
        const int HtClient = 1;
        const int VkLButton = 0x01;
        const int VkRButton = 0x02;
        const int VkMButton = 0x04;
        const int VkXButton1 = 0x05;
        const int VkXButton2 = 0x06;
        const int VkCapital = 0x14;
        const int VkNumLock = 0x90;

        static readonly Keys[] AllKeys = Enum.GetValues<Keys>();

        BajajMultiAssignmentTest _view;
        bool _resourcesReady;
        int _wheel;
        readonly bool[] _buttonHeldFromInside = new bool[5];
        readonly List<Keys> _keysDown = [];
        bool _altUsedInDrag;

        public HamrSceneHost()
        {
            Drawing += OnDrawing;
            Focusable = true;
        }

        /// <summary>The control's own pixels, so the picture is sharp on a scaled display.</summary>
        protected override (int Width, int Height) DrawSize =>
            Handle != IntPtr.Zero && GetClientRect(Handle, out NativeRect rect)
                ? (Math.Max(1, rect.Right - rect.Left), Math.Max(1, rect.Bottom - rect.Top))
                : base.DrawSize; //The control's window is still being made; its first WM_SIZE asks again.

        /// <summary>Screen pixels per WPF unit: 1.5 on a display at 150%.</summary>
        float DisplayScale => (float)System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleY;

        /// <summary>The view drawn in this control; null shows an empty scene.</summary>
        public BajajMultiAssignmentTest View
        {
            get => _view;
            set
            {
                _view = value;
                RequestRender();
            }
        }

        /// <summary>Raised after each drawn frame, on the UI thread, so the window can refresh its status bar.</summary>
        public event EventHandler FrameDrawn;

        #region IMeshDrawHost

        public GraphicsDevice GraphicsDevice => Device;

        Scene IMeshDrawHost.Scene => Scene;

        public BasicEffect basicEffect { get; private set; }

        public RoundLineManager lineManager { get; } = new();

        public CurveManager curveManager { get; } = new();

        public SpriteBatch spriteBatch { get; private set; }

        public SpriteFont fontArial { get; private set; }

        public Texture2D WhitePixel { get; private set; }

        public int MenuBarHeight => 0;

        public bool IsActive => System.Windows.Application.Current?.MainWindow?.IsActive == true;

        #endregion

        void EnsureResources(GraphicsDevice device)
        {
            if (_resourcesReady)
                return;

            spriteBatch = new SpriteBatch(device);
            WhitePixel = new Texture2D(device, 1, 1);
            WhitePixel.SetData([Color.White]);
            fontArial = Content.Load<SpriteFont>("Arial");
            DeviceFontStore.GetOrCreateForDevice(device, Content);
            lineManager.Init(device, Content);
            curveManager.Init(device, Content);
            basicEffect = new BasicEffect(device) { AmbientLightColor = new Vector3(1f, 1f, 1f) };
            device.RasterizerState = new RasterizerState { CullMode = CullMode.None };
            _resourcesReady = true;
        }

        void OnDrawing(object sender, DrawingEventArgs e)
        {
            EnsureResources(e.Device);

            BajajMultiAssignmentTest view = _view;
            if (view is not null && view.Initialized)
            {
                view.DisplayScale = DisplayScale;
                view.Update(PollKeyboard(), PollMouse(), GamePad.GetState(PlayerIndex.One));
                view.Draw(this);
            }
            else if (view is not null)
            {
                DrawCentered(view.LoadText);
            }

            if (HamrText.FirstStepShown(view is not null))
                DrawCentered(HamrText.FirstStep);

            //Meshes arrive from worker threads and the camera follows held keys, so keep drawing.  The host caps
            //presents at about 60 per second.
            RequestRender();
            FrameDrawn?.Invoke(this, EventArgs.Empty);
        }

        void DrawCentered(string text)
        {
            Vector2 room = new(Device.Viewport.Width, Device.Viewport.Height);
            Vector2 size = fontArial.MeasureString(text);
            //Shrink text that is wider than the view instead of cutting it off.
            float scale = Math.Min(DisplayScale, room.X * 0.9f / size.X);
            spriteBatch.Begin();
            spriteBatch.DrawString(fontArial, text, (room - size * scale) / 2, Color.White, 0f, Vector2.Zero, scale, SpriteEffects.None, 0f);
            spriteBatch.End();
        }

        /// <summary>
        /// Give the view the keyboard, as a click on it does.  WPF must know too: it hands the keyboard back to the
        /// element it last saw focused, which would otherwise still be a text box.
        /// </summary>
        public void FocusView()
        {
            Focus();
            FocusNative();
        }

        protected override void OnGotKeyboardFocus(System.Windows.Input.KeyboardFocusChangedEventArgs e)
        {
            base.OnGotKeyboardFocus(e);
            FocusNative();
        }

        void FocusNative()
        {
            if (Handle != IntPtr.Zero)
                SetFocus(Handle);
        }

        /// <summary>
        /// Letting go of Alt opens the menu bar, which takes the keyboard from the view.  After a drag with Alt held it was
        /// part of the drag, so keep it here.
        /// </summary>
        protected override void OnPreviewKeyUp(System.Windows.Input.KeyEventArgs e)
        {
            base.OnPreviewKeyUp(e);
            System.Windows.Input.Key key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
            if (_altUsedInDrag && key is System.Windows.Input.Key.LeftAlt or System.Windows.Input.Key.RightAlt)
            {
                e.Handled = true;
                _altUsedInDrag = false;
            }
        }

        /// <summary>Keys held while the view itself has focus, so typing in the side panel does not fire hotkeys.</summary>
        KeyboardState PollKeyboard()
        {
            if (!IsActive || Handle == IntPtr.Zero || GetFocus() != Handle)
                return default;

            _keysDown.Clear();
            foreach (Keys key in AllKeys)
            {
                if (key != Keys.None && (GetAsyncKeyState((int)key) & 0x8000) != 0)
                    _keysDown.Add(key);
            }

            bool capsLock = (GetKeyState(VkCapital) & 1) != 0;
            bool numLock = (GetKeyState(VkNumLock) & 1) != 0;
            return new KeyboardState([.. _keysDown], capsLock, numLock);
        }

        /// <summary>
        /// Cursor in the control's pixels, which are the ones the view draws (<see cref="DrawSize"/>).  A button counts as pressed only when it went down over the view and the
        /// app is active, so clicks on menus or other windows do not drag the camera; a drag that leaves the view
        /// keeps going until the button is released.
        /// </summary>
        MouseState PollMouse()
        {
            GetCursorPos(out NativePoint screen);
            NativePoint client = screen;
            IntPtr hwnd = Handle;
            if (hwnd != IntPtr.Zero)
                ScreenToClient(hwnd, ref client);

            GetClientRect(hwnd, out NativeRect rect);
            bool inside = client.X >= rect.Left && client.X < rect.Right && client.Y >= rect.Top && client.Y < rect.Bottom;
            bool active = IsActive;

            ButtonState Button(int index, int vk)
            {
                bool down = active && (GetAsyncKeyState(vk) & 0x8000) != 0;
                if (!down)
                    _buttonHeldFromInside[index] = false;
                else if (inside)
                    _buttonHeldFromInside[index] = true;
                return down && _buttonHeldFromInside[index] ? ButtonState.Pressed : ButtonState.Released;
            }

            ButtonState right = Button(2, VkRButton);
            if (right == ButtonState.Pressed)
                _altUsedInDrag = (GetAsyncKeyState((int)Keys.LeftAlt) & 0x8000) != 0 || (GetAsyncKeyState((int)Keys.RightAlt) & 0x8000) != 0;

            return new MouseState(client.X, client.Y, _wheel,
                Button(0, VkLButton), Button(1, VkMButton), right, Button(3, VkXButton1), Button(4, VkXButton2));
        }

        protected override IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            //A "static" window answers HTTRANSPARENT, which sends clicks to the main window behind it, so the text box
            //there kept the keyboard.  Claim the click; Jotunn's host relies on the pass-through, so this stays here.
            if (msg == WmNcHitTest)
            {
                handled = true;
                return HtClient;
            }

            if (msg == WmMouseWheel)
                _wheel += (short)((wParam.ToInt64() >> 16) & 0xFFFF);
            else if (msg == 0x0201 || msg == 0x0204 || msg == 0x0207)
                FocusView();

            return base.WndProc(hwnd, msg, wParam, lParam, ref handled);
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativePoint
        {
            public int X;
            public int Y;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct NativeRect
        {
            public int Left;
            public int Top;
            public int Right;
            public int Bottom;
        }

        [LibraryImport("user32.dll")]
        private static partial short GetAsyncKeyState(int vKey);

        [LibraryImport("user32.dll")]
        private static partial short GetKeyState(int vKey);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetCursorPos(out NativePoint point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ScreenToClient(IntPtr hwnd, ref NativePoint point);

        [LibraryImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool GetClientRect(IntPtr hwnd, out NativeRect rect);

        [LibraryImport("user32.dll")]
        private static partial IntPtr SetFocus(IntPtr hwnd);

        [LibraryImport("user32.dll")]
        private static partial IntPtr GetFocus();
    }
}
