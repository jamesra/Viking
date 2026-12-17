#nullable enable

using System;
using System.Collections.Generic;
using Geometry;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>The four buttons drawn inside an auto-segmentation proposal.</summary>
    internal enum ProposalButtonKind
    {
        /// <summary>Green circle with a white check: saves the proposal as the cell's outline.</summary>
        Accept,

        /// <summary>Red rounded square with a black X: hides the proposal until its circle changes.</summary>
        Hide,

        /// <summary>
        /// Gray translucent oval with a black border and a closed eye: hides the proposal for a while, as Del over it does
        /// (Insert brings it back). One click, since it undoes itself.
        /// </summary>
        Eye,

        /// <summary>
        /// Blue triangle with a white paintbrush: opens the mask painter on the proposal, as the menu's Paint mask does (Becca,
        /// 2026-12-17). One click, with no "?": painting changes nothing until it is accepted, and Esc puts the proposal back.
        /// </summary>
        Paint,
    }

    /// <summary>
    /// How the buttons sit relative to each other: always a 2 x 2 block, with accept and hide in one line and the paintbrush
    /// and eye beside them, the paintbrush next to accept and the eye next to hide.
    /// </summary>
    internal enum ProposalButtonArrangement
    {
        /// <summary>Accept and hide side by side (accept on the left) at the bottom, the paintbrush and eye above them.</summary>
        LeftToRight,

        /// <summary>Accept above hide on the right, the paintbrush and eye to their left. The proposals no longer use it (the block
        /// is square); the mask edit's chrome does.</summary>
        TopToBottom,
    }

    /// <summary>The eye to draw on a proposal's eye button this frame, in world units.</summary>
    /// <param name="Center">Centre of the eye button.</param>
    /// <param name="Radius">Radius of the eye (the hide eye's unit), inside the button's oval.</param>
    /// <param name="Openness">0 closed (at rest) to 1 open (under the cursor).</param>
    /// <param name="Key">Picks the animal: the proposal's location, so it matches the circle's own hide eye.</param>
    /// <param name="Alpha">The buttons' opacity this frame (setting x zoom fade x the proposal's fade-in).</param>
    /// <param name="GazeSeconds">Where its glancing is (<see cref="PenHideButtonLayout.GazeSeconds"/>); negative looks straight ahead.</param>
    internal readonly record struct ProposalEye(Vector2 Center, double Radius, double Openness, long Key, float Alpha, double GazeSeconds);

    /// <summary>Sizes of the proposal buttons, from the auto-segmentation preferences.</summary>
    /// <param name="SizePixels">Button diameter in screen pixels at 1x, which is volume units: the size in the image.</param>
    /// <param name="MinDiameterPixels">Smallest button that can be clicked, on screen; smaller buttons fade out.</param>
    internal readonly record struct ProposalButtonOptions(double SizePixels, double MinDiameterPixels);

    /// <summary>Where a proposal's four buttons go, in volume (world) space, and how visible they are.</summary>
    /// <param name="Accept">Centre of the accept button.</param>
    /// <param name="Hide">Centre of the hide button.</param>
    /// <param name="Eye">Centre of the eye button, beside hide.</param>
    /// <param name="Paint">Centre of the paint mask button, beside accept.</param>
    /// <param name="Radius">Radius of every button, in world units.</param>
    /// <param name="Fade">0 to 1 at the current zoom: 1 at or above an easily clickable size, falling to 0 just below the smallest clickable size.</param>
    /// <param name="BesideCircle">True when the proposal had no room for the buttons, so they sit just outside the seed
    /// circle at its lower right. Never inside it: the circle holds the structure's labels and link markers.</param>
    /// <param name="Arrangement">Side by side or one above the other.</param>
    internal sealed record ProposalButtonPlacement(Vector2 Accept, Vector2 Hide, Vector2 Eye, Vector2 Paint, double Radius, double Fade, bool BesideCircle,
        ProposalButtonArrangement Arrangement = ProposalButtonArrangement.LeftToRight)
    {
        /// <summary>
        /// The placement for the centre of the buttons' 2 x 2 block (<see cref="ProposalButtonLayout.HalfSize"/>), the
        /// neighbouring centres <see cref="ProposalButtonLayout.Spacing"/> apart.
        /// </summary>
        internal static ProposalButtonPlacement Around(Vector2 middle, double radius, ProposalButtonArrangement arrangement, bool besideCircle)
        {
            double half = ProposalButtonLayout.Spacing(radius) / 2;
            double left = middle.X - half, right = middle.X + half, bottom = middle.Y - half, top = middle.Y + half;

            // World y points up: "above" is the larger y.
            return arrangement == ProposalButtonArrangement.LeftToRight
                ? new(Accept: new Vector2(left, bottom), Hide: new Vector2(right, bottom), Eye: new Vector2(right, top), Paint: new Vector2(left, top),
                      radius, Fade: 1, besideCircle, arrangement)
                : new(Accept: new Vector2(right, top), Hide: new Vector2(right, bottom), Eye: new Vector2(left, bottom), Paint: new Vector2(left, top),
                      radius, Fade: 1, besideCircle, arrangement);
        }

        /// <summary>Centre of the buttons' block.</summary>
        public Vector2 Middle => new((Accept.X + Hide.X + Eye.X + Paint.X) / 4, (Accept.Y + Hide.Y + Eye.Y + Paint.Y) / 4);

        /// <summary>Below this fade the buttons are too faint to click: a click passes through to what is under them.</summary>
        internal const double ClickableFade = 0.5;

        /// <summary>True when the buttons are large enough on screen to take clicks.</summary>
        public bool IsClickable => Fade >= ClickableFade;

        /// <summary>Centre of <paramref name="kind"/>.</summary>
        public Vector2 CenterOf(ProposalButtonKind kind) => kind switch
        {
            ProposalButtonKind.Accept => Accept,
            ProposalButtonKind.Hide => Hide,
            ProposalButtonKind.Paint => Paint,
            _ => Eye,
        };

        /// <summary>The button under <paramref name="worldPosition"/>, or null; nothing is hit while the buttons are not clickable.</summary>
        public ProposalButtonKind? HitTest(Vector2 worldPosition)
        {
            if (!IsClickable)
                return null;

            if (Vector2.Distance(worldPosition, Accept) <= Radius)
                return ProposalButtonKind.Accept;
            if (Vector2.Distance(worldPosition, Hide) <= Radius)
                return ProposalButtonKind.Hide;
            if (Vector2.Distance(worldPosition, Eye) <= Radius)
                return ProposalButtonKind.Eye;
            if (Vector2.Distance(worldPosition, Paint) <= Radius)
                return ProposalButtonKind.Paint;
            return null;
        }
    }

    /// <summary>
    /// Places the accept and hide buttons of an auto-segmentation proposal in volume space, once: the layout does not
    /// depend on the zoom, so the buttons never move and keep their size in the image.
    /// </summary>
    /// <remarks>
    /// The four buttons go in one 2 x 2 block (user, 2026-12-04 for the eye; the paintbrush, Becca and James, 2026-12-17):
    /// accept and hide side by side (accept on the left) with the paintbrush above accept and the eye above hide, inside
    /// the proposed polygon and outside the circle it grew from. The block goes where the
    /// largest one of its shape fits (<see cref="PoleOfInaccessibility.MaximumClearCircle"/> with a rectangle-shaped
    /// clearance), and the buttons take <see cref="RoomFill"/> of that room, up to
    /// <see cref="ProposalButtonOptions.SizePixels"/>. If neither arrangement leaves a button of
    /// <see cref="ProposalButtonOptions.MinDiameterPixels"/> (at 1x), the block goes just outside the circle's
    /// lower right, never over its labels. Only the fade follows the zoom (<see cref="FadeFor"/>).
    /// </remarks>
    internal static class ProposalButtonLayout
    {
        /// <summary>Fraction of the free room a button fills, so it never touches the outline or the circle.</summary>
        internal const double RoomFill = 0.8;

        /// <summary>Gap between two buttons, as a fraction of the button radius.</summary>
        internal const double GapFraction = 0.3;

        /// <summary>Half the side of the buttons' 2 x 2 block, in button radii: two buttons and the gap.</summary>
        internal const double PairHalfLength = 2 + GapFraction / 2;

        /// <summary>Distance between the centres of two neighbouring buttons in the block.</summary>
        internal static double Spacing(double radius) => 2 * radius * (1 + GapFraction / 2);

        /// <summary>The fade runs from the smallest clickable size up to this many times that size.</summary>
        internal const double FadeRange = 1.25;

        /// <summary>Button radius beside the seed circle, as a fraction of the circle's radius.</summary>
        internal const double BesideRadiusFraction = 0.22;

        /// <summary>
        /// The buttons for a proposal <paramref name="polygon"/> grown from <paramref name="seed"/> (null when the seed is
        /// unknown). <paramref name="downsample"/> (world units per screen pixel) only sets the returned
        /// <see cref="ProposalButtonPlacement.Fade"/>; the positions and size do not depend on it. Null when the polygon
        /// is null or the downsample is not positive.
        /// </summary>
        public static ProposalButtonPlacement? Place(Polygon polygon, Circle? seed, double downsample, ProposalButtonOptions options) =>
            Place(polygon, seed, downsample, options, []);

        /// <summary>
        /// As <see cref="Place(Polygon, Circle?, double, ProposalButtonOptions)"/>, kept clear of
        /// <paramref name="obstacles"/>: other buttons' reserved circles (<c>CanvasButtonLayer.Reserve</c>), such as the
        /// hide eyes on annotations. They are kept out of the buttons' rectangle as the seed circle is.
        /// </summary>
        public static ProposalButtonPlacement? Place(Polygon polygon, Circle? seed, double downsample, ProposalButtonOptions options,
                                                     IReadOnlyList<Circle> obstacles)
        {
            if (polygon is null || downsample <= 0 || double.IsNaN(downsample))
                return null;

            obstacles ??= [];
            double maxRadius = options.SizePixels / 2.0;
            double minRadius = options.MinDiameterPixels / 2.0;

            // The block is square, so turning it (TopToBottom) never fits where side by side does not; only one is tried.
            ProposalButtonPlacement? outside = PlaceOutsideSeed(polygon, seed, maxRadius, ProposalButtonArrangement.LeftToRight, obstacles);
            if (outside is not null && outside.Radius >= minRadius)
                return outside with { Fade = FadeFor(outside.Radius, downsample, options) };

            if (seed is Circle circle && circle.Radius > 0)
            {
                ProposalButtonPlacement beside = PlaceBesideSeed(circle, maxRadius, obstacles);
                return beside with { Fade = FadeFor(beside.Radius, downsample, options) };
            }

            return outside is null ? null : outside with { Fade = FadeFor(outside.Radius, downsample, options) };
        }

        /// <summary>Screen fade for buttons of world <paramref name="radius"/>; see <see cref="ProposalButtonPlacement.Fade"/>.</summary>
        internal static double FadeFor(double radius, double downsample, ProposalButtonOptions options)
        {
            double diameterPixels = 2 * radius / downsample;
            double start = options.MinDiameterPixels;
            double full = options.MinDiameterPixels * FadeRange;
            if (diameterPixels >= full)
                return 1;
            if (diameterPixels <= start)
                return 0;
            return (diameterPixels - start) / (full - start);
        }

        /// <summary>The buttons' block half sizes, in button radii; both arrangements are the same square.</summary>
        internal static (double X, double Y) HalfSize(ProposalButtonArrangement arrangement) => (PairHalfLength, PairHalfLength);

        private static ProposalButtonPlacement? PlaceOutsideSeed(Polygon polygon, Circle? seed, double maxRadius, ProposalButtonArrangement arrangement,
                                                                 IReadOnlyList<Circle> obstacles)
        {
            (double halfX, double halfY) = HalfSize(arrangement);
            List<(Vector2 A, Vector2 B)> edges = EdgesOf(polygon);

            // The largest button radius r whose buttons' rectangle, centred at p, stays inside the polygon and clear of the seed.
            // It is 1-Lipschitz (the rectangle norm is never longer than the Euclidean one), as the search needs.
            double RectangleClearance(Vector2 p)
            {
                double clearance = double.MaxValue;
                foreach ((Vector2 a, Vector2 b) in edges)
                    clearance = Math.Min(clearance, RectangleNormDistance(p, a, b, halfX, halfY));

                if (seed is Circle c)
                    clearance = Math.Min(clearance, SeedClearance(p, c, halfX, halfY));

                foreach (Circle obstacle in obstacles)
                    clearance = Math.Min(clearance, SeedClearance(p, obstacle, halfX, halfY));

                return clearance;
            }

            Circle room;
            try
            {
                room = polygon.MaximumClearCircle(RectangleClearance);
            }
            catch (ArgumentException)
            {
                return null;
            }

            if (room.Radius <= 0)
                return null;

            double radius = Math.Min(maxRadius, room.Radius * RoomFill);
            return ProposalButtonPlacement.Around(room.Center, radius, arrangement, besideCircle: false);
        }

        /// <summary>
        /// The buttons (accept and hide side by side, the eye above) just outside <paramref name="seed"/>, at its lower right unless that covers one of
        /// <paramref name="obstacles"/>; then the first clear one of lower left, upper right and upper left, or, if every
        /// corner is covered, the one farthest from them. In each, the buttons' rectangle's nearest corner is on the circle at
        /// 45° to the axes, so the whole rectangle is beyond the tangent there and clear of the circle, whatever its labels
        /// and markers hold. The circle's labels are laid out inside it (each row's width is the circle's chord), so no
        /// label can be covered, at any size or text length.
        /// </summary>
        private static ProposalButtonPlacement PlaceBesideSeed(Circle seed, double maxRadius, IReadOnlyList<Circle> obstacles)
        {
            double radius = Math.Min(maxRadius, seed.Radius * BesideRadiusFraction);
            (double halfX, double halfY) = HalfSize(ProposalButtonArrangement.LeftToRight);
            double diagonal = seed.Radius / Math.Sqrt(2);

            // (sx, sy): which way from the centre; world y points up, so lower right is (+1, -1).
            ProposalButtonPlacement? farthest = null;
            double farthestClearance = double.MinValue;
            foreach ((int sx, int sy) in new[] { (1, -1), (-1, -1), (1, 1), (-1, 1) })
            {
                Vector2 corner = new(seed.Center.X + sx * diagonal, seed.Center.Y + sy * diagonal);
                Vector2 middle = new(corner.X + sx * halfX * radius, corner.Y + sy * halfY * radius);
                ProposalButtonPlacement placement = ProposalButtonPlacement.Around(middle, radius, ProposalButtonArrangement.LeftToRight, besideCircle: true);

                // The largest buttons this spot could hold clear of every obstacle; it is clear when that is at least the radius.
                double clearance = double.MaxValue;
                foreach (Circle obstacle in obstacles)
                    clearance = Math.Min(clearance, SeedClearance(middle, obstacle, halfX, halfY));

                if (clearance >= radius)
                    return placement;

                if (clearance > farthestClearance)
                {
                    farthestClearance = clearance;
                    farthest = placement;
                }
            }

            return farthest!;
        }

        private static List<(Vector2 A, Vector2 B)> EdgesOf(Polygon polygon)
        {
            List<(Vector2, Vector2)> edges = [];
            void AddRing(Vector2[] ring)
            {
                for (int i = 1; i < ring.Length; i++)
                    edges.Add((ring[i - 1], ring[i]));
            }

            AddRing(polygon.ExteriorRing);
            foreach (Vector2[] hole in polygon.InteriorRings)
                AddRing(hole);
            return edges;
        }

        /// <summary>
        /// Distance from <paramref name="p"/> to the segment <paramref name="a"/>-<paramref name="b"/> in the norm
        /// max(|dx| / halfX, |dy| / halfY): the largest scale of a halfX x halfY rectangle centred at p that the segment
        /// does not cross.
        /// </summary>
        internal static double RectangleNormDistance(Vector2 p, Vector2 a, Vector2 b, double halfX, double halfY)
        {
            // u(t), v(t): the scaled offsets of the segment point at t from p, both linear in t. max(|u|, |v|) is convex
            // in t, so its minimum on [0, 1] is at an end or where u = 0, v = 0 or |u| = |v|.
            double u0 = (a.X - p.X) / halfX, du = (b.X - a.X) / halfX;
            double v0 = (a.Y - p.Y) / halfY, dv = (b.Y - a.Y) / halfY;
            double Norm(double t) => Math.Max(Math.Abs(u0 + du * t), Math.Abs(v0 + dv * t));

            double best = Math.Min(Norm(0), Norm(1));
            void Try(double numerator, double denominator)
            {
                if (denominator == 0)
                    return;
                double t = numerator / denominator;
                if (t > 0 && t < 1)
                    best = Math.Min(best, Norm(t));
            }

            Try(-u0, du);
            Try(-v0, dv);
            Try(v0 - u0, du - dv);
            Try(-u0 - v0, du + dv);
            return best;
        }

        /// <summary>
        /// The largest button radius whose halfX x halfY (in radii) rectangle centred at <paramref name="p"/> stays clear
        /// of <paramref name="seed"/>; negative inside the seed so the search is pushed out of it.
        /// </summary>
        internal static double SeedClearance(Vector2 p, Circle seed, double halfX, double halfY)
        {
            double dx = Math.Abs(p.X - seed.Center.X), dy = Math.Abs(p.Y - seed.Center.Y);
            double centerDistance = Math.Sqrt(dx * dx + dy * dy);
            if (centerDistance <= seed.Radius)
                return centerDistance - seed.Radius;

            // Distance from the seed centre to the rectangle shrinks as the rectangle grows; find where it meets the radius.
            double DistanceToRectangle(double r)
            {
                double ox = Math.Max(dx - halfX * r, 0), oy = Math.Max(dy - halfY * r, 0);
                return Math.Sqrt(ox * ox + oy * oy);
            }

            double low = 0, high = Math.Max(dx / halfX, dy / halfY);
            for (int i = 0; i < 50; i++)
            {
                double mid = (low + high) / 2;
                if (DistanceToRectangle(mid) >= seed.Radius)
                    low = mid;
                else
                    high = mid;
            }

            return low;
        }
    }
}
