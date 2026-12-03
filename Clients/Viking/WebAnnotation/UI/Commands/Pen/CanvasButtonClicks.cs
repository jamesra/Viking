using System.Collections.Generic;
using System.Linq;
using Viking.UI;
using VikingXNAGraphics;
using VikingXNAGraphics.Controls;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// Glue between the viewer's <see cref="CanvasButtonLayer"/> and the <see cref="IClickable"/> buttons the pen commands
    /// draw (<see cref="CircularButton"/>): turns a layer press into the <see cref="IClickable.OnClick"/> call the command
    /// used to make from its own OnMouseDown or OnPenContact.
    /// </summary>
    internal static class CanvasButtonClicks
    {
        /// <summary>Clicks <paramref name="clickable"/> at <paramref name="world"/> as the mouse or the pen of <paramref name="press"/>.</summary>
        /// <returns>What <see cref="IClickable.OnClick"/> returned: true when the button acted.</returns>
        public static bool Click(IClickable clickable, Geometry.Vector2 world, CanvasButtonPress press) =>
            press.Pen is PenEventArgs pen
                ? clickable.OnClick(clickable, world, InputDevice.Pen, pen)
                : clickable.OnClick(clickable, world, InputDevice.Mouse, press.Button.ToVikingButton());

        /// <summary>
        /// The <see cref="CircularButton"/>s among <paramref name="candidates"/> that contain <paramref name="world"/>, the last
        /// listed (drawn last, so on top) first.
        /// </summary>
        public static List<IClickable> ButtonsAt(IEnumerable<IHitTesting> candidates, Geometry.Vector2 world) =>
            [.. candidates.OfType<CircularButton>().Where(b => b.Contains(world)).Cast<IClickable>().Reverse()];
    }
}
