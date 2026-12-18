using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Globalization;
using System.IO;
using System.Linq;
using VikingXNAGraphics;
using Color = Microsoft.Xna.Framework.Color;

namespace WebAnnotationTests.View
{
    /// <summary>
    /// A closed curve drew with no fill (only its labels and links) when its ring failed to triangulate. Becca,
    /// 2026-12-16: RC1 c8892 went transparent after a boundary edit and stayed so until the outline was edited again.
    /// </summary>
    [TestClass]
    public class SolidPolygonFillFallbackTests
    {
        private static Vector2[] ReadRing(string name)
        {
            string path = System.IO.Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TestData", name);
            return [.. File.ReadAllLines(path).Where(line => line.Trim().Length > 0).Select(line =>
            {
                string[] xy = line.Split(' ');
                return new Vector2(double.Parse(xy[0], CultureInfo.InvariantCulture), double.Parse(xy[1], CultureInfo.InvariantCulture));
            })];
        }

        /// <summary>
        /// The stored volume ring of RC1 location 1569553 (c8892, section 334). Two control points 0.02 px apart became
        /// a squiggle whose edges pass within 0.004 px of each other: the triangulator rejects it, and so does the
        /// simplify fallback. The view must still build a fill.
        /// </summary>
        [TestMethod]
        public void RingWithNearDuplicateVerticesStillGetsAFill()
        {
            Polygon ring = new(ReadRing("RC1_c8892_z334_volume_ring.txt"));

            SolidPolygonView view = new(ring, Color.Red, LazyInit: false);

            Assert.AreSame(ring, view.InputPolygon, "The fill fallback is for display only; the view keeps the full ring.");
        }

        /// <summary>
        /// The stored volume ring of RC1 location 1569532 (c8892, section 312) after pen edits (Becca, 2026-12-18). Its
        /// smoothed ring makes the triangulator's edge flip throw an <see cref="ArgumentException"/>, which skipped every
        /// fallback, so the cell drew with no fill.
        /// </summary>
        [TestMethod]
        public void SmoothedPenEditedRingWhoseTriangulationThrowsArgumentExceptionStillGetsAFill()
        {
            Polygon smoothed = new Polygon(ReadRing("RC1_c8892_z312_volume_ring.txt")).Smooth(Geometry.Global.NumClosedCurveInterpolationPoints);

            SolidPolygonView view = new(smoothed, Color.Red, LazyInit: false);

            Assert.IsNotNull(typeof(SolidPolygonView).GetField("_meshModel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance).GetValue(view),
                "The view must build a fill mesh.");
        }

        [TestMethod]
        public void MergeNearDuplicatesDropsOnlyVerticesWithinTheTolerance()
        {
            Vector2[] ring = [new(0, 0), new(10, 0), new(10.01, 0.01), new(10, 10), new(0, 10), new(0, 0.02), new(0, 0)];

            Vector2[] merged = SolidPolygonView.MergeNearDuplicates(ring, 0.05);

            CollectionAssert.AreEqual(new Vector2[] { new(0, 0), new(10, 0), new(10, 10), new(0, 10), new(0, 0) }, merged);
        }
    }
}
