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
        private static PairedLineSearchGrid GridWithEdges(IReadOnlyList<Vector2> points, IEnumerable<(int, int)> edgeEnds, int pointCount) =>
            GridWithEdges(VolumeBounds, points, edgeEnds, pointCount);

        /// <summary>As the overload above, over <paramref name="bounds"/>; the padding points need not lie inside them.</summary>
        private static PairedLineSearchGrid GridWithEdges(Rectangle bounds, IReadOnlyList<Vector2> points, IEnumerable<(int, int)> edgeEnds, int pointCount)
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

            return new PairedLineSearchGrid(mapPoints, bounds, edges);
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
            MeshesFrom(VolumePoint, VolumePoint, maxPoints: 400, maxEdges: 40, queryCount: 10);

        /// <summary>
        /// Up to <paramref name="maxPoints"/> distinct mesh points drawn from <paramref name="meshPoint"/>, up to
        /// <paramref name="maxEdges"/> random edges between them, each from its lower to its higher point index, and up to
        /// <paramref name="queryCount"/> query lines with ends drawn from <paramref name="queryPoint"/>.
        /// </summary>
        private static Gen<(Vector2[] Points, (int, int)[] Edges, LineSegment[] Queries)> MeshesFrom(Gen<Vector2> meshPoint, Gen<Vector2> queryPoint, int maxPoints, int maxEdges, int queryCount) =>
            from n in Gen.Choose(2, maxPoints)
            from rawPoints in Gen.ArrayOf(n, meshPoint)
            let points = rawPoints.Distinct().ToArray()
            where points.Length >= 2
            from edgeCount in Gen.Choose(1, maxEdges)
            from rawEdges in Gen.ArrayOf(edgeCount, Gen.Two(Gen.Choose(0, points.Length - 1)))
            from queryEnds in Gen.ArrayOf(queryCount, Gen.Two(queryPoint))
            select (points,
                    rawEdges.Where(e => e.Item1 != e.Item2)
                            .Select(e => (System.Math.Min(e.Item1, e.Item2), System.Math.Max(e.Item1, e.Item2)))
                            .Distinct()
                            .ToArray(),
                    queryEnds.Where(q => q.Item1 != q.Item2).Select(q => new LineSegment(q.Item1, q.Item2)).ToArray());

        /// <summary>
        /// The brute-force check both properties share: over a grid built on <paramref name="bounds"/>, every edge whose
        /// map line intersects a query line is among the grid's potential intersections for that query.
        /// </summary>
        private static void AssertEveryIntersectedEdgeIsReturned(Rectangle bounds, Vector2[] points, (int, int)[] edges, LineSegment[] queries)
        {
            PairedLineSearchGrid grid = GridWithEdges(bounds, points, edges, points.Length);
            LineSegment[] edgeLines = edges.Select(e => new LineSegment(points[e.Item1], points[e.Item2])).ToArray();

            foreach (LineSegment query in queries)
            {
                foreach (LineSegment edge in edgeLines.Where(e => e.Intersects(query, out Vector2 _)))
                {
                    Assert.IsTrue(Returns(grid, query, edge), $"edge {edge} from query {query}, {points.Length} points, bounds {bounds}");
                }
            }
        }

        /// <summary>
        /// Agrees with a brute-force check: every edge whose map line intersects a query line is among the grid's
        /// potential intersections for that query.
        /// </summary>
        [TestMethod]
        public void GetPotentialIntersections_FsCheck_ReturnsEveryEdgeTheQueryIntersects()
        {
            Prop.ForAll(Arb.From(Meshes), mesh =>
            {
                AssertEveryIntersectedEdgeIsReturned(VolumeBounds, mesh.Points, mesh.Edges, mesh.Queries);
                return true;
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Regression inputs <see cref="GetPotentialIntersections_FsCheck_AnyBoundsAndQueriesFromOutside"/> found, one per
        /// way <c>GetCoordsForLine</c> can drop the cell where an edge and a query cross. Each is checked with the edge
        /// and the query in both directions.
        /// </summary>
        /// <remarks>
        /// In the first case 1201 points give a 6 x 5 grid of cells about 59 097 pixels wide, in which both grid lines at
        /// the lower-left corner of cell (1, 2) map back to the cell below their own index: (x - left) / width comes to
        /// 0.9999999999999999 for column line 1 and 1.9999999999999998 for row line 2. The edge cuts that corner and the
        /// query lies wholly inside the cell. Each other case failed under the one change to the crossing loops its name
        /// describes and passes without it; all five have an edge that ends on the left or right bound, which is itself
        /// a column line, and three have a query with an end outside the bounds.
        /// </remarks>
        [DataTestMethod]
        [DataRow(-289_027, 82_331, 354_583, 262_596, 1201, -85_714, 109_729, -289_027, 311_819, -218_443, 219_356, -171_074, 215_809,
            DisplayName = "Column and row lines that both round into the cell before them")]
        [DataRow(293_647, -62_304, 186_245, 376_790, 850, 479_892, 186_182, 293_647, 243_098, 567_883, -94_985, 378_689, 492_532,
            DisplayName = "Column line that rounds into the column before it")]
        [DataRow(50_798, -271_356, 168_263, 115_194, 1479, 201_287, -271_356, 219_061, -203_641, 51_641, -179_117, 217_326, -215_353,
            DisplayName = "Row line that rounds into the row below it")]
        [DataRow(277_637, -78_477, 378_753, 60_768, 1832, 649_784, -23_510, 656_390, -59_592, 652_668, -37_488, 246_265, -90_378,
            DisplayName = "Row crossing files the row below its grid line")]
        [DataRow(245_116, -229_260, 244_840, 347_076, 140, 489_956, -127_074, 377_979, -229_260, 470_020, -116_011, 457_355, -162_816,
            DisplayName = "Row crossing files the row above its grid line")]
        [DataRow(-88_139, -129_533, 232_120, 259_145, 111, 24_054, 40_864, 143_981, -127_723, -118_004, -163_920, 121_009, -77_759,
            DisplayName = "Row crossing at grid line 1 files row 0")]
        public void RegressionEdges_AreFoundWhereTheGridArithmeticRounds(int left, int bottom, int width, int height, int pointCount,
            int edgeAX, int edgeAY, int edgeBX, int edgeBY, int queryAX, int queryAY, int queryBX, int queryBY)
        {
            Rectangle bounds = new(left, left + width, bottom, bottom + height);
            Vector2 edgeA = new(edgeAX, edgeAY);
            Vector2 edgeB = new(edgeBX, edgeBY);
            Vector2 queryA = new(queryAX, queryAY);
            Vector2 queryB = new(queryBX, queryBY);

            foreach ((Vector2 first, Vector2 second) in new[] { (edgeA, edgeB), (edgeB, edgeA) })
            {
                PairedLineSearchGrid grid = GridWithEdges(bounds, new[] { first, second }, new[] { (0, 1) }, pointCount);
                LineSegment edge = new(first, second);

                foreach (LineSegment query in new[] { new LineSegment(queryA, queryB), new LineSegment(queryB, queryA) })
                {
                    Assert.IsTrue(edge.Intersects(query, out Vector2 _), "premise: the lines cross");
                    Assert.IsTrue(Returns(grid, query, edge), $"edge {edge} from query {query}");
                }
            }
        }

        /// <summary>
        /// A whole-pixel offset from 0 to <paramref name="extent"/> that lands on each end about one time in ten, as the
        /// mesh points that define their own bounding box do.
        /// </summary>
        private static Gen<int> OnOrBetweenTheEnds(int extent) =>
            Gen.Frequency(System.Tuple.Create(8, Gen.Choose(0, extent)), System.Tuple.Create(1, Gen.Constant(0)), System.Tuple.Create(1, Gen.Constant(extent)));

        /// <summary>
        /// Meshes shaped like the ones <c>MeshTransform</c> gives the grid: bounds with any origin, size and aspect at
        /// volume magnitudes (mapped bounds are the points' bounding box and seldom start at zero), points on the bounds
        /// as well as inside them, and query lines whose ends may lie up to half the bounds' size outside, as the edge
        /// from a point the transform cannot map does.
        /// </summary>
        private static Gen<(Rectangle Bounds, Vector2[] Points, (int, int)[] Edges, LineSegment[] Queries)> MeshesInAnyBounds =>
            from left in Gen.Choose(-300_000, 300_000)
            from bottom in Gen.Choose(-300_000, 300_000)
            from width in Gen.Choose(10, 400_000)
            from height in Gen.Choose(10, 400_000)
            let meshPoint = from x in OnOrBetweenTheEnds(width)
                            from y in OnOrBetweenTheEnds(height)
                            select new Vector2(left + x, bottom + y)
            let queryPoint = from x in Gen.Choose(-width / 2, width + (width / 2))
                             from y in Gen.Choose(-height / 2, height + (height / 2))
                             select new Vector2(left + x, bottom + y)
            from mesh in MeshesFrom(meshPoint, queryPoint, maxPoints: 2000, maxEdges: 60, queryCount: 20)
            select (new Rectangle(left, left + width, bottom, bottom + height), mesh.Points, mesh.Edges, mesh.Queries);

        /// <summary>
        /// The same agreement with brute force over <see cref="MeshesInAnyBounds"/>. It runs 1000 cases because the
        /// defect it guards is rare: a cell is missed only by a line that cuts the corner of a cell whose two grid lines
        /// both round into the cell below, which about one case in 65 held before crossings were filed by index.
        /// </summary>
        [TestMethod]
        public void GetPotentialIntersections_FsCheck_AnyBoundsAndQueriesFromOutside()
        {
            Configuration configuration = Configuration.QuickThrowOnFailure;
            configuration.MaxNbOfTest = 1000;

            Prop.ForAll(Arb.From(MeshesInAnyBounds), mesh =>
            {
                AssertEveryIntersectedEdgeIsReturned(mesh.Bounds, mesh.Points, mesh.Edges, mesh.Queries);
                return true;
            }).Check(configuration);
        }
    }
}
