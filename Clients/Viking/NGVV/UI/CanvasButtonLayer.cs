using System;
using System.Collections.Generic;
using System.Windows.Forms;

namespace Viking.UI
{
    /// <summary>
    /// One press on a canvas button: where it landed (client pixels) and what pressed it.
    /// A pen tap is <see cref="MouseButtons.Left"/> with <see cref="Pen"/> set.
    /// </summary>
    public sealed class CanvasButtonPress(int x, int y, MouseButtons button, PenEventArgs? pen = null)
    {
        /// <summary>Client X of the press.</summary>
        public int X { get; } = x;
        /// <summary>Client Y of the press.</summary>
        public int Y { get; } = y;
        /// <summary>The mouse button, or <see cref="MouseButtons.Left"/> for a pen tap.</summary>
        public MouseButtons Button { get; } = button;
        /// <summary>The pen event for a pen tap, null for the mouse.</summary>
        public PenEventArgs? Pen { get; } = pen;
        /// <summary>True for a left click or a pen tap, the press most buttons act on.</summary>
        public bool IsPrimary => Button == MouseButtons.Left;
    }

    /// <summary>How a canvas button should be drawn now (<see cref="CanvasButtonLayer.StateOf"/>).</summary>
    public enum CanvasButtonVisualState
    {
        Normal,

        /// <summary>The mouse or a hovering pen is over it.</summary>
        Hovered,

        /// <summary>Pressed, from mouse down or pen contact until the gesture lifts.</summary>
        Pressed,
    }

    /// <summary>
    /// A user-clickable button drawn on the viewer canvas, as returned by <see cref="ICanvasButtonProvider.ButtonAt"/>.
    /// The layer calls <see cref="Press"/> on the press (mouse down or pen contact) and <see cref="Release"/> when that
    /// gesture lifts. The press never reaches the command or the overlays, whatever <see cref="Press"/> does with it.
    /// </summary>
    public sealed class CanvasButton(Action<CanvasButtonPress> press, Action? release = null, object? owner = null)
    {
        private readonly Action<CanvasButtonPress> press = press ?? throw new ArgumentNullException(nameof(press));

        /// <summary>
        /// What the button belongs to (a proposal, an annotation), so key handlers such as Del can act on the thing a
        /// hovered button stands for. Null when it stands for nothing but itself.
        /// </summary>
        public object? Owner { get; } = owner;

        /// <summary>
        /// True when a second press inside the double-click window should reach this button again instead of being
        /// swallowed. Only for buttons whose own state machine ignores a too-early second press (the proposal accept and
        /// hide buttons wait for a confirm delay and then need a second click).
        /// </summary>
        public bool AcceptsRepeatPress { get; init; }

        /// <summary>
        /// Names the button for hover highlighting: equal keys are the same button, however often <c>ButtonAt</c> builds
        /// a new <see cref="CanvasButton"/> for it. The button's draw code asks <see cref="CanvasButtonLayer.IsHovered"/>
        /// with the same key. Falls back to <see cref="Owner"/>; with neither, the button is never reported hovered.
        /// </summary>
        public object? HoverKey { get; init; }

        /// <summary>The key hover is tracked by: <see cref="HoverKey"/>, else <see cref="Owner"/>.</summary>
        internal object? EffectiveHoverKey => HoverKey ?? Owner;

        /// <summary>Runs the button's action for <paramref name="e"/>.</summary>
        public void Press(CanvasButtonPress e) => press(e);

        /// <summary>The gesture that pressed the button lifted.</summary>
        public void Release() => release?.Invoke();
    }

    /// <summary>
    /// Something that draws buttons on the canvas: a command (registered while it is current) or an overlay. It returns
    /// the topmost of its own buttons under a client point, drawn-on-top first.
    /// </summary>
    public interface ICanvasButtonProvider
    {
        /// <summary>The topmost button of this provider at client point (<paramref name="x"/>, <paramref name="y"/>), or null.</summary>
        CanvasButton? ButtonAt(int x, int y);
    }

    /// <summary>
    /// The shared button layer of a <see cref="Controls.SectionViewerControl"/>: a canvas button is on top for deciding
    /// what a click or tap hits. The control asks it before it raises a mouse or pen event to the command and the overlays;
    /// a press on a button goes only to that button, and the rest of the gesture (moves while held, the release, and any
    /// second click or double-click until <see cref="DoubleClickTimeMs"/> after release) is swallowed so a fast double
    /// click cannot reach the annotation under a button that ended a command. Hover, ObjectAtPosition, the help bar,
    /// <see cref="PenInputHelper.IsScreenPointBlocked"/> and the Del/Insert target use <see cref="ButtonAt"/> too.
    /// UI thread only.
    /// </summary>
    public sealed class CanvasButtonLayer
    {
        private readonly List<ICanvasButtonProvider> providers = [];
        private readonly Func<long> clockMs;

