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
    /// - a polygon with a drawn label: just after its ID text, on the same line (<see cref="AfterLabel"/>);
    /// otherwise inside the shape it marks:
    /// - a circle: at its centre, half the size of the overlapped-link markers ("link icons",
    ///   <see cref="LabelLayout.CircleMarkerRadius"/> of the radius);
    /// - a polygon or closed curve: at the centre of its largest inscribed circle, sized as for that circle;
    /// - a polyline or open curve: at the midpoint of its longest segment, the size of a vertex point, and only when that
    ///   segment has room for it between its two end vertices.
    /// </remarks>
    internal static class PenHideButtonLayout
    {
        /// <summary>The eye's radius as a fraction of the link markers' radius.</summary>
        internal const double FractionOfLinkMarker = 0.5;

        /// <summary>Below this radius in screen pixels the eye is neither drawn nor clickable: too small to aim at.</summary>
        internal const double MinimumRadiusPixels = 4;

        /// <summary>The eye of a circle (or a polygon's inscribed circle) in world units: its centre, half a link marker.</summary>
        internal static (GeometryVector2 Center, double Radius) InsideCircle(Circle circle) =>
            (circle.Center, LabelLayout.CircleMarkerRadius * circle.Radius * FractionOfLinkMarker);

        /// <summary>The eye's radius as a fraction of the ID text's line height.</summary>
        internal const double FractionOfLineHeight = 0.3;

        /// <summary>Gap between the end of the ID text and the eye, in eye radii.</summary>
        internal const double GapAfterLabel = 0.6;

        /// <summary>
        /// The eye just after a label row in world units: on the row's centre line, past its right end (on screen) by
        /// <see cref="GapAfterLabel"/> eye radii, <see cref="FractionOfLineHeight"/> of the line height in radius.
        /// </summary>
        internal static (GeometryVector2 Center, double Radius) AfterLabel(GeometryVector2 rowCenter, GeometryVector2 direction, double halfWidth, double lineHeight)
        {
            double radius = lineHeight * FractionOfLineHeight;
            double reach = halfWidth + radius * (1 + GapAfterLabel);
            return (new GeometryVector2(rowCenter.X + direction.X * reach, rowCenter.Y + direction.Y * reach), radius);
        }

        /// <summary>The eye of a polygon in world units: inside it, at its largest inscribed circle.</summary>
        internal static (GeometryVector2 Center, double Radius) InsidePolygon(Polygon polygon) =>
            InsideCircle(polygon.MaximumInscribedCircle());

        /// <summary>
        /// The eye of a polyline in world units: the midpoint of its longest segment, the size of a vertex point; null when
        /// that segment is too short to fit the eye between the vertex points at its ends (four vertex radii).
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

            if (length < 4 * vertexRadius)
                return null;

            GeometryVector2 a = points[longest], b = points[longest + 1];
            return (new GeometryVector2((a.X + b.X) / 2, (a.Y + b.Y) / 2), vertexRadius);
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
        internal static GeometryVector2[][] Glyph(double openness)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            const int arcPoints = 11;
            GeometryVector2[] Arc(Func<double, GeometryVector2> lid) => [.. Enumerable.Range(0, arcPoints).Select(i => lid(-1 + 2.0 * i / (arcPoints - 1)))];

            List<GeometryVector2[]> strokes = [Arc(LowerLid)];
            if (o > 0.02)
                strokes.Add(Arc(t => UpperLid(t, o)));

            double lash = 1 - o;
            if (lash > 0.05)
            {
                foreach (double t in new[] { -0.75, -0.25, 0.25, 0.75 })
                {
                    GeometryVector2 root = UpperLid(t, o);
                    strokes.Add([root, root + new GeometryVector2(0.18 * t * lash, 0.26 * lash)]);
                }
            }

            return [.. strokes];
        }

        /// <summary>The fixed lower lid at <paramref name="t"/> (-1 to 1, corner to corner).</summary>
        private static GeometryVector2 LowerLid(double t) => new(0.65 * t, -0.05 + 0.3 * (1 - t * t));

        /// <summary>The upper lid: on the lower lid when closed, arched up when open.</summary>
        private static GeometryVector2 UpperLid(double t, double o) => new(0.65 * t, -0.05 + (0.3 - 0.7 * o) * (1 - t * t));

        /// <summary>
        /// The iris's centre and radius, and the pupil's radius, at <paramref name="openness"/> in units of the eye's
        /// radius: centred in the opening between the lids and no taller than it; null when too closed to show.
        /// </summary>
        internal static (GeometryVector2 Center, double IrisRadius, double PupilRadius)? Iris(double openness)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            if (o <= 0.15)
                return null;

            double halfGap = 0.35 * o;
            double iris = Math.Min(0.24, halfGap);
            return (new GeometryVector2(0, LowerLid(0).Y - halfGap), iris, iris * 0.45);
        }

        /// <summary>
        /// Triangles (unit disc, x right, y down) covering the eye's white disc except the opening between the lids, so the
        /// sclera shows the image through it. Built column by column: each column of the disc is split at the lids where it
        /// crosses the eye, and is whole outside it.
        /// </summary>
        internal static List<GeometryVector2[]> WhiteTriangles(double openness, int columns = 32)
        {
            double o = Math.Max(0.0, Math.Min(1.0, openness));
            const double corner = 0.65;
            (double X, double Top, double Bottom, double Upper, double Lower) Column(double x)
            {
                double h = Math.Sqrt(Math.Max(0.0, 1 - x * x));
                double t = x / corner;
                bool inEye = Math.Abs(t) < 1;
                double upper = inEye ? UpperLid(t, o).Y : LowerLid(1).Y;
                double lower = inEye ? LowerLid(t).Y : LowerLid(1).Y;
                return (x, -h, h, upper, lower);
            }

            // Columns at even steps, plus the two eye corners so the split meets them exactly.
            List<double> xs = [.. Enumerable.Range(0, columns + 1).Select(i => -1 + 2.0 * i / columns)];
            xs.Add(-corner);
            xs.Add(corner);
            xs = [.. xs.Distinct().OrderBy(x => x)];

            List<GeometryVector2[]> triangles = [];
            void Quad(GeometryVector2 a, GeometryVector2 b, GeometryVector2 c, GeometryVector2 d)
            {
                triangles.Add([a, b, c]);
                triangles.Add([b, d, c]);
            }

            for (int i = 0; i + 1 < xs.Count; i++)
            {
                var l = Column(xs[i]);
                var r = Column(xs[i + 1]);
                Quad(new(l.X, l.Top), new(r.X, r.Top), new(l.X, Math.Min(l.Upper, l.Bottom)), new(r.X, Math.Min(r.Upper, r.Bottom)));
                Quad(new(l.X, Math.Max(l.Lower, l.Top)), new(r.X, Math.Max(r.Lower, r.Top)), new(l.X, l.Bottom), new(r.X, r.Bottom));
            }

            return triangles;
        }

        /// <summary>The pupil's radius at <paramref name="openness"/>, in units of the eye's radius; 0 when too closed to show.</summary>
        internal static double PupilRadius(double openness) => Iris(openness)?.PupilRadius ?? 0;

        /// <summary>How long a hovered eye takes to open, or to close again when the cursor leaves.</summary>
        internal static readonly TimeSpan HoverOpenTime = TimeSpan.FromMilliseconds(150);

        /// <summary>A clicked eye finishes closing this long before its annotation's fade-out ends.</summary>
        internal static readonly TimeSpan CloseLead = TimeSpan.FromMilliseconds(100);

        /// <summary>How long a clicked eye takes to close for an annotation fading out over <paramref name="fadeOut"/>.</summary>
        internal static TimeSpan CloseTime(TimeSpan fadeOut) => fadeOut > CloseLead ? fadeOut - CloseLead : TimeSpan.Zero;
    }

    /// <summary>The closed-eye hide buttons drawn on annotations in pen mode.</summary>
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

        /// <summary>The disc behind an eye under the cursor, so it pops.</summary>
        private static readonly Color EyeHoverBackground = Color.White;


        /// <summary>True while the eyes are shown: pen mode, the preference on, annotations shown, and no other command running.</summary>
        private bool PenHideButtonsShown =>
            Global.PenMode && Global.AnnotationSettings.PenHideButtonsEnabled &&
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

        /// <summary>The eye's world centre and radius for a view (<see cref="PenHideButtonLayout"/>), or null when it gets none.</summary>
        private static (GeometryVector2 Center, double Radius)? PenHideButtonSpot(LocationCanvasView view)
        {
            // Polygons: just after the ID text, the one place the user learns to look; their interior only until the label
            // has been drawn once. Circles and lines keep their own places.
            if (view is LocationPolygonView polygonView && polygonView.Labels?.IdRowExtent() is { } row)
                return PenHideButtonLayout.AfterLabel(row.Center, row.Direction, row.HalfWidth, row.LineHeight);

            switch (view)
            {
                case LocationCircleViewBase circle:
                    return PenHideButtonLayout.InsideCircle(circle.VolumeCircle);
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
                penHideEyeOpenness.AnimateTo(left, 0, PenHideButtonLayout.HoverOpenTime);
            if (hovered is long entered)
                penHideEyeOpenness.AnimateTo(entered, 1, PenHideButtonLayout.HoverOpenTime);

            hoveredPenHideLocation = hovered;
            InvalidateParent();
        }

        /// <summary>
        /// Draws an eye on each location of this section drawn this frame, under the auto-segmentation buttons. Faint so it does
        /// not compete with the tissue: a dark glyph at 30% and a barely visible ring; under the cursor it pops on a white disc.
        /// </summary>
        private void DrawPenHideButtons(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, IEnumerable<LocationCanvasView> drawn)
        {
            if (!PenHideButtonsShown)
            {
                penHideButtonLocations = [];
                return;
            }

            int section = CurrentSectionNumber;
            penHideButtonLocations = [.. drawn.Where(view => (int)view.Z == section)];

            double downsample = _Parent.Downsample;
            List<CircleView> discs = [];
            List<PolyLineView> glyphs = [];
            List<PositionColorMeshModel> whites = [];
            foreach (LocationCanvasView view in penHideButtonLocations)
            {
                if (!TryPlacePenHideButton(view, out GeometryVector2 center, out double radius))
                    continue;

                // The eye opens under the cursor and pops with it; a clicked eye closes and fades back as it shuts.
                double openness = penHideEyeOpenness.Value(view.ID);
                // Closed: translucent. Opening and open: popped on a white disc (white by a quarter open), black and white,
                // with the sclera and pupil left as transparent holes.
                float pop = (float)Math.Min(1.0, openness * 4);
                Circle disc = new(_Parent.ScreenToWorld(center.X, center.Y), radius * downsample);
                if (pop > 0f)
                    whites.Add(WhiteAroundOpening(center, radius, openness, 0.9f * pop));
                CircleView ring = PenButtonStyle.RingFor(disc, EyeColor);
                ring.Alpha = 0.12f + (0.9f - 0.12f) * pop;
                discs.Add(ring);

                float glyphAlpha = 0.3f + 0.7f * pop;
                if (PenHideButtonLayout.Iris(openness) is { } iris)
                {
                    GeometryVector2 irisCenter = new(center.X + iris.Center.X * radius, center.Y + iris.Center.Y * radius);
                    GeometryVector2 irisWorld = _Parent.ScreenToWorld(irisCenter.X, irisCenter.Y);
                    // A black ring whose middle (the pupil) is left clear.
                    discs.Add(new RingCircleView(new Circle(irisWorld, radius * iris.IrisRadius * downsample), EyeColor)
                    {
                        Alpha = glyphAlpha,
                        SolidStart = (float)(iris.PupilRadius / iris.IrisRadius),
                        FadeStart = (float)(iris.PupilRadius / iris.IrisRadius * 0.85),
                    });
                }

                double lineWidth = Math.Max(1.5, radius * 0.14) * downsample;
                foreach (GeometryVector2[] stroke in PenHideButtonLayout.Glyph(openness))
                {
                    glyphs.Add(new PolyLineView(
                        stroke.Select(o => _Parent.ScreenToWorld(center.X + o.X * radius, center.Y + o.Y * radius)),
                        EyeColor, null, lineWidth)
                    { Alpha = glyphAlpha });
                }
            }

            if (penHideEyeOpenness.AnyRunning())
                VikingXNAGraphics.FrameRequests.Request("eye animation");

            if (discs.Count == 0)
                return;

            if (whites.Count > 0 && basicEffect is not null)
            {
                bool vertexColors = basicEffect.VertexColorEnabled;
                basicEffect.VertexColorEnabled = true;
                MeshView<VertexPositionColor>.Draw(graphicsDevice, scene, basicEffect, CullMode.None, FillMode.Solid, whites);
                basicEffect.VertexColorEnabled = vertexColors;
            }

            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. discs]);
            PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. glyphs]);
        }

        /// <summary>The white disc behind an opening eye, with the opening between the lids left out, as a world-space mesh.</summary>
        private PositionColorMeshModel WhiteAroundOpening(GeometryVector2 screenCenter, double radius, double openness, float alpha)
        {
            Color white = EyeHoverBackground.SetAlpha(alpha);
            List<VertexPositionColor> vertices = [];
            foreach (GeometryVector2[] triangle in PenHideButtonLayout.WhiteTriangles(openness))
            {
                foreach (GeometryVector2 o in triangle)
                {
                    GeometryVector2 world = _Parent.ScreenToWorld(screenCenter.X + o.X * radius, screenCenter.Y + o.Y * radius);
                    vertices.Add(new VertexPositionColor(new Microsoft.Xna.Framework.Vector3((float)world.X, (float)world.Y, 0), white));
                }
            }

            return new PositionColorMeshModel
            {
                Verticies = [.. vertices],
                Edges = [.. Enumerable.Range(0, vertices.Count)],
            };
        }
    }
}
