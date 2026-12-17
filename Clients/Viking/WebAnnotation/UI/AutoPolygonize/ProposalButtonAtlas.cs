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
            // The paintbrush's handle; its ferrule, bristles and drop are drawn by PaintbrushCoverage.
            ProposalButtonKind.Paint => [[PaintbrushHandleEnd, PaintbrushHandleStart]],
            // The eye button's eye is drawn live over its oval (EyeGlyphRadius).
            _ => [],
        };

        /// <summary>
        /// Circumradius of the paint button's triangle before its corners are rounded, in button radii: each button has its
        /// own shape (circle, square, oval, triangle; James, 2026-12-17). Its corners are well rounded, which leaves the
        /// middle wide enough for the brush (James, 2026-12-17); the points sit about where a sharper triangle's did.
        /// </summary>
        internal const double TriangleCircumradius = 0.97;

        /// <summary>Corner radius of the paint button's triangle, in button radii.</summary>
        internal const double TriangleCornerRadius = 0.26;

        // The paintbrush (James, 2026-12-17, chosen from mock-ups): a handle leaning up to the left, a metal band (the ferrule) as
        // wide as the bristles, then straight-sided bristles whose painting edge is cut at a slight angle, longest on the right.
        // The bristles are see-through apart from a thin rim; paint fills their last 30% and wicks up them in thin pointed
        // streaks of different heights. A drop falls to the lower left. All in button radii, world y up.

        /// <summary>The handle's ends.</summary>
        internal static readonly GeometryVector2 PaintbrushHandleEnd = new(-0.095, 0.454), PaintbrushHandleStart = new(0.052, -0.036);

        /// <summary>Unit vector down the brush, from the handle to the painting edge.</summary>
        private static readonly GeometryVector2 BrushAxis = new(0.28635, -0.95812);

        /// <summary>Where the ferrule ends and the bristles start (the middle of that line).</summary>
        private static readonly GeometryVector2 BristlesStart = new(0.0957, -0.1827);

        private const double FerruleLength = 0.153, FerruleHalfWidth = 0.242, FerruleCornerRadius = 0.03;

        /// <summary>Bristles: half width, length along the axis at their middle, and the edge's slope (length gained per unit
        /// across; this sign makes the right side the longer one).</summary>
        private const double BristleHalfWidth = 0.22, BristleLength = 0.495, BristleEdgeSlope = -1.0 / 6;

        /// <summary>Half width of the white rim around the see-through bristles, and the painted fraction at the edge.</summary>
        private const double BristleRimHalfWidth = 0.022, PaintedFraction = 0.3;

        /// <summary>How far each paint streak wicks up, as a fraction of the bristles' length from the edge, across the brush.</summary>
        private static readonly double[] StreakReach = [0.50, 0.66, 0.44, 0.72, 0.52, 0.61, 0.46];

        private const double StreakHalfWidth = 0.02;

        /// <summary>The paint drop: centre and radius of its round part.</summary>
        private static readonly GeometryVector2 DropCenter = new(-0.48, -0.50);
        private const double DropRadius = 0.11;

        /// <summary>
        /// How much white the paintbrush's ferrule, bristles and drop put on point <paramref name="p"/> (the handle is a stroke
        /// of <see cref="Symbol"/>), all scaled by <paramref name="scale"/>. Coverage rather than a distance, because the
        /// bristles are a rim around a see-through middle.
        /// </summary>
        internal static float PaintbrushCoverage(GeometryVector2 p, double scale, double texel)
        {
            GeometryVector2 normal = new(BrushAxis.Y, -BrushAxis.X);
            double rx = p.X - BristlesStart.X * scale, ry = p.Y - BristlesStart.Y * scale;
            double u = (rx * BrushAxis.X + ry * BrushAxis.Y) / scale;   // along the brush, bristles at u > 0
            double v = (rx * normal.X + ry * normal.Y) / scale;         // across the brush

            // The ferrule: a box with slightly rounded corners, squared where the bristles meet it.
            double qx = Math.Abs(u + FerruleLength / 2) - (FerruleLength / 2 - FerruleCornerRadius);
            double qy = Math.Abs(v) - (FerruleHalfWidth - FerruleCornerRadius);
            double ferrule = Math.Sqrt(Math.Max(qx, 0) * Math.Max(qx, 0) + Math.Max(qy, 0) * Math.Max(qy, 0))
                             + Math.Min(Math.Max(qx, qy), 0) - FerruleCornerRadius;

            // The bristles: straight sides; the painting edge's signed distance (negative inside).
            double edge = (u - (BristleLength + BristleEdgeSlope * v)) / Math.Sqrt(1 + BristleEdgeSlope * BristleEdgeSlope);
            double bristles = Math.Max(Math.Abs(v) - BristleHalfWidth, Math.Max(-u, edge));
            double inside = Coverage(bristles * scale, texel);
            double rim = u > 0 ? Coverage((Math.Abs(bristles) - BristleRimHalfWidth) * scale, texel) : 0;

            // Paint: the last part of the bristles, its inner line parallel to the edge, and streaks wicked up from it.
            double paintBase = PaintedFraction * BristleLength;
            double paint = Coverage((-edge - paintBase) * scale, texel);
            for (int k = 0; k < StreakReach.Length; k++)
            {
                double centre = (-0.5 + (k + 0.5) / StreakReach.Length) * 2 * BristleHalfWidth * 0.86;
                double reach = StreakReach[k] * BristleLength;
                double up = Math.Max(0, Math.Min(1, (-edge - paintBase) / (reach - paintBase)));
                double streak = Math.Max(Math.Abs(v - centre) - StreakHalfWidth * (1 - up), -edge - reach);
                paint = Math.Max(paint, Coverage(streak * scale, texel));
            }

            // The drop: a disc with a point on top.
            GeometryVector2 c = DropCenter * scale;
            double r = DropRadius * scale;
            double disc = GeometryVector2.Distance(p, c) - r;
            double t = Math.Max(0, Math.Min(1, (p.Y - c.Y) / (2.3 * r)));
            double cone = GeometryVector2.Distance(p, new GeometryVector2(c.X, c.Y + 2.3 * r * t)) - r * Math.Pow(1 - t, 1.2);
            double drop = Coverage(Math.Min(disc, cone), texel);

            return (float)Math.Max(Math.Max(Coverage(ferrule * scale, texel), Math.Max(inside * paint, rim)), drop);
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
                        float glyphCoverage = Coverage(symbol, texel);
                        if (phase != ProposalButtonPhase.Armed && kind == ProposalButtonKind.Paint)
                            glyphCoverage = Math.Max(glyphCoverage, PaintbrushCoverage(p, scale, texel));
                        color = Vector4.Lerp(color, glyph.ToVector4(), glyphCoverage);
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
