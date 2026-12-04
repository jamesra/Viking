using System;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework;
using RoundLineCode;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// <see cref="RoundLineManager.JoinOf"/>: the shader keeps a line's pixel only on its own side of each joint's bisector
    /// (LineVertexShader.fx, ClipJoins), so a translucent polyline blends every pixel once instead of showing darker dots at
    /// its vertices (user, 2026-12-04). This test runs the same clip on the CPU over a grid of points.
    /// </summary>
    [TestClass]
    public class RoundLineJoinTests
    {
        private const float Radius = 1f;

        /// <summary>How many lines of the polyline draw <paramref name="p"/>: inside its round-capped body and kept by its clips.</summary>
        private static int TimesDrawn(RoundLine[] lines, Vector2 p)
        {
            int count = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                RoundLine line = lines[i];
                Vector4 joins = RoundLineManager.JoinOf(i > 0 ? lines[i - 1] : null, line, i + 1 < lines.Length ? lines[i + 1] : null, Radius);

                float cos = (float)Math.Cos(line.Theta), sin = (float)Math.Sin(line.Theta);
                Vector2 d = p - line.P0;
                Vector2 local = new(d.X * cos + d.Y * sin, -d.X * sin + d.Y * cos);

                float along = MathHelper.Clamp(local.X, 0, line.Rho);
                if (Vector2.Distance(local, new Vector2(along, 0)) > Radius)
                    continue;

                float startCut = joins.X * local.X + joins.Y * local.Y;
                float endCut = joins.Z * (local.X - line.Rho) + joins.W * local.Y;
                if (startCut < 0 || endCut > 0)
                    continue;

                count++;
            }

            return count;
        }

        private static RoundLine[] Polyline(params Vector2[] points) =>
            [.. points.Zip(points.Skip(1), (a, b) => new RoundLine(a, b))];

        private static void AssertCoverage(RoundLine[] lines, bool exactlyOnce)
        {
            float minX = lines.Min(l => Math.Min(l.P0.X, l.P1.X)) - 2, maxX = lines.Max(l => Math.Max(l.P0.X, l.P1.X)) + 2;
            float minY = lines.Min(l => Math.Min(l.P0.Y, l.P1.Y)) - 2, maxY = lines.Max(l => Math.Max(l.P0.Y, l.P1.Y)) + 2;
            for (float x = minX; x <= maxX; x += 0.037f)
            {
                for (float y = minY; y <= maxY; y += 0.041f)
                {
                    Vector2 p = new(x, y);
                    bool covered = lines.Any(l => DistanceToSegment(p, l) < Radius - 1e-3f);
                    if (!covered)
                        continue;

                    int drawn = TimesDrawn(lines, p);
                    Assert.IsTrue(drawn >= 1, $"Gap at {p}: covered by a line but drawn by none.");
                    if (exactlyOnce)
                        Assert.AreEqual(1, drawn, $"{p} is blended {drawn} times.");
                }
            }
        }

        private static float DistanceToSegment(Vector2 p, RoundLine l)
        {
            Vector2 d = l.P1 - l.P0;
            float t = d.LengthSquared() == 0 ? 0 : MathHelper.Clamp(Vector2.Dot(p - l.P0, d) / d.LengthSquared(), 0, 1);
            return Vector2.Distance(p, l.P0 + t * d);
        }

        [TestMethod]
        public void GentleCurve_EveryPixelIsDrawnOnce()
        {
            // An arc of short segments, as the eye glyphs are drawn.
            Vector2[] arc = [.. Enumerable.Range(0, 13).Select(i => 20f * new Vector2((float)Math.Cos(i * 0.1), (float)Math.Sin(i * 0.1)))];
            AssertCoverage(Polyline(arc), exactlyOnce: true);
        }

        [TestMethod]
        public void RightAngle_EveryPixelIsDrawnOnce()
        {
            AssertCoverage(Polyline(new Vector2(0, 0), new Vector2(10, 0), new Vector2(10, 10)), exactlyOnce: true);
        }

        [TestMethod]
        public void SharpTurnOrShortSegments_LeaveNoGap()
        {
            AssertCoverage(Polyline(new Vector2(0, 0), new Vector2(10, 0), new Vector2(1, 3)), exactlyOnce: false);
            AssertCoverage(Polyline(new Vector2(0, 0), new Vector2(0.3f, 0), new Vector2(0.4f, 0.3f), new Vector2(5, 1)), exactlyOnce: false);
        }

        [TestMethod]
        public void LoneOrDisjointLines_AreNotClipped()
        {
            RoundLine a = new(new Vector2(0, 0), new Vector2(5, 0));
            RoundLine b = new(new Vector2(6, 0), new Vector2(9, 0));
            Assert.AreEqual(Vector4.Zero, RoundLineManager.JoinOf(null, a, null, Radius));
            Assert.AreEqual(Vector4.Zero, RoundLineManager.JoinOf(null, a, b, Radius));
        }
    }
}
