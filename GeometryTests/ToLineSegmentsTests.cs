using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Tests for <see cref="Vector2Extensions.ToLineSegments(ICollection{Vector2})"/>: one segment per adjacent pair of
    /// points, in order and with the pair's own endpoints, skipping pairs that are equal within
    /// <see cref="Tolerance.Epsilon"/>. Callers (<c>Path</c> loops, polygon cut lines, the line control-point
    /// <c>Insert</c> and <c>Remove</c> edits) pass pen paths and rings that repeat points.
    /// </summary>
    [TestClass]
    public class ToLineSegmentsTests
    {
        /// <summary>
        /// Slow reference: checks each adjacent pair with <c>==</c> and keeps the pairs that differ.
        /// </summary>
        private static LineSegment[] Reference(IList<Vector2> points)
        {
            List<LineSegment> segments = [];
            for (int i = 0; i < points.Count - 1; i++)
            {
                if (points[i] != points[i + 1])
                    segments.Add(new LineSegment(points[i], points[i + 1]));
            }

            return [.. segments];
        }

        /// <summary>
        /// Compares endpoints exactly. <see cref="LineSegment"/> equality is tolerant and would hide a segment built
        /// from a neighbouring duplicate instead of the pair's own point.
        /// </summary>
        private static void AssertSameSegments(IList<LineSegment> expected, IList<LineSegment> actual)
        {
            Assert.AreEqual(expected.Count, actual.Count, "segment count");
            for (int i = 0; i < expected.Count; i++)
            {
                Assert.AreEqual(expected[i].A.X, actual[i].A.X, $"segment {i} A.X");
                Assert.AreEqual(expected[i].A.Y, actual[i].A.Y, $"segment {i} A.Y");
                Assert.AreEqual(expected[i].B.X, actual[i].B.X, $"segment {i} B.X");
                Assert.AreEqual(expected[i].B.Y, actual[i].B.Y, $"segment {i} B.Y");
            }
        }

        [TestMethod]
        public void ToLineSegments_Null_ReturnsNull()
        {
            Vector2[] points = null;
            Assert.IsNull(points.ToLineSegments());
        }

        [TestMethod]
        public void ToLineSegments_FewerThanTwoPoints_Throws()
        {
            Assert.ThrowsException<ArgumentException>(() => Array.Empty<Vector2>().ToLineSegments());
            Assert.ThrowsException<ArgumentException>(() => new[] { new Vector2(1, 2) }.ToLineSegments());
        }

        [TestMethod]
        public void ToLineSegments_TwoDistinctPoints_OneSegmentInOrder()
        {
            LineSegment[] segments = new[] { new Vector2(5, 1), new Vector2(0, 0) }.ToLineSegments();

            AssertSameSegments([new LineSegment(new Vector2(5, 1), new Vector2(0, 0))], segments);
        }

        [TestMethod]
        public void ToLineSegments_TwoIdenticalPoints_Empty()
        {
            LineSegment[] segments = new[] { new Vector2(3, 3), new Vector2(3, 3) }.ToLineSegments();

            Assert.AreEqual(0, segments.Length);
        }

        [TestMethod]
        public void ToLineSegments_AllIdentical_Empty()
        {
            Vector2[] points = Enumerable.Repeat(new Vector2(7, -7), 6).ToArray();

            Assert.AreEqual(0, points.ToLineSegments().Length);
        }

        [TestMethod]
        public void ToLineSegments_NoDuplicates_ReturnsCountMinusOne()
        {
            Vector2[] ring = [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0)];

            LineSegment[] segments = ring.ToLineSegments();

            AssertSameSegments(Reference(ring), segments);
            Assert.AreEqual(4, segments.Length);
        }

        [TestMethod]
        public void ToLineSegments_DuplicatesAtStartMiddleEnd_Skipped()
        {
            Vector2 a = new(0, 0), b = new(1, 0), c = new(1, 1), d = new(0, 1);
            Vector2[] points = [a, a, b, c, c, c, d, d];

            AssertSameSegments(
                [new LineSegment(a, b), new LineSegment(b, c), new LineSegment(c, d)],
                points.ToLineSegments());
        }

        /// <summary>
        /// A pair within <see cref="Tolerance.Epsilon"/> is skipped, and the next segment starts at the second point of
        /// that pair, not at the first.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_NearDuplicate_NextSegmentStartsAtSecondPoint()
        {
            Vector2 b = new(10, 0);
            Vector2 bNear = new(10.0005, 0);
            Vector2[] points = [new(0, 0), b, bNear, new(20, 0)];

            AssertSameSegments(
                [new LineSegment(new Vector2(0, 0), b), new LineSegment(bNear, new Vector2(20, 0))],
                points.ToLineSegments());
        }

        /// <summary>
        /// Tolerant equality is not transitive. Points 0.0007 apart each equal their neighbour, so every pair is
        /// skipped even though the first and last points differ by more than <see cref="Tolerance.Epsilon"/>.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_ChainOfNearDuplicates_ComparesAdjacentPairsOnly()
        {
            Vector2[] points = [new(0, 0), new(0.0007, 0), new(0.0014, 0)];
            Assert.AreNotEqual(points[0], points[2]);

            Assert.AreEqual(0, points.ToLineSegments().Length);
        }

        /// <summary>
        /// NaN coordinates never compare equal, so a pair holding them still becomes a segment, including a pair that
        /// starts at the first point.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_NaNPoints_KeptAsSegments()
        {
            Vector2[] points = [Vector2.NaN, Vector2.NaN, new(0, 0)];

            LineSegment[] segments = points.ToLineSegments();

            Assert.AreEqual(2, segments.Length);
            Assert.AreEqual(0, segments[1].B.X);
        }

        /// <summary>
        /// A collection that is not an <see cref="IList{T}"/> is read in enumeration order.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_LinkedList_SameAsArray()
        {
            Vector2[] points = [new(0, 0), new(0, 0), new(4, 0), new(4, 3), new(4, 3), new(0, 0)];

            AssertSameSegments(points.ToLineSegments(), new LinkedList<Vector2>(points).ToLineSegments());
        }

        /// <summary>
        /// A contour of the size real annotations reach, with every tenth vertex repeated as pen input does.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_LargeContourWithRepeats()
        {
            const int vertexCount = 5000;
            const double radius = 250_000;
            List<Vector2> points = [];
            for (int i = 0; i < vertexCount; i++)
            {
                double angle = 2 * Math.PI * i / vertexCount;
                Vector2 p = new(radius * Math.Cos(angle), radius * Math.Sin(angle));
                points.Add(p);
                if (i % 10 == 0)
                    points.Add(p);
            }
            points.Add(points[0]);

            LineSegment[] segments = points.ToLineSegments();

            Assert.AreEqual(vertexCount, segments.Length);
            AssertSameSegments(Reference(points), segments);
        }

        /// <summary>
        /// Points on a 4 x 4 integer grid, so a generated list repeats adjacent points often.
        /// </summary>
        private static Gen<Vector2> GridVector2 =>
            from x in Gen.Choose(0, 3)
            from y in Gen.Choose(0, 3)
            select new Vector2(x, y);

        [TestMethod]
        public void ToLineSegments_FsCheck_MatchesReferenceForArrayAndLinkedList()
        {
            var arb = Arb.From(
                from n in Gen.Choose(2, 40)
                from pts in Gen.ArrayOf(n, GridVector2)
                select pts);

            Prop.ForAll(arb, points =>
            {
                LineSegment[] expected = Reference(points);
                LineSegment[] fromArray = points.ToLineSegments();
                LineSegment[] fromLinkedList = new LinkedList<Vector2>(points).ToLineSegments();
                bool hasRepeat = expected.Length < points.Length - 1;

                return (SameEndpoints(expected, fromArray)).Label("array matches reference")
                    .And(SameEndpoints(expected, fromLinkedList).Label("linked list matches reference"))
                    .Classify(hasRepeat, "adjacent repeat");
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// The rule the method had while it built every pair and caught the failure: a pair is skipped exactly when
        /// the <see cref="LineSegment"/> constructor refuses it. The method now makes that decision itself, so this
        /// reference fails the property if the two rules ever drift apart.
        /// </summary>
        private static LineSegment[] ConstructorReference(IList<Vector2> points)
        {
            List<LineSegment> segments = [];
            for (int i = 0; i < points.Count - 1; i++)
            {
                try
                {
                    segments.Add(new LineSegment(points[i], points[i + 1]));
                }
                catch (ArgumentException)
                {
                }
            }

            return [.. segments];
        }

        /// <summary>
        /// Distances between consecutive generated points: none, either side of <see cref="Tolerance.Epsilon"/>, and
        /// ordinary pen-sample steps.
        /// </summary>
        private static readonly double[] Steps =
            [0, 0, 0.0004, -0.0007, 0.00099, 0.00101, -0.0011, 0.0015, 1, -3, 250];

        private static readonly double[] NonFinite = [double.NaN, double.PositiveInfinity, double.NegativeInfinity];

        /// <summary>
        /// A path that starts anywhere in a volume (coordinates to 900,000) and moves by <see cref="Steps"/> on each
        /// axis, so adjacent points are often identical, within tolerance, or just outside it. About one point in
        /// twenty has a NaN or infinite coordinate; the path continues from the finite position after it.
        /// </summary>
        private static Gen<Vector2[]> VolumeScalePath =>
            from originX in Gen.Choose(-900_000, 900_000)
            from originY in Gen.Choose(-900_000, 900_000)
            from n in Gen.Choose(2, 40)
            from stepsX in Gen.ArrayOf(n, Gen.Elements(Steps))
            from stepsY in Gen.ArrayOf(n, Gen.Elements(Steps))
            from nonFinite in Gen.ArrayOf(n, Gen.Choose(0, 119))
            select BuildPath(originX, originY, stepsX, stepsY, nonFinite);

        private static Vector2[] BuildPath(double x, double y, double[] stepsX, double[] stepsY, int[] nonFinite)
        {
            Vector2[] points = new Vector2[stepsX.Length];
            for (int i = 0; i < points.Length; i++)
            {
                x += stepsX[i];
                y += stepsY[i];
                points[i] = nonFinite[i] switch
                {
                    < 3 => new Vector2(NonFinite[nonFinite[i]], y),
                    < 6 => new Vector2(x, NonFinite[nonFinite[i] - 3]),
                    _ => new Vector2(x, y),
                };
            }

            return points;
        }

        /// <summary>
        /// At volume-scale coordinates the method never throws and skips exactly the pairs the
        /// <see cref="LineSegment"/> constructor rejects, for indexed and enumerated input.
        /// </summary>
        [TestMethod]
        public void ToLineSegments_FsCheck_VolumeScale_SkipsExactlyThePairsLineSegmentRejects()
        {
            Prop.ForAll(Arb.From(VolumeScalePath), points =>
            {
                LineSegment[] expected = ConstructorReference(points);
                bool hasSkip = expected.Length < points.Length - 1;
                bool hasNonFinite = points.Any(p =>
                    double.IsNaN(p.X) || double.IsInfinity(p.X) || double.IsNaN(p.Y) || double.IsInfinity(p.Y));

                return SameEndpoints(expected, points.ToLineSegments()).Label("array matches the constructor's rule")
                    .And(SameEndpoints(expected, new LinkedList<Vector2>(points).ToLineSegments())
                        .Label("linked list matches the constructor's rule"))
                    .Classify(hasSkip, "skipped pair")
                    .Classify(hasNonFinite, "non-finite coordinate");
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>
        /// Compares endpoints exactly, as <see cref="AssertSameSegments"/> does. <see cref="double.Equals(double)"/>
        /// rather than <c>==</c>, so a NaN coordinate matches the same NaN coordinate.
        /// </summary>
        private static bool SameEndpoints(LineSegment[] expected, LineSegment[] actual)
        {
            if (expected.Length != actual.Length)
                return false;

            for (int i = 0; i < expected.Length; i++)
            {
                if (!expected[i].A.X.Equals(actual[i].A.X) || !expected[i].A.Y.Equals(actual[i].A.Y) ||
                    !expected[i].B.X.Equals(actual[i].B.X) || !expected[i].B.Y.Equals(actual[i].B.Y))
                    return false;
            }

            return true;
        }
    }
}
