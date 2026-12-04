using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.UI;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins the shared canvas button layer: the topmost provider wins a point, a press on a button swallows the rest of
    /// its gesture through the double-click time, pen points on or during a button are blocked, and the hover query
    /// sees the same button a click would press.
    /// </summary>
    [TestClass]
    public class CanvasButtonLayerTests
    {
        private const int DoubleClickMs = 500;
        private long now;

        /// <summary>A provider with square buttons; records each press and release.</summary>
        private sealed class SquareProvider(string name, Rectangle area, List<string> log, bool repeat = false) : ICanvasButtonProvider
        {
            public CanvasButton? ButtonAt(int x, int y) =>
                area.Contains(x, y)
                    ? new CanvasButton(p => log.Add($"{name} {p.Button}"), () => log.Add($"{name} up"), name) { AcceptsRepeatPress = repeat }
                    : null;
        }

        private CanvasButtonLayer NewLayer() => new(() => now, DoubleClickMs);

        [TestInitialize]
        public void Init() => now = 1000;

        [TestMethod]
        public void HoverFollowsThePointerAndReportsEachChangeOnce()
        {
            CanvasButtonLayer layer = NewLayer();
            List<string> log = [];
            layer.Register(new SquareProvider("a", new Rectangle(0, 0, 10, 10), log));
            IDisposable b = layer.Register(new SquareProvider("b", new Rectangle(20, 0, 10, 10), log));
            int changes = 0;
            layer.StateChanged += (_, _) => changes++;

            layer.OnPointerMove(5, 5);
            layer.OnPointerMove(6, 6);
            Assert.IsTrue(layer.IsHovered("a"));
            Assert.AreEqual(1, changes, "moving within a button is not a change");

            layer.OnPointerMove(25, 5);
            Assert.IsTrue(layer.IsHovered("b") && !layer.IsHovered("a"));

            b.Dispose();
            layer.RefreshHover();
            Assert.IsNull(layer.HoveredKey, "a button that went away under a still pointer is no longer hovered");

            layer.OnPointerMove(5, 5);
            layer.OnPointerLeave();
            Assert.IsNull(layer.HoveredKey);
            Assert.AreEqual(5, changes);
            Assert.IsFalse(layer.IsHovered(null));
        }

        [TestMethod]
        public void StateIsPressedFromPressToReleaseThenHovered()
        {
            CanvasButtonLayer layer = NewLayer();
            List<string> log = [];
            layer.Register(new SquareProvider("a", new Rectangle(0, 0, 10, 10), log));
            int changes = 0;
            layer.StateChanged += (_, _) => changes++;

            layer.OnPointerMove(5, 5);
            Assert.AreEqual(CanvasButtonVisualState.Hovered, layer.StateOf("a"));

            layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left));
            Assert.AreEqual(CanvasButtonVisualState.Pressed, layer.StateOf("a"));
            layer.OnPointerMove(50, 50);
            Assert.AreEqual(CanvasButtonVisualState.Pressed, layer.StateOf("a"), "dragging off keeps it pressed until the lift");

            layer.OnRelease();
            Assert.AreEqual(CanvasButtonVisualState.Normal, layer.StateOf("a"));
            Assert.AreEqual(CanvasButtonVisualState.Normal, layer.StateOf(null));
            Assert.AreEqual(4, changes, "hover, press, leave the button, release");
        }

        [TestMethod]
        public void HoverKeyNamesTheButtonOverItsOwner()
        {
            CanvasButton button = new(_ => { }, owner: "annotation") { HoverKey = "eye" };
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new FixedProvider(button));
            layer.OnPointerMove(0, 0);
            Assert.IsTrue(layer.IsHovered("eye"));
            Assert.IsFalse(layer.IsHovered("annotation"));
        }

        private sealed class FixedProvider(CanvasButton button) : ICanvasButtonProvider
        {
            public CanvasButton? ButtonAt(int x, int y) => button;
        }

        [TestMethod]
        public void LaterProviderIsOnTop()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("overlay", new Rectangle(0, 0, 20, 20), log));
            layer.Register(new SquareProvider("command", new Rectangle(10, 10, 20, 20), log));

            Assert.AreEqual("command", layer.ButtonAt(15, 15)?.Owner);
            Assert.AreEqual("overlay", layer.ButtonAt(5, 5)?.Owner);
            Assert.IsNull(layer.ButtonAt(50, 50));

            Assert.IsTrue(layer.OnPress(new CanvasButtonPress(15, 15, MouseButtons.Left)));
            CollectionAssert.AreEqual(new[] { "command Left" }, log);
        }

        [TestMethod]
        public void ReservationsAreSharedPerOwnerAndFoundByArea()
        {
            CanvasButtonLayer layer = NewLayer();
            object eyes = new(), other = new();
            layer.Reserve(eyes, [new Geometry.Circle(new Geometry.Vector2(0, 0), 5), new Geometry.Circle(new Geometry.Vector2(100, 100), 5)]);
            layer.Reserve(other, [new Geometry.Circle(new Geometry.Vector2(12, 0), 3)]);

            Geometry.Rectangle nearOrigin = new(-20, 20, -20, 20);
            Assert.AreEqual(2, layer.ReservedNear(nearOrigin).Count, "both owners' circles near the origin");

            layer.Reserve(eyes, [new Geometry.Circle(new Geometry.Vector2(100, 100), 5)]);
            Assert.AreEqual(1, layer.ReservedNear(nearOrigin).Count, "a new reservation replaces the owner's old one");

            layer.Reserve(other, []);
            Assert.AreEqual(0, layer.ReservedNear(nearOrigin).Count, "an empty one clears it");
        }

        [TestMethod]
        public void UnregisteredProviderNoLongerHits()
        {
            CanvasButtonLayer layer = NewLayer();
            var registration = layer.Register(new SquareProvider("command", new Rectangle(0, 0, 20, 20), []));
            registration.Dispose();
            Assert.IsNull(layer.ButtonAt(5, 5));
        }

        [TestMethod]
        public void PressOffButtonsPassesThrough()
        {
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("b", new Rectangle(0, 0, 20, 20), []));

            Assert.IsFalse(layer.OnPress(new CanvasButtonPress(50, 50, MouseButtons.Left)));
            Assert.IsFalse(layer.ShouldSwallowMove());
            Assert.IsFalse(layer.OnRelease());
            Assert.IsFalse(layer.ShouldSwallowClick());
        }

        [TestMethod]
        public void FastDoubleClickOnAButtonThatEndedItsCommandIsSwallowed()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            using (layer.Register(new SquareProvider("accept", new Rectangle(0, 0, 20, 20), log)))
            {
                Assert.IsTrue(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left)));
            }

            // The button ended its command: it is gone, but the gesture is still the button's.
            Assert.IsTrue(layer.ShouldSwallowMove());
            Assert.IsTrue(layer.ShouldSwallowClick());
            Assert.IsTrue(layer.OnRelease());

            now += DoubleClickMs - 1;
            Assert.IsTrue(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left)), "second click of the double-click");
            Assert.IsTrue(layer.ShouldSwallowClick(), "the DoubleClick event");
            Assert.IsTrue(layer.OnRelease());
            CollectionAssert.AreEqual(new[] { "accept Left", "accept up" }, log);

            now += DoubleClickMs;
            Assert.IsFalse(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left)), "a later click reaches the annotation");
        }

        [TestMethod]
        public void SecondClickInsideTheWindowDoesNotPressAButtonAgain()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("eye", new Rectangle(0, 0, 20, 20), log));

            layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left));
            layer.OnRelease();
            now += 100;
            Assert.IsTrue(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left)));
            CollectionAssert.AreEqual(new[] { "eye Left", "eye up" }, log);
        }

        [TestMethod]
        public void RepeatPressButtonGetsTheSecondClick()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("proposal", new Rectangle(0, 0, 20, 20), log, repeat: true));

            layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left));
            layer.OnRelease();
            now += 100;
            Assert.IsTrue(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left)));
            layer.OnRelease();
            CollectionAssert.AreEqual(new[] { "proposal Left", "proposal up", "proposal Left", "proposal up" }, log);
        }

        [TestMethod]
        public void RightClickOnAButtonGoesOnlyToTheButton()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("proposal", new Rectangle(0, 0, 20, 20), log));

            Assert.IsTrue(layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Right)));
            CollectionAssert.AreEqual(new[] { "proposal Right" }, log);
        }

        [TestMethod]
        public void PenPointsOnAButtonOrDuringItsGestureAreBlocked()
        {
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("cancel", new Rectangle(0, 0, 20, 20), []));

            Assert.IsTrue(layer.IsScreenPointBlocked(5, 5));
            Assert.IsFalse(layer.IsScreenPointBlocked(50, 50));

            layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left));
            Assert.IsTrue(layer.IsScreenPointBlocked(50, 50), "dragging off a pressed button does not start a stroke");
            layer.OnRelease();
            Assert.IsFalse(layer.IsScreenPointBlocked(50, 50));
        }

        [TestMethod]
        public void HoverQuerySeesTheButtonAClickWouldPress()
        {
            List<string> log = [];
            CanvasButtonLayer layer = NewLayer();
            layer.Register(new SquareProvider("under", new Rectangle(0, 0, 40, 40), log));
            layer.Register(new SquareProvider("over", new Rectangle(0, 0, 10, 10), log));

            CanvasButton? hovered = layer.ButtonAt(5, 5);
            layer.OnPress(new CanvasButtonPress(5, 5, MouseButtons.Left));
            Assert.AreEqual("over", hovered?.Owner);
            CollectionAssert.AreEqual(new[] { "over Left" }, log);
        }

        [TestMethod]
        public void PenInputHelperOnItsOwnHasNoBlock()
        {
            var helper = new PenInputHelper();
            Assert.IsNull(helper.IsScreenPointBlocked);
        }
    }
}
