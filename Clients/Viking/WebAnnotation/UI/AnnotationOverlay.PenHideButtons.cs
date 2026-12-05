using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking.Common;
using Viking.UI;
using VikingXNAGraphics;
using WebAnnotation.UI;
using WebAnnotation.UI.Commands;
using WebAnnotation.View;
using GeometryVector2 = Geometry.Vector2;

namespace WebAnnotation
{
    /// <summary>
    /// Where the closed-eye hide button of an annotation goes, and how big it is. Pure arithmetic so tests can pin it
    /// without a viewer.
    /// </summary>
    /// <remarks>
    /// The eye is placed consistently so the user finds it without it standing out (user, 2026-12-03):
    /// - a polygon with a laid-out label: on its own label row just above the ID (user, 2026-12-04;
    ///   <see cref="WebAnnotation.View.StructureLabelsBase.EyeRowSpot"/>), sized to the row;
    /// otherwise inside the shape it marks:
    /// - a circle: just outside its rim at the screen's top right, clear of neighbours (<see cref="OnRim"/>; user,
    ///   2026-12-04: annotators drag circles from the centre), half the size of the overlapped-link markers ("link
    ///   icons", <see cref="LabelLayout.CircleMarkerRadius"/> of the radius);
    /// - a polygon or closed curve: at the centre of its largest inscribed circle, sized as for that circle;
    /// - a polyline or open curve: at the midpoint of its longest segment, the size of a vertex point, and only when that
    ///   segment has room for it between its two end vertices.
    /// </remarks>
    internal static class PenHideButtonLayout
    {
        /// <summary>How much larger than its base size the eye is drawn (user: 50% larger radius on 2026-12-03, then 25% more on 2026-12-04).</summary>
        internal const double SizeScale = 1.5 * 1.25;

        /// <summary>The eye's radius as a fraction of the link markers' radius.</summary>
        internal const double FractionOfLinkMarker = 0.5 * SizeScale;

        /// <summary>Below this radius in screen pixels the eye is neither drawn nor clickable: too small to aim at.</summary>
        internal const double MinimumRadiusPixels = 4;

        /// <summary>The eye of a circle (or a polygon's inscribed circle) in world units: its centre, half a link marker.</summary>
        internal static (GeometryVector2 Center, double Radius) InsideCircle(Circle circle) =>
            (circle.Center, LabelLayout.CircleMarkerRadius * circle.Radius * FractionOfLinkMarker);

        /// <summary>Gap between a circle's rim and its eye, as a fraction of the eye's radius.</summary>
        internal const double RimGap = 0.15;

        /// <summary>Step between the rim spots tried when the preferred one is taken, in degrees.</summary>
        internal const double RimStepDegrees = 15;

        /// <summary>
        /// The eye of a circle in world units: just outside its rim toward <paramref name="topRight"/> (the screen's top
        /// right, where a window's close button is; user, 2026-12-04), so its centre stays free for dragging and nothing
        /// inside it (labels, link markers) is covered. When <paramref name="isClear"/> rejects that spot (a neighbouring
        /// annotation or another eye is there), the nearest clear spot around the rim, alternating sides in
        /// <see cref="RimStepDegrees"/> steps; when none is clear, the top right anyway. Same size as before, half a link marker.
        /// </summary>
        internal static (GeometryVector2 Center, double Radius) OnRim(Circle circle, GeometryVector2 topRight, Func<GeometryVector2, double, bool> isClear)
        {
            double eyeRadius = LabelLayout.CircleMarkerRadius * circle.Radius * FractionOfLinkMarker;
            double distance = circle.Radius + eyeRadius * (1 + RimGap);
            double length = Math.Sqrt(topRight.X * topRight.X + topRight.Y * topRight.Y);
            double preferred = length > 0 ? Math.Atan2(topRight.Y, topRight.X) : Math.PI / 4;

            GeometryVector2 At(double angle) =>
                new(circle.Center.X + distance * Math.Cos(angle), circle.Center.Y + distance * Math.Sin(angle));

            int steps = (int)Math.Round(180 / RimStepDegrees);
            for (int i = 0; i <= steps; i++)
            {
                foreach (int side in i == 0 || i == steps ? new[] { 1 } : new[] { -1, 1 })
                {
                    GeometryVector2 spot = At(preferred + side * i * RimStepDegrees * Math.PI / 180);
                    if (isClear is null || isClear(spot, eyeRadius))
                        return (spot, eyeRadius);
                }
            }

            return (At(preferred), eyeRadius);
        }

        /// <summary>The eye of a polygon in world units: inside it, at its largest inscribed circle.</summary>
        internal static (GeometryVector2 Center, double Radius) InsidePolygon(Polygon polygon) =>
            InsideCircle(polygon.MaximumInscribedCircle());

        /// <summary>
        /// The eye of a polyline in world units: the midpoint of its longest segment, <see cref="SizeScale"/> times a vertex
        /// point; null when that segment is too short to fit the eye between the vertex points at its ends.
        /// </summary>
        internal static (GeometryVector2 Center, double Radius)? OnLongestSegment(IReadOnlyList<GeometryVector2> points, double vertexRadius)
        {
            if (points is null || points.Count < 2 || !(vertexRadius > 0))
                return null;

            int longest = 0;
            double length = -1;
            for (int i = 0; i + 1 < points.Count; i++)
            {
                double d = GeometryVector2.Distance(points[i], points[i + 1]);
                if (d > length)
                {
                    length = d;
                    longest = i;
                }
            }

            // Room for the eye's diameter plus a vertex point's radius at each end.
            double eyeRadius = vertexRadius * SizeScale;
            if (length < 2 * eyeRadius + 2 * vertexRadius)
                return null;

            GeometryVector2 a = points[longest], b = points[longest + 1];
            return (new GeometryVector2((a.X + b.X) / 2, (a.Y + b.Y) / 2), eyeRadius);
        }

        /// <summary>
        /// The eye's screen centre and radius for a world spot, through <paramref name="worldToScreen"/>.
        /// False when it would be smaller than <see cref="MinimumRadiusPixels"/>.
        /// </summary>
        internal static bool TryPlace(GeometryVector2 worldCenter, double worldRadius, Func<GeometryVector2, GeometryVector2> worldToScreen,
                                      out GeometryVector2 screenCenter, out double screenRadius)
        {
            screenCenter = worldToScreen(worldCenter);
            double pixelsPerWorld = GeometryVector2.Distance(screenCenter, worldToScreen(worldCenter + new GeometryVector2(1, 0)));
            screenRadius = worldRadius * pixelsPerWorld;
            return screenRadius >= MinimumRadiusPixels;
        }

        /// <summary>True when the screen point is on the eye.</summary>
        internal static bool Contains(GeometryVector2 screenCenter, double screenRadius, double x, double y) =>
            GeometryVector2.DistanceSquared(screenCenter, new GeometryVector2(x, y)) <= screenRadius * screenRadius;

        /// <summary>
        /// The strokes of a closed eye, as offsets from the centre in units of the eye's radius (x right, y down): the closed
        /// lid, an arc sagging downward, and four lashes hanging from it.
        /// </summary>
        internal static GeometryVector2[][] Glyph() => Glyph(0);

        /// <summary>
        /// The eye's strokes at <paramref name="openness"/> (0 closed, 1 open), in units of the eye's radius (x right, y
        /// down), drawn black. The lower lid never moves; the upper lid lies on it when closed and swings up as the eye opens. The lashes
        /// hang from the closed lid and shrink away as it opens. The iris is a black ring around a clear pupil (<see cref="Iris"/>).
        /// </summary>
        internal static GeometryVector2[][] Glyph(double openness) => Glyph(openness, lashes: true);

        /// <summary>
        /// As <see cref="Glyph(double)"/>; with <paramref name="lashes"/> false an opening eye has no lashes (species without them, user
        /// 2026-12-04). The closed eye always has them: they are what make it read as closed.
        /// </summary>
        internal static GeometryVector2[][] Glyph(double openness, bool lashes)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            const int arcPoints = 11;
            GeometryVector2[] Arc(Func<double, GeometryVector2> lid) => [.. Enumerable.Range(0, arcPoints).Select(i => lid(-1 + 2.0 * i / (arcPoints - 1)))];

            List<GeometryVector2[]> strokes = [Arc(LowerLid)];
            if (o > 0.02)
                strokes.Add(Arc(t => UpperLid(t, o)));

            double lash = 1 - o;
            if (lash > 0.05 && (lashes || o <= 0))
            {
                foreach (double t in new[] { -0.75, -0.25, 0.25, 0.75 })
                {
                    GeometryVector2 root = UpperLid(t, o);
                    strokes.Add([root, root + new GeometryVector2(0.18 * t * lash, 0.26 * lash)]);
                }
            }

            return [.. strokes];
        }

        /// <summary>The closed eye's stroke width, as a fraction of the eye's radius; never thinner than <see cref="MinimumStrokePixels"/>.</summary>
        internal const double StrokeFraction = 0.14;

        /// <summary>The thinnest stroke drawn, in screen pixels, so a small eye stays visible.</summary>
        internal const double MinimumStrokePixels = 1.5;

