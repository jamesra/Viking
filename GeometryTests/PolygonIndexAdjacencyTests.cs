using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GeometryTests
{
    /// <summary>
    /// Pins <see cref="PolygonIndex.AreAdjacent"/> and <see cref="PolygonIndex.IsBorderLine"/>: two indices are adjacent
    /// only when they are different vertices on the same ring of the same polygon and one follows the other, including
    /// the wrap from the last unique vertex back to vertex 0. The self-intersection check in <see cref="Polygon"/> skips
    /// adjacent segments this way, and <see cref="PolygonIndex.SortByRing"/> uses it to find where a partial ring wraps.
    /// </summary>
    [TestClass]
    public class PolygonIndexAdjacencyTests
    {
        /// <summary>Adjacency on a ring of <paramref name="n"/> unique vertices, written without the code under test.</summary>
        private static bool ReferenceAdjacent(int i, int j, int n) => i != j && ((i + 1) % n == j || (j + 1) % n == i);

        /// <summary>
        /// Every pair of vertex indices on rings of 3 to 12 unique vertices, on the exterior ring and on a hole, agrees
        /// with <see cref="ReferenceAdjacent"/> in both argument orders.
        /// </summary>
        [TestMethod]
        public void EveryPairOnARingMatchesReference()
        {
            foreach (int? inner in new int?[] { null, 0, 3 })
            {
                for (int n = 3; n <= 12; n++)
                {
                    for (int i = 0; i < n; i++)
                    {
                        for (int j = 0; j < n; j++)
                        {
                            PolygonIndex a = new(2, inner, i, n);
                            PolygonIndex b = new(2, inner, j, n);
                            bool expected = ReferenceAdjacent(i, j, n);
                            Assert.AreEqual(expected, a.AreAdjacent(b), $"ring {inner?.ToString() ?? "exterior"} n={n} {i}->{j}");
                            Assert.AreEqual(expected, PolygonIndex.IsBorderLine(a, b, null), $"IsBorderLine ring {inner?.ToString() ?? "exterior"} n={n} {i}->{j}");
                        }
                    }
                }
            }
        }

        [TestMethod]
        public void LastAndFirstUniqueVertexAreAdjacent()
        {
            PolygonIndex first = new(0, 0, 5);
            PolygonIndex last = new(0, 4, 5);
            Assert.IsTrue(first.AreAdjacent(last));
            Assert.IsTrue(last.AreAdjacent(first));

            PolygonIndex holeFirst = new(0, 1, 0, 7);
            PolygonIndex holeLast = new(0, 1, 6, 7);
            Assert.IsTrue(holeFirst.AreAdjacent(holeLast));
            Assert.IsTrue(holeLast.AreAdjacent(holeFirst));
        }

        [TestMethod]
        public void SameIndexIsNotAdjacent()
        {
            PolygonIndex a = new(0, 2, 5);
            Assert.IsFalse(a.AreAdjacent(a));

            PolygonIndex hole = new(0, 0, 0, 5);
            Assert.IsFalse(hole.AreAdjacent(hole));

            // On a one-vertex ring vertex 0 is both first and last, so only the same-vertex check keeps it from being
            // its own neighbour through the wrap.
            PolygonIndex lone = new(0, 0, 1);
            Assert.IsFalse(lone.AreAdjacent(lone));
        }

        [TestMethod]
        public void DifferentPolygonsAreNotAdjacent()
        {
            Assert.IsFalse(new PolygonIndex(0, 1, 5).AreAdjacent(new PolygonIndex(1, 2, 5)));
            Assert.IsFalse(new PolygonIndex(0, 0, 5).AreAdjacent(new PolygonIndex(1, 4, 5)));
            Assert.IsFalse(new PolygonIndex(0, 0, 1, 5).AreAdjacent(new PolygonIndex(1, 0, 2, 5)));
        }

        /// <summary>Consecutive vertex numbers on different rings of one polygon are not an edge.</summary>
        [TestMethod]
        public void DifferentRingsAreNotAdjacent()
        {
            PolygonIndex exterior = new(0, 1, 5);
            PolygonIndex hole0 = new(0, 0, 2, 5);
            PolygonIndex hole1 = new(0, 1, 2, 5);
            PolygonIndex hole1Next = new(0, 1, 3, 5);

            Assert.IsFalse(exterior.AreAdjacent(hole0));
            Assert.IsFalse(hole0.AreAdjacent(exterior));
            Assert.IsFalse(hole0.AreAdjacent(hole1Next));
            Assert.IsFalse(hole1Next.AreAdjacent(hole0));
            Assert.IsTrue(hole1.AreAdjacent(hole1Next));

            Assert.IsFalse(new PolygonIndex(0, 0, 5).AreAdjacent(new PolygonIndex(0, 0, 4, 5)));
            Assert.IsFalse(new PolygonIndex(0, 0, 0, 5).AreAdjacent(new PolygonIndex(0, 1, 4, 5)));
        }

        /// <summary>
        /// <see cref="PolygonIndex.IsBorderLine"/> answers from the indices alone; the polygon argument is not read, so a
        /// real polygon with a hole gives the same answers as <see cref="PolygonIndex.AreAdjacent"/>.
        /// </summary>
        [TestMethod]
        public void IsBorderLineMatchesAreAdjacentOnARealPolygon()
        {
            Vector2[] outer = [new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000), new(0, 0)];
            Vector2[] hole = [new(100, 100), new(200, 100), new(200, 200), new(100, 200), new(100, 100)];
            Polygon poly = new(outer, [hole]);

            PolygonIndex o0 = new(0, 0, 4), o1 = new(0, 1, 4), o2 = new(0, 2, 4), o3 = new(0, 3, 4);
            PolygonIndex h0 = new(0, 0, 0, 4), h3 = new(0, 0, 3, 4);

            Assert.IsTrue(PolygonIndex.IsBorderLine(o0, o1, poly));
            Assert.IsTrue(PolygonIndex.IsBorderLine(o3, o0, poly));
            Assert.IsFalse(PolygonIndex.IsBorderLine(o0, o2, poly));
            Assert.IsTrue(PolygonIndex.IsBorderLine(h0, h3, poly));
            Assert.IsFalse(PolygonIndex.IsBorderLine(o0, h0, poly));
            Assert.IsFalse(PolygonIndex.IsBorderLine(o3, h0, poly));
        }

        /// <summary>
        /// <see cref="PolygonIndex.IsBorderLine"/> documents false rather than an exception for indices that share no
        /// ring. Its earlier body threw <see cref="System.ArgumentException"/> for indices into different polygons, so
        /// each case here goes through <see cref="PolygonIndex.IsBorderLine"/> itself, with a real polygon, in both
        /// argument orders.
        /// </summary>
        [TestMethod]
        public void IsBorderLineIsFalseNotAnExceptionWhenIndicesShareNoRing()
        {
            Vector2[] outer = [new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000), new(0, 0)];
            Vector2[] hole0 = [new(100, 100), new(200, 100), new(200, 200), new(100, 200), new(100, 100)];
            Vector2[] hole1 = [new(600, 600), new(700, 600), new(700, 700), new(600, 700), new(600, 600)];
            Polygon poly = new(outer, [hole0, hole1]);

            (PolygonIndex A, PolygonIndex B, string Case)[] cases =
            [
                (new(0, 1, 4), new(1, 2, 4), "different polygons, exterior rings"),
                (new(0, 0, 4), new(1, 3, 4), "different polygons, exterior rings, wrap"),
                (new(0, 0, 1, 4), new(1, 0, 2, 4), "different polygons, holes"),
                (new(0, 1, 4), new(1, 0, 2, 4), "different polygons, exterior ring and hole"),
                (new(0, 0, 1, 4), new(0, 1, 2, 4), "different holes of one polygon"),
                (new(0, 0, 0, 4), new(0, 1, 3, 4), "different holes of one polygon, wrap"),
                (new(0, 2, 4), new(0, 2, 4), "same exterior vertex"),
                (new(0, 1, 2, 4), new(0, 1, 2, 4), "same hole vertex"),
            ];

            foreach ((PolygonIndex a, PolygonIndex b, string name) in cases)
            {
                Assert.IsFalse(PolygonIndex.IsBorderLine(a, b, poly), name);
                Assert.IsFalse(PolygonIndex.IsBorderLine(b, a, poly), name + ", reversed");
            }
        }
    }
}
