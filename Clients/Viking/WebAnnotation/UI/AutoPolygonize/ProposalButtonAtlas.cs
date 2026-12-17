#nullable enable

using System;
using System.Collections.Generic;
using Microsoft.Xna.Framework;
using WebAnnotation.UI.Commands;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// The pictures of every look of the proposal buttons, rasterised once into one texture atlas: a row per button kind and
    /// hover state, a column per <see cref="ProposalButtonPhase"/>. Each frame then draws one textured quad per button, scaled
    /// to the layout's radius, instead of building circles, polylines and labels.
    /// </summary>
    /// <remarks>
    /// The shapes are drawn from signed distance functions with one pixel of anti-aliasing, so the edges are smooth at every
    /// mip level. Colours are not premultiplied, to match the viewer's SourceAlpha / InverseSourceAlpha blending; mip levels
    /// are averaged premultiplied so transparent texels do not darken the edges.
    /// </remarks>
    internal static class ProposalButtonAtlas
    {
        /// <summary>Side of one cell, in texels.</summary>
        internal const int CellPixels = 128;

        /// <summary>Button radius inside a cell, in texels; the rest of the cell is a transparent margin for the mip levels.</summary>
        internal const double ButtonRadiusPixels = 56;

        internal const int Columns = 4;
        /// <summary>Two rows (plain, hovered) for each <see cref="ProposalButtonKind"/>, rounded up to a power of two.</summary>
        internal const int Rows = 8;
        internal const int Width = Columns * CellPixels;
        internal const int Height = Rows * CellPixels;

        /// <summary>How much darker a pressed button is drawn.</summary>
        private const float PressedShade = 0.65f;

        /// <summary>How far a hovered button's fill moves towards white.</summary>
        private const float HoverTint = 0.25f;

        /// <summary>A pressed button shrinks to this fraction of its radius, so it looks pushed in.</summary>
        internal const double PressedScale = 0.92;

        /// <summary>Half the side of the hide square, as a fraction of the button radius, so its area is close to the circle's.</summary>
        private const double SquareHalfSide = 0.88;

        /// <summary>Corner radius of the hide square, as a fraction of its half side.</summary>
        private const double SquareCornerFraction = 0.35;

        /// <summary>Width of the outline, inside the shape's edge, as a fraction of the button radius.</summary>
        private const double OutlineFraction = 0.1;

        /// <summary>Half the width of the check, X and "?" strokes, as a fraction of the button radius.</summary>
        private const double StrokeHalfWidth = 0.08;

        internal static readonly Color AcceptColor = new(20, 170, 60);
        internal static readonly Color HideColor = new(225, 35, 35);

        /// <summary>The paint mask button's fill: a blue triangle with a white paintbrush (Becca, 2026-12-17).</summary>
        internal static readonly Color PaintColor = new(30, 100, 220);

        /// <summary>The eye button's fill: gray and see-through, so it stays quieter than accept and hide.</summary>
        internal static readonly Color EyeColor = new(128, 128, 128, 115);

        /// <summary>The eye button's oval, half width and half height in button radii.</summary>
        internal const double EyeOvalHalfWidth = 1.0, EyeOvalHalfHeight = 0.72;

        /// <summary>
        /// Radius of the eye drawn in the eye button, in button radii. The atlas holds only the oval; the eye itself is the
        /// annotations' animated hide eye, drawn over it each frame so it opens on hover (<c>AutoCirclePolygonizeController.DrawEyes</c>).
        /// The eye is ±0.65 of its radius wide, so it fills about 62% of the oval's width; the closed eye's lashes, the
        /// lowest part once the eye is centred, stay just inside the border (user, 2026-12-04: it looked small).
        /// </summary>
        internal const double EyeGlyphRadius = 0.95 * EyeOvalHalfWidth;

        /// <summary>Half the side of the quad that shows a button of world <paramref name="radius"/>: the cell plus its margin.</summary>
        internal static double QuadHalfSize(double radius) => radius * (CellPixels / 2.0) / ButtonRadiusPixels;

        /// <summary>The cell of a look: column = phase, row = kind and hover.</summary>
        internal static (int Column, int Row) CellOf(ProposalButtonKind kind, ProposalButtonPhase phase, bool hovered) =>
            ((int)phase, (int)kind * 2 + (hovered ? 1 : 0));

        /// <summary>The texture coordinates of a look's cell: top left and bottom right.</summary>
        internal static (Vector2 TopLeft, Vector2 BottomRight) UvOf(ProposalButtonKind kind, ProposalButtonPhase phase, bool hovered)
        {
            (int column, int row) = CellOf(kind, phase, hovered);
            return (new Vector2((float)column / Columns, (float)row / Rows),
                    new Vector2((float)(column + 1) / Columns, (float)(row + 1) / Rows));
        }

        /// <summary>The fill of <paramref name="kind"/> in <paramref name="phase"/>: darker when pressed, lighter when hovered.</summary>
        internal static Color FillColor(ProposalButtonKind kind, ProposalButtonPhase phase, bool hovered)
        {
            Color color = kind switch
            {
                ProposalButtonKind.Accept => AcceptColor,
                ProposalButtonKind.Hide => HideColor,
                ProposalButtonKind.Paint => PaintColor,
                _ => EyeColor,
            };
            if (phase == ProposalButtonPhase.Pressed)
                return new Color((int)(color.R * PressedShade), (int)(color.G * PressedShade), (int)(color.B * PressedShade), (int)color.A);
            if (hovered)
                return Color.Lerp(color, Color.White, HoverTint);
            return color;
        }

        /// <summary>
        /// The strokes of a button's symbol as offsets from its centre in button radii, world y up: the check follows the
        /// segmentation pen buttons' check, the X spans most of the square.
        /// </summary>
        internal static GeometryVector2[][] Symbol(ProposalButtonKind kind) => kind switch
        {
            ProposalButtonKind.Accept => [[new(-0.43, 0), new(-0.13, -0.33), new(0.43, 0.37)]],
            ProposalButtonKind.Hide => [[new(-0.42, -0.42), new(0.42, 0.42)], [new(-0.42, 0.42), new(0.42, -0.42)]],
            // The paintbrush's handle; its bristles are a wider shape (PaintbrushDistance).
            ProposalButtonKind.Paint => [[PaintbrushHandleEnd, PaintbrushHandleStart]],
            // The eye button's eye is drawn live over its oval (EyeGlyphRadius).
            _ => [],
        };

        /// <summary>
        /// Circumradius of the paint button's triangle before its corners are rounded, in button radii: each button has its
        /// own shape (circle, square, oval, triangle; James, 2026-12-17), and this one fills about as much of its cell.
        /// </summary>
        internal const double TriangleCircumradius = 1.15;

        /// <summary>Corner radius of the paint button's triangle, in button radii.</summary>
        internal const double TriangleCornerRadius = 0.08;

        /// <summary>The paintbrush, in button radii, world y up: a thin handle from the upper right down to a wider metal
        /// band (the ferrule), then bristles that swell and taper to a point at the lower left, where the triangle is wide.</summary>
        internal static readonly GeometryVector2 PaintbrushHandleEnd = new(0.15, 0.32), PaintbrushHandleStart = new(-0.07, -0.02);

        /// <summary>Where the ferrule ends and the bristles start, and the bristles' tip, in button radii.</summary>
        internal static readonly GeometryVector2 PaintbrushBristles = new(-0.14, -0.13), PaintbrushTip = new(-0.38, -0.58);

        /// <summary>Half widths of the ferrule and of the bristles at their widest, in button radii.</summary>
        private const double FerruleHalfWidth = 0.1, BristleHalfWidth = 0.16;

        /// <summary>
        /// Signed distance to the paintbrush's ferrule and bristles, all scaled by <paramref name="scale"/>. The bristles'
        /// half width runs as √(1 - t) along them, so they are full near the ferrule and come to a point at the tip.
        /// </summary>
        private static double BristlesDistance(GeometryVector2 p, double scale)
        {
            double ferrule = SegmentDistance(p, PaintbrushHandleStart * scale, PaintbrushBristles * scale) - FerruleHalfWidth * scale;

            GeometryVector2 a = PaintbrushBristles * scale, b = PaintbrushTip * scale;
            GeometryVector2 ab = b - a;
            double lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
            double t = Math.Max(0, Math.Min(1, ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lengthSquared));
            double halfWidth = BristleHalfWidth * scale * Math.Sqrt(1 - t);
            double bristles = GeometryVector2.Distance(p, new GeometryVector2(a.X + ab.X * t, a.Y + ab.Y * t)) - halfWidth;
            return Math.Min(ferrule, bristles);
        }

        /// <summary>The "?" as strokes in button radii, world y up: a hook, a short stem, and a dot (<see cref="QuestionDot"/>).</summary>
        internal static GeometryVector2[][] QuestionMark { get; } = BuildQuestionMark();

        /// <summary>Centre and radius of the dot of the "?", in button radii.</summary>
        internal static readonly (GeometryVector2 Center, double Radius) QuestionDot = (new GeometryVector2(0, -0.42), 0.1);

        /// <summary>
        /// Every mip level of the atlas, largest first, as non-premultiplied texels in rows from the top. Level 0 is
        /// <see cref="Width"/> x <see cref="Height"/>; each next level halves both, down to 1 x 1.
        /// </summary>
        internal static List<Color[]> BuildMipLevels()
        {
            Vector4[] premultiplied = RasterizeLevelZero();
            List<Color[]> levels = [ToColors(premultiplied)];

            int width = Width, height = Height;
            while (width > 1 || height > 1)
            {
                int nextWidth = Math.Max(1, width / 2), nextHeight = Math.Max(1, height / 2);
                Vector4[] next = new Vector4[nextWidth * nextHeight];
                for (int y = 0; y < nextHeight; y++)
                {
                    for (int x = 0; x < nextWidth; x++)
                    {
                        int x0 = Math.Min(2 * x, width - 1), x1 = Math.Min(2 * x + 1, width - 1);
                        int y0 = Math.Min(2 * y, height - 1), y1 = Math.Min(2 * y + 1, height - 1);
                        next[y * nextWidth + x] = (premultiplied[y0 * width + x0] + premultiplied[y0 * width + x1] +
                                                   premultiplied[y1 * width + x0] + premultiplied[y1 * width + x1]) / 4f;
                    }
                }

                premultiplied = next;
                width = nextWidth;
                height = nextHeight;
                levels.Add(ToColors(premultiplied));
            }

            return levels;
        }

        /// <summary>Level 0, premultiplied (rgb already times alpha), in 0..1.</summary>
        private static Vector4[] RasterizeLevelZero()
        {
            Vector4[] texels = new Vector4[Width * Height];
            foreach (ProposalButtonKind kind in new[] { ProposalButtonKind.Accept, ProposalButtonKind.Hide, ProposalButtonKind.Eye, ProposalButtonKind.Paint })
            {
                foreach (ProposalButtonPhase phase in new[] { ProposalButtonPhase.Idle, ProposalButtonPhase.Pressed, ProposalButtonPhase.Waiting, ProposalButtonPhase.Armed })
                {
                    foreach (bool hovered in new[] { false, true })
                    {
                        (int column, int row) = CellOf(kind, phase, hovered);
                        RasterizeCell(texels, column * CellPixels, row * CellPixels, kind, phase, hovered);
                    }
                }
            }

            return texels;
        }

        private static void RasterizeCell(Vector4[] texels, int left, int top, ProposalButtonKind kind, ProposalButtonPhase phase, bool hovered)
        {
            double scale = phase == ProposalButtonPhase.Pressed ? PressedScale : 1;
            Color fill = FillColor(kind, phase, hovered);
            // The eye keeps its black border; hovered, its fill is lighter and less see-through instead.
            Color outline = hovered && kind != ProposalButtonKind.Eye ? Color.White : Color.Black;
            Color glyph = phase == ProposalButtonPhase.Armed
                ? PenButtonStyle.LabelColorFor(fill)
                : kind is ProposalButtonKind.Accept or ProposalButtonKind.Paint ? Color.White : Color.Black;
            if (kind is ProposalButtonKind.Eye or ProposalButtonKind.Paint)
            {
                // One click acts, so they have no "?": every phase shows the plain look (the eye's oval, which the live eye
                // is drawn on; the paintbrush).
                glyph = kind == ProposalButtonKind.Eye ? Color.Black : Color.White;
                phase = phase == ProposalButtonPhase.Pressed ? phase : ProposalButtonPhase.Idle;
            }

            GeometryVector2[][]? strokes = phase switch
            {
                ProposalButtonPhase.Idle => Symbol(kind),
                ProposalButtonPhase.Armed => QuestionMark,
                _ => null,
            };

            double texel = 1 / ButtonRadiusPixels;
            double half = CellPixels / 2.0;
            for (int y = 0; y < CellPixels; y++)
            {
                for (int x = 0; x < CellPixels; x++)
                {
                    // Button radii, origin at the cell centre, y up.
                    GeometryVector2 p = new((x + 0.5 - half) * texel, (half - (y + 0.5)) * texel);

                    double shape = kind switch
                    {
                        ProposalButtonKind.Accept => Math.Sqrt(p.X * p.X + p.Y * p.Y) - scale,
                        ProposalButtonKind.Paint => RoundedTriangleDistance(p, TriangleCircumradius * scale, TriangleCornerRadius * scale),
                        ProposalButtonKind.Hide => RoundedSquareDistance(p, SquareHalfSide * scale, SquareHalfSide * scale * SquareCornerFraction),
                        _ => EllipseDistance(p, EyeOvalHalfWidth * scale, EyeOvalHalfHeight * scale),
                    };

                    float alpha = Coverage(shape, texel);
                    if (alpha <= 0)
                        continue;

                    // Outline inside the edge, fill inside that, then the symbol on top.
                    Vector4 color = Vector4.Lerp(outline.ToVector4(), fill.ToVector4(), Coverage(shape + OutlineFraction * scale, texel));
                    if (strokes is not null)
                    {
                        double symbol = StrokesDistance(p, strokes, scale);
                        if (phase == ProposalButtonPhase.Armed)
                            symbol = Math.Min(symbol, GeometryVector2.Distance(p, QuestionDot.Center * scale) - QuestionDot.Radius * scale);
                        else if (kind == ProposalButtonKind.Paint)
                            symbol = Math.Min(symbol, BristlesDistance(p, scale));
                        color = Vector4.Lerp(color, glyph.ToVector4(), Coverage(symbol, texel));
                    }

                    texels[(top + y) * Width + left + x] = new Vector4(color.X * alpha, color.Y * alpha, color.Z * alpha, alpha);
                }
            }
        }

        /// <summary>How much of a texel a shape covers, from its signed distance (negative inside), with one texel of blur.</summary>
        private static float Coverage(double distance, double texel) => (float)Math.Max(0, Math.Min(1, 0.5 - distance / texel));

        /// <summary>Signed distance to an axis-aligned ellipse, close enough near its edge for one texel of anti-aliasing.</summary>
        internal static double EllipseDistance(GeometryVector2 p, double halfWidth, double halfHeight)
        {
            double k0 = Math.Sqrt(p.X * p.X / (halfWidth * halfWidth) + p.Y * p.Y / (halfHeight * halfHeight));
            if (k0 <= 0)
                return -Math.Min(halfWidth, halfHeight);
            double k1 = Math.Sqrt(p.X * p.X / Math.Pow(halfWidth, 4) + p.Y * p.Y / Math.Pow(halfHeight, 4));
            return k0 * (k0 - 1) / k1;
        }

        /// <summary>
        /// Signed distance to an upward equilateral triangle of circumradius <paramref name="circumradius"/> (before rounding),
        /// centred on its bounding box rather than its centroid, with corners rounded by <paramref name="cornerRadius"/>.
        /// </summary>
        internal static double RoundedTriangleDistance(GeometryVector2 p, double circumradius, double cornerRadius)
        {
            // Inigo Quilez's equilateral triangle about its centroid (vertices (±h, -h/√3) and (0, 2h/√3), h = half the
            // side); the centroid is circumradius / 4 below the box centre.
            double k = Math.Sqrt(3);
            double h = circumradius * k / 2;
            double x = Math.Abs(p.X) - h, y = p.Y + circumradius / 4 + h / k;
            if (x + k * y > 0)
                (x, y) = ((x - k * y) / 2, (-k * x - y) / 2);
            x -= Math.Max(-2 * h, Math.Min(0, x));
            return -Math.Sqrt(x * x + y * y) * Math.Sign(y) - cornerRadius;
        }

        private static double RoundedSquareDistance(GeometryVector2 p, double halfSide, double cornerRadius)
        {
            double inner = halfSide - cornerRadius;
            double qx = Math.Abs(p.X) - inner, qy = Math.Abs(p.Y) - inner;
            double outside = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0));
            return outside + Math.Min(Math.Max(qx, qy), 0) - cornerRadius;
        }

        /// <summary>Signed distance to strokes of <see cref="StrokeHalfWidth"/> with round ends, all scaled by <paramref name="scale"/>.</summary>
        private static double StrokesDistance(GeometryVector2 p, GeometryVector2[][] strokes, double scale)
        {
            double best = double.MaxValue;
            foreach (GeometryVector2[] stroke in strokes)
            {
                for (int i = 1; i < stroke.Length; i++)
                    best = Math.Min(best, SegmentDistance(p, stroke[i - 1] * scale, stroke[i] * scale));
            }

            return best - StrokeHalfWidth * scale;
        }

        private static double SegmentDistance(GeometryVector2 p, GeometryVector2 a, GeometryVector2 b)
        {
            GeometryVector2 ab = b - a;
            double lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
            double t = lengthSquared <= 0 ? 0 : Math.Max(0, Math.Min(1, ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lengthSquared));
            return GeometryVector2.Distance(p, new GeometryVector2(a.X + ab.X * t, a.Y + ab.Y * t));
        }

        private static GeometryVector2[][] BuildQuestionMark()
        {
            // The hook: an arc round (0, 0.2) from upper left, over the top, down to its bottom, then the stem.
            const int segments = 24;
            const double radius = 0.26;
            GeometryVector2 center = new(0, 0.2);
            double start = Math.PI * 160 / 180, end = -Math.PI / 2;
            List<GeometryVector2> hook = new(segments + 2);
            for (int i = 0; i <= segments; i++)
            {
                double angle = start + (end - start) * i / segments;
                hook.Add(new GeometryVector2(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle)));
            }

            hook.Add(new GeometryVector2(0, -0.2));
            return [hook.ToArray()];
        }

        private static Color[] ToColors(Vector4[] premultiplied)
        {
            Color[] colors = new Color[premultiplied.Length];
            for (int i = 0; i < premultiplied.Length; i++)
            {
                Vector4 v = premultiplied[i];
                colors[i] = v.W <= 0 ? Color.Transparent : new Color(v.X / v.W, v.Y / v.W, v.Z / v.W, v.W);
            }

            return colors;
        }
    }
}
