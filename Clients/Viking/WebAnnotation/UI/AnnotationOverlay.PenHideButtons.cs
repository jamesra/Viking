using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking.Common;
using Viking.UI;
using VikingXNAGraphics;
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
    /// - a circle or polygon with a drawn label: just after its ID text, on the same line (<see cref="AfterLabel"/>);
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
        internal static GeometryVector2[][] Glyph()
        {
            List<GeometryVector2[]> strokes = [];
            const int arcPoints = 9;
            GeometryVector2 Lid(double t) => new(0.62 * t, -0.12 + 0.3 * (1 - t * t));
            strokes.Add([.. Enumerable.Range(0, arcPoints).Select(i => Lid(-1 + 2.0 * i / (arcPoints - 1)))]);
            foreach (double t in new[] { -0.75, -0.25, 0.25, 0.75 })
            {
                GeometryVector2 root = Lid(t);
                GeometryVector2 tip = root + new GeometryVector2(0.18 * t, 0.26);
                strokes.Add([root, tip]);
            }

            return [.. strokes];
        }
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
            // Circles and polygons: just after the ID text, the one place the user learns to look. Inside the shape
            // (circle centre, polygon interior) only until the label has been drawn once.
            StructureLabelsBase? labels = view switch
            {
                LocationCircleView c => c.structureLabels,
                LocationPolygonView p => p.Labels,
                _ => null,
            };
            if (labels?.IdRowExtent() is { } row)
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
            foreach (LocationCanvasView view in penHideButtonLocations)
            {
                if (!TryPlacePenHideButton(view, out GeometryVector2 center, out double radius))
                    continue;

                bool hover = hoveredPenHideLocation == view.ID;
                Circle disc = new(_Parent.ScreenToWorld(center.X, center.Y), radius * downsample);
                if (hover)
                    discs.Add(new CircleView(disc, EyeHoverBackground) { Alpha = 0.75f });
                CircleView ring = PenButtonStyle.RingFor(disc, EyeColor);
                ring.Alpha = hover ? 0.9f : 0.12f;
                discs.Add(ring);

                double lineWidth = Math.Max(1.5, radius * 0.14) * downsample;
                foreach (GeometryVector2[] stroke in PenHideButtonLayout.Glyph())
                {
                    glyphs.Add(new PolyLineView(
                        stroke.Select(o => _Parent.ScreenToWorld(center.X + o.X * radius, center.Y + o.Y * radius)),
                        EyeColor, null, lineWidth)
                    { Alpha = hover ? 1.0f : 0.3f });
                }
            }

            if (discs.Count == 0)
                return;

            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. discs]);
            PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. glyphs]);
        }
    }
}
