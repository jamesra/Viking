using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using System;
using System.Collections.Generic;

namespace HamrTests
{
    /// <summary>The framing camera is checked by projecting the points through a view built from the camera it returns.</summary>
    [TestClass]
    public class CameraFitTests
    {
        const float FieldOfView = MathHelper.PiOver4;
        const int Seed = 20261223;
        const int PointCount = 500;
        /// <summary>Cloud size and offset, nm: a cell is tens of micrometres, far from the volume origin.</summary>
        const float CloudSize = 60000f, CloudOffset = 250000f;
        static readonly Vector3 Direction = Vector3.Normalize(new Vector3(-1f, -0.35f, 0.2f));

        /// <summary>
        /// Slack on a normalised screen coordinate (-1 to 1) from single precision: a few dozen machine epsilons
        /// (2^-23 each, 64) times the ratio of coordinate to view distance, which stays below ten for these clouds.
        /// </summary>
        static readonly float NdcTolerance = 640f * (MathF.BitIncrement(1f) - 1f);

        static readonly (int Width, int Height)[] Windows = [(1600, 400), (800, 800), (300, 1200)];

        static List<Vector3> Cloud(int seed, Vector3 scale)
        {
            var random = new Random(seed);
            var points = new List<Vector3>(PointCount);
            for (int i = 0; i < PointCount; i++)
                points.Add(new Vector3(CloudOffset + CloudSize * scale.X * (float)random.NextDouble(),
                    -CloudOffset + CloudSize * scale.Y * (float)random.NextDouble(),
                    CloudSize * scale.Z * (float)random.NextDouble() - 3000f));
            return points;
        }

        static float Aspect((int Width, int Height) window) => window.Width / (float)window.Height;

        static (Vector3 Position, Vector3 LookAt, float Distance) Frame(IEnumerable<Vector3> points, (int, int) window, float margin)
        {
            var fit = new CameraFit(Direction, FieldOfView, Aspect(window));
            foreach (Vector3 p in points)
                fit.Add(p);
            Assert.IsTrue(fit.TrySolve(margin, 100f, out Vector3 position, out Vector3 lookAt, out float distance, out _));
            return (position, lookAt, distance);
        }

        /// <summary>Normalised screen coordinates and depth sign of each point, as the scene camera would show them.</summary>
        static List<Vector4> Project(IEnumerable<Vector3> points, Vector3 position, Vector3 lookAt, (int, int) window)
        {
            //Same up vector the scene camera uses.
            Matrix view = Matrix.CreateTranslation(-position) * Matrix.CreateLookAt(Vector3.Zero, lookAt - position, Vector3.UnitZ);
            Matrix projection = Matrix.CreatePerspectiveFieldOfView(FieldOfView, Aspect(window), 1f, 1e8f);
            var result = new List<Vector4>();
            foreach (Vector3 p in points)
            {
                Vector4 clip = Vector4.Transform(new Vector4(p, 1f), view * projection);
                result.Add(new Vector4(clip.X / clip.W, clip.Y / clip.W, clip.W, 0));
            }
            return result;
        }

        static void AssertFramed(List<Vector3> points, (int, int) window, bool invertZ, float margin, bool touches)
        {
            if (invertZ)
                points = points.ConvertAll(p => new Vector3(p.X, p.Y, -p.Z));
            var (position, lookAt, _) = Frame(points, window, margin);
            List<Vector4> screen = Project(points, position, lookAt, window);

            float maxX = float.MinValue, minX = float.MaxValue, maxY = float.MinValue, minY = float.MaxValue;
            foreach (Vector4 s in screen)
            {
                Assert.IsTrue(s.Z > 0, "in front of the camera");
                Assert.IsTrue(Math.Abs(s.X) <= 1f + NdcTolerance && Math.Abs(s.Y) <= 1f + NdcTolerance,
                    $"inside the view: {s.X}, {s.Y} in {window}");
                maxX = Math.Max(maxX, s.X); minX = Math.Min(minX, s.X);
                maxY = Math.Max(maxY, s.Y); minY = Math.Min(minY, s.Y);
            }

            if (!touches)
                return;
            bool horizontal = Math.Abs(maxX - 1f) <= NdcTolerance && Math.Abs(minX + 1f) <= NdcTolerance;
            bool vertical = Math.Abs(maxY - 1f) <= NdcTolerance && Math.Abs(minY + 1f) <= NdcTolerance;
            Assert.IsTrue(horizontal || vertical,
                $"two opposite edges touched in {window}: x {minX}..{maxX}, y {minY}..{maxY}");
        }

        [TestMethod]
        public void EveryPointIsInsideAndTheLimitingAxisTouchesBothEdges()
        {
            foreach (var window in Windows)
                for (int seed = 0; seed < 5; seed++)
                    AssertFramed(Cloud(Seed + seed, new Vector3(1f, 0.5f + seed * 0.3f, 0.2f + seed * 0.4f)), window, false, 1f, true);
        }

        [TestMethod]
        public void InvertedZIsFramedToo()
        {
            foreach (var window in Windows)
                AssertFramed(Cloud(Seed, new Vector3(1f, 0.7f, 0.4f)), window, true, 1f, true);
        }

        [TestMethod]
        public void AMarginKeepsEveryPointInsideWithoutTouching()
        {
            var points = Cloud(Seed, Vector3.One);
            foreach (var window in Windows)
            {
                AssertFramed(points, window, false, 1.05f, false);
                var (position, lookAt, _) = Frame(points, window, 1.05f);
                foreach (Vector4 s in Project(points, position, lookAt, window))
                    Assert.IsTrue(Math.Abs(s.X) < 1f && Math.Abs(s.Y) < 1f);
            }
        }

        [TestMethod]
        public void ADistanceIsFromTheCameraToTheLookAtPointOnTheViewingDirection()
        {
            var (position, lookAt, distance) = Frame(Cloud(Seed, Vector3.One), (800, 800), 1.05f);
            Assert.AreEqual(distance, Vector3.Distance(position, lookAt), distance * 1e-5f);
            Vector3 along = Vector3.Normalize(position - lookAt);
            Assert.IsTrue(Vector3.Distance(along, Direction) < 1e-4f);
        }

        [TestMethod]
        public void OnePointAndAFlatCloudGiveAFiniteCamera()
        {
            foreach (var window in Windows)
            {
                var single = Frame([new Vector3(1000, 2000, 3000)], window, 1.05f);
                Assert.IsTrue(float.IsFinite(single.Distance) && single.Distance >= 100f);
                Assert.IsTrue(Vector3.Distance(single.LookAt, new Vector3(1000, 2000, 3000)) < 1f);

                var flat = Cloud(Seed, new Vector3(1f, 1f, 0f));
                AssertFramed(flat, window, false, 1f, true);
            }
        }

        [TestMethod]
        public void NothingAddedGivesNoCamera()
        {
            var fit = new CameraFit(Direction, FieldOfView, 1f);
            fit.Add(new Vector3(float.NaN, 0, 0));
            Assert.IsFalse(fit.TrySolve(1f, 100f, out _, out _, out _, out _));
        }
    }
}
