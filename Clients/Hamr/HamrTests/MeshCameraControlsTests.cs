using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Input;
using System;
using System.IO;
using VikingXNA;

namespace HamrTests
{
    /// <summary>Camera moves checked through a projection built from the camera's own view matrix.</summary>
    [TestClass]
    public class MeshCameraControlsTests
    {
        const float FieldOfView = MathHelper.PiOver2;
        const float StartDistance = 10000;
        /// <summary>Pixels a point may drift from rounding in single precision at these coordinates.</summary>
        const float PixelTolerance = 0.5f;
        static readonly Point View = new(1000, 500);
        static readonly Point Cursor = new(700, 150);

        readonly CameraSettings _settings = new();
        readonly Camera3D _camera = new() { Position = new Vector3(-StartDistance, -3500, 2000), LookAt = Vector3.Zero };
        readonly MeshCameraControls _controls = new() { ViewDistance = StartDistance };

        static MouseState Mouse(Point p, int wheel = 0, bool left = false, bool right = false, bool middle = false) => new(p.X, p.Y, wheel,
            left ? ButtonState.Pressed : ButtonState.Released, middle ? ButtonState.Pressed : ButtonState.Released,
            right ? ButtonState.Pressed : ButtonState.Released, ButtonState.Released, ButtonState.Released);

        void Step(MouseState mouse, float? surface, double seconds = 0.016, params Keys[] keys) =>
            _controls.Update(_camera, View, FieldOfView, _settings, seconds, new KeyboardState(keys), mouse, 1, _ => surface);

        /// <summary>Let the last drag glide to its end: ten seconds, far longer than one lasts.</summary>
        void Settle(double seconds = 0.016)
        {
            for (double t = 0; t < 10; t += seconds)
                Step(Mouse(Cursor), null, seconds);
        }

        void Drag(Point by, bool left = false, bool right = false, bool middle = false, params Keys[] keys)
        {
            Step(Mouse(Cursor), StartDistance, keys: keys);
            Step(Mouse(Cursor, left: left, right: right, middle: middle), StartDistance, keys: keys);
            Step(Mouse(Cursor + by, left: left, right: right, middle: middle), StartDistance, keys: keys);
            Settle();
        }

        Matrix Projection => Matrix.CreatePerspectiveFieldOfView(FieldOfView, View.X / (float)View.Y, 1, 1e6f);

        Vector2 Screen(Vector3 world)
        {
            Vector4 clip = Vector4.Transform(new Vector4(world, 1), _camera.View * Projection);
            return new((clip.X / clip.W + 1) / 2 * View.X, (1 - clip.Y / clip.W) / 2 * View.Y);
        }

        /// <summary>The point <paramref name="distance"/> away under a pixel, from the inverse of the same matrices.</summary>
        Vector3 Under(Point pixel, float distance)
        {
            Vector4 far = Vector4.Transform(new Vector4(2f * pixel.X / View.X - 1, 1 - 2f * pixel.Y / View.Y, 0.5f, 1),
                Matrix.Invert(_camera.View * Projection));
            return _camera.Position + Vector3.Normalize(new Vector3(far.X, far.Y, far.Z) / far.W - _camera.Position) * distance;
        }

        static void AreClose(Vector2 expected, Vector2 actual, string message) =>
            Assert.IsTrue(Vector2.Distance(expected, actual) < PixelTolerance, $"{message}: expected {expected}, was {actual}");

        [TestMethod]
        public void OneNotchCoversTheSetShareAndKeepsTheTargetUnderTheCursor()
        {
            const float surface = 4000;
            Vector3 target = Under(Cursor, surface);
            Step(Mouse(Cursor), surface);
            Step(Mouse(Cursor, wheel: 120), surface);

            Assert.AreEqual(surface * (1 - _settings.ZoomPercentPerNotch / 100), Vector3.Distance(_camera.Position, target), 1);
            AreClose(Cursor.ToVector2(), Screen(target), "zoom target");
        }

        [TestMethod]
        [DataRow(900, 1f, DisplayName = "Never smaller than its normal size")]
        [DataRow(1800, 1.5f, DisplayName = "Grows with a view higher than 1200 pixels: 1800 / 1200")]
        public void TheSliceMenuKeepsItsSizeOnAScaledDisplay(int height, float expected)
        {
            //The same view at 150% has 1.5 times the pixels, so the menu needs 1.5 times as many to look the same.
            Assert.AreEqual(expected, SliceContextMenu.SizeFactorFor(height, 1f), 1e-5f);
            Assert.AreEqual(expected * 1.5f, SliceContextMenu.SizeFactorFor(height * 3 / 2, 1.5f), 1e-5f);
        }

