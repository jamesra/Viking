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
    /// Where the closed-eye hide button of an annotation goes on screen, and how big it is. Pure screen arithmetic so tests
    /// can pin it without a viewer.
    /// </summary>
    /// <remarks>
    /// Size: half the on-screen radius of the overlapped-link markers ("link icons", <see cref="OverlappedLinkCircleView"/>),
    /// which on a circle annotation are <see cref="LabelLayout.CircleMarkerRadius"/> of its radius. Shapes other than
    /// circles use half the shorter side of their bounding box as that radius.
    /// Place: just outside the annotation's upper-right edge on screen. On a circle the eye touches the outline from outside
    /// at 45°, so it never covers the link markers (all inside the circle, within 0.92 of its radius) or the auto-segmentation
    /// buttons (inside the proposal ring); other shapes put it on the upper-right corner of their bounding box.
    /// </remarks>
    internal static class PenHideButtonLayout
    {
        /// <summary>The eye's radius as a fraction of the link markers' radius.</summary>
        internal const double FractionOfLinkMarker = 0.5;

        /// <summary>Below this radius in screen pixels the eye is neither drawn nor clickable: too small to aim at.</summary>
        internal const double MinimumRadiusPixels = 4;

        /// <summary>The link markers' radius in world units for an annotation with this bounding box and, if a circle, this circle.</summary>
        internal static double LinkMarkerWorldRadius(Geometry.Rectangle worldBounds, Circle? circle) =>
            LabelLayout.CircleMarkerRadius * (circle?.Radius ?? Math.Min(worldBounds.Width, worldBounds.Height) / 2.0);

        /// <summary>
        /// The eye's screen centre and radius for an annotation, through <paramref name="worldToScreen"/>.
        /// False when it would be smaller than <see cref="MinimumRadiusPixels"/>.
        /// </summary>
        internal static bool TryPlace(Geometry.Rectangle worldBounds, Circle? circle, Func<GeometryVector2, GeometryVector2> worldToScreen,
                                      out GeometryVector2 screenCenter, out double screenRadius)
        {
            double worldRadius = LinkMarkerWorldRadius(worldBounds, circle) * FractionOfLinkMarker;
            GeometryVector2 anchor = circle?.Center ?? worldBounds.Center;
            GeometryVector2 anchorScreen = worldToScreen(anchor);
            double pixelsPerWorld = GeometryVector2.Distance(anchorScreen, worldToScreen(anchor + new GeometryVector2(1, 0)));
            screenRadius = worldRadius * pixelsPerWorld;

            if (circle is Circle c)
            {
                // Screen x right, y down: the up-right diagonal, outside the outline by the eye's own radius.
                double reach = c.Radius * pixelsPerWorld + screenRadius;
                double diagonal = reach / Math.Sqrt(2);
                screenCenter = new GeometryVector2(anchorScreen.X + diagonal, anchorScreen.Y - diagonal);
            }
            else
            {
                GeometryVector2[] corners = [.. new[] { worldBounds.LowerLeft, worldBounds.LowerRight, worldBounds.UpperLeft, worldBounds.UpperRight }.Select(worldToScreen)];
                screenCenter = new GeometryVector2(corners.Max(p => p.X), corners.Min(p => p.Y));
            }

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

        private static readonly Color EyeColor = Color.White;

        /// <summary>True while the eyes are shown: pen mode, the preference on, annotations shown, and no other command running.</summary>
        private bool PenHideButtonsShown =>
            Global.PenMode && Global.AnnotationSettings.PenHideButtonsEnabled &&
            _Parent is not null && _Parent.ShowOverlays && IsCommandDefault();

        /// <summary>The eye of <paramref name="view"/> on screen now, or false when it is too small to show.</summary>
        private bool TryPlacePenHideButton(LocationCanvasView view, out GeometryVector2 center, out double radius) =>
            PenHideButtonLayout.TryPlace(view.BoundingBox, (view as LocationCircleViewBase)?.VolumeCircle,
                world => _Parent.WorldToScreen(world.X, world.Y), out center, out radius);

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
        /// not compete with the tissue: a 25% black disc, a thin white ring and a white glyph at 55%, brighter under the cursor.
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
                discs.Add(new CircleView(disc, Color.Black) { Alpha = hover ? 0.45f : 0.25f });
                CircleView ring = PenButtonStyle.RingFor(disc, EyeColor);
                ring.Alpha = hover ? 0.9f : 0.45f;
                discs.Add(ring);

                double lineWidth = Math.Max(1.5, radius * 0.14) * downsample;
                foreach (GeometryVector2[] stroke in PenHideButtonLayout.Glyph())
                {
                    glyphs.Add(new PolyLineView(
                        stroke.Select(o => _Parent.ScreenToWorld(center.X + o.X * radius, center.Y + o.Y * radius)),
                        EyeColor, null, lineWidth)
                    { Alpha = hover ? 1.0f : 0.55f });
                }
            }

            if (discs.Count == 0)
                return;

            CircleView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. discs]);
            PolyLineView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, [.. glyphs]);
        }
    }
}
