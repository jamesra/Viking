using Geometry;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System;
using System.Data.SqlTypes;
using System.Globalization;
using System.IO;
using System.Linq;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>
    /// The C# settle against the approved Python prototype on one reviewed pair (RC1 z251, 1446930 over 3483): the same drawn
    /// outlines and the same smoothed logits must give the same settled outlines. The fixture is written by
    /// TestData/make_overlap_settle_fixture.py from a SETTLE_DUMP of settle_overlaps.py (2026-12-27).
    /// </summary>
    [TestClass]
    public class OverlapSettleFixtureTests
    {
        private const string Fixture = "RC1_z251_1446930_3483_settle.txt";

        /// <summary>
        /// Largest mean distance, in pixels, between the C# and the Python border where the settle moves it. PROVISIONAL: one
        /// pixel, twice <see cref="OverlapSettleRule.GraphTolerancePixels"/>, allows for the two ports tracing the 4 px lattice
        /// and rasterising the signed distances differently; settle it by running this comparison over all 28 reviewed pairs.
        /// </summary>
        private const double MeanDistancePixels = 1;

        /// <summary>The prototype's claim threshold, CLAIM_P = 0.5, as a logit.</summary>
        private const double PrototypeClaimLogit = 0;

        [TestMethod]
        public void TheSettledOutlinesMatchThePrototype()
        {
            string[] lines = File.ReadAllLines(System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", Fixture));
            Polygon a = Shape(lines[0]).ToPolygon();
            Polygon b = Shape(lines[1]).ToPolygon();
            SqlGeometry overlap = Shape(lines[2]);
            SqlGeometry pythonA = Shape(lines[3]);
            SqlGeometry pythonB = Shape(lines[4]);
            double[] xs = Numbers(lines[5]);
            double[] ys = Numbers(lines[6]);
            double[] la = Numbers(lines[7]);
            double[] lb = Numbers(lines[8]);

            Polygon part = OverlapCrop.Parts(a, b).OrderByDescending(p => p.Area).First();
            Assert.AreEqual(overlap.STArea().Value, part.Area, 1, "the C# overlap is the prototype's");
            OverlapPlan plan = OverlapCrop.Plan(a, b, part, 1);
            OverlapLattice lattice = OverlapCrop.Lattice(plan.Crop, 1);
            float[] logitsA = [.. Enumerable.Range(0, lattice.Count).Select(i => Bilinear(xs, ys, la, lattice.Center(i)))];
            float[] logitsB = [.. Enumerable.Range(0, lattice.Count).Select(i => Bilinear(xs, ys, lb, lattice.Center(i)))];

            OverlapSettler.PartResult result = OverlapSettler.Resolve(plan, lattice, logitsA, logitsB, PrototypeClaimLogit, a, b, pixel: 1);

            Assert.IsNull(result.Failure, result.Failure);
            SqlGeometry moved = overlap.STBuffer(OverlapSettleRule.BlendOutPixels);
            AssertClose(result.A!, pythonA, moved, "A");
            AssertClose(result.B!, pythonB, moved, "B");
        }

        /// <summary>Mean distance between the two borders inside <paramref name="near"/>: differing area over border length.</summary>
        private static void AssertClose(Polygon csharp, SqlGeometry python, SqlGeometry near, string name)
        {
            SqlGeometry mine = OverlapGeometry.Valid(csharp).STIntersection(near);
            SqlGeometry theirs = OverlapGeometry.Valid(python).STIntersection(near);
            double differing = mine.STSymDifference(theirs).STArea().Value;
            double border = python.STBoundary().STIntersection(near).STLength().Value;
            double mean = differing / border;
            Assert.IsTrue(mean <= MeanDistancePixels, $"{name}: the C# border is {mean:F2} px from the prototype's on average");
        }

        private static SqlGeometry Shape(string wkt) =>
            OverlapGeometry.Valid(SqlGeometry.STGeomFromText(new SqlChars(wkt), 0));

        private static double[] Numbers(string line) =>
            [.. line.Split([' '], StringSplitOptions.RemoveEmptyEntries).Select(v => double.Parse(v, CultureInfo.InvariantCulture))];

        /// <summary>The prototype's lattice (rows along y) read at <paramref name="p"/>, bilinear, clamped at its edges.</summary>
        private static float Bilinear(double[] xs, double[] ys, double[] values, Vector2 p)
        {
            double fx = Math.Max(0, Math.Min(xs.Length - 1, (p.X - xs[0]) / (xs[1] - xs[0])));
            double fy = Math.Max(0, Math.Min(ys.Length - 1, (p.Y - ys[0]) / (ys[1] - ys[0])));
            int x0 = Math.Min(xs.Length - 2, (int)fx);
            int y0 = Math.Min(ys.Length - 2, (int)fy);
            double tx = fx - x0;
            double ty = fy - y0;
            double At(int x, int y) => values[(y * xs.Length) + x];
            return (float)(((1 - ty) * (((1 - tx) * At(x0, y0)) + (tx * At(x0 + 1, y0)))) + (ty * (((1 - tx) * At(x0, y0 + 1)) + (tx * At(x0 + 1, y0 + 1)))));
        }
    }
}
