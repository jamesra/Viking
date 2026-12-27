using AnnotationVizLib;
using Geometry;
using SqlGeometryUtils;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// Finds links that pass over an annotation of the same process.  When A, B and C follow each other through the sections
    /// and are linked A-B-C, a further link A-C would build the same stretch a second time, inside the first (RC1 8924, 8925
    /// and 8926; about 230 places in RC1, 2026-12-27).
    /// </summary>
    internal static class RedundantLinks
    {
        /// <summary>Removes those links from <paramref name="graph"/>.  The annotations' own links are not touched.</summary>
        public static void Remove(MorphologyGraph graph)
        {
            foreach (MorphologyEdge edge in graph.Edges.Values.ToArray())
            {
                MorphologyNode a = graph[edge.SourceNodeKey], b = graph[edge.TargetNodeKey];
                (MorphologyNode low, MorphologyNode high) = a.Z < b.Z ? (a, b) : (b, a);
                if (IsCoveredByOtherLinks(graph, low, high) == false)
                    continue;

                Trace.WriteLine($"Link {low.ID}-{high.ID} is not meshed: the annotations between them are linked to both.");
                graph.RemoveEdge(edge);
            }
        }

        /// <summary>
        /// True when other links lead from <paramref name="low"/> up to <paramref name="high"/> through annotations that all lie
        /// on the straight line between the two.  A process that splits and joins again has its two arms side by side, so
        /// the line does not run through both and neither arm is dropped.
        /// </summary>
        private static bool IsCoveredByOtherLinks(MorphologyGraph graph, MorphologyNode low, MorphologyNode high)
        {
            Stack<MorphologyNode> open = new(OnTheLine(low));
            HashSet<ulong> seen = [];
            while (open.TryPop(out MorphologyNode node))
            {
                if (seen.Add(node.ID) == false)
                    continue;
                if (node.GetEdgesAbove(graph).Contains(high.ID))
                    return true;
                foreach (MorphologyNode next in OnTheLine(node))
                    open.Push(next);
            }

            return false;

            IEnumerable<MorphologyNode> OnTheLine(MorphologyNode from) => from.GetEdgesAbove(graph)
                .Select(id => graph[id])
                .Where(n => n.Z < high.Z && Covers(n, low.Center.XY() + (high.Center.XY() - low.Center.XY()) * ((n.Z - low.Z) / (high.Z - low.Z))));
        }

        private static bool Covers(MorphologyNode node, Vector2 point) =>
            node.Geometry.GeometryType() is SupportedGeometryType.CURVEPOLYGON or SupportedGeometryType.POLYGON
            && node.Geometry.ToPolygon(0).Contains((IPoint2D)point);
    }
}
