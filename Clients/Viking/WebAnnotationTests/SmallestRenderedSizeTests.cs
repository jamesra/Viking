using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework.Graphics;
using VikingXNAGraphics;

namespace WebAnnotationTests
{
    /// <summary>
    /// Smallest Rendered Size is in on-screen pixels for circles, as for polygons (D-SmallestRenderedSizeUnit,
    /// James, 2026-12-18): a circle hides when its diameter divided by the camera downsample is under the setting.
    /// </summary>
    [TestClass]
    public class SmallestRenderedSizeTests
    {
        private Func<double> savedAccessor;

        [TestInitialize]
        public void SaveAccessor() => savedAccessor = CircleView.SmallestRenderedSizeAccessor;

        [TestCleanup]
        public void RestoreAccessor() => CircleView.SmallestRenderedSizeAccessor = savedAccessor;

        private static VikingXNA.Scene SceneAt(double downsample)
        {
            var camera = new VikingXNA.Camera { LookAt = new Microsoft.Xna.Framework.Vector2(0, 0), Downsample = downsample };
            return new VikingXNA.Scene(new Viewport(0, 0, 1000, 1000), camera);
        }

        [DataTestMethod]
        [DataRow(1.0, 3.0, false)]   // 6 px across at full resolution: under 8
        [DataRow(1.0, 4.0, true)]    // 8 px across
        [DataRow(4.0, 12.0, false)]  // 24 volume px / 4 = 6 px on screen
        [DataRow(4.0, 16.0, true)]   // 32 / 4 = 8 px on screen
        public void CircleHidesBelowTheOnScreenDiameter(double downsample, double radius, bool visible)
        {
            CircleView.SmallestRenderedSizeAccessor = () => 8.0;
            Assert.AreEqual(visible, CircleView.IsCircleVisible(radius, new Geometry.Vector2(0, 0), SceneAt(downsample)));
        }
    }
}
