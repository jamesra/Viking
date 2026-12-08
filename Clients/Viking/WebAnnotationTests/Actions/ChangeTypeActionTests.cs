using AnnotationService.Types;
using Geometry;
using Geometry.Transforms;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotation.UI.Actions;
using WebAnnotationModel;

namespace WebAnnotationTests.Actions
{
    /// <summary>
    /// A change-type action whose new volume shape cannot be mapped to the section must leave the location untouched
    /// instead of throwing after its type was already changed.
    /// </summary>
    [TestClass]
    public class ChangeTypeActionTests
    {
        /// <summary>
        /// The action constructors read smoothing settings from WebAnnotation's Global, whose type initializer needs a volume name.
        /// </summary>
        [TestInitialize]
        public void EnsureGlobalCanInitialize()
        {
            SegmentationServiceSessionTests.EnsureVolumeCachePathAvailable();
            savedWarning = WebAnnotation.LocationActions.ShowWarning;
            warnings.Clear();
            WebAnnotation.LocationActions.ShowWarning = (owner, text, caption) => warnings.Add(caption);
        }

        [TestCleanup]
        public void RestoreWarning() => WebAnnotation.LocationActions.ShowWarning = savedWarning;

        private System.Action<System.Windows.Forms.IWin32Window, string, string> savedWarning;
        private readonly System.Collections.Generic.List<string> warnings = [];

        /// <summary>
        /// A 3x3 grid covering section and volume 0..200; volume points far outside it cannot be mapped.
        /// </summary>
        internal static IVolumeToSectionTransform CreateBoundedTransform()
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

        internal static LocationObj NewLocation(LocationType type, string wkt)
        {
            SqlGeometry shape = SqlGeometry.STGeomFromText(new System.Data.SqlTypes.SqlChars(wkt), 0);
            Location data = new()
            {
                ID = 1,
                TypeCode = (short)type,
                Section = 1,
                MosaicShapeWKB = shape.AsBinary(),
                VolumeShapeWKB = shape.AsBinary()
            };
            return new LocationObj(data);
        }

        internal static Vector2[] UnmappableRing() =>
            [new(-1000, -1000), new(-900, -1000), new(-900, -900), new(-1000, -900), new(-1000, -1000)];

        [TestMethod]
        public void ChangeToPolygonWithUnmappableShapeKeepsLocationTypeAndShape()
        {
            LocationObj location = NewLocation(LocationType.POLYLINE, "LINESTRING(10 10, 50 50, 90 10)");
            string originalShape = location.MosaicShape.ToString();

            ChangeToPolygonAction action = new(location, new Polygon(UnmappableRing()), CreateBoundedTransform());
            action.OnExecute();

            Assert.AreEqual(LocationType.POLYLINE, location.TypeCode);
            Assert.AreEqual(originalShape, location.MosaicShape.ToString());
            CollectionAssert.AreEqual(new[] { "Could not convert to polygon" }, warnings, "the user is told why nothing changed");
        }

        [TestMethod]
        public void ChangeToPolylineWithUnmappableShapeKeepsLocationTypeAndShape()
        {
            LocationObj location = NewLocation(LocationType.CURVEPOLYGON, "POLYGON((10 10, 90 10, 90 90, 10 90, 10 10))");
            string originalShape = location.MosaicShape.ToString();

            ChangeToPolylineAction action = new(location, new Polyline(UnmappableRing()), CreateBoundedTransform());
            action.OnExecute();

            Assert.AreEqual(LocationType.CURVEPOLYGON, location.TypeCode);
            Assert.AreEqual(originalShape, location.MosaicShape.ToString());
            CollectionAssert.AreEqual(new[] { "Could not convert to line" }, warnings, "the user is told why nothing changed");
        }
    }
}
