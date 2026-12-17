using Geometry;
using Geometry.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace GeometryTests
{
    /// <summary>
    /// The rigid-family .stos types Nornir writes map points exactly as Nornir does (q000969). Expected values were produced
    /// by running Nornir (nornir_imageregistration, D:\src\git\nornir, 2026-12-07) on the same strings and points:
    /// factory.LoadTransform for Rigid2D and CenteredSimilarity2D, and AffineMatrixTransform built exactly as
    /// factory.ParseFixedCenterOfRotationAffineTransform builds it for the affine type (LoadTransform then replaces a mirrored
    /// affine by a fitted rigid that agrees only to about 0.002 px, so the exact affine is the reference).
    /// </summary>
    [TestClass]
    public class StosRigidFamilyParseTests
    {
        private const double Tolerance = 1e-6;

        private static async Task<ITransform> Parse(string transformLine, int pixelSpacing = 1)
        {
            string stos = string.Join("\n",
                "0", "0", "control.png", "mapped.png", "0 0 4096 4096", "0 0 4096 4096", transformLine, "");
            using MemoryStream stream = new(Encoding.ASCII.GetBytes(stos));
            return await TransformFactory.ParseStos(stream, new StosTransformInfo(1, 2), pixelSpacing);
        }

        /// <summary>
        /// A rigid-family stos registered on images downsampled by <c>pixelspacing</c> maps full-resolution points as
        /// s * T(p / s): its offset and centre scale, its angle, scale and matrix do not (q002095; NasalMonkey 2353-2354
        /// are Rigid2D at spacing 32). Grid and Mesh points already scale this way.
        /// </summary>
        [DataTestMethod]
        [DataRow("Rigid2DTransform_double_2_2 vp 3 0.3 150.5 -75.25 fp 2 2048 1024")]
        [DataRow("Rigid2DTransform_double_2_2 vp 3 0 150.5 -75.25 fp 2 2048 1024")]
        [DataRow("CenteredSimilarity2DTransform_double_2_2 vp 6 1.25 0.3 2048 1024 150.5 -75.25 fp 0")]
        [DataRow("FixedCenterOfRotationAffineTransform_double_2_2 vp 8 0.615661 -0.788011 0.788011 0.615661 -7.60573 -17.8375 0 0 fp 2 122 61")]
        public async Task PixelSpacingScalesTheRigidFamily(string transformLine)
        {
            const int spacing = 32;
            IContinuousTransform atOne = (IContinuousTransform)await Parse(transformLine);
            IContinuousTransform atSpacing = (IContinuousTransform)await Parse(transformLine, spacing);
            foreach (Vector2 p in new[] { new Vector2(0, 0), new Vector2(32015.5, -8008.25), new Vector2(-96000, 144000), new Vector2(395061.7, 316048) })
            {
                Vector2 small = atOne.Transform(new Vector2(p.X / spacing, p.Y / spacing));
                Vector2 expected = new(small.X * spacing, small.Y * spacing);
                Vector2 actual = atSpacing.Transform(p);
                Assert.AreEqual(expected.X, actual.X, 1e-6 * spacing, $"X of {p}");
                Assert.AreEqual(expected.Y, actual.Y, 1e-6 * spacing, $"Y of {p}");
                Vector2 back = atSpacing.InverseTransform(actual);
                Assert.AreEqual(p.X, back.X, 1e-6 * spacing, $"inverse X of {p}");
                Assert.AreEqual(p.Y, back.Y, 1e-6 * spacing, $"inverse Y of {p}");
            }
        }

        private static async Task AssertMapsAsNornir(string transformLine, (double X, double Y, double MX, double MY)[] expected)
        {
            ITransform t = await Parse(transformLine);
            Assert.IsNotNull(t, transformLine);
            IContinuousTransform c = (IContinuousTransform)t;
            foreach (var (x, y, mx, my) in expected)
            {
                Vector2 p = new(x, y);
                Vector2 m = c.Transform(p);
                Assert.AreEqual(mx, m.X, Tolerance, $"forward X of {p}");
                Assert.AreEqual(my, m.Y, Tolerance, $"forward Y of {p}");
                Vector2 back = c.InverseTransform(new Vector2(mx, my));
                Assert.AreEqual(x, back.X, Tolerance, $"inverse X of {p}");
                Assert.AreEqual(y, back.Y, Tolerance, $"inverse Y of {p}");
            }
        }

        [TestMethod]
        public Task Rigid2DMatchesNornir() => AssertMapsAsNornir(
            "Rigid2DTransform_double_2_2 vp 3 0.3 150.5 -75.25 fp 2 2048 1024",
            [
                (0.0, 0.0, 544.5835618919707, -634.7399481070438),
                (1000.5, -250.25, 1574.3516509791398, -578.1449377460565),
                (-3000.0, 4500.0, -3651.266835460875, 2777.713632974165),
                (12345.678, 9876.5, 9420.154917196483, 12449.038200676356),
            ]);

        [TestMethod]
        public Task CenteredSimilarityWithScaleAndRotationMatchesNornir() => AssertMapsAsNornir(
            "CenteredSimilarity2DTransform_double_2_2 vp 6 1.25 0.3 2048 1024 150.5 -75.25 fp 0",
            [
                (0.0, 0.0, -625.4272766880658, 482.45102297225367),
                (1000.5, -250.25, 476.8980053783948, -185.97513098818774),
                (-3000.0, 4500.0, -2545.637948439053, 6964.419549283811),
                (12345.678, 9876.5, 17765.800220169374, 7716.180424115621),
            ]);

        [TestMethod]
        public Task CenteredSimilarityShrinkWithoutRotationMatchesNornir() => AssertMapsAsNornir(
            "CenteredSimilarity2DTransform_double_2_2 vp 6 0.8 0 500 600 -10 20 fp 0",
            [
                (0.0, 0.0, 90.0, 140.0),
                (1000.5, -250.25, 890.4000000000001, -60.20000000000002),
                (-3000.0, 4500.0, -2310.0, 3740.0),
                (12345.678, 9876.5, 9966.5424, 8041.200000000001),
            ]);

        [TestMethod]
        public Task FixedCenterOfRotationAffineMatchesNornir() => AssertMapsAsNornir(
            "FixedCenterOfRotationAffineTransform_double_2_2 vp 8 0.615661 -0.788011 0.788011 0.615661 -7.60573 -17.8375 0 0 fp 2 122 61",
            [
                (0.0, 0.0, -19.298393000000004, 16.120529000000005),
                (1000.5, -250.25, 615.03744725, 829.28911225),
                (-3000.0, 4500.0, 387.14310699999993, -5376.9119709999995),
                (12345.678, 9876.5, 15789.807539958001, -165.9176493419997),
            ]);

        /// <summary>
        /// The string Nornir writes for CenteredSimilarity2DTransform(offset (y -75.25, x 150.5), centre (y 1024, x 2048),
        /// angle 0.3, scale 1.25, flip_ud) (rigid_family_to_itk_string); these points are also that flipped transform's own mapping.
        /// </summary>
        [TestMethod]
        public Task FlippedSimilarityWrittenByNornirMatchesNornir() => AssertMapsAsNornir(
            "FixedCenterOfRotationAffineTransform_double_2_2 vp 8 -0.36940025832667445 -1.1941706114070074 1.1941706114070074 -0.36940025832667445 150.5 -75.25 0 0 fp 2 2048.0 1024.0",
            [
                (0.0, 0.0, 131.10445236496344, 2928.112435133805),
                (1000.5, -250.25, 1418.3145637239245, 2857.3686721825707),
                (-3000.0, 4500.0, -5113.708544326094, -1337.454541217705),
                (12345.678, 9876.5, 11225.568646495603, -13426.610250845446),
            ]);

        [TestMethod]
        public async Task AffineItkTextReadsBackToTheSameTransform()
        {
            string line = "FixedCenterOfRotationAffineTransform_double_2_2 vp 8 -0.36940025832667445 -1.1941706114070074 1.1941706114070074 -0.36940025832667445 150.5 -75.25 0 0 fp 2 2048.0 1024.0";
            IContinuousTransform first = (IContinuousTransform)await Parse(line);
            IContinuousTransform second = (IContinuousTransform)await Parse(((IITKSerialization)first).GetITKTransform());
            Vector2 p = new(12345.678, 9876.5);
            Assert.IsTrue(Vector2.Distance(first.Transform(p), second.Transform(p)) < Tolerance);
        }

        [TestMethod]
        public async Task LegendreIsRefusedNotMisread() =>
            Assert.IsNull(await Parse("LegendrePolynomialTransform_double_2_2_1 vp 6 1 0 0 0 0 1 fp 4 0 0 100 100"));

        [TestMethod]
        public void UnsupportedMessageNamesTheTypeAndTheSections()
        {
            string message = TransformFactory.UnsupportedStosMessage("LegendrePolynomialTransform_double_2_2_1", new StosTransformInfo(1, 2));
            StringAssert.Contains(message, "LegendrePolynomialTransform_double_2_2_1");
            StringAssert.Contains(message, "2 to 1");
            StringAssert.Contains(message, "not aligned");
        }

        [TestMethod]
        public void UnsupportedMessageForATileNamesTheTile()
        {
            string message = TransformFactory.UnsupportedStosMessage("LegendrePolynomialTransform_double_2_2_1",
                new TileTransformInfo("012.png", 12, System.DateTime.UtcNow, 100, 100));
            StringAssert.Contains(message, "tile 012.png");
            StringAssert.Contains(message, "not placed");
            Assert.IsFalse(message.Contains("aligned"));
        }
    }
}
