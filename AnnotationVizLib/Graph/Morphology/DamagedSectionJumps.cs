using Geometry;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace AnnotationVizLib
{
    partial class MorphologyGraph
    {
        /// <summary>Smallest link length (nm) that counts as a jump: no process moves this far between sections.</summary>
        public const double JumpMinLengthNm = 5000.0;

        /// <summary>A jump is also longer than this many radii of the larger of the two linked locations.</summary>
        public const double JumpMinRadii = 5.0;

        /// <summary>How far (nm) on the same section the section-shift pass looks for corrected locations to borrow from.</summary>
        public const double SectionShiftReachNm = 20000.0;

        /// <summary>Corrected locations that must agree before the section-shift pass moves a location.</summary>
        public const int SectionShiftMinAgreeing = 3;

        /// <summary>
        /// True when the link between <paramref name="a"/> and <paramref name="b"/> is a jump: longer than
        /// <see cref="JumpMinLengthNm"/> and longer than <see cref="JumpMinRadii"/> radii of the larger location.
        /// </summary>
        public static bool IsJump(MorphologyNode a, MorphologyNode b) => IsJump(a, a.Center.XY(), b, b.Center.XY());

        static bool IsJump(MorphologyNode a, Vector2 at, MorphologyNode b, Vector2 bt)
        {
            double length = (at - bt).Magnitude;
            return length > JumpMinLengthNm && length > JumpMinRadii * Math.Max(ApproximateRadius(a), ApproximateRadius(b));
        }

        /// <summary>
        /// True when every LocationLink of <paramref name="node"/> is a jump (<see cref="IsJump"/>): the location sits away
        /// from its whole process. A location with one link counts only when the location at the other end is anchored by
        /// a link that is not a jump; otherwise the two are a pair and nothing says which one is off. A location with no
        /// links is never jumped.
        /// </summary>
        public static bool IsJumped(MorphologyNode node) => IsJumpedAt(node, n => n.Center.XY());

        static bool IsJumpedAt(MorphologyNode node, Func<MorphologyNode, Vector2> centre)
        {
            MorphologyGraph graph = node.Graph;
            if (node.Edges.Count == 0)
                return false;
            Vector2 at = centre(node);
            foreach (ulong otherId in node.Edges.Keys)
            {
                MorphologyNode other = graph.Nodes[otherId];
                if (!IsJump(node, at, other, centre(other)))
                    return false;
            }
            if (node.Edges.Count >= 2)
                return true;

            MorphologyNode neighbour = graph.Nodes[node.Edges.Keys.First()];
            Vector2 nt = centre(neighbour);
            return neighbour.Edges.Keys.Any(k => k != node.Key && !IsJump(neighbour, nt, graph.Nodes[k], centre(graph.Nodes[k])));
        }

        /// <summary>Location ids in <paramref name="graph"/> (not its subgraphs) that are jumped (<see cref="IsJumped"/>).</summary>
        public static ISet<ulong> FindJumpedLocations(MorphologyGraph graph) =>
            new HashSet<ulong>(graph.Nodes.Values.Where(IsJumped).Select(n => n.Key));

        static double ApproximateRadius(MorphologyNode node)
        {
            Rectangle box = node.Geometry.BoundingBox();
            return 0.5 * Math.Max(box.Width, box.Height);
        }

        /// <summary>
        /// Second stage of the damaged-section correction, after <see cref="CurveFitProcesses(MorphologyGraph, CurveFitOptions)"/>
        /// with <see cref="CurveFitOptions.DamagedSections"/>. It moves only jumped locations (<see cref="IsJumped"/>) on
        /// damaged sections, which the fit leaves in place when a chain has fewer than two fitting points, at a tip, or at
        /// a branch.
        /// <list type="number">
        /// <item><b>Bridge:</b> place the location between its nearest reference locations above and below, by Z. A
        /// reference is a linked location that is not jumped itself, or lies on an undamaged section; the walk passes
        /// through jumped locations on damaged sections. The references on each side must agree (lie within
        /// <see cref="JumpMinLengthNm"/> of each other).</item>
        /// <item><b>Section shift:</b> a location still jumped (a tip, or no references on one side) takes the median of the
        /// offsets that <paramref name="preFit"/> and the bridge gave other jumped-then-corrected locations on its section
        /// within <see cref="SectionShiftReachNm"/>, across all <paramref name="cells"/>, when at least
        /// <see cref="SectionShiftMinAgreeing"/> of them agree. A misregistered region of a section moves every
        /// location in it by about the same amount.</item>
        /// </list>
        /// Every move passes the same-section overlap and link-length gates of the fit, so the sum of LocationLink lengths
        /// never grows.
        /// </summary>
        /// <param name="cells">Every cell of one answer; the section shift pools corrected offsets across them.</param>
        /// <param name="damaged">The correction set's damaged sections.</param>
        /// <param name="preFit">Each location's centre before the damaged-section fit (after the field), by location id.</param>
        public static void RepairDamagedSectionJumps(
            IReadOnlyList<MorphologyGraph> cells,
            ISet<int> damaged,
            IReadOnlyDictionary<ulong, Vector2> preFit)
        {
            if (cells is null || cells.Count == 0 || damaged is null || damaged.Count == 0)
                return;

            List<MorphologyGraph> graphs = [.. cells.SelectMany(AllGraphs)];
            Dictionary<MorphologyGraph, Dictionary<int, List<MorphologyNode>>> sectionIndex =
                graphs.ToDictionary(g => g, BuildSameSectionIndex);

            bool OnDamaged(MorphologyNode n) => damaged.Contains((int)Math.Round(n.UnscaledZ));

            // Locations the fit already pulled off a jump: their offsets seed the section shift.
            HashSet<ulong> jumpedBefore = [];
            foreach (MorphologyGraph g in graphs)
            {
                foreach (MorphologyNode n in g.Nodes.Values)
                {
                    if (!OnDamaged(n) || !preFit.ContainsKey(n.Key))
                        continue;
                    if (IsJumpedAt(n, m => preFit.TryGetValue(m.Key, out Vector2 p) ? p : m.Center.XY()))
                        jumpedBefore.Add(n.Key);
                }
            }

            // 1. Bridge.
            foreach (MorphologyGraph g in graphs)
            {
                List<MorphologyNode> jumped = [.. g.Nodes.Values.Where(n => OnDamaged(n) && IsJumped(n))];
                foreach (MorphologyNode node in jumped)
                {
                    if (!IsJumped(node))
                        continue;
                    Vector2? target = BridgeTarget(node, OnDamaged);
                    if (target is null)
                        continue;
                    TryMove(g, node, target.Value - node.Center.XY(), sectionIndex[g]);
                }
            }

            // 2. Section shift, from the offsets of locations that were jumped and no longer are.
            Dictionary<int, List<(Vector2 Was, Vector2 Offset)>> shifts = [];
            foreach (MorphologyGraph g in graphs)
            {
                foreach (MorphologyNode n in g.Nodes.Values)
                {
                    if (!jumpedBefore.Contains(n.Key) || IsJumped(n) || !preFit.TryGetValue(n.Key, out Vector2 was))
                        continue;
                    Vector2 offset = n.Center.XY() - was;
                    if (offset.Magnitude <= JumpMinLengthNm)
                        continue;
                    int section = (int)Math.Round(n.UnscaledZ);
                    if (!shifts.TryGetValue(section, out var list))
                        shifts[section] = list = [];
                    list.Add((was, offset));
                }
            }

            foreach (MorphologyGraph g in graphs)
            {
                List<MorphologyNode> still = [.. g.Nodes.Values.Where(n => OnDamaged(n) && IsJumped(n))];
                foreach (MorphologyNode node in still)
                {
                    if (!shifts.TryGetValue((int)Math.Round(node.UnscaledZ), out var list))
                        continue;
                    Vector2 at = preFit.TryGetValue(node.Key, out Vector2 was) ? was : node.Center.XY();
                    Vector2? shift = AgreeingMedianOffset(list.Where(s => (s.Was - at).Magnitude <= SectionShiftReachNm)
                        .Select(s => s.Offset).ToList());
                    if (shift is null)
                        continue;
                    TryMove(g, node, shift.Value, sectionIndex[g]);
                }
            }

            foreach (MorphologyGraph g in graphs)
            {
                g._RTree = null;
                g._NodesByZ = null;
                g.ResetCachedMeasurements();
            }
        }

        static IEnumerable<MorphologyGraph> AllGraphs(MorphologyGraph graph)
        {
            yield return graph;
            foreach (MorphologyGraph sub in graph.Subgraphs.Values)
            {
                foreach (MorphologyGraph g in AllGraphs(sub))
                    yield return g;
            }
        }

        /// <summary>
        /// Where the bridge would put <paramref name="node"/>: linear in Z between the mean reference above and the mean
        /// reference below. Null when a side has no reference or its references disagree.
        /// </summary>
        static Vector2? BridgeTarget(MorphologyNode node, Func<MorphologyNode, bool> onDamaged)
        {
            List<MorphologyNode> above = NearestReferences(node, up: true, onDamaged);
            List<MorphologyNode> below = NearestReferences(node, up: false, onDamaged);
            if (above.Count == 0 || below.Count == 0 || !Agree(above) || !Agree(below))
                return null;

            Vector2 a = Mean(above.Select(n => n.Center.XY()));
            Vector2 b = Mean(below.Select(n => n.Center.XY()));
            double za = above.Average(n => n.Z);
            double zb = below.Average(n => n.Z);
            if (Math.Abs(za - zb) <= double.Epsilon)
                return null;
            double t = (node.Z - zb) / (za - zb);
            return b + (a - b) * t;
        }

        /// <summary>
        /// The first reference locations reached by walking links away from <paramref name="node"/> in one Z direction.
        /// A linked location is a reference when it is not jumped or lies on an undamaged section; otherwise the walk
        /// continues through it (at most eight steps).
        /// </summary>
        static List<MorphologyNode> NearestReferences(MorphologyNode node, bool up, Func<MorphologyNode, bool> onDamaged)
        {
            MorphologyGraph graph = node.Graph;
            List<MorphologyNode> found = [];
            HashSet<ulong> seen = [node.Key];
            List<MorphologyNode> frontier = [node];
            for (int step = 0; step < 8 && frontier.Count > 0 && found.Count == 0; step++)
            {
                List<MorphologyNode> next = [];
                foreach (MorphologyNode from in frontier)
                {
                    foreach (ulong id in from.Edges.Keys)
                    {
                        MorphologyNode other = graph.Nodes[id];
                        if (!seen.Add(id))
                            continue;
                        if (up ? other.Z <= node.Z : other.Z >= node.Z)
                            continue;
                        if (!onDamaged(other) || !IsJumped(other))
                            found.Add(other);
                        else
                            next.Add(other);
                    }
                }
                frontier = next;
            }

            return found;
        }

        static bool Agree(List<MorphologyNode> nodes)
        {
            for (int i = 0; i < nodes.Count; i++)
            {
                for (int j = i + 1; j < nodes.Count; j++)
                {
                    if ((nodes[i].Center.XY() - nodes[j].Center.XY()).Magnitude > JumpMinLengthNm)
                        return false;
                }
            }
            return true;
        }

        static Vector2 Mean(IEnumerable<Vector2> points)
        {
            double x = 0, y = 0;
            int count = 0;
            foreach (Vector2 p in points)
            {
                x += p.X;
                y += p.Y;
                count++;
            }
            return new Vector2(x / count, y / count);
        }

        /// <summary>
        /// The component-wise median of <paramref name="offsets"/> when at least <see cref="SectionShiftMinAgreeing"/> of
        /// them lie within a tenth of its length (and at least <see cref="JumpMinLengthNm"/> / 5) of it; otherwise null.
        /// </summary>
        static Vector2? AgreeingMedianOffset(List<Vector2> offsets)
        {
            if (offsets.Count < SectionShiftMinAgreeing)
                return null;
            Vector2 median = new(Median(offsets.Select(o => o.X)), Median(offsets.Select(o => o.Y)));
            double tolerance = Math.Max(JumpMinLengthNm / 5.0, 0.1 * median.Magnitude);
            int agreeing = offsets.Count(o => (o - median).Magnitude <= tolerance);
            return agreeing >= SectionShiftMinAgreeing ? median : null;
        }

        static double Median(IEnumerable<double> values)
        {
            double[] sorted = [.. values.OrderBy(v => v)];
            int mid = sorted.Length / 2;
            return sorted.Length % 2 == 1 ? sorted[mid] : 0.5 * (sorted[mid - 1] + sorted[mid]);
        }

        static void TryMove(MorphologyGraph graph, MorphologyNode node, Vector2 offset,
            Dictionary<int, List<MorphologyNode>> nodesBySection)
        {
            if (offset.Magnitude <= Tolerance.Epsilon)
                return;
            offset = LimitOffsetToAvoidSameSectionOverlap(node, offset, nodesBySection);
            if (offset.Magnitude <= Tolerance.Epsilon)
                return;
            offset = LimitOffsetToAvoidLengtheningLinks(node, offset);
            if (offset.Magnitude <= Tolerance.Epsilon)
                return;
            TranslateNodeAndAttachedSubgraphs(graph, node, offset);
            Trace.WriteLine($"RepairDamagedSectionJumps: moved location {node.Key} by {offset.Magnitude:G4}.");
        }
    }
}
