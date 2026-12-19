using System.Collections.ObjectModel;
using System.Collections.Generic;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using VikingXNAGraphics;
using GeoVector2 = Geometry.Vector2;

namespace WebAnnotationTests
{
    /// <summary>
    /// <see cref="PointSetView"/> keeps one circle per point: it follows the bound collection, recolours in place and
    /// copes with no points. Label paths need a font and are not covered.
    /// </summary>
    [TestClass]
    public class PointSetViewTests
    {
        [TestMethod]
        public void ChangingTheCollectionRebuildsTheCircles()
        {
            var points = new ObservableCollection<GeoVector2> { new GeoVector2(1, 2) };
            var view = new PointSetView { Points = points };
            Assert.AreEqual(1, view.PointViews.Length);

            points.Add(new GeoVector2(3, 4));
            Assert.AreEqual(2, view.PointViews.Length);
            Assert.AreEqual(new GeoVector2(3, 4), view.PointViews[1].Circle.Center);
        }

        [TestMethod]
        public void ReplacingThePointsStopsFollowingTheOldCollection()
        {
            var first = new ObservableCollection<GeoVector2> { new GeoVector2(1, 2) };
            var second = new ObservableCollection<GeoVector2> { new GeoVector2(5, 6), new GeoVector2(7, 8) };
            var view = new PointSetView { Points = first };
            view.Points = second;
            Assert.AreEqual(2, view.PointViews.Length);

            var circles = view.PointViews;
            first.Add(new GeoVector2(9, 9));
            Assert.AreSame(circles, view.PointViews, "the old collection no longer drives the view");

            second.RemoveAt(1);
            Assert.AreEqual(1, view.PointViews.Length);
        }

        [TestMethod]
        public void ColorAndAlphaRecolourTheExistingCircles()
        {
            var view = new PointSetView(Color.Red, 2.0) { Points = new List<GeoVector2> { new GeoVector2(1, 1), new GeoVector2(2, 2) } };
            var circles = view.PointViews;

            view.Color = Color.Blue;
            Assert.AreSame(circles, view.PointViews, "same count: recoloured in place");
            Assert.IsTrue(circles.All(c => c.Color == Color.Blue));

            view.Alpha = 0.5f;
            Assert.AreSame(circles, view.PointViews);
            Assert.AreEqual(view.Color, circles[0].Color);
            Assert.AreEqual(0.5f, view.Alpha, 0.01f);
        }

        [TestMethod]
        public void ColorChangeRebuildsWhenTheCirclesNoLongerMatchThePoints()
        {
            var points = new List<GeoVector2> { new GeoVector2(1, 1) };
            var view = new PointSetView { Points = points };
            points.Add(new GeoVector2(2, 2)); // a plain list does not notify
            Assert.AreEqual(1, view.PointViews.Length);

            view.Color = Color.Green;
            Assert.AreEqual(2, view.PointViews.Length);
            Assert.AreEqual(Color.Green, view.PointViews[1].Color);
        }

        [TestMethod]
        public void NullPointsClearTheViewsAndEmptyPointsGiveNoCircles()
        {
            var view = new PointSetView { Points = new List<GeoVector2> { new GeoVector2(1, 1) } };
            view.Points = null;
            Assert.AreEqual(0, view.PointViews.Length);

            view.Points = new List<GeoVector2>();
            Assert.AreEqual(0, view.PointViews.Length);
        }

        [TestMethod]
        public void BorderedCirclesAreRingsAndCarryTheRadius()
        {
            var view = new PointSetView(3.0) { UseBorderedCircles = true, Points = new List<GeoVector2> { new GeoVector2(1, 1) } };
            Assert.IsInstanceOfType(view.PointViews[0], typeof(RingCircleView));
            Assert.AreEqual(3.0, view.PointViews[0].Circle.Radius, 1e-12);
        }
    }
}
