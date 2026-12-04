#nullable enable

using System;
using System.Linq;
using System.Windows.Forms;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking.UI.Controls;
using VikingXNAGraphics;
using GeometryCircle = Geometry.Circle;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// The red X pinned to the top right corner of the viewer that cancels the pen command in progress. It sits in the
    /// same place for every pen command so a pen user always knows where to find it.
    /// </summary>
    /// <remarks>
    /// Layout and hit testing are pure screen-pixel arithmetic (<see cref="CenterOf"/>, <see cref="HitTest"/>), so they
    /// do not depend on the camera. Drawing converts the pixel position to world space every frame, because the button
    /// stays put on screen while the view pans and zooms. Call <see cref="Draw"/> from the render thread only.
    /// </remarks>
    internal sealed class PenCancelButton(SectionViewerControl parent)
    {
        /// <summary>Radius of the button in screen pixels. Large enough for a pen tip.</summary>
        internal const double RadiusPixels = 38;

        private const double MarginPixels = 24;
        private const double GapBelowPixels = 14;
        private const double GlyphLineWidthPixels = 5;
        private const double GlyphHalfSizePixels = 9;

        /// <summary>How far above the disc centre the X sits, leaving the lower half for the caption.</summary>
        private const double GlyphRaisePixels = 10;

        /// <summary>How far below the disc centre the caption's middle sits.</summary>
        private const double CaptionDropPixels = 17;

        private const double CaptionFontPixels = 13;
        

        /// <summary>
        /// Distance in screen pixels from the top of the viewer below which other pen chrome may be stacked without
        /// touching the cancel button.
        /// </summary>
        internal const double ReservedTopPixels = MarginPixels + 2 * RadiusPixels + GapBelowPixels;

        /// <summary>Red of the X and the ring. The disc behind them is 50% black.</summary>
        private static readonly Color RedColor = new(235, 40, 40);

        private LabelView? caption;

        /// <summary>The views drawn for <see cref="cachedFrame"/>; rebuilt only when the screen frame changes.</summary>
        private PenButtonStyle.ScreenFrame? cachedFrame;
        private CircleView[] discViews = [];
        /// <summary>The disc drawn for <see cref="cachedFrame"/>, in world space; its hover and press look is <see cref="PenButtonStyle.DrawEffects"/>.</summary>
        private GeometryCircle? disc;
        private PolyLineView[] glyphViews = [];

        private readonly SectionViewerControl parent = parent ?? throw new ArgumentNullException(nameof(parent));

        /// <summary>
        /// Screen position of the centre of the button for a viewer <paramref name="clientWidth"/> pixels wide.
        /// <paramref name="insets"/> are the parts of the viewer covered by docked controls
        /// (<see cref="SectionViewerControl.DockedChromeInsets"/>); the button sits just inside them.
        /// </summary>
        internal static (double X, double Y) CenterOf(int clientWidth, Padding insets = default) =>
            (clientWidth - insets.Right - MarginPixels - RadiusPixels, insets.Top + MarginPixels + RadiusPixels);

        /// <summary>True when the screen point (<paramref name="x"/>, <paramref name="y"/>) is on the button.</summary>
        internal static bool HitTest(int clientWidth, double x, double y, Padding insets = default)
        {
            (double cx, double cy) = CenterOf(clientWidth, insets);
            double dx = x - cx;
            double dy = y - cy;
            return dx * dx + dy * dy <= RadiusPixels * RadiusPixels;
        }

        /// <summary>True when the screen point is on the button of this viewer.</summary>
        internal bool HitTest(double x, double y) => HitTest(parent.ClientSize.Width, x, y, parent.DockedChromeInsets);

        /// <summary>
        /// The canvas button for this button at (<paramref name="x"/>, <paramref name="y"/>), running
        /// <paramref name="cancel"/> on a left click or pen tap, or null off it. Hover is tracked under this instance.
        /// </summary>
        internal Viking.UI.CanvasButton? ButtonAt(int x, int y, Action cancel) =>
            HitTest(x, y)
                ? new Viking.UI.CanvasButton(press =>
                {
                    if (press.IsPrimary)
                        cancel();
                })
                { HoverKey = this }
                : null;

        /// <summary>Draws the button over the scene. Depth testing should already be off.</summary>
        internal void Draw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            PenButtonStyle.ScreenFrame frame = PenButtonStyle.ScreenFrame.Of(parent);
            if (cachedFrame != frame)
                Rebuild(frame);

            // 50% black backing so the red X and white caption read on any tissue, then the red ring.
            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, discViews);
            if (disc is GeometryCircle drawn)
                PenButtonStyle.DrawEffects(graphicsDevice, scene, parent.ButtonLayer, [(this, drawn)]);

            foreach (PolyLineView line in glyphViews)
                line.Draw(graphicsDevice, scene, OverlayStyle.Alpha);

            if (parent.spriteBatch is null || parent.fontArial is null || caption is null)
                return;

            LabelView.Draw(parent.spriteBatch, parent.fontArial, scene, [caption]);
        }

        private void Rebuild(PenButtonStyle.ScreenFrame frame)
        {
            double downsample = parent.Downsample;
            (double cx, double cy) = CenterOf(frame.ClientWidth, frame.Insets);
            GeometryCircle disc = new(parent.ScreenToWorld(cx, cy), RadiusPixels * downsample);

            discViews = [new CircleView(disc, Color.Black) { Alpha = PenButtonStyle.DiscAlpha }, PenButtonStyle.RingFor(disc, RedColor)];
            this.disc = disc;
            glyphViews = [.. Glyph().Select(stroke => new PolyLineView(
                stroke.Select(offset => parent.ScreenToWorld(cx + offset.X, cy + offset.Y)),
                RedColor,
                null,
                GlyphLineWidthPixels * downsample))];

            caption ??= new LabelView("Cancel", GeometryVector2.Zero, Color.White, Alignment.CenterCenter, Anchor.CenterCenter, scaleFontWithScene: true);
            caption.Position = parent.ScreenToWorld(cx, cy + CaptionDropPixels);
            caption.FontSize = CaptionFontPixels * downsample;
            cachedFrame = frame;
        }

        /// <summary>The strokes of the X as pixel offsets from the centre (x right, y down).</summary>
        private static GeometryVector2[][] Glyph() =>
        [
            [new(-GlyphHalfSizePixels, -GlyphHalfSizePixels - GlyphRaisePixels), new(GlyphHalfSizePixels, GlyphHalfSizePixels - GlyphRaisePixels)],
            [new(-GlyphHalfSizePixels, GlyphHalfSizePixels - GlyphRaisePixels), new(GlyphHalfSizePixels, -GlyphHalfSizePixels - GlyphRaisePixels)],
        ];
    }
}
