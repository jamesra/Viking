using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Tests for <see cref="Vector2Extensions.NearestPoint"/> which returns the index and distance
    /// of the closest point in a collection to a given test point.
    /// </summary>
    [TestClass]
    public class NearestPointTests
    {
        [TestMethod]
        public void NearestPoint_ReturnsIndexOfClosestPoint()
        {
            Vector2[] points = [new(0, 0), new(10, 0), new(3, 0), new(20, 0)];
            int index = points.NearestPoint(new Vector2(4, 0), out double minDist);

            Assert.AreEqual(2, index);
            Assert.AreEqual(1.0, minDist, 1e-12);
        }

        [TestMethod]
        public void NearestPoint_FirstOccurrenceOnTie()
        {
            // Indices 1, 2 and 3 are each exactly 10 from the test point and nearer than index 0, so the tie is at the
            // minimum and its first holder is neither the first nor the last element.
            Vector2[] points = [new(20, 0), new(10, 0), new(-10, 0), new(0, 10)];
            int index = points.NearestPoint(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(1, index);
            Assert.AreEqual(10.0, minDist, 1e-12);
        }

        /// <summary>
        /// A closed ring stores its first vertex again as its last. <c>RemoveLineControlPointCommand.RemoveControlPoint</c>
        /// re-closes the ring only when index 0 comes back, so the repeated vertex must resolve to index 0.
        /// </summary>
        [TestMethod]
        public void NearestPoint_ClosedRing_ReturnsFirstVertexNotClosingDuplicate()
        {
            Vector2[] ring = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];
            int index = ring.NearestPoint(new Vector2(-1, -1), out _);

            Assert.AreEqual(0, index);
        }

        [TestMethod]
        public void NearestPoint_EmptyCollection_Throws()
        {
            InvalidOperationException ex = Assert.ThrowsException<InvalidOperationException>(
                () => Array.Empty<Vector2>().NearestPoint(new Vector2(0, 0), out _));

            // The cause LINQ's Min reported when this method was built on it; a log of the message still names it.
            StringAssert.Contains(ex.Message, "no elements");
        }

        /// <summary>
        /// A null collection is reported as a bad argument, as the LINQ-based body did, not as a NullReferenceException
        /// from inside the scan.
        /// </summary>
        [TestMethod]
        public void NearestPoint_NullCollection_ThrowsArgumentNull()
        {
            Vector2[] points = null;

            Assert.ThrowsException<ArgumentNullException>(() => points.NearestPoint(new Vector2(0, 0), out _));
        }

        /// <summary>
        /// A NaN distance counts as the minimum and the returned index stays inside the collection. An index of
        /// <c>points.Count</c>, which the TakeWhile form of this method returned, makes the caller's array copy throw.
        /// </summary>
        [TestMethod]
        public void NearestPoint_NaNPoint_ReturnsFirstNaNIndexAndNaNDistance()
        {
            Vector2[] points = [new(1, 1), new(double.NaN, 0), new(2, 2), Vector2.NaN];
            int index = points.NearestPoint(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(1, index);
            Assert.IsTrue(double.IsNaN(minDist));
        }

        /// <summary>
        /// A contour of the size real annotations reach: 5,000 vertices on a circle of volume-scale radius, closed by
        /// repeating the first vertex. Each probe sits 25 px outside one vertex; neighbours are about 314 px away.
        /// </summary>
        [TestMethod]
        public void NearestPoint_LargeClosedContour()
        {
            const int vertexCount = 5000;
            const double radius = 250_000;
            const double probeOffset = 25;

            Vector2[] ring = new Vector2[vertexCount + 1];
            for (int i = 0; i < vertexCount; i++)
            {
                double angle = 2 * Math.PI * i / vertexCount;
                ring[i] = new Vector2(radius * Math.Cos(angle), radius * Math.Sin(angle));
            }
            ring[vertexCount] = ring[0];

            double outward = (radius + probeOffset) / radius;
            foreach (int expected in new[] { 0, 1, 1234, vertexCount - 1 })
            {
                Vector2 probe = new(ring[expected].X * outward, ring[expected].Y * outward);
                int index = ring.NearestPoint(probe, out double minDist);

                Assert.AreEqual(expected, index);
                // 250,000 carries about 3e-11 of rounding per coordinate; 1e-6 px is far above that and far below a pixel.
                Assert.AreEqual(probeOffset, minDist, 1e-6);
            }
        }

        [TestMethod]
        public void NearestPoint_SinglePoint()
        {
            Vector2[] points = [new(5, 5)];
            int index = points.NearestPoint(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(0, index);
            Assert.AreEqual(Vector2.Distance(new Vector2(5, 5), new Vector2(0, 0)), minDist, 1e-12);
        }

        [TestMethod]
        public void NearestPoint_ExactMatch()
        {
            Vector2[] points = [new(1, 1), new(2, 2), new(3, 3)];
            int index = points.NearestPoint(new Vector2(2, 2), out double minDist);

            Assert.AreEqual(1, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
        }

        [TestMethod]
        public void NearestPoint_LastPointIsNearest()
        {
            Vector2[] points = [new(100, 100), new(50, 50), new(1, 1)];
            int index = points.NearestPoint(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(2, index);
        }

        /// <summary>
        /// Coordinate generator in a range that keeps <see cref="Vector2.Distance"/> finite.
        /// Volume coordinates reach the hundreds of thousands; ±1e6 covers that with margin
        /// while keeping squared differences well below <see cref="double.MaxValue"/>.
        /// </summary>
        private static Gen<Vector2> BoundedVector2 =>
            from x in Gen.Choose(-1_000_000, 1_000_000)
            from y in Gen.Choose(-1_000_000, 1_000_000)
            select new Vector2(x, y);

        [TestMethod]
        public void NearestPoint_FsCheck_ReturnedIndexHoldsMinimumDistance()
        {
            var arb = Arb.From(
                from n in Gen.Choose(1, 50)
                from pts in Gen.ArrayOf(n, BoundedVector2)
                from tp in BoundedVector2
                select (Points: (ICollection<Vector2>)pts, TestPoint: tp));

            Prop.ForAll(arb, input =>
            {
                int index = input.Points.NearestPoint(input.TestPoint, out double minDist);
                double[] allDistances = input.Points.Select(p => Vector2.Distance(p, input.TestPoint)).ToArray();
                double expectedMin = allDistances.Min();

                return (index >= 0 && index < input.Points.Count)
                    .Label("index in range")
                    .And((Math.Abs(minDist - expectedMin) < 1e-12)
                        .Label("minDist equals minimum"))
                    .And((Math.Abs(allDistances[index] - expectedMin) < 1e-12)
                        .Label("element at index holds the minimum"));
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Points on a 7 x 7 integer grid. A list of them repeats points and ties distances exactly (equal integer sums
        /// under the square root), which coordinates drawn from <see cref="BoundedVector2"/> almost never do.
        /// </summary>
        private static Gen<Vector2> GridVector2 =>
            from x in Gen.Choose(-3, 3)
            from y in Gen.Choose(-3, 3)
            select new Vector2(x, y);

        /// <summary>
        /// Slow reference for the tie-break: scans once and moves only to a strictly nearer point, so the first holder
        /// of the minimum distance wins.
        /// </summary>
        private static int FirstNearestIndexReference(Vector2[] points, Vector2 testPoint)
        {
            int nearest = 0;
            for (int i = 1; i < points.Length; i++)
            {
                if (Vector2.Distance(points[i], testPoint) < Vector2.Distance(points[nearest], testPoint))
                    nearest = i;
            }

            return nearest;
        }

        [TestMethod]
        public void NearestPoint_FsCheck_TieBreaksToFirstOccurrence()
        {
            var arb = Arb.From(
                from n in Gen.Choose(1, 30)
                from pts in Gen.ArrayOf(n, GridVector2)
                from tp in GridVector2
                select (Points: pts, TestPoint: tp));

            Prop.ForAll(arb, input =>
            {
                int index = input.Points.NearestPoint(input.TestPoint, out _);
                int expectedIndex = FirstNearestIndexReference(input.Points, input.TestPoint);

                double minDistance = Vector2.Distance(input.Points[expectedIndex], input.TestPoint);
                bool tiedAtMinimum = input.Points.Count(p => Vector2.Distance(p, input.TestPoint) == minDistance) > 1;

                return (index == expectedIndex).Label("first occurrence of min")
                    .Classify(tiedAtMinimum, "tie at the minimum");
            }).QuickCheckThrowOnFailure();
        }
    }
}