        [TestMethod]
        public void NotchBackUndoesNotchForward()
        {
            const float surface = 4000;
            Vector3 start = _camera.Position;
            Step(Mouse(Cursor), surface);
            Step(Mouse(Cursor, wheel: 120), surface);
            Step(Mouse(Cursor, wheel: 0), surface);
            Assert.AreEqual(0, Vector3.Distance(start, _camera.Position), 1);
        }

        [TestMethod]
        public void ZoomOverEmptySpaceKeepsItsPace()
        {
            Step(Mouse(Cursor), null);
            Vector3 a = _camera.Position;
            Step(Mouse(Cursor, wheel: 120), null);
            Vector3 b = _camera.Position;
            Step(Mouse(Cursor, wheel: 240), null);
            Assert.AreEqual(Vector3.Distance(a, b), Vector3.Distance(b, _camera.Position), 1);
        }

        /// <summary>
        /// The view follows the angles exactly wherever the camera is; far from the origin it used to turn in steps, so the
        /// picture shook and a click missed what it showed.
        /// </summary>
        [DataTestMethod]
        [DataRow(0f)]
        [DataRow(100000f)]
        [DataRow(250000f)]
        public void TheViewTurnsSmoothlyFarFromTheOrigin(float away)
        {
            _camera.Position = new Vector3(away, away, away / 5);
            const float distance = 50000;
            for (int step = 0; step < 50; step++)
            {
                _camera.Yaw = 0.3 + (step * 0.0004);
                _camera.Pitch = 1.7;
                Vector3 seen = _camera.Position + (MeshCameraControls.RayThrough(_camera, View, MathF.Tan(FieldOfView / 2), Cursor.ToVector2()) * distance);
                AreClose(Cursor.ToVector2(), Screen(seen), $"step {step}");
            }
        }

        /// <summary>A key held toward a surface slows down as it comes close, instead of flying through at the starting pace.</summary>
        [TestMethod]
        public void HeldKeySlowsDownNearTheMesh()
        {
            Vector3 forward = Vector3.Normalize(-_camera.Position);
            float travelled = 0;
            Vector3 start = _camera.Position;
            for (int frame = 0; frame < 600; frame++) //About ten seconds.
            {
                _controls.Update(_camera, View, FieldOfView, _settings, 0.016, new KeyboardState(Keys.W), Mouse(Cursor), 1, _ => StartDistance - travelled);
                travelled = Vector3.Dot(_camera.Position - start, forward);
            }

            Assert.IsTrue(travelled > StartDistance / 2, $"it does approach: {travelled}");
            Assert.IsTrue(travelled < StartDistance, $"it stops short of the surface: {travelled}");
        }

        [TestMethod]
        public void ReverseWheelMovesAway()
        {
            _settings.ReverseWheel = true;
            Vector3 target = Under(Cursor, 4000);
            Step(Mouse(Cursor), 4000);
            Step(Mouse(Cursor, wheel: 120), 4000);
            Assert.IsTrue(Vector3.Distance(_camera.Position, target) > 4000);
        }

        [TestMethod]
        [DataRow(true, DisplayName = "Middle drag")]
        [DataRow(false, DisplayName = "Right drag")]
        public void PannedPointStaysUnderTheCursor(bool middle)
        {
            Point dragged = new(620, 180);
            Vector3 grabbed = Under(Cursor, StartDistance);
            Drag(dragged - Cursor, right: !middle, middle: middle);
            AreClose(dragged.ToVector2(), Screen(grabbed), "grabbed point");
        }

        /// <summary>A click selects or opens the menu; without a drag it must not move the view.</summary>
        [TestMethod]
        public void AClickOfAnyButtonLeavesTheCameraAlone()
        {
            Matrix start = _camera.View;
            Drag(Point.Zero, left: true);
            Drag(Point.Zero, middle: true);
            Drag(Point.Zero, right: true);
            Assert.AreEqual(start, _camera.View);
        }

        /// <summary>The turn is about the middle of the view, at the depth last pointed at, and follows the drag.</summary>
        [TestMethod]
        public void ATurnKeepsTheMiddleInPlaceAndFollowsTheDrag()
        {
            Point centre = new(View.X / 2, View.Y / 2);
            Vector3 pivot = Under(centre, StartDistance);
            Vector3 nearer = Vector3.Lerp(pivot, _camera.Position, 0.2f);
            Vector2 before = Screen(nearer);
            Drag(new Point(30, 10), left: true);

            AreClose(centre.ToVector2(), Screen(pivot), "pivot");
            Assert.AreEqual(StartDistance, Vector3.Distance(_camera.Position, pivot), 1);
            Assert.IsTrue(Screen(nearer).X > before.X && Screen(nearer).Y > before.Y, "the near side follows the cursor");
        }

