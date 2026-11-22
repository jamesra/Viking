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
            // Two points equidistant: should return the first one (Array.IndexOf finds the first match)
            Vector2[] points = [new(0, 0), new(10, 0), new(-10, 0)];
            int index = points.NearestPoint(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(0, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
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

        [TestMethod]
        public void NearestPoint_FsCheck_TieBreaksToFirstOccurrence()
        {
            var arb = Arb.From(
                from n in Gen.Choose(2, 30)
                from pts in Gen.ArrayOf(n, BoundedVector2)
                from tp in BoundedVector2
                select (Points: pts, TestPoint: tp));

            Prop.ForAll(arb, input =>
            {
                int index = ((ICollection<Vector2>)input.Points).NearestPoint(input.TestPoint, out _);
                double[] allDistances = input.Points.Select(p => Vector2.Distance(p, input.TestPoint)).ToArray();
                double expectedMin = allDistances.Min();

                int expectedIndex = Array.IndexOf(allDistances, expectedMin);
                return (index == expectedIndex).Label("first occurrence of min");
            }).QuickCheckThrowOnFailure();
        }
    }
}
