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
    /// <summary>
    /// Assigning the crop's samples to A or B from the two runs' logits and tracing the line between them (plan
    /// overlap-segmentation-resolution, "Assign pixels").
    /// </summary>
    [TestClass]
    public class OverlapLogitAssignmentTests
    {
        // A is drawn over x 0..120, B over 80..200: the overlap is x 80..120. The crop is the whole 200 x 100 area.
        private static readonly Polygon A = Box(0, 0, 120, 100);
        private static readonly Polygon B = Box(80, 0, 200, 100);
        private static readonly Rectangle Crop = new(0, 200, 0, 100);

        private static OverlapLattice Lattice => OverlapCrop.Lattice(Crop, 1);

        private static bool[] Where(OverlapLattice lattice, System.Func<Vector2, bool> test) =>
            [.. Enumerable.Range(0, lattice.Count).Select(i => test(lattice.Center(i)))];

        private static float[] Field(OverlapLattice lattice, System.Func<Vector2, float> value) =>
            [.. Enumerable.Range(0, lattice.Count).Select(i => value(lattice.Center(i)))];

        [TestMethod]
        public void LinearFieldsPutTheBoundaryWhereDIsZero()
        {
            OverlapLattice lattice = Lattice;
            float[] la = Field(lattice, c => (float)((110 - c.X) * 0.1));
            float[] lb = Field(lattice, c => (float)((c.X - 110) * 0.1));
            bool[] coreA = Where(lattice, c => c.X > 0 && c.X < 50 && c.Y > 0 && c.Y < 100);
            bool[] coreB = Where(lattice, c => c.X > 150 && c.X < 200 && c.Y > 0 && c.Y < 100);

            float[] d = OverlapLogitAssignment.Difference(lattice, la, lb, SegmentationLogitField.DefaultSmoothingSigma);
            sbyte[] labels = OverlapLogitAssignment.Label(lattice, lattice.Rasterize(A), lattice.Rasterize(B), d, coreA, coreB);
            OverlapShares? shares = OverlapLogitAssignment.Shares(lattice, labels, d, A, B, Crop);

            Assert.IsNotNull(shares);
            Assert.AreEqual(110 * 100, shares.ShareA.STArea().Value, 100, "A's share ends at x = 110, where D = 0");
            Assert.AreEqual(90 * 100, shares.ShareB.STArea().Value, 100);
            Assert.AreEqual(0, shares.ShareA.STIntersection(shares.ShareB).STArea().Value, 1e-6, "the shares meet along one line");
            Assert.AreEqual(200 * 100, shares.ShareA.STUnion(shares.ShareB).STArea().Value, 1e-3, "together they are the whole union in the crop");
            Assert.AreEqual(0, OverlapLogitAssignment.ChangedOutsideOverlap(shares, A, B), 1, "nothing outside the overlap changed hands");
        }

        [TestMethod]
        public void TiesInsideTheOverlapGoToTheNearerCoreAndEqualDistanceToB()
        {
            OverlapLattice lattice = new(0, 8, 4, 5, 2);
            bool[] union = Enumerable.Repeat(true, lattice.Count).ToArray(); // every sample in both cells: all of it is I
            bool[] coreA = new bool[lattice.Count];
            bool[] coreB = new bool[lattice.Count];
            coreA[0] = coreA[5] = true;    // column 0
            coreB[4] = coreB[9] = true;    // column 4
            float[] d = new float[lattice.Count]; // every sample a tie

            sbyte[] labels = OverlapLogitAssignment.Label(lattice, union, union, d, coreA, coreB);

            Assert.AreEqual(1, labels[1], "column 1 is nearer A's core");
            Assert.AreEqual(-1, labels[3], "column 3 is nearer B's core");
            Assert.AreEqual(-1, labels[2], "column 2 is equally near: the existing outline, B, keeps it");
        }

        [TestMethod]
        public void ConfidentLogitsOverruleTheNearerCore()
        {
            OverlapLattice lattice = new(0, 8, 4, 5, 2);
            bool[] union = Enumerable.Repeat(true, lattice.Count).ToArray();
            bool[] coreA = new bool[lattice.Count];
            bool[] coreB = new bool[lattice.Count];
            coreA[0] = true;
            coreB[4] = true;
            float[] d = Enumerable.Repeat(-3f, lattice.Count).ToArray();

            sbyte[] labels = OverlapLogitAssignment.Label(lattice, union, union, d, coreA, coreB);

            Assert.AreEqual(-1, labels[1]);
        }

        [TestMethod]
        public void TiesOutsideTheOverlapKeepTheirOwner()
        {
            OverlapLattice lattice = new(0, 4, 4, 5, 1);
            bool[] inA = [true, true, true, false, false];
            bool[] inB = [false, false, true, true, true];
            bool[] coreA = [true, false, false, false, false];
            bool[] coreB = [false, false, false, false, true];
            float[] d = new float[lattice.Count];
            d[1] = -0.4f; // a tie in A's own area, nearer B's core than... still A's
            d[3] = 0.4f;

            sbyte[] labels = OverlapLogitAssignment.Label(lattice, inA, inB, d, coreA, coreB);

            Assert.AreEqual(1, labels[1], "A's own sample stays A's on a tie");
            Assert.AreEqual(-1, labels[3], "B's own sample stays B's on a tie");
            Assert.AreEqual(-1, labels[2], "the contested sample is equally near both cores: B keeps it");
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
        public void StraysGoToTheOtherCell()
        {
            OverlapLattice lattice = Lattice;
            bool[] inA = lattice.Rasterize(A);
            bool[] inB = lattice.Rasterize(B);
            bool[] coreA = Where(lattice, c => c.X < 40 && c.Y > 0 && c.Y < 100);
            bool[] coreB = Where(lattice, c => c.X > 160 && c.X < 200 && c.Y > 0 && c.Y < 100);
            sbyte[] labels = [.. Enumerable.Range(0, lattice.Count).Select(i =>
            {
                Vector2 c = lattice.Center(i);
                if (!(inA[i] || inB[i]))
                    return (sbyte)0;
                bool islandOfA = c.X > 140 && c.X < 160 && c.Y > 40 && c.Y < 60;
                return c.X < 100 || islandOfA ? (sbyte)1 : (sbyte)-1;
            })];

            OverlapLogitAssignment.ReassignStrays(lattice, labels, coreA, coreB, inA, inB);

            int middle = Enumerable.Range(0, lattice.Count).First(i => lattice.Center(i).X > 148 && lattice.Center(i).Y > 48 && lattice.Center(i).Y < 52);
            Assert.AreEqual(-1, labels[middle], "an A piece detached from A goes to B");
            int kept = Enumerable.Range(0, lattice.Count).First(i => lattice.Center(i).X > 60 && lattice.Center(i).X < 64 && lattice.Center(i).Y > 48 && lattice.Center(i).Y < 52);
            Assert.AreEqual(1, labels[kept]);
        }

        [TestMethod]
        public void TheThinSplitChangesOnlyTheOverlap()
        {
            // A 6 px overlap (x 97..103) between two boxes; the split goes by nearer core, and only I changes hands.
            Polygon a = Box(0, 0, 103, 100);
            Polygon b = Box(97, 0, 200, 100);
            OverlapLattice lattice = Lattice;
            bool[] inA = lattice.Rasterize(a);
            bool[] inB = lattice.Rasterize(b);
            bool[] coreA = Where(lattice, c => c.X > 10 && c.X < 60 && c.Y > 0 && c.Y < 100);
            bool[] coreB = Where(lattice, c => c.X > 140 && c.X < 190 && c.Y > 0 && c.Y < 100);

            sbyte[] labels = OverlapLogitAssignment.SplitByNearerCore(lattice, inA, inB, coreA, coreB);
            OverlapShares? shares = OverlapLogitAssignment.Shares(lattice, labels, new float[lattice.Count], a, b, Crop, onlyInsideOverlap: true);

            Assert.IsNotNull(shares);
            Assert.AreEqual(0, OverlapLogitAssignment.ChangedOutsideOverlap(shares, a, b), 1e-6, "outside I nothing moves");
            Assert.AreEqual(0, shares.ShareA.STIntersection(shares.ShareB).STArea().Value, 1e-6);
            double aInOverlap = shares.ShareA.STIntersection(Box(97, 0, 103, 100).ToSqlGeometry()).STArea().Value;
            Assert.IsTrue(aInOverlap > 0 && aInOverlap < 600, $"I is divided ({aInOverlap} of 600 to A)");
        }

        [TestMethod]
        public void NothingOutsideTheCropChanges()
        {
            Polygon a = Box(-100, 0, 120, 100);
            SqlGeometry share = Box(0, 0, 110, 100).ToSqlGeometry();

            SqlGeometry target = OverlapOutlineSplice.Target(a, Crop, share);

            SqlGeometry outside = OverlapGeometry.Rect(new Rectangle(-1000, 1000, -1000, 1000)).STDifference(OverlapGeometry.Rect(Crop));
            double changed = target.STSymDifference(a.ToSqlGeometry()).STIntersection(outside).STArea().Value;
            Assert.IsTrue(changed <= CellOverlapGeometry.MinRegionArea, $"changed {changed} outside the crop");
            Assert.AreEqual((100 + 110) * 100, target.STArea().Value, 1e-6);
        }
    }
}
