using System;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation;
using WebAnnotation.View;
using WebAnnotationTests.Actions;
using WebAnnotationModel;
using AnnotationSettings = WebAnnotation.Global.AnnotationSettings;

namespace WebAnnotationTests
{
    /// <summary>
    /// A polygon's hide eye has its own label row just above the ID (user, 2026-12-04), sized to the row; the row is only
    /// there while the eyes are turned on.
    /// </summary>
    [TestClass]
    public class PolygonEyeRowTests
    {
        private bool savedEnabled;

        [TestInitialize]
        public void Init()
        {
            savedEnabled = AnnotationSettings.PenHideButtonsEnabled;
            // The WCF stores cannot start in tests; without a parent structure the ID row is empty, which is enough here.
            LocationObj.ParentLookup = _ => null!;
        }

        [TestCleanup]
        public void Cleanup()
        {
            AnnotationSettings.PenHideButtonsEnabled = savedEnabled;
            LocationObj.ParentLookup = LocationObj.DefaultParentLookup;
        }

        private static LocationObj Square() =>
            ChangeTypeActionTests.NewLocation(LocationType.POLYGON, "POLYGON((0 0, 400 0, 400 400, 0 400, 0 0))");

        private static Polygon SquarePolygon() =>
            new([new(0, 0), new(400, 0), new(400, 400), new(0, 400), new(0, 0)]);

        [TestMethod]
        public void EyeRowSitsJustAboveTheIdAndFitsInIt()
        {
            AnnotationSettings.PenHideButtonsEnabled = true;
            StructurePlacedLabels labels = new(Square());
            LabelContent content = labels.Content(0, 0);

            // The ID row is the one at scale 1; the eye row comes right before it.
            int id = -1;
            for (int i = 0; i < content.Rows.Count; i++)
            {
                if (content.Rows[i].Scale == 1.0)
                    id = i;
            }

            Assert.IsTrue(id >= 1, "there is a row above the ID");
            Assert.AreEqual(StructureLabelsBase.EyeRowScale, content.Rows[id - 1].Scale, "the eye row is just above the ID");

            LabelPlacement placement = new LabelLayout(SquarePolygon()).Fit(content);
            var spot = labels.EyeSpotIn(placement);
            Assert.IsNotNull(spot);
            var (center, radius) = spot!.Value;
            Assert.AreEqual(placement.RowCenters[id - 1], center, "at the eye row's centre");
            Assert.AreEqual(placement.FontSize * StructureLabelsBase.EyeRowScale * StructureLabelsBase.EyeRowRadiusFraction, radius, 1e-9);
            Assert.IsTrue(2 * radius < placement.FontSize * StructureLabelsBase.EyeRowScale, "the eye fits its row's height");
            Assert.IsTrue(Vector2.Distance(center, placement.RowCenters[id]) >= radius, "clear of the ID row's centre line");
        }

        [TestMethod]
        public void NoEyeRowWhileTheEyesAreOff()
        {
            AnnotationSettings.PenHideButtonsEnabled = false;
            StructurePlacedLabels labels = new(Square());
            LabelContent content = labels.Content(0, 0);
            foreach (LabelRow row in content.Rows)
                Assert.AreNotEqual(StructureLabelsBase.EyeRowScale, row.Scale, "no eye row");

            Assert.IsNull(labels.EyeSpotIn(new LabelLayout(SquarePolygon()).Fit(content)));
        }
    }
}
