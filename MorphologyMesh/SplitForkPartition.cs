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
    /// A drawn outline can be long and bent, and the end that a straight cut takes off can then be micrometres from the branch
    /// it feeds (RC1 199775, 200043).  Such a branch gets a round notch in the edge beside it instead (<see cref="SplitForkNotch"/>).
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

        /// <param name="isCircle">Which shapes are circle annotations; those are always cut straight.</param>
        public static SplitForkPartition Create(IShape2D[] shapes, List<int>[] partners, bool[] isCircle)
        {
            Polygon[] polygons = [.. shapes.Cast<Polygon>()];
            SplitForkPartition result = new();

            double[] weight = [.. polygons.Select(p => p.Area)];
            Vector2[] centre = [.. polygons.Select(p => p.Centroid)];

            HashSet<Vector2>[] interior = [.. polygons.Select(_ => new HashSet<Vector2>())];
            for (int i = 0; i < polygons.Length; i++)
            {
                List<List<Vector2>> rings = [[.. polygons[i].ExteriorRing[..^1]]];
                result.Divide(polygons[i], rings, 0, partners[i], weight, centre, isCircle[i] ? null : polygons, interior[i]);
                foreach ((int partner, int ring) in result._ringOf)
                    result._parts[(i, partner)] = rings[ring];
                result._ringOf.Clear();
            }

            foreach ((int i, int j) in result._parts.Keys.Where(k => k.shape < k.partner && isCircle[k.shape] == false && isCircle[k.partner] == false).Order().ToArray())
            {
                if (result._parts.ContainsKey((j, i)))
                    result.ShareIntersections(polygons, interior, i, j);
            }

            return result;
        }

        /// <summary>
        /// Adds the points where two drawn outlines cross to both, which <see cref="SplitForkMeshGenerator"/> needs in case it
        /// tiles them with Bajaj.
        /// </summary>
        private void ShareIntersections(Polygon[] polygons, HashSet<Vector2>[] interior, int i, int j)
        {
            Polygon[] parts = [new(SplitForkCutSearch.Closed(_parts[(i, j)])), new(SplitForkCutSearch.Closed(_parts[(j, i)]))];
            if (SliceTopology.OverlapsInterior(parts[0], parts[1]) == false)
                return;

            HashSet<Vector2> crossings = [.. parts.AddCorrespondingVertices()];

            foreach ((int shape, int partner, Polygon part) in new[] { (i, j, parts[0]), (j, i, parts[1]) })
            {
                HashSet<Vector2> old = [.. _parts[(shape, partner)]];
                List<Vector2> points = [.. part.ExteriorRing[..^1]];
                int first = points.FindIndex(old.Contains);
                points = [.. points[first..], .. points[..first]];
                //Bajaj needs a point between two crossings that follow each other.  Halfway, so that the outline keeps its shape.
                points = [.. points.SelectMany((p, k) => points[(k + 1) % points.Count] is Vector2 q && crossings.Contains(p) && crossings.Contains(q)
                    ? new[] { p, (p + q) / 2 }
                    : [p])];
                List<List<Vector2>> rings = [.. _parts.Where(p => p.Key.shape == shape).Select(p => p.Value)];
                Vector2 before = points[0];
                for (int k = 1; k < points.Count; k++)
                {
                    if (old.Contains(points[k]) == false)
                    {
                        int next = points.FindIndex(k, old.Contains);
                        Insert(polygons[shape], rings, interior[shape], before, next < 0 ? points[0] : points[next], points[k]);
                    }

                    before = points[k];
                }
            }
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
            return (first, second, GroupCentre(first, weight, centre) - GroupCentre(second, weight, centre));
        }

        /// <param name="outlines">All shapes when a branch may get a notch, null when every cut is straight.</param>
        private void Divide(Polygon contour, List<List<Vector2>> rings, int ring, List<int> branches, double[] weight, Vector2[] centre, Polygon[] outlines, HashSet<Vector2> interior)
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
            List<Vector2> whole = rings[ring];

            //The first part is the outline from start to end, closed by the cut from end back to start.
            if (TryStraightCut(whole, share, direction, out (int edge, Vector2 point) end, out (int edge, Vector2 point) start) == false)
            {
                if (SplitForkCutSearch.TryCut(whole, share, direction, out int s, out int e) == false)
                    return;
                (start, end) = ((s, whole[s]), (e, whole[e]));
            }

            //At least one point inside the cut, so a cut is never mistaken for a contour edge.
            int segments = Math.Max(2, (int)Math.Round(Vector2.Distance(start.point, end.point) / spacing));
            List<Vector2> points = [.. Enumerable.Range(1, segments - 1).Select(k => start.point + (end.point - start.point) * (k / (double)segments))];

            if (outlines is not null)
            {
                bool firstMisses = SplitForkNotch.IsAwayFrom([.. SplitForkNotch.Between(whole, start, end), .. Enumerable.Reverse(points)], whole, [.. first.Select(b => outlines[b])]);
                bool secondMisses = SplitForkNotch.IsAwayFrom([.. SplitForkNotch.Between(whole, end, start), .. points], whole, [.. second.Select(b => outlines[b])]);
                //When neither part lies at its branches, the notch goes to the smaller one.
                bool notchFirst = firstMisses && (secondMisses == false || share <= 0.5);
                if ((firstMisses || secondMisses)
                    && SplitForkNotch.TryCut(whole, interior, notchFirst ? share : 1 - share, GroupCentre(notchFirst ? first : second, weight, centre), spacing, SnapToVertexFraction,
                        out (int edge, Vector2 point) into, out (int edge, Vector2 point) outOf, out List<Vector2> arc))
                {
                    (start, end) = notchFirst ? (into, outOf) : (outOf, into);
                    points = notchFirst ? arc : [.. Enumerable.Reverse(arc)];
                }
            }

            //Both edges are read before the first insertion, which shifts indices.  They are never the same edge.
            (Vector2 a, Vector2 b) startEdge = (whole[start.edge], whole[(start.edge + 1) % whole.Count]), endEdge = (whole[end.edge], whole[(end.edge + 1) % whole.Count]);
            Vector2 from = Insert(contour, rings, interior, startEdge.a, startEdge.b, start.point);
            Vector2 to = Insert(contour, rings, interior, endEdge.a, endEdge.b, end.point);

            interior.UnionWith(points);
            whole = rings[ring];
            int s1 = whole.IndexOf(from), e1 = whole.IndexOf(to);
            rings[ring] = [.. Arc(whole, s1, e1), .. Enumerable.Reverse(points)];
            rings.Add([.. Arc(whole, e1, s1), .. points]);
            int secondIndex = rings.Count - 1;
            Divide(contour, rings, ring, first, weight, centre, outlines, interior);
            Divide(contour, rings, secondIndex, second, weight, centre, outlines, interior);
        }

        private static Vector2 GroupCentre(List<int> group, double[] weight, Vector2[] centre) =>
            group.Aggregate(Vector2.Zero, (sum, b) => sum + centre[b] * weight[b]) * (1 / group.Sum(b => weight[b]));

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
