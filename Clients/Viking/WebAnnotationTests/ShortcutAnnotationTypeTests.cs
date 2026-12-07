using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation;

namespace WebAnnotationTests
{
    /// <summary>A shortcut's AnnotationType is read exactly; a misspelling is no longer read as Circle (q000973).</summary>
    [TestClass]
    public class ShortcutAnnotationTypeTests
    {
        [TestMethod]
        public void KnownNamesAreRead()
        {
            Assert.IsTrue(AnnotationExtensions.TryGetLocationType("ClosedCurve", out LocationType type));
            Assert.AreEqual(LocationType.CLOSEDCURVE, type);
        }

        [TestMethod]
        public void AMisspellingIsNotACircle()
        {
            Assert.IsFalse(AnnotationExtensions.TryGetLocationType("Circel", out _));
        }

        [TestMethod]
        public void NoAnnotationTypeIsACircle()
        {
            Assert.IsTrue(AnnotationExtensions.TryGetLocationType(null, out LocationType type));
            Assert.AreEqual(LocationType.CIRCLE, type);
            Assert.IsTrue(AnnotationExtensions.TryGetLocationType("", out type));
            Assert.AreEqual(LocationType.CIRCLE, type);
        }

        [TestMethod]
        public void OnlyTypesWithAPlacementCommandArePlaceable()
        {
            CollectionAssert.AreEquivalent(
                new[] { LocationType.CIRCLE, LocationType.OPENCURVE, LocationType.CLOSEDCURVE, LocationType.CURVEPOLYGON },
                new System.Collections.Generic.List<LocationType>(WebAnnotation.AnnotationOverlay.HotkeyPlaceableTypes));
        }
    }
}
