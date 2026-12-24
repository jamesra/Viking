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
            _controls.Update(_camera, View, FieldOfView, _settings, seconds, new KeyboardState(keys), mouse, _ => surface);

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
                _controls.Update(_camera, View, FieldOfView, _settings, 0.016, new KeyboardState(Keys.W), Mouse(Cursor), _ => StartDistance - travelled);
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
        public void PannedPointStaysUnderTheCursor()
        {
            Point centre = new(View.X / 2, View.Y / 2), dragged = new(620, 180);
            Vector3 grabbed = Under(centre, 4000);
            Step(Mouse(centre), 4000);
            Step(Mouse(centre, middle: true), 4000);
            Step(Mouse(dragged, middle: true), 4000);
            AreClose(dragged.ToVector2(), Screen(grabbed), "grabbed point");
        }

        /// <summary>The left button only selects, and pressing the middle one starts a drag; neither may move the view by itself.</summary>
        [TestMethod]
        public void ALeftDragAndAMiddleClickLeaveTheCameraAlone()
        {
            Matrix start = _camera.View;
            Step(Mouse(Cursor), 4000);
            Step(Mouse(Cursor, left: true), 4000);
            Step(Mouse(new Point(620, 180), left: true), 4000);
            Step(Mouse(Cursor), 4000);
            Step(Mouse(Cursor, middle: true), 4000);
            Step(Mouse(Cursor), 4000);
            Assert.AreEqual(start, _camera.View);
        }

        [TestMethod]
        public void OrbitKeepsThePivotInPlaceAndFollowsTheDrag()
        {
            const float surface = 4000;
            Vector3 pivot = Under(Cursor, surface);
            //A point in front of the pivot must follow the drag to the right.
            Vector3 nearer = Vector3.Lerp(pivot, _camera.Position, 0.2f);
            Step(Mouse(Cursor), surface);
            Step(Mouse(Cursor, right: true), surface);
            float before = Screen(nearer).X;
            Step(Mouse(new Point(Cursor.X + 30, Cursor.Y + 10), right: true), surface);

            AreClose(Cursor.ToVector2(), Screen(pivot), "pivot");
            Assert.AreEqual(surface, Vector3.Distance(_camera.Position, pivot), 1);
            Assert.IsTrue(Screen(nearer).X > before, "the near side follows the cursor");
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