        /// <summary>
        /// The closed eye (<see cref="Glyph()"/>) rasterized into a <paramref name="size"/>-pixel square whose edges are the
        /// eye's unit circle: per-pixel coverage 0..1, row-major, top row first (y down). Each pixel's coverage is how far its
        /// centre lies inside the nearest stroke, with one pixel of antialiasing, and the stroke width follows the same rule
        /// as the vector eye at this size (<see cref="StrokeFraction"/>, at least <see cref="MinimumStrokePixels"/>). Each mip
        /// level is rasterized on its own so a small eye keeps a visible, crisp line instead of an averaged grey one.
        /// </summary>
        internal static float[] RasterizeClosedEye(int size, double extraPixelsEachSide = 0)
        {
            float[] coverage = new float[size * size];
            double pixelsPerUnit = size / 2.0;
            double halfWidth = Math.Max(MinimumStrokePixels, StrokeFraction * pixelsPerUnit) / 2 + extraPixelsEachSide;
            List<(GeometryVector2 A, GeometryVector2 B)> segments = [];
            foreach (GeometryVector2[] stroke in Glyph(0))
            {
                for (int i = 0; i + 1 < stroke.Length; i++)
                {
                    segments.Add((new GeometryVector2((stroke[i].X + 1) * pixelsPerUnit, (stroke[i].Y + 1) * pixelsPerUnit),
                                  new GeometryVector2((stroke[i + 1].X + 1) * pixelsPerUnit, (stroke[i + 1].Y + 1) * pixelsPerUnit)));
                }
            }

            for (int row = 0; row < size; row++)
            {
                for (int col = 0; col < size; col++)
                {
                    GeometryVector2 p = new(col + 0.5, row + 0.5);
                    double nearest = double.MaxValue;
                    foreach ((GeometryVector2 a, GeometryVector2 b) in segments)
                        nearest = Math.Min(nearest, DistanceToSegment(p, a, b));

                    coverage[row * size + col] = (float)Math.Max(0.0, Math.Min(1.0, halfWidth + 0.5 - nearest));
                }
            }

            return coverage;
        }

        private static double DistanceToSegment(GeometryVector2 p, GeometryVector2 a, GeometryVector2 b)
        {
            GeometryVector2 ab = b - a;
            double lengthSquared = ab.X * ab.X + ab.Y * ab.Y;
            double t = lengthSquared <= 0 ? 0 : Math.Max(0.0, Math.Min(1.0, ((p.X - a.X) * ab.X + (p.Y - a.Y) * ab.Y) / lengthSquared));
            return GeometryVector2.Distance(p, new GeometryVector2(a.X + ab.X * t, a.Y + ab.Y * t));
        }

        /// <summary>The fixed lower lid at <paramref name="t"/> (-1 to 1, corner to corner).</summary>
        private static GeometryVector2 LowerLid(double t) => new(0.65 * t, -0.05 + 0.3 * (1 - t * t));

        /// <summary>The upper lid: on the lower lid when closed, arched up when open.</summary>
        private static GeometryVector2 UpperLid(double t, double o) => new(0.65 * t, -0.05 + (0.3 - 0.7 * o) * (1 - t * t));

        /// <summary>
        /// The iris, one fixed circle in units of the eye's radius (centred in the fully open eye), with the pupil a clear
        /// hole in it. It never moves or resizes; the lids crop it (<see cref="IrisTriangles"/>).
        /// </summary>
        internal static readonly GeometryVector2 IrisCenter = new(0, -0.1);

        /// <summary>The iris's radius, in units of the eye's radius.</summary>
        internal const double IrisRadius = 0.3;

        /// <summary>The pupil's radius, in units of the eye's radius.</summary>
        internal const double PupilRadius = 0.135;

        /// <summary>
        /// An eye's iris and pupil. The iris is a disc in units of the eye's radius; the pupil is any region, given as a test
        /// in units of the iris's radius from its centre (u right, v down), so every pupil shape is drawn by the same code.
        /// <paramref name="IrisColors"/> are the species' usual iris colours, one picked per location
        /// (<see cref="IrisColorOf"/>); <paramref name="ThirdEyelid"/> is true for animals with a nictitating membrane
        /// (<see cref="MembraneTriangles"/>); <paramref name="Lashes"/> is true for species with eyelashes (mammals).
        /// <paramref name="WhiteSclera"/> is true where the white of the eye shows around the iris (people); in the other
        /// species the iris fills the opening, and its corners get a darker shade of the iris colour.
        /// </summary>
        internal readonly record struct EyeAnatomy(GeometryVector2 IrisCenter, double IrisRadius, Func<double, double, bool> InPupil,
                                                   Color[] IrisColors, bool ThirdEyelid, bool Lashes, bool WhiteSclera)
        {
            /// <summary>True when the eye-unit point (<paramref name="x"/>, <paramref name="y"/>) is in the pupil.</summary>
            public bool IsPupil(double x, double y) => InPupil((x - IrisCenter.X) / IrisRadius, (y - IrisCenter.Y) / IrisRadius);
        }

        /// <summary>
        /// The pupil shapes an eye can have (Banks et al. 2015, Sci. Adv. 1:e1500391, on why pupils differ); see
        /// <see cref="AnatomyOf"/>.
        /// </summary>
        internal enum PupilKind
        {
            /// <summary>Round, as in people: a modest iris with white around it.</summary>
            Round,

            /// <summary>A vertical slit, as in cats in daylight (small ambush hunters), and in many snakes and crocodiles.</summary>
            CatSlit,

            /// <summary>
            /// A cat's slit in mid light: shorter and opened wider, a vertical football with pointed ends (user, 2026-12-04).
            /// </summary>
            CatMidLight,

            /// <summary>A horizontal bar with rounded ends, as in goats and sheep (grazing prey watching the horizon).</summary>
            GoatBar,

            /// <summary>A W, as in cuttlefish.</summary>
            CuttlefishW,

            /// <summary>A U-shaped crescent under a lobe of iris (the operculum) hanging from the top, as in skates and rays.</summary>
            SkateCrescent,

            /// <summary>A vertical row of pinholes, as a gecko's slit closes to in bright light.</summary>
            GeckoPinholes,

            /// <summary>A heart pointing down, as in fire-bellied toads.</summary>
            FrogHeart,
        }

        private static bool InEllipse(double u, double v, double halfWidth, double halfHeight) =>
            (u / halfWidth) * (u / halfWidth) + (v / halfHeight) * (v / halfHeight) < 1;

        /// <summary>The round, human eye: <see cref="IrisCenter"/>, <see cref="IrisRadius"/>, <see cref="PupilRadius"/>.</summary>
        // Brown is the most common human iris colour, so it is listed twice.
        internal static readonly EyeAnatomy Human = new(IrisCenter, IrisRadius, (u, v) => InEllipse(u, v, PupilRadius / IrisRadius, PupilRadius / IrisRadius),
            [new(99, 57, 29), new(99, 57, 29), new(142, 112, 58) /* hazel */, new(96, 130, 74) /* green */,
             new(88, 128, 176) /* blue */, new(124, 136, 148) /* grey */, new(176, 122, 44) /* amber */],
            ThirdEyelid: false, Lashes: true, WhiteSclera: true);

        /// <summary>
        /// Animals show little or no white: the iris fills most of the opening, so it is larger, and the lids crop it. It is
        /// centred where the human iris is, the middle of the fully open eye (upper lid -0.45, lower lid 0.25 at x = 0); set
        /// higher, the lower half of a goat's bar showed and the upper half was hidden.
        /// </summary>
        private static readonly GeometryVector2 AnimalIrisCenter = IrisCenter;

        internal const double AnimalIrisRadius = 0.44;

        /// <summary>
        /// Iris radius that covers the whole fully open eye from <see cref="IrisCenter"/>: its farthest points are the
        /// corners (±0.65, -0.05), 0.652 away.
        /// </summary>
        internal const double OpeningIrisRadius = 0.66;

        /// <summary>
        /// <paramref name="eye"/> with its iris filling the whole opening, corner to corner, as in fish, cephalopods,
        /// reptiles and amphibians, which show no sclera at all (user, 2026-12-04). The pupil keeps its size: its shape is
        /// given in <see cref="AnimalIrisRadius"/> units and scaled into the larger iris's.
        /// </summary>
        private static EyeAnatomy FillsOpening(EyeAnatomy eye)
        {
            Func<double, double, bool> pupil = eye.InPupil;
            double scale = OpeningIrisRadius / eye.IrisRadius;
            return eye with { IrisRadius = OpeningIrisRadius, InPupil = (u, v) => pupil(u * scale, v * scale) };
        }

        /// <summary>A cat's slit: tall and narrow, nearly the iris's height (as in daylight).</summary>
        internal static readonly EyeAnatomy Cat = new(AnimalIrisCenter, AnimalIrisRadius, (u, v) => InEllipse(u, v, 0.1, 0.85),
            [new(214, 162, 40) /* gold */, new(184, 180, 64) /* yellow-green */, new(112, 162, 72) /* green */,
             new(192, 112, 40) /* copper */, new(104, 156, 210) /* blue, as in Siamese */],
            ThirdEyelid: true, Lashes: true, WhiteSclera: true); // mammals: white, seen only at the corners (user, 2026-12-04)

