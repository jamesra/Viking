using System.Windows.Forms;

namespace Viking.UI.Controls
{
    /// <summary>
    /// Routes mouse and pen input through the shared <see cref="CanvasButtonLayer"/> before the command and the overlays
    /// see it. Every command and overlay subscribes to this control's events, so withholding an event here keeps it from
    /// all of them at once. The wheel is never routed: it zooms over buttons too.
    /// </summary>
    public partial class SectionViewerControl
    {
        /// <summary>The canvas buttons of the current command and the overlays; see <see cref="CanvasButtonLayer"/>.</summary>
        public CanvasButtonLayer ButtonLayer { get; } = new();

        private PenEventHandler? _penContact;
        private PenEventHandler? _penLeaveContact;
        private PenEventHandler? _penMove;

        /// <summary>
        /// Subscribes to the pen manager's contact, lift and move so they pass the button layer before reaching
        /// <see cref="OnPenContact"/>, <see cref="OnPenLeaveContact"/> and <see cref="OnPenMove"/> subscribers.
        /// </summary>
        private void HookPenEventsThroughButtonLayer(PenEventManager manager)
        {
            // Every canvas button highlights while the mouse or a hovering pen is over it; redraw when that changes.
            ButtonLayer.HoverChanged += (_, _) => Invalidate();
            manager.OnPenLeaveRange += (_, _) => ButtonLayer.OnPointerLeave();

            manager.OnPenContact += (sender, e) =>
            {
                // The eraser end never presses a button; it keeps its own meaning.
                if (!e.Erase && ButtonLayer.OnPress(new CanvasButtonPress(e.X, e.Y, MouseButtons.Left, e)))
                    return;

                _penContact?.Invoke(sender, e);
            };
            manager.OnPenLeaveContact += (sender, e) =>
            {
                if (ButtonLayer.OnRelease())
                    return;

                _penLeaveContact?.Invoke(sender, e);
            };
            manager.OnPenMove += (sender, e) =>
            {
                // A hovering pen highlights the button under it, as the mouse does.
                if (!e.InContact)
                    ButtonLayer.OnPointerMove(e.X, e.Y);

                if (ButtonLayer.ShouldSwallowMove())
                    return;

                _penMove?.Invoke(sender, e);
            };
        }

        /// <summary>Only left and right clicks press buttons; middle and the X buttons keep their viewer meaning.</summary>
        private static bool IsButtonLayerMouseButton(MouseButtons button) =>
            button == MouseButtons.Left || button == MouseButtons.Right;

        /// <inheritdoc />
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (IsButtonLayerMouseButton(e.Button) && ButtonLayer.OnPress(new CanvasButtonPress(e.X, e.Y, e.Button)))
            {
                Focus();
                return;
            }

            base.OnMouseDown(e);
        }

        /// <inheritdoc />
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (IsButtonLayerMouseButton(e.Button) && ButtonLayer.OnRelease())
                return;

            base.OnMouseUp(e);
        }

        /// <inheritdoc />
        protected override void OnMouseClick(MouseEventArgs e)
        {
            if (IsButtonLayerMouseButton(e.Button) && ButtonLayer.ShouldSwallowClick())
                return;

            base.OnMouseClick(e);
        }

        /// <inheritdoc />
        protected override void OnMouseDoubleClick(MouseEventArgs e)
        {
            if (IsButtonLayerMouseButton(e.Button) && ButtonLayer.ShouldSwallowClick())
                return;

            base.OnMouseDoubleClick(e);
        }

        /// <inheritdoc />
        protected override void OnMouseMove(MouseEventArgs e)
        {
            ButtonLayer.OnPointerMove(e.X, e.Y);
            if (ButtonLayer.ShouldSwallowMove())
                return;

            base.OnMouseMove(e);
        }

        /// <inheritdoc />
        protected override void OnMouseLeave(System.EventArgs e)
        {
            ButtonLayer.OnPointerLeave();
            base.OnMouseLeave(e);
        }

        /// <inheritdoc />
        protected override void OnMouseCaptureChanged(System.EventArgs e)
        {
            // A lost capture (a dialog opened by the button) never delivers the mouse up; don't leave the gesture held.
            if (ButtonLayer.IsCapturing && !Capture)
                ButtonLayer.OnRelease();

            base.OnMouseCaptureChanged(e);
        }
    }
}
