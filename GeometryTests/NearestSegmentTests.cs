using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Tests for <see cref="PrimitiveExtensions.NearestSegment(ICollection{LineSegment}, Vector2, out double)"/>
    /// which returns the index and distance of the closest line segment in a collection to a given point.
    /// </summary>
    [TestClass]
    public class NearestSegmentTests
    {
        [TestMethod]
        public void NearestSegment_ReturnsIndexOfClosestSegment()
        {
            LineSegment[] segments =
            [
                new(new Vector2(0, 0), new Vector2(1, 0)),
                new(new Vector2(10, 10), new Vector2(11, 10)),
                new(new Vector2(2, 0), new Vector2(3, 0)),
            ];

            int index = segments.NearestSegment(new Vector2(2.5, 0.1), out double minDist);

            Assert.AreEqual(2, index);
            Assert.IsTrue(minDist < 0.2, $"Expected small distance, got {minDist}");
        }

        /// <summary>
        /// When the query point is the <see cref="LineSegment.A"/> of a segment, that segment is returned
        /// with distance 0 via the fast-path, although the segment before it ends at the same point.
        /// </summary>
        [TestMethod]
        public void NearestSegment_ExactVertexMatch_ReturnsSegmentWithDistanceZero()
        {
            LineSegment[] segments =
            [
                new(new Vector2(0, 0), new Vector2(5, 0)),
                new(new Vector2(5, 0), new Vector2(10, 0)),
                new(new Vector2(10, 0), new Vector2(15, 0)),
            ];

            int index = segments.NearestSegment(new Vector2(5, 0), out double minDist);

            Assert.AreEqual(1, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
        }

        [TestMethod]
        public void NearestSegment_EmptyCollection_ReturnsZero()
        {
            LineSegment[] segments = [];
            int index = segments.NearestSegment(new Vector2(1, 1), out double minDist);

            Assert.AreEqual(0, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
        }

        /// <summary>
        /// The last vertex of an open poly-line starts no segment, so the fast-path does not fire and the distance
        /// search returns the last segment, which ends there.
        /// </summary>
        [TestMethod]
        public void NearestSegment_LastVertexOfOpenPolyline_ReturnsLastSegment()
        {
            LineSegment[] segments = LineSegment.SegmentsFromPoints(
                [new Vector2(0, 0), new Vector2(5, 0), new Vector2(5, 5), new Vector2(9, 8)]);

            int index = segments.NearestSegment(new Vector2(9, 8), out double minDist);

            Assert.AreEqual(2, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
        }

        /// <summary>
        /// The same segment stored twice (a path that retraces itself) resolves to its first copy.
        /// </summary>
        [TestMethod]
        public void NearestSegment_RepeatedSegment_ReturnsFirstCopy()
        {
            LineSegment repeated = new(new Vector2(0, 0), new Vector2(10, 0));
            LineSegment[] segments =
            [
                new(new Vector2(0, 50), new Vector2(10, 50)),
                repeated,
                new(new Vector2(10, 0), new Vector2(0, 0)),
                repeated,
            ];

            int index = segments.NearestSegment(new Vector2(4, 1), out double minDist);

            Assert.AreEqual(1, index);
            Assert.AreEqual(1.0, minDist, 1e-12);
        }

        /// <summary>
        /// When two segments are equidistant, the first (lowest index) wins: the scan moves only to a strictly nearer
        /// segment. The <c>Array.IndexOf</c> and <c>TakeWhile(...).Count()</c> bodies it replaced did the same.
        /// </summary>
        [TestMethod]
        public void NearestSegment_FirstOccurrenceOnTie()
        {
            // Segments at indices 1 and 2 mirror each other across the query point (0, 0.5):
            // both are exactly 5 away, while segment 0 is far away.
            LineSegment[] segments =
            [
                new(new Vector2(100, 100), new Vector2(101, 100)),
                new(new Vector2(5, 0), new Vector2(5, 1)),
                new(new Vector2(-5, 0), new Vector2(-5, 1)),
            ];

            int index = segments.NearestSegment(new Vector2(0, 0.5), out double minDist);

            Assert.AreEqual(1, index, "Tie should break to the first (lowest-index) segment");
            double dist2 = segments[2].DistanceToPoint(new Vector2(0, 0.5));
            Assert.AreEqual(minDist, dist2, 1e-12, "Both tied segments should have the same distance");
        }

        /// <summary>
        /// A NaN distance from a degenerate segment does not cause an out-of-range index.
        /// The scan stops at the first NaN and returns its position; the old <c>TakeWhile</c> body would
        /// return <c>segments.Count</c> because <c>d != NaN</c> is always true.
        /// </summary>
        [TestMethod]
        public void NearestSegment_NaNDistance_ReturnsFirstNaNIndex()
        {
            // A segment whose A and B are both NaN produces a NaN distance. Two of them, so "first" is tested.
            LineSegment nanSeg = new(Vector2.NaN, Vector2.NaN);
            LineSegment[] segments =
            [
                new(new Vector2(10, 0), new Vector2(20, 0)),
                nanSeg,
                new(new Vector2(30, 0), new Vector2(40, 0)),
                nanSeg,
            ];

            int index = segments.NearestSegment(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(1, index);
            Assert.IsTrue(double.IsNaN(minDist));
        }

        [TestMethod]
        public void NearestSegment_SingleSegment()
        {
            LineSegment[] segments = [new(new Vector2(0, 0), new Vector2(10, 0))];
            int index = segments.NearestSegment(new Vector2(5, 3), out double minDist);

            Assert.AreEqual(0, index);
            Assert.AreEqual(3.0, minDist, 1e-12);
        }

        /// <summary>
        /// A closed poly-line ring: the first segment's A equals the last segment's B. The closest
        /// segment should be found regardless of the closing structure.
        /// </summary>
        [TestMethod]
        public void NearestSegment_ClosedRing()
        {
            // Square ring: (0,0)->(10,0)->(10,10)->(0,10)->(0,0)
            LineSegment[] ring =
            [
                new(new Vector2(0, 0), new Vector2(10, 0)),
                new(new Vector2(10, 0), new Vector2(10, 10)),
                new(new Vector2(10, 10), new Vector2(0, 10)),
                new(new Vector2(0, 10), new Vector2(0, 0)),
            ];

            // Point near the right edge (segment 1)
            int index = ring.NearestSegment(new Vector2(12, 5), out double minDist);

            Assert.AreEqual(1, index);
            Assert.AreEqual(2.0, minDist, 1e-12);
        }

        /// <summary>
        /// A closed ring's first vertex starts segment 0 and ends the closing segment. It resolves to segment 0.
        /// </summary>
        [TestMethod]
        public void NearestSegment_ClosedRing_FirstVertexReturnsSegmentZero()
        {
            LineSegment[] ring = LineSegment.SegmentsFromPoints(
                [new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10), new Vector2(0, 10), new Vector2(0, 0)]);

            int index = ring.NearestSegment(new Vector2(0, 0), out double minDist);

            Assert.AreEqual(0, index);
            Assert.AreEqual(0.0, minDist, 1e-12);
        }

        /// <summary>
        /// A contour of the size real annotations reach: 5,000 segments around a circle of volume-scale radius, closed
        /// by repeating the first vertex. Each probe sits 25 px outside the middle of one segment; the segments on
        /// either side are about 159 px away (half a 314 px segment along, 25 px out).
        /// </summary>
        [TestMethod]
        public void NearestSegment_LargeClosedContour()
        {
            const int segmentCount = 5000;
            const double radius = 250_000;
            const double probeOffset = 25;

            Vector2[] vertices = new Vector2[segmentCount + 1];
            for (int i = 0; i < segmentCount; i++)
            {
                double angle = 2 * Math.PI * i / segmentCount;
                vertices[i] = new Vector2(radius * Math.Cos(angle), radius * Math.Sin(angle));
            }
            vertices[segmentCount] = vertices[0];
            LineSegment[] ring = LineSegment.SegmentsFromPoints(vertices);

            foreach (int expected in new[] { 0, 1, 1234, segmentCount - 1 })
            {
                Vector2 middle = ring[expected].PointAlongLine(0.5);
                double middleRadius = Vector2.Distance(middle, new Vector2(0, 0));
                double outward = (middleRadius + probeOffset) / middleRadius;
                Vector2 probe = new(middle.X * outward, middle.Y * outward);

                int index = ring.NearestSegment(probe, out double minDist);

                Assert.AreEqual(expected, index);
                // 250,000 carries about 3e-11 of rounding per coordinate; 1e-6 px is far above that and far below a pixel.
                Assert.AreEqual(probeOffset, minDist, 1e-6);
            }

            // A vertex of the ring is the start of exactly one segment, and the end of the one before it.
            foreach (int expected in new[] { 0, 1234, segmentCount - 1 })
            {
                int index = ring.NearestSegment(vertices[expected], out double minDist);

                Assert.AreEqual(expected, index);
                Assert.AreEqual(0.0, minDist);
            }
        }

        /// <summary>
        /// Coordinate generator in a range covering real volume magnitudes.
        /// </summary>
        private static Gen<Vector2> BoundedVector2 =>
            from x in Gen.Choose(-1_000_000, 1_000_000)
            from y in Gen.Choose(-1_000_000, 1_000_000)
            select new Vector2(x, y);

        [TestMethod]
        public void NearestSegment_FsCheck_ReturnedIndexHoldsMinimumDistance()
        {
            var arb = Arb.From(
                from n in Gen.Choose(1, 20)
                from pts in Gen.ArrayOf(n + 1, BoundedVector2)
                from tp in BoundedVector2
                select (Segments: MakeSegments(pts), TestPoint: tp));

            Prop.ForAll(arb, input =>
            {
                if (input.Segments.Length == 0)
                    return true.Label("no segments after dedup");

                int index = input.Segments.NearestSegment(input.TestPoint, out double minDist);
                double[] allDistances = input.Segments
                    .Select(s => s.DistanceToPoint(input.TestPoint))
                    .ToArray();
                double expectedMin = allDistances.Min();

                return (index >= 0 && index < input.Segments.Length)
                    .Label("index in range")
                    .And((Math.Abs(minDist - expectedMin) < 1e-12)
                        .Label("minDist equals minimum"))
                    .And((Math.Abs(allDistances[index] - expectedMin) < 1e-12)
                        .Label("element at index holds the minimum"));
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Points on a small integer grid so ties happen frequently.
        /// </summary>
        private static Gen<Vector2> GridVector2 =>
            from x in Gen.Choose(-3, 3)
            from y in Gen.Choose(-3, 3)
            select new Vector2(x, y);

        /// <summary>
        /// Slow reference: single pass, moves only on strictly smaller distance, so the first holder
        /// of the minimum wins.
        /// </summary>
        private static int FirstNearestSegmentReference(LineSegment[] segments, Vector2 testPoint)
        {
            int nearest = 0;
            double nearestDist = segments[0].DistanceToPoint(testPoint);
            for (int i = 1; i < segments.Length; i++)
            {
                double d = segments[i].DistanceToPoint(testPoint);
                if (d < nearestDist)
                {
                    nearest = i;
                    nearestDist = d;
                }
            }
            return nearest;
        }

        [TestMethod]
        public void NearestSegment_FsCheck_TieBreaksToFirstOccurrence()
        {
            var arb = Arb.From(
                from n in Gen.Choose(1, 15)
                from pts in Gen.ArrayOf(n + 1, GridVector2)
                from tp in GridVector2
                select (Segments: MakeSegments(pts), TestPoint: tp));

            Prop.ForAll(arb, input =>
            {
                if (input.Segments.Length == 0)
                    return true.Label("no segments after dedup");

                // Skip when the fast-path (vertex match) fires, since we test the distance path here.
                if (input.Segments.Any(s => s.A == input.TestPoint))
                    return true.Label("fast-path skipped");

                int index = input.Segments.NearestSegment(input.TestPoint, out _);
                int expected = FirstNearestSegmentReference(input.Segments, input.TestPoint);

                double minDist = input.Segments[expected].DistanceToPoint(input.TestPoint);
                bool tied = input.Segments.Count(s => Math.Abs(s.DistanceToPoint(input.TestPoint) - minDist) < 1e-14) > 1;

                return (index == expected).Label("first occurrence of min")
                    .Classify(tied, "tie at the minimum");
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Build consecutive line segments from an array of vertices, skipping zero-length segments
        /// whose <see cref="LineSegment"/> constructor rejects.
        /// </summary>
        private static LineSegment[] MakeSegments(Vector2[] pts)
        {
            var segs = new List<LineSegment>(pts.Length - 1);
            for (int i = 0; i < pts.Length - 1; i++)
            {
                if (pts[i] != pts[i + 1])
                    segs.Add(new LineSegment(pts[i], pts[i + 1]));
            }
            return segs.ToArray();
        }
    }
}