        /// <summary>A drag down the whole view is one full turn: it passes straight up and down and ends where it began.</summary>
        [TestMethod]
        [DataRow(true, DisplayName = "Down")]
        [DataRow(false, DisplayName = "Across")]
        public void ADragOfTheViewHeightIsAFullTurnInAnyDirection(bool down)
        {
            const int steps = 50;
            int pixels = View.Y / steps;
            Vector3 position = _camera.Position;
            _camera.GetAxes(out _, out Vector3 up, out Vector3 forward);
            float furthest = 0;
            Step(Mouse(Cursor), StartDistance);
            Step(Mouse(Cursor, left: true), StartDistance);
            for (int i = 1; i <= steps; i++)
            {
                _camera.GetAxes(out _, out _, out Vector3 before);
                Step(Mouse(down ? new Point(Cursor.X, Cursor.Y + (i * pixels)) : new Point(Cursor.X + (i * pixels), Cursor.Y), left: true), StartDistance);
                _camera.GetAxes(out _, out _, out Vector3 after);
                Assert.IsTrue(Vector3.Dot(before, after) > 0.9f, $"no jump at step {i}");
                furthest = MathF.Max(furthest, Vector3.Distance(position, _camera.Position));
            }
            Settle();

            _camera.GetAxes(out _, out Vector3 upAfter, out Vector3 forwardAfter);
            Assert.AreEqual(1, Vector3.Dot(forward, forwardAfter), 1e-4);
            Assert.AreEqual(1, Vector3.Dot(up, upAfter), 1e-4);
            Assert.AreEqual(2 * StartDistance, furthest, StartDistance / 20, "it went round the far side");
        }

        /// <summary>A turn in many small steps is as far as one large step, and goes on for a moment after the last one.</summary>
        [TestMethod]
        public void ATurnGlidesToTheSameEndAtAnyFrameRate()
        {
            Vector3 start = _camera.Position;
            Vector3 End(double seconds)
            {
                _camera.Position = start;
                _camera.LookAt = Vector3.Zero;
                _camera.Roll = 0;
                Step(Mouse(Cursor), StartDistance, seconds);
                Step(Mouse(Cursor, left: true), StartDistance, seconds);
                Step(Mouse(new Point(Cursor.X + 60, Cursor.Y), left: true), StartDistance, seconds);
                Vector3 released = _camera.Position;
                Settle(seconds);
                Assert.IsTrue(Vector3.Distance(released, _camera.Position) > 1, "it glides");
                return _camera.Position;
            }

            Assert.AreEqual(0, Vector3.Distance(End(1 / 60.0), End(1 / 25.0)), 5);
        }

        [TestMethod]
        [DataRow(Keys.LeftShift, DisplayName = "Shift rolls")]
        [DataRow(Keys.LeftControl, DisplayName = "Ctrl only tips")]
        [DataRow(Keys.LeftAlt, DisplayName = "Alt only turns left and right")]
        public void AHeldKeyLimitsTheTurnToOneAxis(Keys key)
        {
            _camera.GetAxes(out Vector3 across, out Vector3 up, out Vector3 forward);
            Drag(new Point(40, 25), left: true, keys: key);
            _camera.GetAxes(out Vector3 across2, out Vector3 up2, out Vector3 forward2);

            float[] kept = [Vector3.Dot(across, across2), Vector3.Dot(up, up2), Vector3.Dot(forward, forward2)];
            int axis = key == Keys.LeftShift ? 2 : key == Keys.LeftControl ? 0 : 1;
            for (int i = 0; i < kept.Length; i++)
                Assert.AreEqual(i == axis, kept[i] > 0.9999f, $"axis {i}: {kept[i]}");
        }

        /// <summary>The picture and the ray through a pixel must agree however the camera is rolled, or clicks miss.</summary>
        [TestMethod]
        public void ARolledViewStillPicksWhatItShows()
        {
            _camera.Roll = 0.7;
            Vector3 seen = _camera.Position + (MeshCameraControls.RayThrough(_camera, View, MathF.Tan(FieldOfView / 2), Cursor.ToVector2()) * StartDistance);
            AreClose(Cursor.ToVector2(), Screen(seen), "ray");
        }

        [TestMethod]
        public void FramingStopsAGlide()
        {
            Step(Mouse(Cursor), StartDistance);
            Step(Mouse(Cursor, left: true), StartDistance);
            Step(Mouse(new Point(Cursor.X + 60, Cursor.Y), left: true), StartDistance);
            _controls.Framed(StartDistance);
            Matrix framed = _camera.View;
            Settle();
            Assert.AreEqual(framed, _camera.View);
        }

