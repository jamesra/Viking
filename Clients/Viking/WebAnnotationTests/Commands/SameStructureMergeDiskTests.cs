using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation.UI.AutoPolygonize;
using WebAnnotationModel;
using WebAnnotationModel.Objects;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// A pen loop around a circle merges the structure's other circles as their disks (<see cref="SameStructureMerge.JoinsAsDisk"/>).
    /// Every location has a position and radius, so a point, line or curve of the same structure must not be swept in as a disk.
    /// </summary>
    [TestClass]
    public class SameStructureMergeDiskTests
    {
        private static LocationObj Location(LocationType type) => new(11) { TypeCode = type };

        [TestMethod]
        public void OnlyCirclesJoinAsDisks()
        {
            Assert.IsTrue(SameStructureMerge.JoinsAsDisk(Location(LocationType.CIRCLE), includeCircles: true));

            foreach (LocationType type in new[] { LocationType.POINT, LocationType.POLYLINE, LocationType.OPENCURVE, LocationType.CLOSEDCURVE, LocationType.ELLIPSE })
                Assert.IsFalse(SameStructureMerge.JoinsAsDisk(Location(type), includeCircles: true), type.ToString());
        }

        [TestMethod]
        public void NoDisksWhenCirclesAreExcluded() =>
            Assert.IsFalse(SameStructureMerge.JoinsAsDisk(Location(LocationType.CIRCLE), includeCircles: false));

        [TestMethod]
        public async System.Threading.Tasks.Task MergeCarriesTheVictimsEndMarksToTheSurvivor()
        {
            LocationObj survivor = Location(LocationType.POLYGON);
            await survivor.ToggleAttribute("Untraceable");
            LocationObj terminalCircle = Location(LocationType.CIRCLE);
            terminalCircle.Terminal = true;
            await terminalCircle.ToggleAttribute("Varicosity Cap");
            await terminalCircle.ToggleAttribute("Untraceable");
            LocationObj offEdgeCircle = Location(LocationType.CIRCLE);
            offEdgeCircle.OffEdge = true;

            await SameStructureMerge.CarryMarksAsync(survivor, [terminalCircle, offEdgeCircle]);

            Assert.IsTrue(survivor.Terminal);
            Assert.IsTrue(survivor.OffEdge);
            Assert.IsTrue(survivor.VericosityCap);
            Assert.AreEqual(2, survivor.Attributes.Count, "a tag both had is kept once");
        }

        [TestMethod]
        public async System.Threading.Tasks.Task MergeOfUnmarkedLocationsChangesNoMarks()
        {
            LocationObj survivor = Location(LocationType.POLYGON);

            await SameStructureMerge.CarryMarksAsync(survivor, [Location(LocationType.CIRCLE)]);

            Assert.IsFalse(survivor.Terminal);
            Assert.IsFalse(survivor.OffEdge);
            Assert.AreEqual(0, survivor.Attributes.Count);
        }
    }
}