        private CanvasButton? captured;
        private bool gestureHeld;
        private long swallowUntilMs = long.MinValue;

        /// <param name="clockMs">Milliseconds clock; <see cref="Environment.TickCount"/> by default. Tests pass their own.</param>
        /// <param name="doubleClickTimeMs">The swallow window after a release; the system double-click time by default.</param>
        public CanvasButtonLayer(Func<long>? clockMs = null, int? doubleClickTimeMs = null)
        {
            this.clockMs = clockMs ?? (() => Environment.TickCount);
            DoubleClickTimeMs = doubleClickTimeMs ?? SystemInformation.DoubleClickTime;
        }

        /// <summary>How long after a button gesture lifts further presses and double-clicks are still swallowed.</summary>
        public int DoubleClickTimeMs { get; }

        /// <summary>True from a button press until its release.</summary>
        public bool IsCapturing => gestureHeld;

        /// <summary>
        /// Adds <paramref name="provider"/> on top of those already registered: later providers win a shared point. The
        /// current command registers after the overlays, and it is drawn after them. Dispose the result to remove it.
        /// </summary>
        public IDisposable Register(ICanvasButtonProvider provider)
        {
            if (provider is null)
                throw new ArgumentNullException(nameof(provider));

            providers.Add(provider);
            return new Registration(this, provider);
        }

        /// <summary>The topmost button at client point (<paramref name="x"/>, <paramref name="y"/>), or null.</summary>
        public CanvasButton? ButtonAt(int x, int y)
        {
            for (int i = providers.Count - 1; i >= 0; i--)
            {
                if (providers[i].ButtonAt(x, y) is CanvasButton button)
                    return button;
            }

            return null;
        }

        private readonly Dictionary<object, Geometry.Circle[]> reserved = [];

        /// <summary>
        /// Records where <paramref name="owner"/>'s buttons sit, as world-space circles, replacing what it reserved before
        /// (an empty list clears it). Buttons with a fixed place (the eyes on annotations) reserve theirs as they are
        /// drawn; buttons that can move (a proposal's accept and hide pair) lay themselves out around
        /// <see cref="ReservedNear"/>, so no two kinds of button cover each other.
        /// </summary>
        public void Reserve(object owner, IReadOnlyList<Geometry.Circle> worldCircles)
        {
            if (owner is null)
                throw new ArgumentNullException(nameof(owner));

            if (worldCircles is null || worldCircles.Count == 0)
                reserved.Remove(owner);
            else
                reserved[owner] = [.. worldCircles];
        }

        /// <summary>The reserved circles that reach into <paramref name="worldBounds"/>, from every owner.</summary>
        public List<Geometry.Circle> ReservedNear(Geometry.Rectangle worldBounds)
        {
            List<Geometry.Circle> near = [];
            foreach (Geometry.Circle[] circles in reserved.Values)
            {
                foreach (Geometry.Circle c in circles)
                {
                    if (c.Center.X + c.Radius >= worldBounds.Left && c.Center.X - c.Radius <= worldBounds.Right &&
                        c.Center.Y + c.Radius >= worldBounds.Bottom && c.Center.Y - c.Radius <= worldBounds.Top)
                        near.Add(c);
                }
            }

            return near;
        }

        /// <summary>True where a pen stroke must not put a point: on a button, or while a button gesture is held.</summary>
        public bool IsScreenPointBlocked(int x, int y) => gestureHeld || ButtonAt(x, y) is not null;

        /// <summary>
        /// A mouse down or pen contact. Presses the button under it, or swallows it inside a button gesture's window.
        /// </summary>
        /// <returns>True when the event must not reach the command or the overlays.</returns>
        public bool OnPress(CanvasButtonPress press)
        {
            object? before = PressedKey;
            try
            {
                return Press(press);
            }
            finally
            {
                NotifyIfPressedChanged(before);
            }
        }