        /// <summary>
        /// A cat's pupil in mid light: a vertical lens (the overlap of two circles), <see cref="CatMidLightHalfWidth"/> wide and
        /// <see cref="CatMidLightHalfHeight"/> tall in iris radii, so its ends stay pointed as the slit's do. Same cat otherwise.
        /// </summary>
        internal static readonly EyeAnatomy CatMidLight = Cat with { InPupil = (u, v) => InLens(u, v, CatMidLightHalfWidth, CatMidLightHalfHeight) };

        internal const double CatMidLightHalfWidth = 0.3, CatMidLightHalfHeight = 0.62;

        /// <summary>
        /// Inside the symmetric lens of half width <paramref name="halfWidth"/> and half height <paramref name="halfHeight"/>:
        /// inside both circles of radius R = (h² + w²) / 2w centred at (±(R - w), 0).
        /// </summary>
        private static bool InLens(double u, double v, double halfWidth, double halfHeight)
        {
            double r = (halfHeight * halfHeight + halfWidth * halfWidth) / (2 * halfWidth);
            double d = r - halfWidth;
            return (u - d) * (u - d) + v * v < r * r && (u + d) * (u + d) + v * v < r * r;
        }

        /// <summary>A goat's bar: wide and low, with rounded-square ends (a superellipse, exponent 4).</summary>
        internal static readonly EyeAnatomy Goat = new(AnimalIrisCenter, AnimalIrisRadius,
            (u, v) => Math.Pow(Math.Abs(u / 0.72), 4) + Math.Pow(Math.Abs(v / 0.24), 4) < 1,
            [new(198, 148, 58) /* amber */, new(206, 186, 112) /* pale gold */, new(138, 94, 50) /* brown */,
             new(132, 172, 204) /* blue */],
            ThirdEyelid: true, Lashes: true, WhiteSclera: true); // mammals: white, seen only at the corners

        /// <summary>
        /// A cuttlefish's W: a band along the curve v = 0.05 - 0.25 cos(2 pi u / 0.8), up at the middle and the ends, down
        /// between, tapering to the tips.
        /// </summary>
        internal static readonly EyeAnatomy Cuttlefish = FillsOpening(new(AnimalIrisCenter, AnimalIrisRadius, (u, v) =>
        {
            const double halfWidth = 0.8;
            if (Math.Abs(u) >= halfWidth)
                return false;

            double centre = 0.05 - 0.25 * Math.Cos(2 * Math.PI * u / halfWidth);
            double halfThickness = 0.04 + 0.16 * Math.Sqrt(1 - (u / halfWidth) * (u / halfWidth));
            return Math.Abs(v - centre) < halfThickness;
        }, [new(176, 166, 128) /* silvery gold */, new(150, 150, 146) /* silver */, new(160, 130, 80) /* bronze */],
           ThirdEyelid: false, Lashes: false, WhiteSclera: false));

        /// <summary>A skate's crescent: a round pupil with the operculum, a lobe of iris, hanging into it from the top.</summary>
        internal static readonly EyeAnatomy Skate = FillsOpening(new(AnimalIrisCenter, AnimalIrisRadius,
            (u, v) => u * u + v * v < 0.6 * 0.6 && u * u + (v + 0.3) * (v + 0.3) > 0.5 * 0.5,
            [new(150, 142, 92) /* olive gold */, new(112, 112, 92) /* grey-green */, new(132, 104, 70) /* brown */],
            ThirdEyelid: false, Lashes: false, WhiteSclera: false));

        /// <summary>A gecko's closed slit: four pinholes in a vertical row. Geckos have no movable lids to blink with.</summary>
        internal static readonly EyeAnatomy Gecko = FillsOpening(new(AnimalIrisCenter, AnimalIrisRadius,
            (u, v) => GeckoPinholeRows.Any(c => u * u + (v - c) * (v - c) < 0.13 * 0.13),
            [new(140, 140, 130) /* grey */, new(190, 160, 90) /* gold */, new(172, 92, 52) /* copper */,
             new(150, 44, 40) /* ruby */],
            ThirdEyelid: false, Lashes: false, WhiteSclera: false));

        private static readonly double[] GeckoPinholeRows = [-0.5, -0.17, 0.17, 0.5];

        /// <summary>A toad's heart, point down: (X^2 + Y^2 - 1)^3 - X^2 Y^3 &lt; 0 with Y up, scaled to half the iris.</summary>
        internal static readonly EyeAnatomy Frog = FillsOpening(new(AnimalIrisCenter, AnimalIrisRadius, (u, v) =>
        {
            double x = u / 0.5, y = -v / 0.5 + 0.1;
            double r = x * x + y * y - 1;
            return r * r * r - x * x * y * y * y < 0;
        }, [new(192, 152, 62) /* gold */, new(162, 150, 72) /* green-gold */, new(150, 98, 54) /* bronze */],
           ThirdEyelid: true, Lashes: false, WhiteSclera: false));

        /// <summary>
        /// The iris colour of <paramref name="locationId"/>'s eye, from its species' colours: the same for a location every
        /// time, taken from other bits of the mixed ID than <see cref="PupilOf"/>.
        /// </summary>
        internal static Color IrisColorOf(long locationId, EyeAnatomy eye)
        {
            ulong mixed = unchecked((ulong)locationId * 0x9E3779B97F4A7C15UL);
            mixed ^= mixed >> 29;
            return eye.IrisColors[(int)((mixed >> 32) % (ulong)eye.IrisColors.Length)];
        }

        /// <summary>
        /// How far the third eyelid has crossed the eye at <paramref name="openness"/>: 0 tucked into the inner corner, 1
        /// covering the opening. It sweeps across in the first 40% of a close, ahead of the lid, and on opening stays over
        /// the eye until the lid is 60% up, then slides back.
        /// </summary>
        internal static double MembraneCover(double openness) => Math.Max(0.0, Math.Min(1.0, (1 - openness) / 0.4));

        /// <summary>Slope of the third eyelid's leading edge (x per y): its lower part leads, so it sweeps slightly down.</summary>
        private const double MembraneEdgeSlope = 0.3;

        /// <summary>
        /// Triangles (eye units, x right, y down) of the third eyelid at <paramref name="openness"/>: a sheet from the inner
        /// corner (left) to a slanted leading edge, cropped to the opening between the lids. Empty when tucked away or closed.
        /// </summary>
        internal static List<GeometryVector2[]> MembraneTriangles(double openness, int columns = 48)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            double cover = MembraneCover(o);
            List<GeometryVector2[]> triangles = [];
            if (o <= 0 || cover <= 0)
                return triangles;

            // The leading edge crosses y = IrisCenter.Y at `lead`; it runs from wholly left of the eye to wholly right.
            double reach = 0.65 + MembraneEdgeSlope * 0.5;
            double lead = -reach + 2 * reach * cover;
            (double Top, double Bottom) Span(double x)
            {
                double t = x / 0.65;
                double top = UpperLid(t, o).Y, bottom = LowerLid(t).Y;
                // Covered where the edge, at this height, is right of x: y >= IrisCenter.Y + (x - lead) / slope.
                double from = Math.Max(top, Math.Min(bottom, IrisCenter.Y + (x - lead) / MembraneEdgeSlope));
                return (from, Math.Max(from, bottom));
            }

            for (int i = 0; i < columns; i++)
            {
                double xl = -0.65 + 1.3 * i / columns, xr = -0.65 + 1.3 * (i + 1) / columns;
                var l = Span(xl);
                var r = Span(xr);
                if (l.Bottom - l.Top <= 0 && r.Bottom - r.Top <= 0)
                    continue;

                GeometryVector2 a = new(xl, l.Top), b = new(xr, r.Top), c = new(xl, l.Bottom), d = new(xr, r.Bottom);
                triangles.Add([a, b, c]);
                triangles.Add([b, d, c]);
            }

