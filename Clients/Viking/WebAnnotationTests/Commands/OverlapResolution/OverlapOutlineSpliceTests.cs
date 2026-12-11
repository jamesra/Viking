using Geometry;
using Geometry.Transforms;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Linq;
using Viking.VolumeModel;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;
using WebAnnotation.UI.CellOverlap;
using WebAnnotationTests.Tools;
using static WebAnnotationTests.Commands.OverlapResolution.OverlapShapes;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>
    /// Writing a settle back into the outlines (plan overlap-segmentation-resolution, "Write back"): the splice replaces only the
    /// new section of the stored control ring; the fallback rebuilds the outline from polygon operations; the checks refuse a
    /// bad result.
    /// </summary>
    [TestClass]
    public class OverlapOutlineSpliceTests
    {
        private static readonly IVolumeToSectionTransform Identity = new ScaleTransform(1, Vector2.Zero);

        /// <summary>A 3x3 identity grid covering 0..200; points outside it cannot be mapped.</summary>
        private static IVolumeToSectionTransform Bounded()
        {
            MappingVector2[] points = new MappingVector2[9];
            for (int y = 0; y < 3; y++)
            {
                for (int x = 0; x < 3; x++)
                {
                    Vector2 mapped = new(x * 100, y * 100);
                    points[x + (y * 3)] = new MappingVector2(mapped, mapped);
                }
            }

            return new VolumeToSectionTransform("grid", new GridTransform(points, new Rectangle(0, 200, 0, 200), 3, 3, new TransformBasicInfo()));
        }

        [TestMethod]
        public void SpliceStartsAtTheFirstCrossingFromEachEnd()
        {
            Polygon square = Box(0, 0, 100, 100);
            List<Vector2> path =
            [
                new(-40, 50), new(-10, 50), new(20, 50), new(20, 40), new(-10, 40), new(-10, 30), new(20, 30), new(20, 20), new(-10, 20), new(-40, 20)
            ];

            List<Vector2>? trimmed = OverlapOutlineSplice.TrimToCrossings(path, square, extension: 4);

            Assert.IsNotNull(trimmed);
            Assert.AreEqual(new Vector2(-10, 50), trimmed[0], "walking in from the start, the first crossing is (-10,50)-(20,50)");
            Assert.AreEqual(new Vector2(-10, 20), trimmed[trimmed.Count - 1], "walking in from the end, the first crossing is (20,20)-(-10,20)");
        }

        [TestMethod]
        public void APathThatDoesNotCrossTwiceIsRefused()
        {
            Assert.IsNull(OverlapOutlineSplice.TrimToCrossings([new Vector2(-50, 50), new Vector2(-20, 50)], Box(0, 0, 100, 100), 4));
        }

        [TestMethod]
        public void NewSectionIsTheOneRunOffTheOldOutline()
        {
            Polygon old = Box(0, 0, 100, 100);
            Polygon target = old.ToSqlGeometry().STDifference(Box(80, 40, 120, 60).ToSqlGeometry()).ToPolygon();

            List<Vector2>? section = OverlapOutlineSplice.NewSection(target, old);

            Assert.IsNotNull(section);
            Assert.AreEqual(4, section.Count, "on-outline end, two new corners, on-outline end");
            Assert.IsTrue(section.Skip(1).Take(2).All(p => p.X == 80));
        }

        [TestMethod]
        public void SharedLineIsIdenticalAndControlPointsOutsideTheSectionAreUnchanged()
        {
            Polygon a = Disc(0, 0, 100, 24);
            Polygon b = Disc(170, 0, 100, 24);
            Rectangle crop = OverlapCrop.Crop(OverlapCrop.Parts(a, b)[0], 1);
            // A gives up the whole overlap: its share is the union in the crop left of x = 70, B's the rest.
            SqlGeometry inCrop = a.ToSqlGeometry().STUnion(b.ToSqlGeometry()).STIntersection(OverlapGeometry.Rect(crop));
            SqlGeometry shareA = inCrop.STIntersection(OverlapGeometry.Rect(new Rectangle(-1000, 70, -1000, 1000)));
            SqlGeometry shareB = inCrop.STDifference(shareA);
            Assert.AreEqual(0, shareA.STIntersection(shareB).STArea().Value, 1e-9);

            SqlGeometry targetA = OverlapOutlineSplice.Target(a, crop, shareA);
            SqlGeometry targetB = OverlapOutlineSplice.Target(b, crop, shareB);
            Assert.IsTrue(targetA.STIntersection(targetB).STArea().Value <= CellOverlapGeometry.MinRegionArea, "the targets share one line");

            SettledOutline? spliced = OverlapOutlineSplice.TrySplice(a, a, targetA.ToPolygon(), Identity, tolerance: 1, extension: 4,
                maxDeviation: 0.05 * a.Area);

            Assert.IsNotNull(spliced, "the target differs from A in one section");
            Assert.IsNotNull(spliced.Mosaic);
            foreach (Vector2 point in a.ExteriorRing.Where(p => p.X < 40))
                Assert.IsTrue(spliced.Mosaic.ExteriorRing.Contains(point), $"control point {point} moved");
            Assert.IsTrue(spliced.Volume.ExteriorRing.All(p => p.X <= 70 + 1), "the kept side is A's");
        }

        [TestMethod]
        public void FallbackKeepsHolesAndSplitsOffPieces()
        {
            Polygon old = new(Box(0, 0, 300, 100).ExteriorRing, [Box(20, 40, 40, 60).ExteriorRing]);
            Rectangle crop = new(140, 160, -10, 110);
            SqlGeometry emptyShare = SqlGeometry.STGeomFromText(new System.Data.SqlTypes.SqlChars("POLYGON EMPTY"), 0);

            SqlGeometry target = OverlapOutlineSplice.Target(old, crop, emptyShare);
            SettledOutline? fallback = OverlapOutlineSplice.Fallback(target, new Vector2(10, 10));

            Assert.IsNotNull(fallback);
            Assert.IsNull(fallback.Mosaic, "a fallback outline is saved from its volume polygon");
            Assert.AreEqual(1, fallback.Volume.InteriorRings.Count, "the hole stays");
            Assert.IsTrue(fallback.Volume.Contains(new Vector2(10, 10)));
            Assert.AreEqual(1, fallback.Extras.Count, "the far piece becomes a new location");
            Assert.AreEqual(140 * 100, fallback.Extras[0].Area, 1e-6);
        }

        [TestMethod]
        public void UnmappedPointsRefuseTheSplice()
        {
            Polygon old = Box(20, 20, 180, 180);
            // The new section bulges out past the grid's edge at 200.
            Polygon target = old.ToSqlGeometry().STUnion(Box(150, 60, 260, 120).ToSqlGeometry()).ToPolygon();

            Assert.IsNull(OverlapOutlineSplice.TrySplice(old, old, target, Bounded(), 1, 4, 1e9));
        }

        [TestMethod]
        public void ChecksRefuseOverlapAndLargeLosses()
        {
            Polygon oldA = Box(0, 0, 100, 100);
            Polygon oldB = Box(80, 0, 200, 100);
            Rectangle crop = new(40, 160, -10, 110);

            Assert.IsNull(OverlapOutlineSplice.Check(oldA, new SettledOutline(Box(0, 0, 90, 100), null, []), oldB,
                new SettledOutline(Box(90, 0, 200, 100), null, []), crop));
            Assert.IsNotNull(OverlapOutlineSplice.Check(oldA, new SettledOutline(Box(0, 0, 95, 100), null, []), oldB,
                new SettledOutline(Box(90, 0, 200, 100), null, []), crop), "still overlapping");
            Assert.IsNotNull(OverlapOutlineSplice.Check(oldA, new SettledOutline(Box(0, 0, 45, 100), null, []), oldB,
                new SettledOutline(Box(45, 0, 200, 100), null, []), crop), "A loses most of its area in the crop");
        }
    }
}
