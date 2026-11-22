using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Pins <see cref="Polygon.DescribeInvalidity"/>: one polygon per failure branch, valid polygons returning null, and
    /// agreement with <see cref="Polygon.IsValid"/>. The pen retrace uses the text to tell a bad source polygon from a bad cut,
    /// so each branch must keep naming its own check and carry the vertex, interior ring and area figures.
    /// </summary>
    [TestClass]
    public class PolygonDescribeInvalidityTests
    {
        private static Vector2[] Square(double min, double max) =>
            [new(min, min), new(max, min), new(max, max), new(min, max), new(min, min)];

        /// <summary>
        /// A 100 by 100 square holding two disjoint 10 by 10 holes, built through the validating API.
        /// </summary>
        private static Polygon SquareWithTwoHoles() =>
            new(Square(0, 100), [Square(10, 20), Square(40, 50)]);

        /// <summary>
        /// Holes are public <see cref="Polygon"/> objects whose ring setter does not validate or notify the parent, which is
        /// the only way to reach a state the constructors refuse. Reassigning the parent's own ring drops its stale segment index.
        /// </summary>
        private static void ResetSegmentIndex(Polygon poly) => poly.ExteriorRing = poly.ExteriorRing;

        [TestMethod]
        public void ValidSquareReturnsNull()
        {
            Polygon square = new(Square(0, 10));

            Assert.IsNull(square.DescribeInvalidity());
            Assert.IsTrue(square.IsValid());
        }

        [TestMethod]
        public void ValidSquareWithHolesReturnsNull()
        {
            Polygon withHoles = SquareWithTwoHoles();

            Assert.IsNull(withHoles.DescribeInvalidity());
            Assert.IsTrue(withHoles.IsValid());
        }

        [TestMethod]
        public void ValidConcavePolygonReturnsNull()
        {
            Polygon concave = new([new(0, 0), new(10, 0), new(10, 10), new(5, 4), new(0, 10), new(0, 0)]);

            Assert.IsNull(concave.DescribeInvalidity());
        }

        /// <summary>
        /// The two-argument constructor does not run the duplicate-vertex check the one-argument constructor does, so a ring that
        /// visits (10, 0) twice can be built and must be reported before any intersection test runs.
        /// </summary>
        [TestMethod]
        public void RepeatedExteriorVertexNamesTheRepeat()
        {
            Polygon repeated = new(
                [new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(10, 0), new(0, 0)],
                []);

            string reason = repeated.DescribeInvalidity();

            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "repeated vertices");
            StringAssert.Contains(reason, "5 vertices");
            StringAssert.Contains(reason, "0 interior ring(s)");
            Assert.IsFalse(repeated.IsValid());
        }

        [TestMethod]
        public void SelfIntersectingBowtieNamesTheCrossing()
        {
            Polygon bowtie = new([new(0, 0), new(10, 10), new(10, 0), new(0, 10), new(0, 0)]);

            string reason = bowtie.DescribeInvalidity();

            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "intersects itself");
            StringAssert.Contains(reason, "4 vertices");
            Assert.IsFalse(bowtie.IsValid());
        }

        [TestMethod]
        public void HoleOutsideTheExteriorNamesTheHoleIndex()
        {
            Polygon poly = SquareWithTwoHoles();
            poly.InteriorPolygons[1].ExteriorRing = Square(200, 210);
            ResetSegmentIndex(poly);

            string reason = poly.DescribeInvalidity();

            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "interior ring 1 is not valid inside the exterior ring");
            StringAssert.Contains(reason, "2 interior ring(s)");
            Assert.IsFalse(poly.IsValid());
        }

        [TestMethod]
        public void ShrunkExteriorLeavingAHoleOutsideNamesTheHoleIndex()
        {
            Polygon poly = SquareWithTwoHoles();
            poly.ExteriorRing = Square(0, 30);

            string reason = poly.DescribeInvalidity();

            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "interior ring 1 is not valid inside the exterior ring");
            Assert.IsFalse(poly.IsValid());
        }

        [TestMethod]
        public void OverlappingHolesNameTheOverlap()
        {
            Polygon poly = SquareWithTwoHoles();
            poly.InteriorPolygons[1].ExteriorRing = Square(15, 25);
            ResetSegmentIndex(poly);

            string reason = poly.DescribeInvalidity();

            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "interior rings intersect each other");
            Assert.IsFalse(poly.IsValid());
        }

        /// <summary>
        /// The area check only applies to a polygon with holes: an exterior whose own area is below the tolerance is rejected
        /// even though its hole sits cleanly inside it.
        /// </summary>
        [TestMethod]
        public void TinyPolygonWithAHoleNamesTheAreaTolerance()
        {
            Polygon poly = new(Square(0, 0.03), [Square(0.01, 0.02)]);

            string reason = poly.DescribeInvalidity();

            Assert.IsTrue(poly.Area < Tolerance.Epsilon, "the fixture must leave less area than the tolerance");
            Assert.IsNotNull(reason);
            StringAssert.Contains(reason, "area is below tolerance");
            StringAssert.Contains(reason, "1 interior ring(s)");
            Assert.IsFalse(poly.IsValid());
        }

        /// <summary>
        /// Without holes the area check is skipped by both methods, so a tiny polygon is still valid. DescribeInvalidity
        /// must not start rejecting it, or the pen retrace would blame a good source polygon.
        /// </summary>
        [TestMethod]
        public void TinyPolygonWithoutHolesIsValid()
        {
            Polygon tiny = new(Square(0, 0.03));

            Assert.IsTrue(tiny.Area < Tolerance.Epsilon, "the fixture must be smaller than the tolerance");
            Assert.IsTrue(tiny.IsValid());
            Assert.IsNull(tiny.DescribeInvalidity());
        }

        /// <summary>
        /// The reason carries the polygon's own figures so a log line identifies the offending shape.
        /// </summary>
        [TestMethod]
        public void ReasonCarriesVertexCountHoleCountAndArea()
        {
            Polygon poly = SquareWithTwoHoles();
            poly.InteriorPolygons[1].ExteriorRing = Square(15, 25);
            ResetSegmentIndex(poly);

            string reason = poly.DescribeInvalidity();

            StringAssert.Contains(reason, "4 vertices, 2 interior ring(s), area " + poly.Area.ToString("F3"));
        }

        /// <summary>
        /// A repeated vertex is reported ahead of the crossing it also causes, and a crossing ahead of the hole checks, matching
        /// the order <see cref="Polygon.IsValid"/> tests them in.
        /// </summary>
        [TestMethod]
        public void ChecksReportInIsValidOrder()
        {
            Polygon repeatedAndCrossing = new(
                [new(0, 0), new(10, 10), new(10, 0), new(0, 10), new(10, 10), new(0, 0)],
                []);
            StringAssert.Contains(repeatedAndCrossing.DescribeInvalidity(), "repeated vertices");

            Polygon crossingWithBadHole = SquareWithTwoHoles();
            crossingWithBadHole.ExteriorRing = [new(0, 0), new(100, 100), new(100, 0), new(0, 100), new(0, 0)];
            StringAssert.Contains(crossingWithBadHole.DescribeInvalidity(), "intersects itself");
        }

        /// <summary>
        /// Every fixture above, valid or not, must satisfy DescribeInvalidity() == null exactly when IsValid().
        /// </summary>
        [TestMethod]
        public void NullExactlyWhenValidForEveryFixture()
        {
            Polygon badHole = SquareWithTwoHoles();
            badHole.InteriorPolygons[1].ExteriorRing = Square(200, 210);
            ResetSegmentIndex(badHole);

            Polygon overlap = SquareWithTwoHoles();
            overlap.InteriorPolygons[1].ExteriorRing = Square(15, 25);
            ResetSegmentIndex(overlap);

            Polygon shrunk = SquareWithTwoHoles();
            shrunk.ExteriorRing = Square(0, 30);

            List<Polygon> fixtures =
            [
                new(Square(0, 10)),
                SquareWithTwoHoles(),
                new([new(0, 0), new(10, 0), new(10, 10), new(5, 4), new(0, 10), new(0, 0)]),
                new([new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(10, 0), new(0, 0)], []),
                new([new(0, 0), new(10, 10), new(10, 0), new(0, 10), new(0, 0)]),
                new(Square(0, 0.03), [Square(0.01, 0.02)]),
                badHole,
                overlap,
                shrunk,
            ];

            foreach (Polygon poly in fixtures)
                Assert.AreEqual(poly.IsValid(), poly.DescribeInvalidity() is null, $"disagreement for {poly}");

            Assert.IsTrue(fixtures.Any(p => p.IsValid()) && fixtures.Any(p => !p.IsValid()), "fixtures must cover both outcomes");
        }

        /// <summary>
        /// Random rings, many of them crossing, must never make the two methods disagree. The seed is fixed so a failure
        /// reproduces. Coordinates are real-valued because on an integer grid two segments can sit at exactly the same
        /// distance and <see cref="Polygon.IsValid"/> throws on the key collision inside its intersection search.
        /// </summary>
        [TestMethod]
        public void RandomRingsAgreeWithIsValid()
        {
            Random random = new(20261122);
            int valid = 0;
            int invalid = 0;

            for (int i = 0; i < 400; i++)
            {
                int count = random.Next(3, 8);
                Vector2[] ring = new Vector2[count + 1];
                for (int v = 0; v < count; v++)
                    ring[v] = new Vector2(random.NextDouble() * 100, random.NextDouble() * 100);
                ring[count] = ring[0];

                Polygon poly;
                try
                {
                    poly = new Polygon(ring, []);
                }
                catch (ArgumentException)
                {
                    continue;
                }

                bool isValid = poly.IsValid();
                Assert.AreEqual(isValid, poly.DescribeInvalidity() is null, $"disagreement for ring {string.Join(" ", ring)}");
                if (isValid)
                    valid++;
                else
                    invalid++;
            }

            Assert.IsTrue(valid > 0 && invalid > 0, $"the sample must hold both outcomes (valid {valid}, invalid {invalid})");
        }
    }
}