            return triangles;
        }

        /// <summary>
        /// The pupil of <paramref name="locationId"/>'s eye: the same for a location every time, drawn from
        /// <see cref="PupilRarity"/>. The ID is mixed first so neighbouring IDs differ.
        /// </summary>
        internal static PupilKind PupilOf(long locationId)
        {
            ulong mixed = unchecked((ulong)locationId * 0x9E3779B97F4A7C15UL);
            mixed ^= mixed >> 29;
            int roll = (int)(mixed % 100UL);
            foreach ((PupilKind kind, int percent) in PupilRarity)
            {
                if (roll < percent)
                    return kind;
                roll -= percent;
            }

            return PupilKind.Round;
        }

        /// <summary>
        /// How far an open eye glances from the centre, in eye units (y down): sideways, up, and down. Down reaches furthest,
        /// as people glance down more than up (user, 2026-12-04); a pupil partly under the lower lid reads as looking down.
        /// </summary>
        internal const double GazeReachX = 0.15, GazeReachUp = 0.06, GazeReachDown = 0.10;

        /// <summary>The longest small glance, in eye units: most glances are short steps from where the eye looks now.</summary>
        internal const double GazeStep = 0.06;

        /// <summary>Chance a fixation looks straight ahead again, and chance it is a big jump anywhere in reach.</summary>
        private const double GazeCentreChance = 0.25, GazeJumpChance = 1.0 / 6;

        /// <summary>Chance a big jump goes below the centre line.</summary>
        private const double GazeDownChance = 0.65;

        /// <summary>
        /// Small steps are followed back at most this many fixations to the last centre return or jump; older history counts
        /// as straight ahead, so a gaze costs a bounded amount of work (a reset comes about every 2.4 fixations).
        /// </summary>
        private const int GazeMaxWalk = 16;

        /// <summary>How long a glance takes from one fixation to the next, in seconds (saccades last tens of milliseconds).</summary>
        internal const double SaccadeSeconds = 0.04;

        /// <summary>True when <paramref name="offset"/> lies inside the gaze reach (the half-ellipses up and down).</summary>
        internal static bool InGazeReach(GeometryVector2 offset, double tolerance = 1e-9)
        {
            double ry = offset.Y < 0 ? GazeReachUp : GazeReachDown;
            return (offset.X / GazeReachX) * (offset.X / GazeReachX) + (offset.Y / ry) * (offset.Y / ry) <= 1 + tolerance;
        }

        /// <summary>Pulls <paramref name="offset"/> back along its ray from the centre onto the reach's edge when it lies outside.</summary>
        private static GeometryVector2 ClampToGazeReach(GeometryVector2 offset)
        {
            double ry = offset.Y < 0 ? GazeReachUp : GazeReachDown;
            double e = Math.Sqrt((offset.X / GazeReachX) * (offset.X / GazeReachX) + (offset.Y / ry) * (offset.Y / ry));
            return e <= 1 ? offset : new GeometryVector2(offset.X / e, offset.Y / e);
        }

        /// <summary>
        /// Where <paramref name="key"/>'s eye looks at <paramref name="seconds"/>, as an offset of its iris in eye units
        /// (user, 2026-12-04: saccades). Fixation k starts at k + 0.5 h(k) seconds, h a hash of the key and k in [0, 1), so
        /// fixations last 0.5 to 1.5 s. Each fixation looks straight ahead (<see cref="GazeCentreChance"/>), jumps anywhere
        /// in reach, mostly down (<see cref="GazeJumpChance"/>), or else takes a small step of at most
        /// <see cref="GazeStep"/> from the last one, kept in reach. The move takes <see cref="SaccadeSeconds"/>, eased. The
        /// same key and time give the same gaze.
        /// </summary>
        internal static GeometryVector2 GazeOffset(long key, double seconds)
        {
            // The salt is multiplied in and the full splitmix64 finalizer applied, so salts one bit apart give independent
            // numbers (with one mixing round, step length and direction were correlated and the gaze drifted up).
            ulong Hash(long k, long n, ulong salt)
            {
                ulong h = unchecked((ulong)k * 0x9E3779B97F4A7C15UL ^ (ulong)n * 0xC2B2AE3D27D4EB4FUL ^ salt * 0xD6E8FEB86659FD93UL);
                h ^= h >> 30;
                h = unchecked(h * 0xBF58476D1CE4E5B9UL);
                h ^= h >> 27;
                h = unchecked(h * 0x94D049BB133111EBUL);
                h ^= h >> 31;
                return h;
            }

            double Unit(long n, ulong salt) => (Hash(key, n, salt) >> 11) * (1.0 / (1UL << 53));
            double Start(long n) => n + 0.5 * Unit(n, 1);

            // A reset fixation's own target (straight ahead or a jump), or null for a small step.
            GeometryVector2? Reset(long n)
            {
                double kind = Unit(n, 2);
                if (kind < GazeCentreChance)
                    return new GeometryVector2(0, 0);
                if (kind >= GazeCentreChance + GazeJumpChance)
                    return null;

                double angle = Math.PI * Unit(n, 3), reach = Math.Sqrt(Unit(n, 4));
                double down = Unit(n, 5) < GazeDownChance ? 1 : -1;
                return new GeometryVector2(GazeReachX * reach * Math.Cos(angle),
                                           down * (down > 0 ? GazeReachDown : GazeReachUp) * reach * Math.Sin(angle));
            }

            GeometryVector2 Target(long n)
            {
                long first = n;
                GeometryVector2 gaze = new(0, 0);
                for (long back = n; back > n - GazeMaxWalk; back--)
                {
                    if (Reset(back) is GeometryVector2 reset)
                    {
                        gaze = reset;
                        first = back + 1;
                        break;
                    }

                    first = back;
                }

                for (long m = first; m <= n; m++)
                {
                    double angle = 2 * Math.PI * Unit(m, 6), step = GazeStep * Math.Sqrt(Unit(m, 7));
                    gaze = ClampToGazeReach(new GeometryVector2(gaze.X + step * Math.Cos(angle), gaze.Y + step * Math.Sin(angle)));
                }

                return gaze;
            }

            long slot = (long)Math.Floor(seconds);
            if (seconds < Start(slot))
                return Target(slot - 1);

            double t = (seconds - Start(slot)) / SaccadeSeconds;
            if (t >= 1)
                return Target(slot);

            double s = t * t * (3 - 2 * t);
            GeometryVector2 from = Target(slot - 1), to = Target(slot);
            return new GeometryVector2(from.X + (to.X - from.X) * s, from.Y + (to.Y - from.Y) * s);
        }

        /// <summary>
        /// How often each pupil appears, in percent, summing to 100 (user, 2026-12-04): people most often, the cuttlefish
        /// rarest.
        /// </summary>
        internal static readonly (PupilKind Kind, int Percent)[] PupilRarity =
        [
            (PupilKind.Round, 40),
            (PupilKind.CatSlit, 15),
            (PupilKind.GoatBar, 12),
            (PupilKind.CatMidLight, 10),
            (PupilKind.GeckoPinholes, 8),
            (PupilKind.FrogHeart, 7),
            (PupilKind.SkateCrescent, 5),
            (PupilKind.CuttlefishW, 3),
        ];

        /// <summary>Every pupil kind.</summary>
        internal static readonly PupilKind[] PupilKinds = [.. Enum.GetValues(typeof(PupilKind)).Cast<PupilKind>()];

        /// <summary>The iris and pupil for a <paramref name="kind"/> of pupil.</summary>
        internal static EyeAnatomy AnatomyOf(PupilKind kind) => kind switch
        {
            PupilKind.CatSlit => Cat,
            PupilKind.CatMidLight => CatMidLight,
            PupilKind.GoatBar => Goat,
            PupilKind.CuttlefishW => Cuttlefish,
            PupilKind.SkateCrescent => Skate,
            PupilKind.GeckoPinholes => Gecko,
            PupilKind.FrogHeart => Frog,
            _ => Human,
        };

        /// <summary>The round iris: see <see cref="IrisTriangles(double, EyeAnatomy, int)"/>.</summary>
        internal static List<GeometryVector2[]> IrisTriangles(double openness, int columns = 96) => IrisTriangles(openness, Human, columns);

        /// <summary>
        /// The spans of iris (not pupil) in the column <paramref name="x"/>, top to bottom, in eye units: the iris disc's
        /// chord minus the pupil. The pupil's edges are found by sampling the column and refining each change by bisection,
        /// so any pupil shape works.
        /// </summary>
        internal static List<(double Top, double Bottom)> IrisSpans(EyeAnatomy eye, double x)
        {
            double dx = x - eye.IrisCenter.X;
            double outer = Math.Sqrt(Math.Max(0.0, eye.IrisRadius * eye.IrisRadius - dx * dx));
            List<(double Top, double Bottom)> spans = [];
            if (outer <= 0)
                return spans;

            const int samples = 64;
            double top = eye.IrisCenter.Y - outer, bottom = eye.IrisCenter.Y + outer;
            double Edge(double a, double b, bool aInPupil)
            {
                for (int i = 0; i < 12; i++)
                {
                    double m = (a + b) / 2;
                    if (eye.IsPupil(x, m) == aInPupil)
                        a = m;
                    else
                        b = m;
                }

                return (a + b) / 2;
            }

            double previousY = top;
            bool previousIn = eye.IsPupil(x, top);
            double? spanStart = previousIn ? null : top;
            for (int i = 1; i <= samples; i++)
            {
                double y = top + (bottom - top) * i / samples;
                bool inPupil = eye.IsPupil(x, y);
                if (inPupil != previousIn)
                {
                    double edge = Edge(previousY, y, previousIn);
                    if (inPupil && spanStart is double start)
                    {
                        spans.Add((start, edge));
                        spanStart = null;
                    }
                    else if (!inPupil)
                    {
                        spanStart = edge;
                    }
                }

                previousY = y;
                previousIn = inPupil;
            }

            if (spanStart is double last)
                spans.Add((last, bottom));

            return spans;
        }

        /// <summary>
        /// Triangles (x right, y down, units of the eye's radius) covering the part of the iris that shows between the
        /// lids at <paramref name="openness"/>: the fixed iris disc of <paramref name="eye"/>, minus its pupil, cropped to
        /// lie below the upper lid and above the lower lid. Built in columns of <see cref="IrisSpans"/>, each span clipped
        /// to the lids (a clipped-away span collapses to zero height, so the mesh stays continuous as the lid sweeps).
        /// Neighbouring columns with the same spans are joined by trapezoids; where the pupil's shape changes the count
        /// (the ends of a pinhole), the strip is filled with the spans of its middle. Empty when closed.
        /// </summary>
        internal static List<GeometryVector2[]> IrisTriangles(double openness, EyeAnatomy eye, int columns = 96) =>
            LidClippedStrips(openness, eye.IrisCenter.X - eye.IrisRadius, eye.IrisCenter.X + eye.IrisRadius, columns, x => IrisSpans(eye, x));

        /// <summary>
        /// The pupil, filled (dark) rather than left as a hole (user, 2026-12-04: for contrast): the gaps
        /// <see cref="IrisSpans"/> leaves in the iris disc's chord, cropped by the lids as the iris is.
        /// </summary>
        internal static List<GeometryVector2[]> PupilTriangles(double openness, EyeAnatomy eye, int columns = 96) =>
            LidClippedStrips(openness, eye.IrisCenter.X - eye.IrisRadius, eye.IrisCenter.X + eye.IrisRadius, columns, x => PupilSpans(eye, x));

        /// <summary>The whole opening between the lids: the sclera, drawn under the iris for species that show white.</summary>
        internal static List<GeometryVector2[]> ScleraTriangles(double openness, int columns = 48) =>
            LidClippedStrips(openness, -0.65, 0.65, columns, x => [(double.MinValue / 4, double.MaxValue / 4)]);

        /// <summary>The pupil's spans in the column <paramref name="x"/>: the iris chord's gaps between <see cref="IrisSpans"/>.</summary>
        internal static List<(double Top, double Bottom)> PupilSpans(EyeAnatomy eye, double x)
        {
            double dx = x - eye.IrisCenter.X;
            double outer = Math.Sqrt(Math.Max(0.0, eye.IrisRadius * eye.IrisRadius - dx * dx));
            List<(double Top, double Bottom)> gaps = [];
            if (outer <= 0)
                return gaps;

            double from = eye.IrisCenter.Y - outer;
            foreach ((double top, double bottom) in IrisSpans(eye, x))
            {
                if (top > from)
                    gaps.Add((from, top));

                from = bottom;
            }

            double end = eye.IrisCenter.Y + outer;
            if (end > from)
                gaps.Add((from, end));

            return gaps;
        }

        /// <summary>
        /// Triangles for the spans <paramref name="spansAt"/> gives in each column from <paramref name="left"/> to
        /// <paramref name="right"/>, each span clipped to the lids at <paramref name="openness"/> (a clipped-away span
        /// collapses to zero height, so the mesh stays continuous as the lid sweeps). Neighbouring columns with as many
        /// spans are joined by trapezoids; where the count changes (the ends of a pinhole) the strip takes its middle's
        /// spans. Empty when closed.
        /// </summary>
        private static List<GeometryVector2[]> LidClippedStrips(double openness, double left, double right, int columns,
                                                                 Func<double, List<(double Top, double Bottom)>> spansAt)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            List<GeometryVector2[]> triangles = [];
            if (o <= 0)
                return triangles;

            List<(double Top, double Bottom)> Clipped(double x)
            {
                double t = Math.Max(-1.0, Math.Min(1.0, x / 0.65));
                double lidTop = UpperLid(t, o).Y;
                double lidBottom = LowerLid(t).Y;
                double Clip(double y) => Math.Max(lidTop, Math.Min(lidBottom, y));
                return [.. spansAt(x).Select(s => (Clip(s.Top), Clip(s.Bottom)))];
            }

            void Quad(double xl, (double Top, double Bottom) l, double xr, (double Top, double Bottom) r)
            {
                if (l.Bottom - l.Top <= 0 && r.Bottom - r.Top <= 0)
                    return;

                GeometryVector2 a = new(xl, l.Top), b = new(xr, r.Top), c = new(xl, l.Bottom), d = new(xr, r.Bottom);
                triangles.Add([a, b, c]);
                triangles.Add([b, d, c]);
            }

            double step = (right - left) / columns;
            List<(double Top, double Bottom)> previous = Clipped(left);
            for (int i = 1; i <= columns; i++)
            {
                double xl = left + step * (i - 1), xr = left + step * i;
                List<(double Top, double Bottom)> current = Clipped(xr);
                if (current.Count == previous.Count)
                {
                    for (int s = 0; s < current.Count; s++)
                        Quad(xl, previous[s], xr, current[s]);
                }
                else
                {
                    foreach ((double Top, double Bottom) span in Clipped((xl + xr) / 2))
                        Quad(xl, span, xr, span);
                }

                previous = current;
            }

            return triangles;
        }

        /// <summary>How long a hovered eye takes to open: slow enough to see the lid sweep up (user, 2026-12-04: 500 ms was slow, 300 too fast).</summary>
        internal static readonly TimeSpan HoverOpenTime = TimeSpan.FromMilliseconds(400);

        /// <summary>
        /// How long an eye that is <paramref name="openness"/> open takes to close when the cursor leaves it without a
        /// click: the opening played backwards from where it is, at the same rate.
        /// </summary>
        internal static TimeSpan ReverseCloseTime(double openness) =>
            TimeSpan.FromTicks((long)(HoverOpenTime.Ticks * Math.Max(0.0, Math.Min(1.0, openness))));

        /// <summary>A clicked eye finishes closing this long before its annotation's fade-out ends.</summary>
        internal static readonly TimeSpan CloseLead = TimeSpan.FromMilliseconds(100);

        /// <summary>How long a clicked eye takes to close for an annotation fading out over <paramref name="fadeOut"/>.</summary>
        internal static TimeSpan CloseTime(TimeSpan fadeOut) => fadeOut > CloseLead ? fadeOut - CloseLead : TimeSpan.Zero;
    }

    /// <summary>The closed-eye hide buttons drawn on annotations.</summary>
    internal partial class AnnotationOverlay
    {
        /// <summary>Help for the eye, listed beside its press handler (<see cref="PenHideButtonAt"/>).</summary>
        internal static readonly HelpEntry[] PenHideButtonHelp =
        [
            new("Hide the annotation for a while, as Del does (Insert brings it back)", HelpModifiers.None,
                [HelpInput.LeftClick, HelpInput.PenContact], "on its closed eye"),
        ];

        /// <summary>The locations whose eyes were drawn last frame, in draw order; the click test uses the same set.</summary>
        private LocationCanvasView[] penHideButtonLocations = [];

        /// <summary>The key the eyes reserve their places under in the shared button layer.</summary>
        private readonly object penHideButtonReservation = new();

        /// <summary>
        /// The circle an eye reserves: its own, a little larger for a gap, rounded to steps of about 10% of its size so a
        /// zoom does not shift every reservation (and re-run the layouts that avoid them) on every frame.
        /// </summary>
        private static Circle ReservationFor(Circle eye)
        {
            double radius = eye.Radius * 1.15;
            if (radius <= 0)
                return eye;

            double stepped = Math.Pow(1.1, Math.Ceiling(Math.Log(radius) / Math.Log(1.1)));
            double grid = stepped * 0.25;
            return new Circle(new GeometryVector2(Math.Round(eye.Center.X / grid) * grid, Math.Round(eye.Center.Y / grid) * grid), stepped + grid);
        }

        /// <summary>The location whose eye the mouse or pen is over, drawn brighter.</summary>
        private long? hoveredPenHideLocation;

        /// <summary>How open each location's eye is (0 closed, the resting look; 1 open, under the cursor).</summary>
        private readonly IconAnimations<long> penHideEyeOpenness = new(rest: 0);

        /// <summary>Closes <paramref name="target"/>'s eye so it is shut <see cref="PenHideButtonLayout.CloseLead"/> before its fade-out ends.</summary>
        private void CloseEyeOf(object target, TimeSpan fadeOut)
        {
            if (TemporarilyHiddenAnnotations.KeyOf(target) is long id)
                penHideEyeOpenness.AnimateTo(id, 0, PenHideButtonLayout.CloseTime(fadeOut));
        }

        /// <summary>The eyes' glyph and ring: dark, so they read as part of the label rather than as a button.</summary>
        private static readonly Color EyeColor = new(25, 25, 25);

        // Opacities of the open eye's parts, fully open (user, 2026-12-04: more opaque, for contrast).

        /// <summary>
        /// The whole eye's opacity when fully open, times each part's own below: strokes and parts (user, 2026-12-04: slightly
        /// more transparent, 0.75). The open eye is composited whole from <see cref="eyeLayer"/>, so where a lid crosses a
        /// pupil the pixel blends once; drawn stroke by stroke, those crossings came out darker.
        /// </summary>
        internal const float OpenEyeOpacity = 0.75f;

        /// <summary>Opacity of the coloured iris.</summary>
        private const float IrisAlpha = 0.9f;

        /// <summary>The white of a person's eye.</summary>
        private static readonly Color ScleraColor = new(248, 246, 240);

        private const float ScleraAlpha = 0.85f;

        /// <summary>An animal's sclera corners: its iris colour times this.</summary>
        private const float AnimalScleraShade = 0.55f;

        /// <summary>The pupil: filled near-black, not a clear hole.</summary>
        private static readonly Color PupilColor = new(12, 12, 12);

        private const float PupilAlpha = 0.9f;

        /// <summary>Adds a mesh of eye-unit <paramref name="triangles"/> to <paramref name="meshes"/>, unless there are none.</summary>
        private void AddEyeMesh(List<PositionColorMeshModel> meshes, List<GeometryVector2[]> triangles, GeometryVector2 center, double radius, Color color)
        {
            if (triangles.Count > 0)
                meshes.Add(MeshFromEyeTriangles(triangles, center, radius, color));
        }

        /// <summary>The third eyelid: a milky, translucent sheet.</summary>
        private static readonly Color MembraneColor = new(236, 232, 226);

        private const float MembraneAlpha = 0.55f;

        /// <summary>
        /// The light halo around the dark strokes, so the eye reads over dark and light tissue alike (user, 2026-12-04:
        /// the halo rather than sampling the image).
        /// </summary>
        private static readonly Color HaloColor = Color.White;

        /// <summary>Opacity of the halo relative to its stroke.</summary>
        internal const float HaloAlpha = 0.55f;

        /// <summary>Width of the halo on each side of a stroke, in screen pixels.</summary>
        internal const double HaloPixels = 1.0;

        /// <summary>
        /// The halo for <paramref name="strokes"/>: the same lines, <see cref="HaloPixels"/> wider on each side, in
        /// <see cref="HaloColor"/>; drawn before the strokes so they sit on it.
        /// </summary>
        private static PolyLineView[] HaloFor(IEnumerable<PolyLineView> strokes, double downsample) =>
            [.. strokes.Select(s => new PolyLineView(s.ControlPoints, HaloColor, null, s.LineWidth + 2 * HaloPixels * downsample, LineStyle.NoBlur)
            { Alpha = HaloAlpha * s.Alpha, ShowControlPoints = false })];


        /// <summary>
        /// True while the eyes are shown: the preference on, annotations shown, and no other command running; with or without
        /// pen mode (user, 2026-12-04).
        /// </summary>
        private bool PenHideButtonsShown =>
            Global.AnnotationSettings.PenHideButtonsEnabled &&
            _Parent is not null && _Parent.ShowOverlays && IsCommandDefault();

        /// <summary>The eye of <paramref name="view"/> on screen now, or false when it is too small to show.</summary>
        private bool TryPlacePenHideButton(LocationCanvasView view, out GeometryVector2 center, out double radius)
        {
            center = default;
            radius = 0;
            if (PenHideButtonSpot(view) is not { } spot)
                return false;

            return PenHideButtonLayout.TryPlace(spot.Center, spot.Radius,
                world => _Parent.WorldToScreen(world.X, world.Y), out center, out radius);
        }

        /// <summary>
        /// The eye's world spot per view. A view is rebuilt when its shape changes, so the view instance is the key; the
        /// inscribed-circle search is too slow to repeat every frame.
        /// </summary>
        private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<LocationCanvasView, Tuple<GeometryVector2, double>> penHideSpots = new();

        /// <summary>
        /// Each circle's eye as placed by the last <see cref="DrawPenHideButtons"/>, so the click test finds it where it was
        /// drawn: its spot depends on the neighbours drawn that frame.
        /// </summary>
        private Dictionary<LocationCanvasView, (GeometryVector2 Center, double Radius)> penHideRimSpots = [];

        /// <summary>The eye's world centre and radius for a view (<see cref="PenHideButtonLayout"/>), or null when it gets none.</summary>
        private (GeometryVector2 Center, double Radius)? PenHideButtonSpot(LocationCanvasView view)
        {
            // Polygons: on their own label row just above the ID, the one place the user learns to look; their interior
            // only until the label has been laid out. Circles and lines keep their own places.
            if (view is LocationPolygonView polygonView && polygonView.Labels?.EyeRowSpot is { } eyeRow)
                return eyeRow;

            switch (view)
            {
                case LocationCircleViewBase circle:
                    // Not placed this frame yet: the top right (world y up), clear of nothing.
                    return penHideRimSpots.TryGetValue(view, out var rim) ? rim
                        : PenHideButtonLayout.OnRim(circle.VolumeCircle, new GeometryVector2(1, 1), null);
                case LocationPolygonView:
                case LocationClosedCurveView:
                    Tuple<GeometryVector2, double> cached = penHideSpots.GetValue(view, v =>
                    {
                        Polygon? polygon = InteriorOf(v);
                        if (polygon is null)
                            return Tuple.Create(default(GeometryVector2), 0.0);
                        (GeometryVector2 c, double r) = PenHideButtonLayout.InsidePolygon(polygon);
                        return Tuple.Create(c, r);
                    });
                    return cached.Item2 > 0 ? (cached.Item1, cached.Item2) : null;
                case LocationLineViewBase line:
                    return PenHideButtonLayout.OnLongestSegment(line.VolumeControlPoints, line.ControlPointRadius);
                default:
                    return null;
            }
        }

        /// <summary>The area a polygon or closed curve encloses, or null when its ring is not a valid polygon.</summary>
        private static Polygon? InteriorOf(LocationCanvasView view)
        {
            if (view is LocationPolygonView polygonView)
                return polygonView.VolumePolygon;

            GeometryVector2[] points = ((LocationClosedCurveView)view).VolumeCurveControlPoints;
            if (points.Length < 3)
                return null;

            try
            {
                return new Polygon([.. points, points[0]]);
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>
        /// The eye button at a screen point, topmost (last drawn) first, or null. A left click or pen tap hides its annotation
        /// exactly as Del over it would (<see cref="HideLocation"/>); other presses do nothing. The button's owner is the
        /// location, so Del over the eye hides the same annotation.
        /// </summary>
        private CanvasButton? PenHideButtonAt(int x, int y)
        {
            if (!PenHideButtonsShown)
                return null;

            for (int i = penHideButtonLocations.Length - 1; i >= 0; i--)
            {
                LocationCanvasView view = penHideButtonLocations[i];
                if (hiddenAnnotations.IsHidden(view))
                    continue;

                if (TryPlacePenHideButton(view, out GeometryVector2 center, out double radius) &&
                    PenHideButtonLayout.Contains(center, radius, x, y))
                {
                    return new CanvasButton(press =>
                    {
                        if (press.IsPrimary)
                            HideLocation(view);
                    }, owner: view);
                }
            }

            return null;
        }

        /// <summary>Tracks the eye under the mouse or pen so it is drawn brighter.</summary>
        private void UpdateHoveredPenHideButton(int x, int y)
        {
            long? hovered = (PenHideButtonAt(x, y)?.Owner as LocationCanvasView)?.ID;
            if (hovered == hoveredPenHideLocation)
                return;

            if (hoveredPenHideLocation is long left && !hiddenAnnotations.IsHidden(left))
                penHideEyeOpenness.AnimateTo(left, 0, PenHideButtonLayout.ReverseCloseTime(penHideEyeOpenness.Value(left)));
            if (hovered is long entered)
                penHideEyeOpenness.AnimateTo(entered, 1, PenHideButtonLayout.HoverOpenTime);

            hoveredPenHideLocation = hovered;
            InvalidateParent();
        }

        /// <summary>
        /// Draws an eye on each location of this section drawn this frame, under the auto-segmentation buttons. Faint so it does
        /// not compete with the tissue: dark strokes over transparency, at 30% with a barely visible ring, solid under the cursor.
        /// </summary>
        private void DrawPenHideButtons(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, IEnumerable<LocationCanvasView> drawn,
                                        IEnumerable<LocationCanvasView> adjacent)
        {
            if (!PenHideButtonsShown)
            {
                penHideButtonLocations = [];
                penHideRimSpots = [];
                _Parent.ButtonLayer.Reserve(penHideButtonReservation, []);
                return;
            }

            int section = CurrentSectionNumber;
            penHideButtonLocations = [.. drawn.Where(view => (int)view.Z == section)];
            penHideRimSpots = PlaceRimEyes(penHideButtonLocations, [.. drawn.Where(view => (int)view.Z != section), .. adjacent]);

            double downsample = _Parent.Downsample;
            List<Circle> reserved = [];
            List<CircleView> discs = [];
            EyeBatch eyes = new();
            foreach (LocationCanvasView view in penHideButtonLocations)
            {
                if (!TryPlacePenHideButton(view, out GeometryVector2 center, out double radius))
                    continue;

                // The eye opens under the cursor and pops with it; a clicked eye closes and fades back as it shuts.
                double openness = penHideEyeOpenness.Value(view.ID);
                // Foreground strokes over transparency, nothing behind them: faint when closed, darkening as the lid opens.
                float pop = (float)openness;
                Circle disc = new(_Parent.ScreenToWorld(center.X, center.Y), radius * downsample);
                reserved.Add(ReservationFor(disc));
                // A border only on lines, where the eye stands in for a vertex point; over a shape it would be clutter.
                if (view is LocationLineViewBase and not LocationClosedCurveView)
                {
                    CircleView ring = PenButtonStyle.RingFor(disc, EyeColor);
                    ring.Alpha = 0.12f + (0.9f - 0.12f) * pop;
                    discs.Add(ring);
                }

                AddEye(eyes, center, radius, openness, view.ID, restAlpha: 0.3f, alpha: 1f, downsample);
            }

            // Drawn before the proposal buttons, which lay themselves out around these in the same frame.
            _Parent.ButtonLayer.Reserve(penHideButtonReservation, reserved);

            if (penHideEyeOpenness.AnyRunning())
                VikingXNAGraphics.FrameRequests.Request("eye animation");

            if (discs.Count > 0)
                CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. discs]);

            DrawEyes(graphicsDevice, scene, eyes, downsample);
        }

        /// <summary>
        /// Places the eye of each circle in <paramref name="views"/> on its rim (<see cref="PenHideButtonLayout.OnRim"/>),
        /// clear of the other circles drawn on this section, of the circles shown from the adjacent sections
        /// (<paramref name="others"/>), and of the eyes placed before it.
        /// </summary>
        /// <remarks>
        /// Only discs block, tested with <see cref="Geometry"/> alone. Polygons, curves and lines do not: a circle usually
        /// sits inside a cell outline (its own, often), and an eye over an outline's interior covers nothing. Testing them
        /// with the views' SqlGeometry distance also threw on an invalid outline, and no eye was drawn (user, 2026-12-04).
        /// A circle's labels and link markers stay inside its disc, so an eye outside the rim never covers them.
        /// </remarks>
        private Dictionary<LocationCanvasView, (GeometryVector2 Center, double Radius)> PlaceRimEyes(
            IReadOnlyList<LocationCanvasView> views, IReadOnlyList<LocationCanvasView> others)
        {
            Dictionary<LocationCanvasView, (GeometryVector2 Center, double Radius)> spots = [];
            LocationCircleViewBase[] circles = [.. views.OfType<LocationCircleViewBase>()];
            if (circles.Length == 0)
                return spots;

            LocationCircleViewBase[] obstacles = [.. views.Concat(others).OfType<LocationCircleViewBase>().Where(v => !hiddenAnnotations.IsHidden(v))];
            List<Circle> eyes = [];
            foreach (LocationCircleViewBase circle in circles)
            {
                if (hiddenAnnotations.IsHidden(circle))
                    continue;

                // The screen's top right as a world direction, so a rotated or flipped view still puts it there.
                Circle volumeCircle = circle.VolumeCircle;
                GeometryVector2 screen = _Parent.WorldToScreen(volumeCircle.Center.X, volumeCircle.Center.Y);
                GeometryVector2 corner = _Parent.ScreenToWorld(screen.X + 1, screen.Y - 1);
                GeometryVector2 topRight = new(corner.X - volumeCircle.Center.X, corner.Y - volumeCircle.Center.Y);

                bool Overlaps(Circle other, GeometryVector2 spot, double radius) =>
                    GeometryVector2.Distance(other.Center, spot) < other.Radius + radius;

                bool IsClear(GeometryVector2 spot, double radius) =>
                    !eyes.Any(other => Overlaps(other, spot, radius)) &&
                    !obstacles.Any(other => !ReferenceEquals(other, circle) && Overlaps(other.VolumeCircle, spot, radius));

                var spot = PenHideButtonLayout.OnRim(volumeCircle, topRight, IsClear);
                spots[circle] = spot;
                eyes.Add(new Circle(spot.Center, spot.Radius));
            }

            return spots;
        }

        /// <summary>The parts of the eyes drawn in one frame, batched by kind so each kind is one draw call.</summary>
        private sealed class EyeBatch
        {
            public readonly List<PositionColorMeshModel> Meshes = [];
            public readonly List<VertexPositionColorTexture> ClosedEyes = [];
            public readonly List<PolyLineView> Glyphs = [];

            /// <summary>Open, translucent eyes: their parts go to <see cref="LayerParts"/>, each composited once at its opacity.</summary>
            public readonly List<(GeometryVector2 Center, double Radius, float Alpha)> Layered = [];

            private EyeBatch? layerParts;

            /// <summary>The parts of the <see cref="Layered"/> eyes, drawn at full strength into the offscreen layer.</summary>
            public EyeBatch LayerParts => layerParts ??= new EyeBatch();
        }

        /// <summary>The time open eyes glance by (<see cref="PenHideButtonLayout.GazeOffset"/>).</summary>
        private static readonly System.Diagnostics.Stopwatch GazeClock = System.Diagnostics.Stopwatch.StartNew();

        /// <summary>The image open translucent eyes are drawn into before they are composited (<see cref="DrawEyes"/>).</summary>
        private readonly OffscreenImageRenderer eyeLayer = new();

        /// <summary>
        /// Adds one eye at screen <paramref name="center"/> and <paramref name="radius"/> (pixels) to <paramref name="batch"/>,
        /// <paramref name="openness"/> open, its animal picked by <paramref name="key"/>. The strokes are at
        /// <paramref name="restAlpha"/> when closed, <see cref="OpenEyeOpacity"/> when open; everything is times <paramref name="alpha"/>.
        /// </summary>
        private void AddEye(EyeBatch batch, GeometryVector2 center, double radius, double openness, long key, float restAlpha, float alpha, double downsample)
        {
            float pop = (float)openness;
            float glyphAlpha = alpha * (restAlpha + (OpenEyeOpacity - restAlpha) * pop);
            float partAlpha = alpha * pop * OpenEyeOpacity;

            // An open, translucent eye is drawn whole at the strokes' full strength into the offscreen layer, then
            // composited once at the strokes' opacity, so where its lid crosses its pupil a pixel blends once. The parts
            // keep their strength relative to the strokes (partAlpha <= glyphAlpha). A closed eye is one texture: direct.
            if (openness > 0 && glyphAlpha > 0 && glyphAlpha < 1)
            {
                batch.Layered.Add((center, radius, glyphAlpha));
                batch = batch.LayerParts;
                partAlpha /= glyphAlpha;
                glyphAlpha = 1;
            }

            // Back to front, all cropped by the lids each frame: the sclera (white in people; in animals, whose iris
            // fills the opening, a darker shade of the iris for the corners), the iris in the species' colour, the
            // dark pupil, then the third eyelid, a milky sheet, for animals that have one.
            PenHideButtonLayout.EyeAnatomy anatomy = PenHideButtonLayout.AnatomyOf(PenHideButtonLayout.PupilOf(key));
            if (openness > 0)
            {
                // An open eye glances around; the lids crop the moved iris. Times openness, so a closing eye looks ahead.
                GeometryVector2 gaze = PenHideButtonLayout.GazeOffset(key, GazeClock.Elapsed.TotalSeconds);
                anatomy = anatomy with { IrisCenter = new GeometryVector2(anatomy.IrisCenter.X + gaze.X * openness, anatomy.IrisCenter.Y + gaze.Y * openness) };
                VikingXNAGraphics.FrameRequests.Request("eye gaze");
            }

            Color irisColor = PenHideButtonLayout.IrisColorOf(key, anatomy);
            Color scleraColor = anatomy.WhiteSclera ? ScleraColor : new Color(irisColor.ToVector3() * AnimalScleraShade);
            AddEyeMesh(batch.Meshes, PenHideButtonLayout.ScleraTriangles(openness), center, radius, scleraColor * (ScleraAlpha * partAlpha));
            AddEyeMesh(batch.Meshes, PenHideButtonLayout.IrisTriangles(openness, anatomy), center, radius, irisColor * (IrisAlpha * partAlpha));
            AddEyeMesh(batch.Meshes, PenHideButtonLayout.PupilTriangles(openness, anatomy), center, radius, PupilColor * (PupilAlpha * partAlpha));

            if (anatomy.ThirdEyelid)
            {
                AddEyeMesh(batch.Meshes, PenHideButtonLayout.MembraneTriangles(openness), center, radius, MembraneColor * (MembraneAlpha * partAlpha));
            }

            if (openness <= 0)
            {
                // At rest the eye never changes: one textured quad from the cached closed-eye texture, batched with the others.
                AddClosedEyeQuad(batch.ClosedEyes, center, radius, glyphAlpha);
                return;
            }

            double lineWidth = Math.Max(PenHideButtonLayout.MinimumStrokePixels, radius * PenHideButtonLayout.StrokeFraction) * downsample;
            // Mammals keep their lashes as the eye opens; fish, cephalopods, reptiles and amphibians have none.
            foreach (GeometryVector2[] stroke in PenHideButtonLayout.Glyph(openness, lashes: anatomy.Lashes))
            {
                batch.Glyphs.Add(new PolyLineView(
                    stroke.Select(o => _Parent.ScreenToWorld(center.X + o.X * radius, center.Y + o.Y * radius)),
                    EyeColor, null, lineWidth, LineStyle.NoBlur)
                { Alpha = glyphAlpha, ShowControlPoints = false });
            }
        }

        /// <summary>
        /// Draws a batch of eyes: those drawn directly, then the open translucent ones, rendered whole into
        /// <see cref="eyeLayer"/> and composited one quad per eye at its opacity (eyes never overlap: they reserve their spots).
        /// </summary>
        private void DrawEyes(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, EyeBatch batch, double downsample)
        {
            DrawEyeParts(graphicsDevice, scene, batch, downsample);
            if (batch.Layered.Count == 0 || basicEffect is null)
                return;

            Viewport viewport = scene.Viewport;
            Texture2D image = eyeLayer.Render(graphicsDevice, viewport.Width, viewport.Height,
                device => DrawEyeParts(device, scene, batch.LayerParts, downsample));

            List<VertexPositionColorTexture> quads = new(batch.Layered.Count * 6);
            foreach ((GeometryVector2 center, double radius, float alpha) in batch.Layered)
                AddLayerQuad(quads, center, radius * EyeLayerPadding + HaloPixels + 2, alpha, viewport);

            OffscreenImageRenderer.DrawTexturedQuads(graphicsDevice, scene, basicEffect, image, quads);
        }

        /// <summary>How far an eye's image reaches past its radius: the lid corners' stroke ends and lashes.</summary>
        private const double EyeLayerPadding = 1.2;

        /// <summary>
        /// Adds the two triangles of the screen square of half-size <paramref name="halfSize"/> around <paramref name="center"/>,
        /// mapped to world, textured with the same pixels of the viewport-sized layer image and tinted by <paramref name="alpha"/>.
        /// </summary>
        private void AddLayerQuad(List<VertexPositionColorTexture> vertices, GeometryVector2 center, double halfSize, float alpha, Viewport viewport)
        {
            VertexPositionColorTexture Corner(double dx, double dy)
            {
                double x = center.X + dx * halfSize, y = center.Y + dy * halfSize;
                GeometryVector2 world = _Parent.ScreenToWorld(x, y);
                return new VertexPositionColorTexture(new Microsoft.Xna.Framework.Vector3((float)world.X, (float)world.Y, 0), Color.White * alpha,
                    new Microsoft.Xna.Framework.Vector2((float)(x / viewport.Width), (float)(y / viewport.Height)));
            }

            VertexPositionColorTexture topLeft = Corner(-1, -1), topRight = Corner(1, -1), bottomLeft = Corner(-1, 1), bottomRight = Corner(1, 1);
            vertices.AddRange([topLeft, topRight, bottomLeft, topRight, bottomRight, bottomLeft]);
        }

        /// <summary>Draws eye parts: the coloured parts, then the closed eyes' quads, then the strokes over their halo.</summary>
        private void DrawEyeParts(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, EyeBatch batch, double downsample)
        {
            if (batch.Meshes.Count > 0 && basicEffect is not null)
            {
                // Premultiplied vertex colours over whatever is drawn, ignoring the annotations' depth and stencil.
                BlendState blend = graphicsDevice.BlendState;
                DepthStencilState depth = graphicsDevice.DepthStencilState;
                RasterizerState raster = graphicsDevice.RasterizerState;
                graphicsDevice.BlendState = BlendState.AlphaBlend;
                graphicsDevice.DepthStencilState = DepthStencilState.None;
                graphicsDevice.RasterizerState = RasterizerState.CullNone;
                // Drawn here rather than with MeshView.Draw, which tints vertex colours by DiffuseColor = Wheat: a person's
                // white sclera came out yellow (user, 2026-12-04). White diffuse leaves the colours as they are.
                basicEffect.SetScene(scene);
                basicEffect.LightingEnabled = false;
                basicEffect.TextureEnabled = false;
                basicEffect.VertexColorEnabled = true;
                basicEffect.DiffuseColor = Microsoft.Xna.Framework.Vector3.One;
                basicEffect.Alpha = 1f;
                Microsoft.Xna.Framework.Matrix sceneWorld = scene.World;
                foreach (PositionColorMeshModel model in batch.Meshes)
                {
                    if (!model.EnsureBuffers(graphicsDevice))
                        continue;

                    basicEffect.World = model.ModelMatrix * sceneWorld;
                    foreach (EffectPass pass in basicEffect.CurrentTechnique.Passes)
                    {
                        pass.Apply();
                        graphicsDevice.SetVertexBuffer(model.VertexBuffer);
                        graphicsDevice.Indices = model.IndexBuffer;
                        graphicsDevice.DrawIndexedPrimitives(model.Primitive, 0, 0, model.PrimitiveCount);
                    }
                }

                graphicsDevice.BlendState = blend;
                graphicsDevice.DepthStencilState = depth;
                graphicsDevice.RasterizerState = raster;
            }

            if (batch.ClosedEyes.Count > 0)
                DrawClosedEyes(graphicsDevice, scene, batch.ClosedEyes);

            if (batch.Glyphs.Count > 0)
            {
                PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, HaloFor(batch.Glyphs, downsample));
                PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. batch.Glyphs]);
            }
        }

        /// <summary>
        /// Draws the eyes of the auto-segmentation proposals' eye buttons over their ovals: the same animated eye, solid at
        /// rest (the oval behind it is already quiet), opening while the cursor is over it.
        /// </summary>
        private void DrawProposalEyes(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, IReadOnlyList<WebAnnotation.UI.AutoPolygonize.ProposalEye> proposalEyes)
        {
            double downsample = _Parent.Downsample;
            if (downsample <= 0)
                return;

            EyeBatch batch = new();
            foreach (WebAnnotation.UI.AutoPolygonize.ProposalEye eye in proposalEyes)
            {
                // The open eye's middle is IrisCenter (0.1 above the eye's origin, y down), so the origin goes that far
                // below the oval's centre to centre the open eye in it (user, 2026-12-04: it sat high).
                double radius = eye.Radius / downsample;
                GeometryVector2 oval = _Parent.WorldToScreen(eye.Center.X, eye.Center.Y);
                GeometryVector2 center = new(oval.X, oval.Y - PenHideButtonLayout.IrisCenter.Y * radius);
                AddEye(batch, center, radius, eye.Openness, eye.Key, restAlpha: 1f, eye.Alpha, downsample);
            }

            DrawEyes(graphicsDevice, scene, batch, downsample);
        }

        /// <summary>The closed-eye texture (<see cref="PenHideButtonLayout.RasterizeClosedEye"/>), made once per device.</summary>
        private static Texture2D? closedEyeTexture;

        /// <summary>Edge of the closed-eye texture's largest mip level, in pixels: larger than any eye is drawn.</summary>
        private const int ClosedEyeTextureSize = 128;

        /// <summary>
        /// The closed-eye texture, in <see cref="EyeColor"/> with premultiplied alpha; every mip level rasterized on its own.
        /// Rebuilt when the device changes or the texture was disposed.
        /// </summary>
        private static Texture2D ClosedEyeTexture(GraphicsDevice device)
        {
            if (closedEyeTexture is { IsDisposed: false } existing && existing.GraphicsDevice == device)
                return existing;

            Texture2D texture = new(device, ClosedEyeTextureSize, ClosedEyeTextureSize, true, SurfaceFormat.Color);
            for (int level = 0, size = ClosedEyeTextureSize; level < texture.LevelCount; level++, size = Math.Max(1, size / 2))
            {
                // Dark strokes on a light halo, premultiplied: the halo shows only where the stroke does not.
                float[] stroke = PenHideButtonLayout.RasterizeClosedEye(size);
                float[] halo = PenHideButtonLayout.RasterizeClosedEye(size, HaloPixels);
                Color[] pixels = new Color[stroke.Length];
                for (int i = 0; i < pixels.Length; i++)
                {
                    float haloOnly = Math.Max(0f, halo[i] - stroke[i]) * HaloAlpha;
                    pixels[i] = new Color(EyeColor.ToVector4() * stroke[i] + HaloColor.ToVector4() * haloOnly);
                }
                texture.SetData(level, null, pixels, 0, pixels.Length);
            }

            closedEyeTexture = texture;
            return texture;
        }

        /// <summary>Adds the two triangles of one closed eye's quad: its screen square mapped to world, tinted by <paramref name="alpha"/>.</summary>
        private void AddClosedEyeQuad(List<VertexPositionColorTexture> vertices, GeometryVector2 center, double radius, float alpha)
        {
            Microsoft.Xna.Framework.Vector3 Corner(double dx, double dy)
            {
                GeometryVector2 world = _Parent.ScreenToWorld(center.X + dx * radius, center.Y + dy * radius);
                return new Microsoft.Xna.Framework.Vector3((float)world.X, (float)world.Y, 0);
            }

            // Premultiplied: the tint scales colour and alpha alike.
            Color tint = Color.White * alpha;
            VertexPositionColorTexture topLeft = new(Corner(-1, -1), tint, new Microsoft.Xna.Framework.Vector2(0, 0));
            VertexPositionColorTexture topRight = new(Corner(1, -1), tint, new Microsoft.Xna.Framework.Vector2(1, 0));
            VertexPositionColorTexture bottomLeft = new(Corner(-1, 1), tint, new Microsoft.Xna.Framework.Vector2(0, 1));
            VertexPositionColorTexture bottomRight = new(Corner(1, 1), tint, new Microsoft.Xna.Framework.Vector2(1, 1));
            vertices.AddRange([topLeft, topRight, bottomLeft, topRight, bottomRight, bottomLeft]);
        }

        /// <summary>Draws every closed eye in one call: textured quads, trilinear filtered, over what is drawn.</summary>
        private static void DrawClosedEyes(GraphicsDevice device, VikingXNA.Scene scene, List<VertexPositionColorTexture> vertices)
        {
            if (basicEffect is not null)
                OffscreenImageRenderer.DrawTexturedQuads(device, scene, basicEffect, ClosedEyeTexture(device), vertices);
        }

        /// <summary>A world-space mesh of eye-unit triangles (x right, y down) around a screen centre, in one premultiplied colour.</summary>
        private PositionColorMeshModel MeshFromEyeTriangles(List<GeometryVector2[]> triangles, GeometryVector2 screenCenter, double radius, Color color)
        {
            VertexPositionColor[] vertices = new VertexPositionColor[triangles.Count * 3];
            int n = 0;
            foreach (GeometryVector2[] triangle in triangles)
            {
                foreach (GeometryVector2 o in triangle)
                {
                    GeometryVector2 world = _Parent.ScreenToWorld(screenCenter.X + o.X * radius, screenCenter.Y + o.Y * radius);
                    vertices[n++] = new VertexPositionColor(new Microsoft.Xna.Framework.Vector3((float)world.X, (float)world.Y, 0), color);
                }
            }

            return new PositionColorMeshModel
            {
                Verticies = vertices,
                Edges = [.. Enumerable.Range(0, vertices.Length)],
            };
        }
    }
}
