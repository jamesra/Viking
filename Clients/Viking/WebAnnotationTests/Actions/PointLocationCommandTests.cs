using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotation;
using WebAnnotationModel;

namespace WebAnnotationTests.Actions
{
    /// <summary>
    /// A point location is drawn as a circle, so dragging it offers the circle's move and resize actions. Points have no
    /// such commands: the action starts nothing instead of throwing (a resize drag on a point showed "Viking hit an
    /// unexpected error", 2026-12-16).
    /// </summary>
    [TestClass]
    public class PointLocationCommandTests
    {
        [TestInitialize]
        public void EnsureGlobalCanInitialize() => SegmentationServiceSessionTests.EnsureVolumeCachePathAvailable();

        [DataTestMethod]
        [DataRow(LocationAction.SCALE)]
        [DataRow(LocationAction.TRANSLATE)]
        [DataRow(LocationAction.SCALETRANSLATE)]
        [DataRow(LocationAction.ADJUST)]
        [DataRow(LocationAction.NONE)]
        public void EditActionsOnAPointStartNothing(LocationAction action)
        {
            LocationObj point = ChangeTypeActionTests.NewLocation(LocationType.POINT, "POINT(10 10)");

            Assert.IsNull(action.CreateCommand(null, point, new Geometry.Vector2(10, 10)));
        }
    }
}
