using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Checks that <see cref="PairedLineSearchGrid"/> files every mesh edge in each cell it crosses, so
    /// <see cref="PairedLineSearchGrid.GetPotentialIntersections"/> (used by <c>MeshTransform.ConvexHullIntersection</c>)
    /// returns every edge a query line meets, whichever way the edge and the query run.
    /// </summary>
    [TestClass]
    public class PairedLineSearchGridTests
    {
        private static readonly Rectangle VolumeBounds = new(0, 100_000, 0, 100_000);

        /// <summary>
        /// 256 map points make the constructor pick a 4 x 4 grid of 25 000 pixel cells over <see cref="VolumeBounds"/>,
        /// so a corner-to-corner line passes through cells between its end cells.
        /// </summary>
        private const int PointCountForFourByFour = 256;

        /// <summary>
        /// Builds a grid over <see cref="VolumeBounds"/> whose only edges join <paramref name="edgeEnds"/>, in the order
        /// given, as <c>MeshTransform</c> does: the edge's map line runs from the lower to the higher point index. Points
        /// past the edges pad the array to <paramref name="pointCount"/> and set the grid size only.
        /// </summary>
        private static PairedLineSearchGrid GridWithEdges(IReadOnlyList<Vector2> points, IEnumerable<(int, int)> edgeEnds, int pointCount)
        {
            MappingVector2[] mapPoints = new MappingVector2[pointCount];
            for (int i = 0; i < pointCount; i++)
            {
                Vector2 p = i < points.Count ? points[i] : new Vector2(1 + i, 1);
                mapPoints[i] = new MappingVector2(p, p);
            }

            List<int>[] edges = Enumerable.Range(0, pointCount).Select(_ => new List<int>()).ToArray();
            foreach ((int i, int j) in edgeEnds)
            {
                edges[i].Add(j);
                edges[j].Add(i);
            }

            return new PairedLineSearchGrid(mapPoints, VolumeBounds, edges);
        }

        private static bool Returns(PairedLineSearchGrid grid, in LineSegment query, LineSegment edge) =>
            grid.GetPotentialIntersections(query).Any(pair => pair.mapLine == edge);

        /// <summary>
        /// A corner-to-corner edge and an anti-diagonal query cross near the centre, far from either line's end cells,
        /// so the edge is found only if both lines were filed in the cells between their ends. Each of the four
        /// direction combinations is checked: a line whose A is right of its B once landed only in its end cells.
        /// </summary>
        [TestMethod]
        public void LongDiagonals_AreFoundInTheMiddleCells_InEveryDirection()
        {
            Vector2 lowLeft = new(1_000, 2_000);
            Vector2 highRight = new(99_000, 97_000);
            Vector2 highLeft = new(1_000, 97_000);
            Vector2 lowRight = new(99_000, 3_000);

            foreach ((Vector2 first, Vector2 second) in new[] { (lowLeft, highRight), (highRight, lowLeft) })
            {
                PairedLineSearchGrid grid = GridWithEdges(new[] { first, second }, new[] { (0, 1) }, PointCountForFourByFour);
                LineSegment edge = new(first, second);

                foreach (LineSegment query in new[] { new LineSegment(highLeft, lowRight), new LineSegment(lowRight, highLeft) })
                {
                    Assert.IsTrue(edge.Intersects(query, out Vector2 _), "premise: the lines cross");
                    Assert.IsTrue(Returns(grid, query, edge), $"edge {edge} from query {query}");
                }
            }
        }

        /// <summary>A whole-pixel point strictly inside <see cref="VolumeBounds"/>.</summary>
        private static Gen<Vector2> VolumePoint =>
            from x in Gen.Choose(1, 99_999)
            from y in Gen.Choose(1, 99_999)
            select new Vector2(x, y);

        /// <summary>
        /// Distinct mesh points (equal points would make the constructor's <c>Debug.Fail</c> fire), enough of them to give
        /// grids from 2 x 2 to 5 x 5, random edges between them, and query lines inside the bounds.
        /// </summary>
        private static Gen<(Vector2[] Points, (int, int)[] Edges, LineSegment[] Queries)> Meshes =>
            from n in Gen.Choose(2, 400)
            from rawPoints in Gen.ArrayOf(n, VolumePoint)
            let points = rawPoints.Distinct().ToArray()
            where points.Length >= 2
            from edgeCount in Gen.Choose(1, 40)
            from rawEdges in Gen.ArrayOf(edgeCount, Gen.Two(Gen.Choose(0, points.Length - 1)))
            from queryEnds in Gen.ArrayOf(10, Gen.Two(VolumePoint))
            select (points,
                    rawEdges.Where(e => e.Item1 != e.Item2)
                            .Select(e => (System.Math.Min(e.Item1, e.Item2), System.Math.Max(e.Item1, e.Item2)))
                            .Distinct()
                            .ToArray(),
                    queryEnds.Where(q => q.Item1 != q.Item2).Select(q => new LineSegment(q.Item1, q.Item2)).ToArray());

        /// <summary>
        /// Agrees with a brute-force check: every edge whose map line intersects a query line is among the grid's
        /// potential intersections for that query.
        /// </summary>
        [TestMethod]
        public void GetPotentialIntersections_FsCheck_ReturnsEveryEdgeTheQueryIntersects()
        {
            Prop.ForAll(Arb.From(Meshes), mesh =>
            {
                PairedLineSearchGrid grid = GridWithEdges(mesh.Points, mesh.Edges, mesh.Points.Length);
                LineSegment[] edgeLines = mesh.Edges.Select(e => new LineSegment(mesh.Points[e.Item1], mesh.Points[e.Item2])).ToArray();

                foreach (LineSegment query in mesh.Queries)
                {
                    foreach (LineSegment edge in edgeLines.Where(e => e.Intersects(query, out Vector2 _)))
                    {
                        Assert.IsTrue(Returns(grid, query, edge), $"edge {edge} from query {query}, {mesh.Points.Length} points");
                    }
                }

                return true;
            }).QuickCheckThrowOnFailure();
        }
    }
}
