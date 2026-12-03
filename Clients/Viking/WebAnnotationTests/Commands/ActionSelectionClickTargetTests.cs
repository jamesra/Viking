using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using VikingXNAGraphics.Controls;
using WebAnnotation.UI.Commands;
using Color = Microsoft.Xna.Framework.Color;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// A tap on a choice button after a pen stroke picks that button's choice, even when a shape preview or contour
    /// region of another choice lies under the button column (tester report: buttons over a polygon were hard to press).
    /// </summary>
    [TestClass]
    public class ActionSelectionClickTargetTests
    {
        private static readonly Polygon BigSquare = new([
            new Vector2(0, 0), new Vector2(100, 0), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);

        private static ClickableGeometryWrapper Region(IShape2D shape) => ClickableGeometryWrapper.CreateSimple(shape, () => { });

        private static CircularButton Button(double x, double y) => CircularButton.CreateSimple(new Circle(new Vector2(x, y), 10), Color.Green, () => { });

        [TestMethod]
        public void AButtonOverAnEarlierChoicesRegionTakesTheTap()
        {
            // Listed as ActionInteractables is: choice A's region first, then choice B with its button (inserted at index 0).
            ClickableGeometryWrapper regionA = Region(BigSquare);
            CircularButton buttonB = Button(90, 50);
            ClickableGeometryWrapper regionB = Region(BigSquare);

            List<IClickable> targets = ActionSelectionCanvasControl.ClickTargetsAt([regionA, buttonB, regionB], new Vector2(90, 50));

            CollectionAssert.AreEqual(new IClickable[] { buttonB }, targets);
        }

        [TestMethod]
        public void OffTheButtonsTheRegionsAreTriedInListOrder()
        {
            ClickableGeometryWrapper regionA = Region(BigSquare);
            CircularButton buttonB = Button(90, 50);
            ClickableGeometryWrapper regionB = Region(BigSquare);

            List<IClickable> targets = ActionSelectionCanvasControl.ClickTargetsAt([regionA, buttonB, regionB], new Vector2(20, 20));

            CollectionAssert.AreEqual(new IClickable[] { regionA, regionB }, targets);
        }

        [TestMethod]
        public void APointOnNothingHasNoTarget()
        {
            List<IClickable> targets = ActionSelectionCanvasControl.ClickTargetsAt([Region(BigSquare), Button(90, 50)], new Vector2(500, 500));

            Assert.AreEqual(0, targets.Count);
        }

        [TestMethod]
        public void WithoutButtonsTheRegionsStillWork()
        {
            ClickableGeometryWrapper regionA = Region(BigSquare);

            List<IClickable> targets = ActionSelectionCanvasControl.ClickTargetsAt([regionA], new Vector2(90, 50));

            CollectionAssert.AreEqual(new IClickable[] { regionA }, targets);
        }
    }
}
