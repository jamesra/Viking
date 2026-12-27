using Geometry;
using Geometry.Meshing;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// Fills the gaps that chords and region closing leave between their faces, typically four or five edges beside a point
    /// where two outlines cross.  Each gap is a loop of edges that still lack a face; it gets the triangles of least area.
    /// A gap whose triangles would pass through the surface stays open, so the slice is still reported as failed.
    /// </summary>
    internal static class SmallGapCloser
    {
        /// <returns>The number of gaps filled.</returns>
        public static int Close(BajajGeneratorMesh mesh) => OpenLoops(mesh)
            .Count(loop => loop.Count <= MostEdges && (TryFill(mesh, loop) || TryReplaceFace(mesh, loop)));

        /// <summary>
        /// Edges of the largest gap that is filled.  The 12 gaps of six whole RC1 cells (180, 410, 476, 514, 593 and 606;
        /// 2026-12-27) have 4 or 5 edges.  A larger one is a region that was not tiled, and stays a reported failure.
        /// </summary>
        private const int MostEdges = 5;

        private static bool TryFill(BajajGeneratorMesh mesh, params List<int>[] loops)
        {
            RingLoft.Obstacles surface = new(mesh.Faces.Select(f => f.iVerts.Select(v => mesh[v].Position).ToArray()));
            bool Meets(int a, int b, int c) => surface.Meet(mesh[a].Position, mesh[b].Position, mesh[c].Position);

            List<int[]> all = [];
            foreach (List<int> loop in loops)
            {
                //Testing every possible triangle is slow, so it is done only when the plain answer meets the surface.
                if (TryTriangulate(mesh, loop, null, out List<int[]> patch) == false
                    || (patch.Any(t => Meets(t[0], t[1], t[2])) && TryTriangulate(mesh, loop, Meets, out patch) == false))
                    return false;
                all.AddRange(patch);
            }

            foreach (int[] t in all)
                mesh.AddFace(new MorphMeshFace(t[0], t[1], t[2]));
            return true;
        }

        /// <summary>
        /// A gap that no triangles fill is one that a triangle was laid across: its three corners are all on the gap.  Without that
        /// triangle the gap falls into two at the corner opposite the shared edge.
        /// </summary>
        private static bool TryReplaceFace(BajajGeneratorMesh mesh, List<int> loop)
        {
            for (int i = 0; i < loop.Count; i++)
            {
                //The loop from the end of this edge round to its start.
                List<int> path = [.. loop[(i + 1)..], .. loop[..(i + 1)]];
                if (mesh[new EdgeKey(path[^1], path[0])] is not MorphMeshEdge { Type: not EdgeType.CONTOUR } edge)
                    continue;

                IFace across = edge.Faces.Single();
                int corner = path.IndexOf(across.iVerts.Single(v => v != edge.A && v != edge.B));
                if (corner < 2 || corner > path.Count - 3)
                    continue;

                mesh.RemoveFace(across);
                if (TryFill(mesh, path[..(corner + 1)], path[corner..]))
                    return true;
                mesh.AddFace(across);
            }

            return false;
        }

        /// <summary>
        /// Loops of edges that lack a face, where every point has exactly two of them.  A loop of contour edges only is a whole
        /// outline without a surface, which is a missing tube and not a gap.
        /// </summary>
        private static List<List<int>> OpenLoops(BajajGeneratorMesh mesh)
        {
            Dictionary<int, List<int>> neighbours = [];
            foreach (MorphMeshEdge edge in mesh.MorphEdges.Where(e => e.Faces.Count == (e.Type == EdgeType.CONTOUR ? 0 : 1)))
            {
                foreach ((int from, int to) in new[] { (edge.A, edge.B), (edge.B, edge.A) })
                {
                    if (neighbours.TryGetValue(from, out List<int> list) == false)
                        neighbours[from] = list = [];
                    list.Add(to);
                }
            }

            List<List<int>> loops = [];
            HashSet<int> seen = [];
            foreach (int start in neighbours.Keys.Order())
            {
                if (seen.Contains(start))
                    continue;

                List<int> loop = [];
                int at = start, before = -1;
                while (seen.Add(at) && neighbours[at].Count == 2)
                {
                    loop.Add(at);
                    int next = neighbours[at][0] == before ? neighbours[at][1] : neighbours[at][0];
                    (before, at) = (at, next);
                }

                if (at == start && loop.Count >= 3
                    && Enumerable.Range(0, loop.Count).Any(i => ((MorphMeshEdge)mesh[new EdgeKey(loop[i], loop[(i + 1) % loop.Count])]).Type != EdgeType.CONTOUR))
                    loops.Add(loop);
            }

            return loops;
        }

        /// <summary>The triangulation of a loop with the least total area, using no chord that already has a face or joins annotations that are not linked, and no triangle to avoid.</summary>
        private static bool TryTriangulate(BajajGeneratorMesh mesh, List<int> loop, Func<int, int, int, bool> avoid, out List<int[]> patch)
        {
            int n = loop.Count;
            double[,] cost = new double[n, n];
            int[,] middle = new int[n, n];
            for (int span = 2; span < n; span++)
            {
                for (int i = 0; i + span < n; i++)
                {
                    int j = i + span;
                    cost[i, j] = double.PositiveInfinity;
                    bool isChord = span < n - 1;
                    if (isChord && (MayJoin(loop[i], loop[j]) == false || (mesh.Contains(loop[i], loop[j]) && mesh[new EdgeKey(loop[i], loop[j])].Faces.Count > 0)))
                        continue;

                    Vector3 a = mesh[loop[i]].Position, b = mesh[loop[j]].Position;
                    for (int k = i + 1; k < j; k++)
                    {
                        Vector3 c = mesh[loop[k]].Position, cross = Vector3.Cross(c - a, b - a);
                        double doubleArea = Math.Sqrt(Vector3.Dot(cross, cross));
                        double longest = Math.Max(Vector3.Distance(a, b), Math.Max(Vector3.Distance(b, c), Vector3.Distance(c, a)));
                        //Three points on a line make no surface.
                        if (doubleArea <= Global.Epsilon * longest)
                            continue;

                        double total = cost[i, k] + cost[k, j] + doubleArea / 2;
                        if (total < cost[i, j] && avoid?.Invoke(loop[i], loop[k], loop[j]) != true)
                            (cost[i, j], middle[i, j]) = (total, k);
                    }
                }
            }

            patch = [];
            if (double.IsPositiveInfinity(cost[0, n - 1]))
                return false;

            Stack<(int, int)> open = new([(0, n - 1)]);
            while (open.TryPop(out (int First, int Last) part))
            {
                if (part.Last - part.First < 2)
                    continue;
                int k = middle[part.First, part.Last];
                patch.Add([loop[part.First], loop[k], loop[part.Last]]);
                open.Push((part.First, k));
                open.Push((k, part.Last));
            }

            return true;

            //Outlines on neighbouring sections are joined only where the annotations are linked.
            bool MayJoin(int from, int to) => mesh[from].ShapeIndex is not { } one || mesh[to].ShapeIndex is not { } other
                || mesh.Topology.MayTile(one.ShapeIndex, other.ShapeIndex);
        }
    }
}
