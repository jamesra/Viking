using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// The share of a branch that leaves a long outline from its side: a round notch in the edge beside the branch, in place of
    /// the end that a straight cut would take off.
    /// </summary>
    internal static class SplitForkNotch
    {
        /// <summary>
        /// How close the notch's area comes to the wanted share, as a fraction of it, before it counts as found.  Smaller than
        /// what moving a cut's end to a corner may cost (up to 1.4 points of the area, SnapToVertexFraction), so it adds nothing to that.
        /// </summary>
        private const double AreaTolerance = 0.01;

        /// <summary>The points of a ring from one place on it to another, both included.</summary>
        public static List<Vector2> Between(List<Vector2> ring, (int edge, Vector2 point) from, (int edge, Vector2 point) to)
        {
            List<Vector2> points = [from.point];
            for (int i = (from.edge + 1) % ring.Count; ; i = (i + 1) % ring.Count)
            {
                if (ring[i] != points[^1] && ring[i] != to.point)
                    points.Add(ring[i]);
                if (i == to.edge)
                    break;
            }

            points.Add(to.point);
            return points;
        }

        /// <summary>
        /// True when a part lies farther from its branches than the whole outline does, by more than the part's own radius (that
        /// of a circle of its area).
        /// </summary>
        public static bool IsAwayFrom(List<Vector2> part, List<Vector2> whole, Polygon[] branches)
        {
            double radius = Math.Sqrt(SplitForkCutSearch.Area(part) / Math.PI);
            return branches.Min(b => Gap(part, b)) - branches.Min(b => Gap(whole, b)) > radius;
        }

        private static double Gap(List<Vector2> ring, Polygon branch)
        {
            if (SliceTopology.OverlapsInterior(new Polygon(SplitForkCutSearch.Closed(ring)), branch))
                return 0;
            Vector2[] other = branch.ExteriorRing[..^1];
            return Math.Min(ring.Min(p => Distance(p, other)), other.Min(p => Distance(p, ring)));
        }

        private static double Distance(Vector2 p, IReadOnlyList<Vector2> ring) => Enumerable.Range(0, ring.Count).Min(i => Distance(p, ring[i], ring[(i + 1) % ring.Count]));

        private static double Distance(Vector2 p, Vector2 a, Vector2 b)
        {
            Vector2 way = b - a;
            double t = Math.Clamp(Vector2.Dot(p - a, way) / Vector2.Dot(way, way), 0, 1);
            return Vector2.Distance(p, a + way * t);
        }

        /// <summary>
        /// Takes <paramref name="share"/> of the ring's area as the part within one radius of the corner nearest to
        /// <paramref name="branch"/>.  False when that circle would reach across the outline and leave it in pieces.
        /// </summary>
        /// <param name="interior">Points of earlier cuts, which are not on the drawn outline; the notch never sits on one.</param>
        /// <param name="into">Where the ring, followed counter-clockwise, enters the circle.</param>
        /// <param name="outOf">Where it leaves the circle.</param>
        /// <param name="arc">The points of the notch inside the ring, from <paramref name="into"/> to <paramref name="outOf"/>.</param>
        public static bool TryCut(List<Vector2> ring, HashSet<Vector2> interior, double share, Vector2 branch, double spacing, double snap,
            out (int edge, Vector2 point) into, out (int edge, Vector2 point) outOf, out List<Vector2> arc)
        {
            (int edge, Vector2 point) entry = default, exit = default;
            List<Vector2> path = [];
            int corner = Enumerable.Range(0, ring.Count).Where(i => interior.Contains(ring[i]) == false).MinBy(i => Vector2.DistanceSquared(ring[i], branch));
            Vector2 centre = ring[corner];
            double wanted = share * SplitForkCutSearch.Area(ring);

            double low = 0, high = ring.Max(p => Vector2.Distance(p, centre));
            bool found = false;
            while (found == false)
            {
                double radius = (low + high) / 2;
                if (radius <= low || radius >= high)
                    break;

                //A circle that reaches too far is too large.
                double area = TryRadius(radius, 0) ? AreaInside() : double.PositiveInfinity;
                if (Math.Abs(area - wanted) <= AreaTolerance * wanted)
                    found = TryRadius(radius, snap);
                else if (area > wanted)
                    high = radius;
                else
                    low = radius;
            }

            (into, outOf, arc) = (entry, exit, path);
            return found;

            double AreaInside() => SplitForkCutSearch.Area([.. Between(ring, entry, exit), .. Enumerable.Reverse(path)]);

            bool TryRadius(double radius, double snapFraction)
            {
                int entries = 0, exits = 0;
                for (int i = 0; i < ring.Count; i++)
                {
                    Vector2 a = ring[i], b = ring[(i + 1) % ring.Count];
                    bool insideA = Vector2.Distance(a, centre) < radius, insideB = Vector2.Distance(b, centre) < radius;
                    if (insideA == insideB)
                    {
                        if (insideA == false && Distance(centre, a, b) < radius)
                            return false;
                        continue;
                    }

                    //The one root of |a + t (b - a) - centre| = radius between the ends.
                    Vector2 way = b - a, offset = a - centre;
                    double qa = Vector2.Dot(way, way), qb = Vector2.Dot(offset, way), qc = Vector2.Dot(offset, offset) - radius * radius;
                    double root = Math.Sqrt(Math.Max(0, qb * qb - qa * qc)), t = (insideA ? -qb + root : -qb - root) / qa;
                    Vector2 point = t <= snapFraction && i != corner ? a : t >= 1 - snapFraction && (i + 1) % ring.Count != corner ? b : a + way * t;
                    if (insideA)
                        (exit, exits) = ((i, point), exits + 1);
                    else
                        (entry, entries) = ((i, point), entries + 1);
                }

                if (entries != 1 || exits != 1)
                    return false;

                //The inside of a counter-clockwise ring is on its left, so seen from its edge the notch runs clockwise.
                double from = Angle(entry.point), sweep = from - Angle(exit.point);
                if (sweep <= 0)
                    sweep += 2 * Math.PI;
                int segments = Math.Max(2, (int)Math.Round(sweep * radius / spacing));
                path = [.. Enumerable.Range(1, segments - 1).Select(k => from - sweep * k / segments)
                    .Select(angle => centre + new Vector2(Math.Cos(angle), Math.Sin(angle)) * radius)];
                return true;
            }

            double Angle(Vector2 p) => Math.Atan2(p.Y - centre.Y, p.X - centre.X);
        }
    }
}
