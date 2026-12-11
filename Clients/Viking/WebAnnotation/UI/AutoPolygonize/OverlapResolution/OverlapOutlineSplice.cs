#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using Viking.VolumeModel;
using WebAnnotation.UI.Actions;
using WebAnnotation.UI.CellOverlap;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// A cell's outline after a settle: the volume polygon, and the mosaic control polygon when it was spliced (control points
    /// outside the new section kept exactly as stored). <see cref="Mosaic"/> null means the outline is saved from
    /// <see cref="Volume"/> through <c>LocationShapeUpdate.AssignVolumePolygon</c>. <see cref="Extras"/> are pieces a split
    /// left over, saved as new locations of the same structure.
    /// </summary>
    internal sealed record SettledOutline(Polygon Volume, Polygon? Mosaic, IReadOnlyList<Polygon> Extras);

    /// <summary>
    /// Writes a settle's shares back into the two outlines (plan "Write back"): splices the new section into the stored control
    /// ring where possible, otherwise rebuilds the outline as (old − crop) ∪ share; then checks the pair before anything is
    /// saved. Pure apart from the transform it maps new points with.
    /// </summary>
    internal static class OverlapOutlineSplice
    {
        /// <summary>World distance within which a vertex of the new outline counts as lying on the old one.</summary>
        public const double OnOutlineTolerance = 1e-3;

        /// <summary>Largest share of a cell's area inside the crop the settle may take from it.</summary>
        public const double MaxLossFraction = 0.5;

        /// <summary>
        /// (old − crop) ∪ share: the target outline of a cell whose part inside <paramref name="crop"/> is now
        /// <paramref name="share"/>. Outside the crop nothing changes.
        /// </summary>
        public static SqlGeometry Target(Polygon old, Rectangle crop, SqlGeometry share) =>
            OverlapGeometry.DropSpecks(OverlapGeometry.Valid(OverlapGeometry.Valid(old).STDifference(OverlapGeometry.Rect(crop)).STUnion(share)));

        /// <summary>
        /// The fallback outline: the target's part holding <paramref name="keepPoint"/> (else the largest) and every other part
        /// as an extra. Null when the target is empty.
        /// </summary>
        public static SettledOutline? Fallback(SqlGeometry target, Vector2 keepPoint)
        {
            List<Polygon> parts = OverlapGeometry.Parts(target);
            if (parts.Count == 0)
                return null;

            Polygon primary = parts.FirstOrDefault(part => part.Contains(keepPoint)) ?? parts.OrderByDescending(part => part.Area).First();
            return new SettledOutline(primary, null, [.. parts.Where(part => !ReferenceEquals(part, primary))]);
        }

        /// <summary>
        /// The section of <paramref name="target"/>'s exterior ring that is not on <paramref name="old"/>'s outline, from the
        /// vertex where it leaves the old outline to the one where it rejoins it, when there is exactly one such section; null
        /// otherwise (nothing changed, or several separate changes). An edge is new when an end or its midpoint is off the old
        /// outline, so a straight cut between two points of the old outline counts.
        /// </summary>
        public static List<Vector2>? NewSection(Polygon target, Polygon old)
        {
            Vector2[] ring = [.. target.ExteriorRing.Take(target.ExteriorRing.Length - 1)];
            int n = ring.Length;
            bool[] onVertex = [.. ring.Select(p => DistanceToOutline(old, p) <= OnOutlineTolerance)];
            bool[] newEdge = new bool[n];
            for (int i = 0; i < n; i++)
            {
                Vector2 p = ring[i];
                Vector2 q = ring[(i + 1) % n];
                newEdge[i] = !onVertex[i] || !onVertex[(i + 1) % n] ||
                    DistanceToOutline(old, new Vector2((p.X + q.X) / 2, (p.Y + q.Y) / 2)) > OnOutlineTolerance;
            }

            if (newEdge.All(x => x) || newEdge.All(x => !x))
                return null;

            int runs = 0;
            int start = -1;
            for (int i = 0; i < n; i++)
            {
                if (!newEdge[i] && newEdge[(i + 1) % n])
                {
                    runs++;
                    start = (i + 1) % n;
                }
            }

            if (runs != 1)
                return null;

            List<Vector2> section = [ring[start]];
            for (int k = start; newEdge[k]; k = (k + 1) % n)
                section.Add(ring[(k + 1) % n]);

            return section;
        }

        /// <summary>
        /// <paramref name="path"/> extended by <paramref name="extension"/> past each end, then trimmed so that, walking in from
        /// each end, it starts and ends one point outside the first crossing of <paramref name="outline"/>'s exterior ring: the
        /// part a splice replaces. Null when the path does not cross the outline twice.
        /// </summary>
        public static List<Vector2>? TrimToCrossings(IReadOnlyList<Vector2> path, Polygon outline, double extension)
        {
            if (path.Count < 2)
                return null;

            List<Vector2> extended = [Extend(path[0], path[1], extension), .. path, Extend(path[path.Count - 1], path[path.Count - 2], extension)];
            Vector2[] ring = outline.ExteriorRing;
            int first = -1;
            for (int i = 0; i < extended.Count - 1 && first < 0; i++)
            {
                if (CrossesRing(extended[i], extended[i + 1], ring))
                    first = i;
            }

            int last = -1;
            for (int i = extended.Count - 2; i >= 0 && last < 0; i--)
            {
                if (CrossesRing(extended[i], extended[i + 1], ring))
                    last = i;
            }

            if (first < 0 || last < 0 || last < first || (first == last && CountRingCrossings(extended[first], extended[first + 1], ring) < 2))
                return null;

            return [.. extended.Skip(first).Take(last - first + 2)];
        }

        /// <summary>
        /// Splices the outline's new section into <paramref name="oldMosaic"/>, the stored control ring
        /// (<see cref="ControlPointCut.TrySplice"/>), keeping the side whose shape is closer to <paramref name="target"/>.
        /// Null when there is no single new section, the splice fails, or the kept side differs from the target by more than
        /// <paramref name="maxDeviation"/> (world area).
        /// </summary>
        public static SettledOutline? TrySplice(Polygon oldVolume, Polygon oldMosaic, Polygon target, IVolumeToSectionTransform transform,
            double tolerance, double extension, double maxDeviation)
        {
            if (oldMosaic.InteriorRings.Count != oldVolume.InteriorRings.Count)
                return null;

            List<Vector2>? section = NewSection(target, oldVolume);
            if (section is null)
                return null;

            List<Vector2>? trimmed = TrimToCrossings(section, oldVolume, extension);
            if (trimmed is null)
                return null;

            // The splice crosses the drawn curve, which bulges past the control polygon between control points: reach past it.
            List<Vector2> path = [Extend(trimmed[0], trimmed[1], extension), .. trimmed,
                Extend(trimmed[trimmed.Count - 1], trimmed[trimmed.Count - 2], extension)];

            PolygonIndex exterior = new(0, 0, oldMosaic.ExteriorRing.Length - 1);
            if (!ControlPointCut.TrySplice(oldMosaic, transform, exterior, path, tolerance, out ControlPointCut.Piece first, out ControlPointCut.Piece second))
                return null;

            SqlGeometry wanted = OverlapGeometry.Valid(target);
            ControlPointCut.Piece? best = null;
            double bestDeviation = double.PositiveInfinity;
            foreach (ControlPointCut.Piece? piece in new[] { first, second })
            {
                if (piece is null)
                    continue;
                double deviation;
                try
                {
                    deviation = OverlapGeometry.Area(OverlapGeometry.Valid(piece.Volume).STSymDifference(wanted));
                }
                catch (ArgumentException)
                {
                    continue;
                }

                if (deviation < bestDeviation)
                {
                    best = piece;
                    bestDeviation = deviation;
                }
            }

            if (best is null || bestDeviation > maxDeviation)
                return null;

            return new SettledOutline(best.Volume, best.Mosaic, []);
        }

        /// <summary>
        /// Checks a settled pair before it is saved: both outlines are valid polygons, they overlap by no more than
        /// <see cref="CellOverlapGeometry.MinRegionArea"/>, and neither lost more than <see cref="MaxLossFraction"/> of its area
        /// inside the crop. Returns why not, or null when the pair may be saved. Mapping is checked when the outlines are
        /// assigned (all points or none).
        /// </summary>
        public static string? Check(Polygon oldA, SettledOutline a, Polygon oldB, SettledOutline b, Rectangle crop)
        {
            try
            {
                SqlGeometry newA = Whole(a);
                SqlGeometry newB = Whole(b);
                if (!newA.STIsValid().IsTrue || !newB.STIsValid().IsTrue)
                    return "a settled outline is not a valid shape";
                if (a.Mosaic is not null && !a.Mosaic.ToSqlGeometry().STIsValid().IsTrue)
                    return "a settled outline is not a valid shape in section coordinates";
                if (b.Mosaic is not null && !b.Mosaic.ToSqlGeometry().STIsValid().IsTrue)
                    return "a settled outline is not a valid shape in section coordinates";

                if (OverlapGeometry.Area(newA.STIntersection(newB)) > CellOverlapGeometry.MinRegionArea)
                    return "the settled outlines still overlap";

                SqlGeometry cropShape = OverlapGeometry.Rect(crop);
                if (Lost(OverlapGeometry.Valid(oldA), newA, cropShape) || Lost(OverlapGeometry.Valid(oldB), newB, cropShape))
                    return "the segmentation would take more than half of one cell here";

                return null;
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return "the settled outlines are not valid shapes";
            }
        }

        private static SqlGeometry Whole(SettledOutline outline)
        {
            SqlGeometry whole = OverlapGeometry.Valid(outline.Volume);
            foreach (Polygon extra in outline.Extras)
                whole = whole.STUnion(OverlapGeometry.Valid(extra));

            return whole;
        }

        private static bool Lost(SqlGeometry before, SqlGeometry after, SqlGeometry crop)
        {
            double was = OverlapGeometry.Area(before.STIntersection(crop));
            double now = OverlapGeometry.Area(after.STIntersection(crop));
            return was > 0 && now < was * (1 - MaxLossFraction);
        }

        private static Vector2 Extend(Vector2 end, Vector2 inner, double extension)
        {
            Vector2 direction = end - inner;
            double length = Math.Sqrt((direction.X * direction.X) + (direction.Y * direction.Y));
            return length > 0 ? end + (direction * (extension / length)) : end;
        }

        private static double DistanceToOutline(Polygon polygon, Vector2 point)
        {
            double best = double.PositiveInfinity;
            foreach (Vector2[] ring in new[] { polygon.ExteriorRing }.Concat(polygon.InteriorRings))
            {
                for (int i = 0; i < ring.Length - 1; i++)
                    best = Math.Min(best, new LineSegment(ring[i], ring[i + 1]).DistanceToPoint(point));
            }

            return best;
        }

        private static bool CrossesRing(Vector2 p, Vector2 q, Vector2[] ring) => CountRingCrossings(p, q, ring) > 0;

        private static int CountRingCrossings(Vector2 p, Vector2 q, Vector2[] ring)
        {
            int count = 0;
            for (int i = 0; i < ring.Length - 1; i++)
            {
                if (SegmentsCross(p, q, ring[i], ring[i + 1]))
                    count++;
            }

            return count;
        }

        /// <summary>True when segments pq and rs meet (an endpoint touching counts).</summary>
        private static bool SegmentsCross(Vector2 p, Vector2 q, Vector2 r, Vector2 s)
        {
            double d1 = Cross(r, s, p);
            double d2 = Cross(r, s, q);
            double d3 = Cross(p, q, r);
            double d4 = Cross(p, q, s);
            return ((d1 > 0 && d2 < 0) || (d1 < 0 && d2 > 0) || d1 == 0 || d2 == 0)
                && ((d3 > 0 && d4 < 0) || (d3 < 0 && d4 > 0) || d3 == 0 || d4 == 0)
                && Math.Min(p.X, q.X) <= Math.Max(r.X, s.X) && Math.Min(r.X, s.X) <= Math.Max(p.X, q.X)
                && Math.Min(p.Y, q.Y) <= Math.Max(r.Y, s.Y) && Math.Min(r.Y, s.Y) <= Math.Max(p.Y, q.Y);
        }

        private static double Cross(Vector2 a, Vector2 b, Vector2 c) => ((b.X - a.X) * (c.Y - a.Y)) - ((b.Y - a.Y) * (c.X - a.X));
    }
}
