using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace GeometryTests
{
    /// <summary>
    /// Closed curves whose control points sit a little over <see cref="Tolerance.Epsilon"/> apart (traced auto-segmentation
    /// rings) fit without losing the closing point or a control point: they raised "First and last point should be
    /// identical in closed curve" in Viking (user, 2026-12-04). <see cref="CatmullRom.MinClosedControlPointSpacing"/>.
    /// </summary>
    [TestClass]
    public class ClosedCurveNearDuplicateTests
    {
        private sealed class ThrowOnAssert : TraceListener
        {
            public override void Fail(string message, string detail) => throw new InvalidOperationException(message);
            public override void Write(string message) { }
            public override void WriteLine(string message) { }
        }

        private TraceListener[] savedListeners = [];

        [TestInitialize]
        public void ThrowOnDebugAssert()
        {
            savedListeners = [.. Trace.Listeners.Cast<TraceListener>()];
            Trace.Listeners.Clear();
            Trace.Listeners.Add(new ThrowOnAssert());
        }

        [TestCleanup]
        public void RestoreListeners()
        {
            Trace.Listeners.Clear();
            Trace.Listeners.AddRange(savedListeners);
        }

        /// <summary>One of the rings that failed before the fix: its last point is 1.3 thousandths of a pixel from its first.</summary>
        [TestMethod]
        public void LastPointJustShortOfFirst_StaysClosed()
        {
            Vector2[] ring =
            [
                new(101182.86151843279, 100000), new(100000, 101035), new(98625, 100000),
                new(100000, 98672.9804874272), new(101182.86464273297, 100000),
            ];

            Vector2[] curve = ring.CalculateCurvePoints(5, true);

            Assert.IsTrue(curve.First() == curve.Last(), "The curve is closed.");
        }

        [TestMethod]
        public void RingsWithNearDuplicatePoints_FitWithoutAsserts()
        {
            Random random = new(1);
            for (int n = 0; n < 5000; n++)
            {
                int count = random.Next(3, 12);
                double scale = Math.Pow(10, random.Next(0, 6));
                List<Vector2> points = [];
                for (int i = 0; i < count; i++)
                {
                    double angle = i * 2 * Math.PI / count;
                    double radius = scale * (0.5 + random.NextDouble());
                    Vector2 p = new(1e5 + radius * Math.Cos(angle), 1e5 + radius * Math.Sin(angle));
                    if (random.Next(4) == 0)
                        p = new Vector2(Math.Round(p.X), Math.Round(p.Y));

                    points.Add(p);
                    if (random.Next(6) == 0)
                        points.Add(new Vector2(p.X + (0.5 + 20 * random.NextDouble()) * Tolerance.Epsilon, p.Y));
                }

                switch (random.Next(3))
                {
                    case 1: points.Add(points[0]); break;
                    case 2: points.Add(new Vector2(points[0].X + (0.5 + 20 * random.NextDouble()) * Tolerance.Epsilon, points[0].Y)); break;
                }

                // As CurveViewControlPoints passes them: without a closing point equal to the first.
                Vector2[] controlPoints = [.. points];
                while (controlPoints.Length > 1 && controlPoints[0] == controlPoints[controlPoints.Length - 1])
                    controlPoints = [.. controlPoints.Take(controlPoints.Length - 1)];

                try
                {
                    controlPoints.CalculateCurvePoints(5, true);
                }
                catch (InvalidOperationException e)
                {
                    Assert.Fail($"{e.Message}: " + string.Join(" ", points.Select(p => $"({p.X:R},{p.Y:R})")));
                }
            }
        }
    }
}
