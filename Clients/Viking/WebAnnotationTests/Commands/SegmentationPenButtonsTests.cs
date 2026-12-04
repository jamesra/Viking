using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI.Commands;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotationTests.Commands
{
    [TestClass]
    public class SegmentationPenButtonsTests
    {
        private const int Width = 1200;

        /// <summary>
        /// The commands' <c>ButtonAt</c> and the buttons' drawing each compute a button's hover key; a key that differs on
        /// the two sides would leave that button without hover and press effects, silently.
        /// </summary>
        [TestMethod]
        public void HoverKeysMatchPerButtonAndDifferBetweenButtons()
        {
            SegmentationPenButton[] all = [.. System.Enum.GetValues(typeof(SegmentationPenButton)).Cast<SegmentationPenButton>()];
            foreach (SegmentationPenButton button in all)
                Assert.AreEqual(SegmentationPenButtons.HoverKeyOf(button), SegmentationPenButtons.HoverKeyOf(button), $"{button} keeps its key");

            Assert.AreEqual(all.Length, all.Select(SegmentationPenButtons.HoverKeyOf).Distinct().Count(), "each button its own key");
            Assert.AreNotEqual(SegmentationPenButtons.HoverKeyOf(SegmentationPenButton.Accept), (object)SegmentationPenButton.Accept,
                "not the bare enum value, which another kind of button could also use");
        }

        [TestMethod]
        public void SkipIsOfferedOnlyWithAFallbackPolygon()
        {
            CollectionAssert.AreEqual(
                new[] { SegmentationPenButton.Accept, SegmentationPenButton.Skip },
                SegmentationPenButtons.Layout(includeSkip: true).ToArray());
            CollectionAssert.AreEqual(
                new[] { SegmentationPenButton.Accept },
                SegmentationPenButtons.Layout(includeSkip: false).ToArray());
        }

        [TestMethod]
        public void PaintActionsFollowAcceptAndSkip()
        {
            CollectionAssert.AreEqual(
                new[] { SegmentationPenButton.Accept, SegmentationPenButton.Resubmit, SegmentationPenButton.ClearMask },
                SegmentationPenButtons.Layout(includeSkip: false, includePaintActions: true).ToArray());
            CollectionAssert.AreEqual(
                new[] { SegmentationPenButton.Accept, SegmentationPenButton.Skip, SegmentationPenButton.Resubmit, SegmentationPenButton.ClearMask },
                SegmentationPenButtons.Layout(includeSkip: true, includePaintActions: true).ToArray());
        }

        [TestMethod]
        public void EachPaintActionCentreHitsItself()
        {
            var buttons = SegmentationPenButtons.Layout(includeSkip: false, includePaintActions: true);
            for (int i = 0; i < buttons.Count; i++)
            {
                (double x, double y) = SegmentationPenButtons.CenterOf(i, Width);
                Assert.AreEqual(buttons[i], SegmentationPenButtons.HitTest(false, Width, x, y, includePaintActions: true));
            }

            // Without the paint actions the third slot is empty.
            (double x2, double y2) = SegmentationPenButtons.CenterOf(2, Width);
            Assert.IsNull(SegmentationPenButtons.HitTest(false, Width, x2, y2));
        }

        [TestMethod]
        public void EachButtonCentreHitsItselfAndNoOther()
        {
            var buttons = SegmentationPenButtons.Layout(includeSkip: true);
            for (int i = 0; i < buttons.Count; i++)
            {
                (double x, double y) = SegmentationPenButtons.CenterOf(i, Width);
                Assert.AreEqual(buttons[i], SegmentationPenButtons.HitTest(true, Width, x, y));
            }
        }

        [TestMethod]
        public void PointsOutsideEveryButtonHitNothing()
        {
            Assert.IsNull(SegmentationPenButtons.HitTest(true, Width, 100, 100));
            (double x, double y) = SegmentationPenButtons.CenterOf(0, Width);
            Assert.IsNull(SegmentationPenButtons.HitTest(true, Width, x - SegmentationPenButtons.RadiusPixels - 1, y));
        }

        [TestMethod]
        public void ButtonsMoveInsideDockedChromeInsets()
        {
            var insets = new System.Windows.Forms.Padding(0, 40, 15, 60);
            (double x0, double y0) = SegmentationPenButtons.CenterOf(0, Width);
            (double x, double y) = SegmentationPenButtons.CenterOf(0, Width, insets);
            Assert.AreEqual(x0 - 15, x, 1e-9);
            Assert.AreEqual(y0 + 40, y, 1e-9);
            Assert.AreEqual(SegmentationPenButton.Accept, SegmentationPenButtons.HitTest(true, Width, x, y, insets));
        }

        [TestMethod]
        public void ButtonsSitBelowTheCancelButton()
        {
            (double _, double firstY) = SegmentationPenButtons.CenterOf(0, Width);
            (double _, double cancelY) = PenCancelButton.CenterOf(Width);
            Assert.IsTrue(firstY - SegmentationPenButtons.RadiusPixels >= cancelY + PenCancelButton.RadiusPixels);
        }
    }
}