        /// <summary>Press P over the mesh, as SBFSEM-pytools does, and release it.</summary>
        void PressP(float? surface)
        {
            Step(Mouse(Cursor), surface, keys: Keys.P);
            Step(Mouse(Cursor), surface);
        }

        /// <summary>After P, a turn keeps the point under the cursor in place, not the middle of the view.</summary>
        [TestMethod]
        public void ATurnPivotsAboutThePointSetWithP()
        {
            const float surface = StartDistance / 2;
            Vector3 point = Under(Cursor, surface);
            PressP(surface);
            Assert.IsTrue(_controls.PivotSet);

            Drag(new Point(30, 10), left: true);
            AreClose(Cursor.ToVector2(), Screen(point), "set point");
            Assert.AreEqual(surface, Vector3.Distance(_camera.Position, point), 1);
            Assert.IsTrue(_controls.PivotSet, "a turn keeps the point");

            Step(Mouse(Cursor), null, keys: Keys.Right);
            AreClose(Cursor.ToVector2(), Screen(point), "an arrow key turns about it too");
        }

        [TestMethod]
        public void PEscOrFramingLetsTheSetPointGo()
        {
            PressP(StartDistance);
            PressP(StartDistance);
            Assert.IsFalse(_controls.PivotSet, "P again");

            PressP(StartDistance);
            Step(Mouse(Cursor), StartDistance, keys: Keys.Escape);
            Assert.IsFalse(_controls.PivotSet, "Esc");

            PressP(StartDistance);
            _controls.Framed(StartDistance);
            Assert.IsFalse(_controls.PivotSet, "framed");

            PressP(null);
            Assert.IsFalse(_controls.PivotSet, "no mesh under the cursor");
        }

        /// <summary>The set point lets go when it leaves the view, or the view moves PivotZoomOut (4) times as far from it.</summary>
        [TestMethod]
        [DataRow(false, DisplayName = "Out of view")]
        [DataRow(true, DisplayName = "Zoomed out")]
        public void TheSetPointLetsGoWhenItIsLostFromView(bool zoomOut)
        {
            PressP(StartDistance);
            _camera.GetAxes(out Vector3 across, out _, out Vector3 forward);
            Vector3 point = Under(Cursor, StartDistance);
            float depth = Vector3.Dot(point - _camera.Position, forward);

            //Just short of the limit it holds; just past it, it lets go.
            Vector3 start = _camera.Position;
            Vector3 Away(float share) => zoomOut ? -forward * depth * (4 * share - 1) : across * (Vector3.Dot(point - start, across) +(depth * MathF.Tan(FieldOfView / 2) * View.X / View.Y * share));
            _camera.Position = start + Away(0.99f);
            Step(Mouse(Cursor), null);
            Assert.IsTrue(_controls.PivotSet, "inside the limit");
            _camera.Position = start + Away(1.01f);
            Step(Mouse(Cursor), null);
            Assert.IsFalse(_controls.PivotSet, "past the limit");
        }

        [TestMethod]
        public void KeysMoveByViewDistancePerSecondAndShiftMultiplies()
        {
            Vector3 start = _camera.Position;
            Step(Mouse(Cursor), null, 0.1, Keys.W);
            float plain = Vector3.Distance(start, _camera.Position);
            Assert.AreEqual(StartDistance * _settings.KeySpeed * 0.1, plain, 1);
            Assert.IsTrue(_camera.Position.Length() < start.Length(), "W moves toward what is ahead");

            start = _camera.Position;
            Step(Mouse(Cursor), null, 0.1, Keys.W, Keys.LeftShift);
            Assert.AreEqual(plain * _settings.ShiftMultiplier, Vector3.Distance(start, _camera.Position), 1);
        }

        [TestMethod]
        public void SettingsSurviveASaveAndADamagedFileGivesDefaults()
        {
            string path = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N"), "Hamr.json");
            try
            {
                new HamrSettings { Camera = { PanSpeed = 2.5, ReverseWheel = true } }.Save(path);
                HamrSettings read = HamrSettings.Load(path);
                Assert.AreEqual(2.5, read.Camera.PanSpeed);
                Assert.IsTrue(read.Camera.ReverseWheel);

                File.WriteAllText(path, "{ not json");
                Assert.AreEqual(new CameraSettings().PanSpeed, HamrSettings.Load(path).Camera.PanSpeed);
            }
            finally
            {
                Directory.Delete(Path.GetDirectoryName(path), recursive: true);
            }
        }
    }
}
