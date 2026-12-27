using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// Divides every forking contour of a slice into one part per linked branch, each part's area in proportion to the branch it
    /// feeds (James, 2026-12-26).  A cut runs straight across the direction from one group of branches to the other.
    ///
    /// The two ends of a cut are added to the contour itself.  The contour is shared with the slice on its other side, so both
    /// slices keep the same vertices.
    /// </summary>
    public sealed class SplitForkPartition
    {
        /// <summary>
        /// A cut that would end this close to a contour vertex, as a fraction of the contour edge it lands on, ends on the vertex,
        /// which keeps slivers out of this slice and the next one.  Measured 2026-12-27 on RC1 180 and 410 (133 fork slices,
        /// neighbor correction): 0, 0.05, 0.1 and 0.2 give the same failed slices; the parts miss their share by at most 0,
        /// 1.4, 3.1 and 13.3 percentage points of area; at 0 edges of 0.1 nm appear, at 0.05 the shortest on 180 is 1.7 nm.
        /// An outline with few corners can miss by more, up to this fraction of its longest edges.
        /// </summary>
        private const double SnapToVertexFraction = 0.05;

        /// <summary>Closed counter-clockwise ring, without a repeated last point, of the part of <c>shape</c> that belongs to <c>partner</c>.</summary>
        public IReadOnlyDictionary<(int shape, int partner), List<Vector2>> Parts => _parts;

        private readonly Dictionary<(int shape, int partner), List<Vector2>> _parts = [];

        public static SplitForkPartition Create(IShape2D[] shapes, List<int>[] partners)
        {
            Polygon[] polygons = [.. shapes.Cast<Polygon>()];
            SplitForkPartition result = new();

            double[] weight = [.. polygons.Select(p => p.Area)];
            Vector2[] centre = [.. polygons.Select(p => p.Centroid)];

            for (int i = 0; i < polygons.Length; i++)
            {
                List<List<Vector2>> rings = [[.. polygons[i].ExteriorRing[..^1]]];
                result.Divide(polygons[i], i, rings, 0, partners[i], weight, centre, []);
                foreach ((int partner, int ring) in result._ringOf)
                    result._parts[(i, partner)] = rings[ring];
                result._ringOf.Clear();
            }

            return result;
        }

        private readonly Dictionary<int, int> _ringOf = [];

        /// <summary>Two groups of branches, separated at the widest gap along the line through the two farthest apart, and the way from the second to the first.</summary>
        private static (List<int> first, List<int> second, Vector2 direction) Separate(List<int> branches, double[] weight, Vector2[] centre)
        {
            (int from, int to) = branches.SelectMany(a => branches.Where(b => b > a).Select(b => (a, b)))
                .MaxBy(p => Vector2.DistanceSquared(centre[p.a], centre[p.b]));
            Vector2 axis = centre[to] - centre[from];
            List<int> ordered = [.. branches.OrderBy(b => Vector2.Dot(centre[b] - centre[from], axis))];
            int split = Enumerable.Range(1, ordered.Count - 1)
                .MaxBy(k => Vector2.Dot(centre[ordered[k]] - centre[ordered[k - 1]], axis));
            List<int> first = ordered[..split], second = ordered[split..];
            Vector2 GroupCentre(List<int> group) => group.Aggregate(Vector2.Zero, (sum, b) => sum + centre[b] * weight[b]) * (1 / group.Sum(b => weight[b]));
            return (first, second, GroupCentre(first) - GroupCentre(second));
        }

        private void Divide(Polygon contour, int shape, List<List<Vector2>> rings, int ring, List<int> branches, double[] weight, Vector2[] centre, HashSet<Vector2> interior)
        {
            if (branches.Count == 0)
                return;
            if (branches.Count == 1)
            {
                _ringOf[branches[0]] = ring;
                return;
            }

            (List<int> first, List<int> second, Vector2 direction) = Separate(branches, weight, centre);
            double share = first.Sum(b => weight[b]) / branches.Sum(b => weight[b]);

            double spacing = contour.Perimeter / (contour.ExteriorRing.Length - 1);
            if (TryStraightCut(rings[ring], share, direction, out (int edge, Vector2 point) leave, out (int edge, Vector2 point) enter))
            {
                //Both edges are found again after the first insertion, which shifts indices.
                Vector2 leaveA = rings[ring][leave.edge], leaveB = rings[ring][(leave.edge + 1) % rings[ring].Count];
                Vector2 enterA = rings[ring][enter.edge], enterB = rings[ring][(enter.edge + 1) % rings[ring].Count];
                Vector2 end = Insert(contour, rings, interior, leaveA, leaveB, leave.point);
                if (leave.edge == enter.edge)
                    enterA = end;
                Vector2 start = Insert(contour, rings, interior, enterA, enterB, enter.point);
                Cut(contour, shape, rings, ring, start, end, spacing, first, second, share, weight, centre, interior);
            }
            else if (SplitForkCutSearch.TryCut(rings[ring], share, direction, out int s, out int e))
            {
                Cut(contour, shape, rings, ring, rings[ring][s], rings[ring][e], spacing, first, second, share, weight, centre, interior);
            }
        }

        private void Cut(Polygon contour, int shape, List<List<Vector2>> rings, int ring, Vector2 start, Vector2 end, double spacing,
            List<int> first, List<int> second, double share, double[] weight, Vector2[] centre, HashSet<Vector2> interior)
        {
            List<Vector2> whole = rings[ring];
            int s = whole.IndexOf(start), e = whole.IndexOf(end);
            List<Vector2> firstRing = Arc(whole, s, e), secondRing = Arc(whole, e, s);

            //At least one point inside the cut, so a cut is never mistaken for a contour edge.
            int segments = Math.Max(2, (int)Math.Round(Vector2.Distance(start, end) / spacing));
            List<Vector2> points = [.. Enumerable.Range(1, segments - 1).Select(k => start + (end - start) * (k / (double)segments))];
            interior.UnionWith(points);
            firstRing.AddRange(Enumerable.Reverse(points));
            secondRing.AddRange(points);

            rings[ring] = firstRing;
            rings.Add(secondRing);
            int secondIndex = rings.Count - 1;
            Divide(contour, shape, rings, ring, first, weight, centre, interior);
            Divide(contour, shape, rings, secondIndex, second, weight, centre, interior);
        }

        private static List<Vector2> Arc(List<Vector2> ring, int start, int end)
        {
            List<Vector2> arc = [];
            for (int i = start; ; i = (i + 1) % ring.Count)
            {
                arc.Add(ring[i]);
                if (i == end)
                    return arc;
            }
        }

        /// <summary>
        /// The straight line across <paramref name="direction"/> with <paramref name="share"/> of the area on its far side, when it
        /// crosses the ring exactly twice.  A line that meets a bent outline more often would leave a part in pieces.
        /// </summary>
        private static bool TryStraightCut(List<Vector2> ring, double share, Vector2 direction, out (int edge, Vector2 point) leave, out (int edge, Vector2 point) enter)
        {
            leave = enter = default;
            double length = Math.Sqrt(Vector2.Dot(direction, direction));
            if (length == 0)
                return false;
            Vector2 n = direction * (1 / length);
            Vector2 origin = ring[0];
            double[] h = [.. ring.Select(p => Vector2.Dot(p - origin, n))];
            double total = SplitForkCutSearch.Area(ring);

            double AreaBeyond(double level)
            {
                List<Vector2> side = [];
                for (int i = 0; i < ring.Count; i++)
                {
                    int j = (i + 1) % ring.Count;
                    if (h[i] >= level)
                        side.Add(ring[i]);
                    if (h[i] >= level != h[j] >= level)
                        side.Add(ring[i] + (ring[j] - ring[i]) * ((level - h[i]) / (h[j] - h[i])));
                }

                return side.Count < 3 ? 0 : SplitForkCutSearch.Area(side);
            }

            double low = h.Min(), high = h.Max();
            while (true)
            {
                double mid = (low + high) / 2;
                if (mid <= low || mid >= high || high - low < Global.Epsilon)
                    break;
                if (AreaBeyond(mid) > share * total)
                    low = mid;
                else
                    high = mid;
            }

            double cut = (low + high) / 2;
            List<int> leaving = [], entering = [];
            for (int i = 0; i < ring.Count; i++)
            {
                int j = (i + 1) % ring.Count;
                if (h[i] >= cut && h[j] < cut)
                    leaving.Add(i);
                else if (h[i] < cut && h[j] >= cut)
                    entering.Add(i);
            }

            if (leaving.Count != 1 || entering.Count != 1)
                return false;

            //Moving both ends to corners of one contour edge would cut nothing off; the ends then stay where the line crosses.
            (leave, enter) = (At(leaving[0], SnapToVertexFraction), At(entering[0], SnapToVertexFraction));
            if (CutsNothingOff(leave, enter))
                (leave, enter) = (At(leaving[0], 0), At(entering[0], 0));
            return CutsNothingOff(leave, enter) == false;

            (int edge, Vector2 point) At(int i, double snap)
            {
                int j = (i + 1) % ring.Count;
                double t = (cut - h[i]) / (h[j] - h[i]);
                return (i, t <= snap ? ring[i] : t >= 1 - snap ? ring[j] : ring[i] + (ring[j] - ring[i]) * t);
            }

            bool CutsNothingOff((int edge, Vector2 point) p, (int edge, Vector2 point) q)
            {
                int a = ring.IndexOf(p.point), b = ring.IndexOf(q.point);
                bool Touches(int corner, int edge) => corner == edge || corner == (edge + 1) % ring.Count;
                return p.point == q.point
                    || (a >= 0 && b >= 0 && (Touches(a, b) || Touches(b, a)))
                    || (a >= 0 && b < 0 && Touches(a, q.edge))
                    || (b >= 0 && a < 0 && Touches(b, p.edge));
            }
        }

        /// <summary>Adds a point between two neighbouring ring points, in every ring that has that edge and in the contour if the edge is part of it.</summary>
        private static Vector2 Insert(Polygon contour, List<List<Vector2>> rings, HashSet<Vector2> interior, Vector2 a, Vector2 b, Vector2 point)
        {
            if (point == a || point == b)
                return point == a ? a : b;

            if (interior.Contains(a) || interior.Contains(b))
                interior.Add(point);
            else
                contour.AddVertex(point);

            foreach (List<Vector2> ring in rings)
            {
                for (int i = 0; i < ring.Count; i++)
                {
                    Vector2 p = ring[i], q = ring[(i + 1) % ring.Count];
                    if ((p == a && q == b) || (p == b && q == a))
                    {
                        ring.Insert(i + 1, point);
                        break;
                    }
                }
            }

            return point;
        }
    }
}
