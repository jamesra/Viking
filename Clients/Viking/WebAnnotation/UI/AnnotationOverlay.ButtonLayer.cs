using Viking.UI;
using WebAnnotation.UI.AutoPolygonize;

namespace WebAnnotation
{
    /// <summary>The annotation overlay's buttons in the viewer's shared <see cref="CanvasButtonLayer"/>.</summary>
    internal partial class AnnotationOverlay
    {
        /// <summary>
        /// The auto-segmentation accept and hide buttons, then the closed-eye hide buttons (AnnotationOverlay.PenHideButtons.cs), while the default command runs and annotations are shown. A left
        /// click or pen tap presses one (the button's own two-step confirm decides whether it acts); a right click cancels a
        /// waiting button and goes no further. The layer swallows the rest of the gesture, so nothing under the button
        /// starts a move, resize or context menu.
        /// </summary>
        public CanvasButton? ButtonAt(int x, int y)
        {
            if (_Parent is null || !_Parent.ShowOverlays || !IsCommandDefault())
                return null;

            // The proposal buttons are drawn over the closed eyes, so they are tested first.
            Geometry.Vector2 world = _Parent.ScreenToWorld(x, y);
            AutoCirclePolygonizeController? controller = autoPolygonizeController;
            if (controller is null || !controller.TryHitButton(world, out AutoPolygonizeProposal proposal, out _))
                return RevealHiddenButtonAt(x, y) ?? PenHideButtonAt(x, y);

            return new CanvasButton(
                press =>
                {
                    if (press.IsPrimary)
                        controller.PressButtonAt(world);
                    else
                        controller.CancelButtons();
                },
                controller.ReleaseButton,
                proposal)
            {
                // The confirm step needs a second click; the button ignores one that comes before its delay.
                AcceptsRepeatPress = true,
            };
        }

        /// <summary>True when a canvas button (this overlay's or the command's) is over <paramref name="world"/>.</summary>
        private bool IsUnderCanvasButton(Geometry.Vector2 world)
        {
            if (_Parent is null || _Parent.Scene is null)
                return false;

            Geometry.Vector2 screen = _Parent.WorldToScreen(world.X, world.Y);
            return _Parent.ButtonLayer.ButtonAt((int)System.Math.Round(screen.X), (int)System.Math.Round(screen.Y)) is not null;
        }
    }
}
