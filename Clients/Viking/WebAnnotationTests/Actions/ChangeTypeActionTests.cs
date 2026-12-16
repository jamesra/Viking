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
        public void RestoreWarning()
        {
            WebAnnotation.LocationActions.ShowWarning = savedWarning;
            WebAnnotation.LocationActions.SaveLineEdit = savedSave;
        }

        private System.Action<System.Windows.Forms.IWin32Window, string, string> savedWarning;
        private readonly System.Func<bool> savedSave = WebAnnotation.LocationActions.SaveLineEdit;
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

        /// <summary>
        /// A polygon has no stored width and the database refuses a line without one, so the pen's convert-to-line stores the
        /// default line width. <see cref="LocationObj.Width"/> never reads null (it reads the minimum width), so a
        /// <c>Width ??= default</c> never stored it.
        /// </summary>
        [TestMethod]
        public void ChangeToPolylineFromPolygonStoresTheDefaultLineWidth()
        {
            LocationObj location = NewLocation(LocationType.CURVEPOLYGON, "POLYGON((10 10, 90 10, 90 90, 10 90, 10 10))");
            Assert.IsNull(location.StoredWidth);
            double? widthSaved = null;
            WebAnnotation.LocationActions.SaveLineEdit = () => { widthSaved = location.StoredWidth; return true; };

            new ChangeToPolylineAction(location, new Polyline([new(20, 20), new(50, 60), new(80, 20)]), CreateBoundedTransform()).OnExecute();

            Assert.AreEqual(WebAnnotation.Global.DefaultClosedLineWidth, widthSaved, "the line is saved with the default width");
            Assert.AreEqual(LocationType.POLYLINE, location.TypeCode);
            Assert.AreEqual(WebAnnotation.Global.DefaultClosedLineWidth, location.StoredWidth);
        }

        /// <summary>
        /// A failed save gives the polygon back with no width: the minimum width <see cref="LocationObj.Width"/> reads would
        /// be refused on a polygon. The same value goes to Ctrl+Z after a successful save.
        /// </summary>
        [TestMethod]
        public void ChangeToPolylineFailedSaveRestoresThePolygonWithoutWidth()
        {
            LocationObj location = NewLocation(LocationType.CURVEPOLYGON, "POLYGON((10 10, 90 10, 90 90, 10 90, 10 10))");
            string originalShape = location.MosaicShape.ToString();
            WebAnnotation.LocationActions.SaveLineEdit = () => false;

            new ChangeToPolylineAction(location, new Polyline([new(20, 20), new(50, 60), new(80, 20)]), CreateBoundedTransform()).OnExecute();

            Assert.AreEqual(LocationType.CURVEPOLYGON, location.TypeCode);
            Assert.AreEqual(originalShape, location.MosaicShape.ToString());
            Assert.IsNull(location.StoredWidth, "a polygon may not keep a width");
        }

        /// <summary>A curve that already has a width keeps it when the pen redraws it as a line.</summary>
        [TestMethod]
        public void ChangeToPolylineKeepsAnExistingStoredWidth()
        {
            LocationObj location = NewLocation(LocationType.OPENCURVE, "LINESTRING(10 10, 50 50, 90 10)");
            location.Width = 3;
            WebAnnotation.LocationActions.SaveLineEdit = () => true;

            new ChangeToPolylineAction(location, new Polyline([new(20, 20), new(50, 60), new(80, 20)]), CreateBoundedTransform()).OnExecute();

            Assert.AreEqual(LocationType.POLYLINE, location.TypeCode);
            Assert.AreEqual(3.0, location.StoredWidth);
        }
    }
}
