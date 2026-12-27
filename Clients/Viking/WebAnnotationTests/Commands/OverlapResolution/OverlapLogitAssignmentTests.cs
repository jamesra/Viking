using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotation.UI.CellOverlap;
using WebAnnotation.UI.Commands.Segmentation;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>Who gets each pixel of the reassigned area from the two runs' logits (<see cref="OverlapLogitAssignment"/>).</summary>
    [TestClass]
    public class OverlapLogitAssignmentTests
    {
        // A is drawn over x 0..120, B over 80..200: the overlap is x 80..120. The crop is the whole 200 x 100 area, and the
        // reassigned area is the overlap.
        private static readonly Polygon A = Box(0, 0, 120, 100);
        private static readonly Polygon B = Box(80, 0, 200, 100);
        private static readonly Polygon Overlap = Box(80, 0, 120, 100);
        private static readonly Rectangle Crop = new(0, 200, 0, 100);
        private const double Claim = 0;

        private static OverlapLattice Lattice => OverlapCrop.Lattice(Crop, 1);

        private static float[] Field(OverlapLattice lattice, System.Func<Vector2, float> value) =>
            [.. Enumerable.Range(0, lattice.Count).Select(i => value(lattice.Center(i)))];

        private static OverlapAssignment Assign(System.Func<Vector2, float> a, System.Func<Vector2, float> b, Polygon? reassigned = null)
        {
            OverlapLattice lattice = Lattice;
            return OverlapLogitAssignment.Assign(lattice, Field(lattice, a), Field(lattice, b), Claim, A, B,
                (reassigned ?? Overlap).ToSqlGeometry(), Overlap);
        }

        private static double Area(SqlGeometry g, Polygon within) => g.STIntersection(within.ToSqlGeometry()).STArea().Value;

        [TestMethod]
        public void TheHigherClaimWinsAndTheBorderIsWhereTheRunsAgree()
        {
            // A's run is confident left of x = 100, B's right of it: the overlap splits at x = 100.
            OverlapAssignment result = Assign(c => (float)((100 - c.X) * 0.5), c => (float)((c.X - 100) * 0.5));

            Assert.AreEqual(20 * 100, Area(result.A, Overlap), 150, "A keeps x 80..100 of the overlap");
            Assert.AreEqual(20 * 100, Area(result.B, Overlap), 150, "B keeps x 100..120");
            Assert.IsTrue(result.A.STIntersection(result.B).STArea().Value <= CellOverlapGeometry.MinRegionArea, "no overlap is left");
        }

        [TestMethod]
        public void ANearTieStaysWithTheOlderOutline()
        {
            // Both runs claim the whole overlap, A ahead by less than TieToOlder in probability: B (the existing outline) keeps it.
            OverlapAssignment result = Assign(c => c.X < 130 ? 1.2f : -5f, c => c.X > 70 ? 1.0f : -5f);

            Assert.IsTrue(Area(result.A, Overlap) <= CellOverlapGeometry.MinRegionArea, $"A took {Area(result.A, Overlap)} of a near tie");
            Assert.AreEqual(Overlap.Area, Area(result.B, Overlap), 150);
        }

        [TestMethod]
        public void ACellNeverTakesAreaItDidNotHave()
        {
            // A's run claims everything; nothing outside A's drawn outline may become A's.
            OverlapAssignment result = Assign(_ => 10f, _ => -10f, reassigned: Box(60, 0, 140, 100));

            Assert.IsTrue(result.A.STDifference(A.ToSqlGeometry()).STArea().Value <= CellOverlapGeometry.MinRegionArea, "shrink only");
            Assert.AreEqual(Box(140, 0, 200, 100).Area, Area(result.B, Box(140, 0, 200, 100)), 1e-6, "outside the reassigned area B keeps its outline");
            Assert.IsTrue(Area(result.B, Box(120, 0, 140, 100)) <= CellOverlapGeometry.MinRegionArea,
                "B-only tissue its own run does not claim is left to neither cell");
        }

        [TestMethod]
        public void WhereOnlyOneCellWasDrawnItKeepsWhatItsOwnRunClaims()
        {
            // The reassigned area reaches into B-only tissue (x 120..140); A's run is far more confident there, but B's own run
            // claims it too and A never had it: B keeps it.
            OverlapAssignment result = Assign(_ => 10f, c => c.X > 110 ? 2f : -10f, reassigned: Box(80, 0, 140, 100));

            Assert.AreEqual(20 * 100, Area(result.B, Box(120, 0, 140, 100)), 150);
        }

        [TestMethod]
        public void OutsideTheReassignedAreaNothingChanges()
        {
            OverlapAssignment result = Assign(c => (float)((100 - c.X) * 0.5), c => (float)((c.X - 100) * 0.5));

            Assert.AreEqual(80 * 100, Area(result.A, Box(0, 0, 80, 100)), 1e-6);
            Assert.AreEqual(80 * 100, Area(result.B, Box(120, 0, 200, 100)), 1e-6);
        }

        [TestMethod]
        public void UnseenSamplesKeepTheirOldOwner()
        {
            // Neither run saw anything: the reassigned area falls back to the overlap and both cells keep their drawn outlines'
            // share of what was seen... here nothing, so neither changes outside the overlap and the overlap is a gap.
            float missing = OverlapLogitAssignment.MissingLogit;
            OverlapAssignment result = Assign(_ => missing, _ => missing);

            Assert.AreEqual(80 * 100, Area(result.A, Box(0, 0, 80, 100)), 1e-6);
            Assert.AreEqual(80 * 100, Area(result.B, Box(120, 0, 200, 100)), 1e-6);
        }

        [TestMethod]
        public void TheUnseenShareCountsOnlySamplesInBothCells()
        {
            OverlapLattice lattice = Lattice;
            bool[] inA = lattice.Rasterize(A);
            bool[] inB = lattice.Rasterize(B);
            float missing = OverlapLogitAssignment.MissingLogit;
            float[] a = Field(lattice, c => c.X < 100 ? 3f : missing);
            float[] b = Field(lattice, _ => missing);

            Assert.AreEqual(0.5, OverlapLogitAssignment.UnseenInOverlap(a, b, inA, inB), 0.1);
        }

        [TestMethod]
        public void UnseenSamplesAreBackgroundAndSaturatedOnesAreKept()
        {
            OverlapLattice lattice = new(0, 8, 4, 4, 2);
            // One island covering the left two columns (grid pixels 0..7, rows 0..7 under the top edge at y = 8).
            SegmentLogits island = new([30f, float.NaN, 30f, 65504f], 2, 2, 4, 0, 7);

            float[] values = OverlapLogitAssignment.Sample(lattice, [island], 1);

            Assert.AreEqual(30f, values[0]);
            Assert.AreEqual(OverlapLogitAssignment.MissingLogit, values[1], "a NaN sample is unseen");
            Assert.AreEqual(65504f, values[5], "a saturated logit is used as sent");
            Assert.AreEqual(OverlapLogitAssignment.MissingLogit, values[2], "outside every island");
            Assert.AreEqual(OverlapLogitAssignment.MissingLogit, values[7]);
        }

        [TestMethod]
        public void TheLargestLogitAcrossIslandsWins()
        {
            OverlapLattice lattice = new(0, 4, 4, 1, 1);
            SegmentLogits low = new([-2f], 1, 1, 4, 0, 3);
            SegmentLogits high = new([5f], 1, 1, 4, 0, 3);

            Assert.AreEqual(5f, OverlapLogitAssignment.Sample(lattice, [low, high], 1)[0]);
        }

        [TestMethod]
        public void ARegionIsTracedWhereTheFieldIsZero()
        {
            OverlapLattice lattice = Lattice;
            SqlGeometry? region = OverlapLogitAssignment.Region(lattice, Field(lattice, c => (float)(c.X - 50.0)));

            Assert.IsNotNull(region);
            Rectangle? box = OverlapGeometry.Bounds(region);
            Assert.AreEqual(50, box!.Value.Left, 0.5, "the edge is at the field's zero, interpolated between samples");
        }
    }
}