        private bool Press(CanvasButtonPress press)
        {
            bool inWindow = gestureHeld || clockMs() < swallowUntilMs;
            CanvasButton? button = ButtonAt(press.X, press.Y);

            if (inWindow)
            {
                gestureHeld = true;
                if (button is not null && button.AcceptsRepeatPress)
                {
                    captured = button;
                    button.Press(press);
                }

                return true;
            }

            if (button is null)
                return false;

            gestureHeld = true;
            captured = button;
            button.Press(press);
            return true;
        }

        /// <summary>A mouse up or pen lift.</summary>
        /// <returns>True when the event must not reach the command or the overlays.</returns>
        public bool OnRelease()
        {
            if (gestureHeld)
            {
                object? before = PressedKey;
                gestureHeld = false;
                swallowUntilMs = clockMs() + DoubleClickTimeMs;
                CanvasButton? button = captured;
                captured = null;
                NotifyIfPressedChanged(before);
                button?.Release();
                return true;
            }

            return clockMs() < swallowUntilMs;
        }

        /// <summary>A mouse move or pen move: swallowed while a button gesture is held.</summary>
        public bool ShouldSwallowMove() => gestureHeld;

        /// <summary>A double-click (or the click WinForms raises before mouse up): swallowed inside a button gesture.</summary>
        public bool ShouldSwallowClick() => gestureHeld || clockMs() < swallowUntilMs;

        private (int X, int Y)? pointer;
        private object? hoveredKey;

        /// <summary>
        /// The <see cref="CanvasButton.HoverKey"/> of the button under the mouse or hovering pen, or null. Every canvas button
        /// highlights while hovered (user, 2026-12-04): its draw code asks <see cref="StateOf"/>.
        /// </summary>
        public object? HoveredKey => hoveredKey;

        /// <summary>The key of the button held from its press until the gesture lifts, or null.</summary>
        public object? PressedKey => gestureHeld ? captured?.EffectiveHoverKey : null;

        /// <summary>
        /// Raised when <see cref="HoveredKey"/> or <see cref="PressedKey"/> changes, so the viewer redraws the buttons whose
        /// look changed.
        /// </summary>
        public event EventHandler? StateChanged;

        /// <summary>True when the button named <paramref name="key"/> is under the mouse or hovering pen.</summary>
        public bool IsHovered(object? key) => key is not null && hoveredKey is not null && Equals(hoveredKey, key);

        /// <summary>
        /// How the button named <paramref name="key"/> should look: pressed while its gesture is held, else hovered while
        /// the pointer is over it, else normal. The input side (this layer and <see cref="CanvasButton"/>) and a button's
        /// drawing share nothing but the key.
        /// </summary>
        public CanvasButtonVisualState StateOf(object? key)
        {
            if (key is null)
                return CanvasButtonVisualState.Normal;
            if (PressedKey is object pressed && Equals(pressed, key))
                return CanvasButtonVisualState.Pressed;

            return IsHovered(key) ? CanvasButtonVisualState.Hovered : CanvasButtonVisualState.Normal;
        }

        /// <summary>The mouse moved, or a pen hovers, at client point (<paramref name="x"/>, <paramref name="y"/>).</summary>
        public void OnPointerMove(int x, int y)
        {
            pointer = (x, y);
            RefreshHover();
        }

        /// <summary>The mouse left the viewer or the pen left its range: nothing is hovered.</summary>
        public void OnPointerLeave()
        {
            pointer = null;
            RefreshHover();
        }

        /// <summary>
        /// Tests the last pointer position again, for buttons that appeared, moved or went away under a still pointer (a
        /// pan, a command ending). The viewer calls it as it draws.
        /// </summary>
        public void RefreshHover()
        {
            object? key = pointer is (int x, int y) ? ButtonAt(x, y)?.EffectiveHoverKey : null;
            if (Equals(key, hoveredKey))
                return;

            hoveredKey = key;
            StateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Raises <see cref="StateChanged"/> when the pressed button changed across a press or release.</summary>
        private void NotifyIfPressedChanged(object? before)
        {
            if (!Equals(before, PressedKey))
                StateChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Ends any gesture, e.g. when the viewer loses the mouse capture.</summary>
        public void Reset()
        {
            object? before = PressedKey;
            gestureHeld = false;
            captured = null;
            swallowUntilMs = long.MinValue;
            NotifyIfPressedChanged(before);
        }

        private sealed class Registration(CanvasButtonLayer layer, ICanvasButtonProvider provider) : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed)
                    return;

                disposed = true;
                layer.providers.Remove(provider);
            }
        }
    }
}
