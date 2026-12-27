using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotation.UI.CellOverlap;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>One overlap part resolved from two runs' logits: assignment, then the normal-graph outline rebuild.</summary>
    [TestClass]
    public class OverlapOutlineRebuildTests
    {
        private static readonly Polygon A = Disc(0, 0, 100);
        private static readonly Polygon B = Disc(170, 0, 100);

        /// <summary>Resolves A ∩ B with runs whose logits cross zero at x = <paramref name="boundary"/>.</summary>
        private static OverlapSettler.PartResult Resolve(double boundary)
        {
            Polygon part = OverlapCrop.Parts(A, B).Single();
            OverlapPlan plan = OverlapCrop.Plan(A, B, part, 1);
            OverlapLattice lattice = OverlapCrop.Lattice(plan.Crop, 1);
            float[] logitsA = [.. Enumerable.Range(0, lattice.Count).Select(i => (float)((boundary - lattice.Center(i).X) * 0.5))];
            float[] logitsB = [.. Enumerable.Range(0, lattice.Count).Select(i => (float)((lattice.Center(i).X - boundary) * 0.5))];
            return OverlapSettler.Resolve(plan, lattice, logitsA, logitsB, claimLogit: 0, A, B, pixel: 1);
        }

        [TestMethod]
        public void TheBorderRunsWhereTheRunsAgreeAndTheCellsDoNotOverlap()
        {
            OverlapSettler.PartResult result = Resolve(85);

            Assert.IsNull(result.Failure, result.Failure);
            SqlGeometry a = result.A!.ToSqlGeometry();
            SqlGeometry b = result.B!.ToSqlGeometry();
            Assert.IsTrue(a.STIsValid().IsTrue && b.STIsValid().IsTrue);
            Assert.IsTrue(a.STIntersection(b).STArea().Value <= CellOverlapGeometry.MinRegionArea, "no overlap is left");
            // Within one logit sample of the border, which is where the region tracing can place it.
            Assert.AreEqual(85, result.A.BoundingBox.Right, OverlapCrop.LogitPixels, "A ends at the runs' border");
            Assert.AreEqual(85, result.B.BoundingBox.Left, OverlapCrop.LogitPixels, "B starts there");
        }

        [TestMethod]
        public void NothingOutsideTheCropMoves()
        {
            OverlapSettler.PartResult result = Resolve(85);

            Rectangle crop = result.Crop;
            foreach (Vector2 point in A.ExteriorRing.Where(p => p.X < crop.Left || p.Y > crop.Top || p.Y < crop.Bottom))
                Assert.IsTrue(result.A!.ExteriorRing.Contains(point), $"A's vertex {point} outside the crop moved");
        }

        [TestMethod]
        public void ACellOnlyShrinks()
        {
            // A's run claims everything: A still may not grow into B's tissue past its own outline.
            OverlapSettler.PartResult result = Resolve(1000);

            Assert.IsNull(result.Failure, result.Failure);
            // The rebuilt curve may sit up to GraphTolerancePixels outside A's straight edges where it resamples them.
            double grown = result.A!.ToSqlGeometry().STDifference(A.ToSqlGeometry()).STArea().Value;
            double allowed = OverlapSettleRule.GraphTolerancePixels * A.ToSqlGeometry().STLength().Value;
            Assert.IsTrue(grown <= allowed, $"A grew by {grown}, more than {allowed}");
            Assert.IsTrue(result.A.BoundingBox.Right <= A.BoundingBox.Right + OverlapSettleRule.GraphTolerancePixels, "not into B");
        }

        [TestMethod]
        public void ThinningKeepsTheStoredVerticesAndDropsTheSamplesOnTheirEdges()
        {
            OverlapSettler.PartResult result = Resolve(85);

            Polygon thinned = OverlapOutlineRebuild.Thin(result.A!, A, pixel: 1);

            Assert.IsTrue(thinned.ExteriorRing.Length < result.A!.ExteriorRing.Length / 2, "the 0.5 px samples are thinned");
            foreach (Vector2 point in A.ExteriorRing.Where(p => p.X < 0))
                Assert.IsTrue(thinned.ExteriorRing.Contains(point), $"stored vertex {point} was dropped");
            double moved = thinned.ToSqlGeometry().STSymDifference(result.A.ToSqlGeometry()).STArea().Value;
            Assert.IsTrue(moved < 0.01 * result.A.Area, $"thinning moved {moved}");
        }
    }
}
