#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking.UI.Controls;
using VikingXNAGraphics;
using GeometryCircle = Geometry.Circle;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>The choices offered by the on-screen buttons of a <see cref="SegmentationCommand"/>.</summary>
    internal enum SegmentationPenButton
    {
        /// <summary>Save the segmented polygon (a check mark).</summary>
        Accept,

        /// <summary>Leave segmentation and save the polygon as it was dragged (a double chevron).</summary>
        Skip,

        /// <summary>Send the painted masks again, for instance after the server timed out (a circular arrow).</summary>
        Resubmit,

        /// <summary>Remove all paint, the mask the command started from included (a crossed-out square).</summary>
        ClearMask,
    }

    /// <summary>
    /// Large buttons down the right edge of the viewer, below the shared <see cref="PenCancelButton"/>, so a pen user can
    /// finish a <see cref="SegmentationCommand"/> without the keyboard or a double-click: accept and skip.
    /// </summary>
    /// <remarks>
    /// Layout and hit testing are pure screen-pixel arithmetic (<see cref="Layout"/>, <see cref="HitTest"/>), so they
    /// do not depend on the camera. Drawing converts the pixel positions to world space every frame, because the
    /// buttons stay put on screen while the view pans and zooms. Call <see cref="Draw"/> from the render thread only.
    /// </remarks>
    internal sealed class SegmentationPenButtons(SectionViewerControl parent)
    {
        /// <summary>Radius of each button in screen pixels. Large enough for a pen tip.</summary>
        internal const double RadiusPixels = 30;

        private const double GapPixels = 14;
        private const double MarginPixels = 24;
        private const double TopPixels = PenCancelButton.ReservedTopPixels;
        private const double GlyphLineWidthPixels = 5;

        private readonly SectionViewerControl parent = parent ?? throw new ArgumentNullException(nameof(parent));

        /// <summary>The views drawn for <see cref="cachedKey"/>; rebuilt only when the screen frame or the button set changes.</summary>
        private (PenButtonStyle.ScreenFrame Frame, bool IncludeSkip, bool IncludePaintActions)? cachedKey;
        private CircleView[] discViews = [];
        private PolyLineView[] glyphViews = [];
        private (SegmentationPenButton Button, CircleView Glow)[] hoverGlows = [];

        /// <summary>
        /// The hover key of <paramref name="button"/>'s canvas button (<c>CanvasButton.HoverKey</c>), the same in every
        /// command that shows these buttons.
        /// </summary>
        internal static object HoverKeyOf(SegmentationPenButton button) => (typeof(SegmentationPenButtons), button);

        /// <summary>
        /// The buttons shown, top to bottom. Skip is offered only when there is a dragged polygon to fall back to;
        /// resubmit and clear only by the paint command (<paramref name="includePaintActions"/>).
        /// </summary>
        internal static IReadOnlyList<SegmentationPenButton> Layout(bool includeSkip, bool includePaintActions = false)
        {
            List<SegmentationPenButton> buttons = [SegmentationPenButton.Accept];
            if (includeSkip)
                buttons.Add(SegmentationPenButton.Skip);
            if (includePaintActions)
            {
                buttons.Add(SegmentationPenButton.Resubmit);
                buttons.Add(SegmentationPenButton.ClearMask);
            }

            return buttons;
        }

        /// <summary>Screen position of the centre of the button at <paramref name="index"/> in the layout.</summary>
        internal static (double X, double Y) CenterOf(int index, int clientWidth, Padding insets = default) =>
            (clientWidth - insets.Right - MarginPixels - RadiusPixels,
             insets.Top + TopPixels + RadiusPixels + index * (2 * RadiusPixels + GapPixels));

        /// <summary>
        /// The button under the screen point (<paramref name="x"/>, <paramref name="y"/>), or null when the point is on
        /// none of them.
        /// </summary>
        internal static SegmentationPenButton? HitTest(
            bool includeSkip, int clientWidth, double x, double y, Padding insets = default, bool includePaintActions = false)
        {
            IReadOnlyList<SegmentationPenButton> buttons = Layout(includeSkip, includePaintActions);
            for (int i = 0; i < buttons.Count; i++)
            {
                (double cx, double cy) = CenterOf(i, clientWidth, insets);
                double dx = x - cx;
                double dy = y - cy;
                if (dx * dx + dy * dy <= RadiusPixels * RadiusPixels)
                    return buttons[i];
            }

            return null;
        }

        /// <summary>Draws the buttons over the scene. Depth testing should already be off.</summary>
        internal void Draw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, bool includeSkip, bool includePaintActions = false)
        {
            var key = (PenButtonStyle.ScreenFrame.Of(parent), includeSkip, includePaintActions);
            if (cachedKey != key)
                Rebuild(key.Item1, includeSkip, includePaintActions);

            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, discViews);
            CircleView[] glows = [.. hoverGlows.Where(g => parent.ButtonLayer.IsHovered(HoverKeyOf(g.Button))).Select(g => g.Glow)];
            if (glows.Length > 0)
                CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, glows);

            foreach (PolyLineView line in glyphViews)
                line.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
        }

        private void Rebuild(PenButtonStyle.ScreenFrame frame, bool includeSkip, bool includePaintActions)
        {
            IReadOnlyList<SegmentationPenButton> buttons = Layout(includeSkip, includePaintActions);
            double downsample = parent.Downsample;
            List<CircleView> discs = new(buttons.Count * 2);
            List<PolyLineView> glyphs = [];
            List<(SegmentationPenButton Button, CircleView Glow)> glowViews = new(buttons.Count);

            for (int i = 0; i < buttons.Count; i++)
            {
                (double cx, double cy) = CenterOf(i, frame.ClientWidth, frame.Insets);
                GeometryCircle circle = new(parent.ScreenToWorld(cx, cy), RadiusPixels * downsample);
                Color color = DiscColor(buttons[i]);
                discs.Add(new CircleView(circle, color) { Alpha = PenButtonStyle.DiscAlpha });
                discs.Add(PenButtonStyle.RingFor(circle, color));
                glowViews.Add((buttons[i], PenButtonStyle.HoverGlowFor(circle)));

                foreach (GeometryVector2[] stroke in Glyph(buttons[i]))
                {
                    glyphs.Add(new PolyLineView(
                        stroke.Select(offset => parent.ScreenToWorld(cx + offset.X, cy + offset.Y)),
                        Color.White,
                        null,
                        GlyphLineWidthPixels * downsample));
                }
            }

            discViews = [.. discs];
            glyphViews = [.. glyphs];
            hoverGlows = [.. glowViews];
            cachedKey = (frame, includeSkip, includePaintActions);
        }

        private static Color DiscColor(SegmentationPenButton button) => button switch
        {
            SegmentationPenButton.Accept => new Color(30, 150, 60),
            SegmentationPenButton.Resubmit => new Color(40, 110, 200),
            SegmentationPenButton.ClearMask => new Color(130, 70, 170),
            _ => new Color(200, 140, 20),
        };

        /// <summary>The strokes of a button's symbol as pixel offsets from its centre (x right, y down).</summary>
        private static IEnumerable<GeometryVector2[]> Glyph(SegmentationPenButton button)
        {
            switch (button)
            {
                case SegmentationPenButton.Accept:
                    yield return [new(-13, 0), new(-4, 10), new(13, -11)];
                    break;
                case SegmentationPenButton.Resubmit:
                    // Three quarters of a circle, open at the top right, with its arrowhead there.
                    yield return [.. Enumerable.Range(0, 13).Select(i =>
                    {
                        double angle = Math.PI * (-0.25 - 1.5 * i / 12.0);
                        return new GeometryVector2(12 * Math.Cos(angle), 12 * Math.Sin(angle));
                    })];
                    yield return [new(-1, -9), new(8.5, -8.5), new(8, -18)];
                    break;
                case SegmentationPenButton.ClearMask:
                    yield return [new(-11, -11), new(11, -11), new(11, 11), new(-11, 11), new(-11, -11)];
                    yield return [new(-14, 14), new(14, -14)];
                    break;
                default:
                    yield return [new(-13, -11), new(-3, 0), new(-13, 11)];
                    yield return [new(1, -11), new(11, 0), new(1, 11)];
                    break;
            }
        }
    }
}
