#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Microsoft.Xna.Framework;
using VikingXNAGraphics;
using Viking.UI.Controls;
using GeometryCircle = Geometry.Circle;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation.UI.Commands
{
    /// <summary>
    /// Look shared by the on-screen pen buttons (choice buttons, accept/skip, cancel): an opaque disc framed by the same
    /// ring the polygon vertices use, with a caption colour chosen to read on the disc.
    /// </summary>
    internal static class PenButtonStyle
    {
        /// <summary>
        /// Where the viewer's screen sits in the world: the world positions of the top-left pixel and of one pixel right of
        /// and below it. Buttons pinned to the screen rebuild their views only when this, the viewer size or the docked
        /// chrome changes (a pan, zoom, rotation or resize), not on every frame.
        /// </summary>
        internal readonly record struct ScreenFrame(GeometryVector2 Origin, GeometryVector2 OnePixelRight, GeometryVector2 OnePixelDown, int ClientWidth, System.Windows.Forms.Padding Insets)
        {
            public static ScreenFrame Of(SectionViewerControl parent) => new(
                parent.ScreenToWorld(0, 0), parent.ScreenToWorld(1, 0), parent.ScreenToWorld(0, 1),
                parent.ClientSize.Width, parent.DockedChromeInsets);
        }

        /// <summary>The ring is drawn at the disc's own radius, so its band is the outermost slice of the button.</summary>
        internal const double RingScale = 1.0;

        /// <summary>Opaque border band, as a fraction of the button radius.</summary>
        internal const double RingThickness = 0.05;

        /// <summary>Soft fade inside the border band, as a fraction of the button radius.</summary>
        internal const double RingFade = 0.05;

        /// <summary>Opacity of the button fill, so the image under a button shows through.</summary>
        internal const float DiscAlpha = 0.5f;

        /// <summary>Opacity of the white glow over a hovered button's disc.</summary>
        internal const float HoverGlowAlpha = 0.3f;

        /// <summary>Opacity of the dark disc over a pressed button's disc.</summary>
        internal const float PressedShadeAlpha = 0.35f;

        /// <summary>How far a pressed button's shade is inset from its rim, as a fraction of the radius: it reads as pushed in.</summary>
        internal const double PressedInset = 0.08;

        /// <summary>
        /// The one place canvas button effects live (user, 2026-12-04: every button shows hover and press). For each
        /// (<c>Key</c>, <c>Disc</c>), asks <paramref name="layer"/> for the state of the button named Key
        /// (<see cref="Viking.UI.CanvasButtonLayer.StateOf"/>) and draws over its disc: hovered, a white glow that brightens
        /// any fill; pressed, a dark disc inset from the rim. Normal draws nothing. Call it after the discs, before the glyphs.
        /// The key must be the <c>CanvasButton.HoverKey</c> the button's <c>ButtonAt</c> returns.
        /// </summary>
        internal static void DrawEffects(Microsoft.Xna.Framework.Graphics.GraphicsDevice device, VikingXNA.Scene scene,
                                         Viking.UI.CanvasButtonLayer layer, IEnumerable<(object Key, GeometryCircle Disc)> buttons)
        {
            List<CircleView> effects = [];
            foreach ((object key, GeometryCircle disc) in buttons)
            {
                switch (layer.StateOf(key))
                {
                    case Viking.UI.CanvasButtonVisualState.Hovered:
                        effects.Add(new CircleView(disc, Color.White) { Alpha = HoverGlowAlpha });
                        break;
                    case Viking.UI.CanvasButtonVisualState.Pressed:
                        effects.Add(new CircleView(new GeometryCircle(disc.Center, disc.Radius * (1 - PressedInset)), Color.Black) { Alpha = PressedShadeAlpha });
                        break;
                }
            }

            if (effects.Count > 0)
                CircleView.Draw(device, scene, OverlayStyle.Alpha, [.. effects]);
        }

        /// <summary><see cref="DrawEffects"/> for <see cref="VikingXNAGraphics.Controls.CircularButton"/>s, which are their own keys.</summary>
        internal static void DrawEffects(Microsoft.Xna.Framework.Graphics.GraphicsDevice device, VikingXNA.Scene scene,
                                         Viking.UI.CanvasButtonLayer layer, IEnumerable<VikingXNAGraphics.Controls.CircularButton> buttons) =>
            DrawEffects(device, scene, layer, buttons.Select(b => ((object)b, b.Circle)));

        /// <summary>Luminance above which a disc is light enough that black text reads better than white.</summary>
        private const double DarkTextLuminanceThreshold = 0.4;

        /// <summary>Longest word, in characters, that fits a button caption at full font size.</summary>
        private const int FullSizeWordLength = 9;

        /// <summary>Smallest fraction of the full font size a long word may shrink to.</summary>
        private const double MinimumFontScale = 0.6;

        /// <summary>
        /// The polygon-vertex ring (see <see cref="RingCircleView"/>) framing a button disc of <paramref name="disc"/>.
        /// Draw it after the disc.
        /// </summary>
        internal static RingCircleView RingFor(GeometryCircle disc, Color color) =>
            new(new GeometryCircle(disc.Center, disc.Radius * RingScale), color)
            {
                SolidStart = (float)(1 - RingThickness),
                FadeStart = (float)(1 - RingThickness - RingFade),
            };

        /// <summary>Black or white, whichever has the better contrast on a disc of <paramref name="background"/>.</summary>
        internal static Color LabelColorFor(Color background) =>
            RelativeLuminance(background) > DarkTextLuminanceThreshold ? Color.Black : Color.White;

        /// <summary>WCAG relative luminance (0 black .. 1 white) of an sRGB color; alpha is ignored.</summary>
        internal static double RelativeLuminance(Color color)
        {
            static double Linear(byte channel)
            {
                double c = channel / 255.0;
                return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
            }

            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }

        /// <summary>
        /// Fraction (<see cref="MinimumFontScale"/>..1) of the base caption font size to use so the longest word of
        /// <paramref name="text"/> still fits across the button.
        /// </summary>
        internal static double LabelFontScale(string text)
        {
            int longestWord = text
                .Split([' ', '\r', '\n'], StringSplitOptions.RemoveEmptyEntries)
                .Select(word => word.Length)
                .DefaultIfEmpty(0)
                .Max();
            if (longestWord <= FullSizeWordLength)
                return 1;

            return Math.Max(MinimumFontScale, (double)FullSizeWordLength / longestWord);
        }
    }
}
