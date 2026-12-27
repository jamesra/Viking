using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>Finds a cut between two vertices of an outline too bent for one straight line across it.</summary>
    internal static class SplitForkCutSearch
    {
        /// <summary>Area of a ring without a repeated last point.</summary>
        internal static double Area(IReadOnlyList<Vector2> ring) => Math.Abs(Closed(ring).PolygonArea());

        /// <summary>Centroid of a ring without a repeated last point.</summary>
        internal static Vector2 Centroid(IReadOnlyList<Vector2> ring) => Polygon.CalculateCentroid(Closed(ring), ValidateRing: false);

        internal static Vector2[] Closed(IReadOnlyList<Vector2> ring) => [.. ring, ring[0]];

        /// <summary>
        /// Finds the cut between two existing contour vertices whose first side holds <paramref name="share"/> of the area and
        /// lies furthest toward <paramref name="direction"/>.
        /// </summary>
        public static bool TryCut(List<Vector2> ring, double share, Vector2 direction, out int start, out int end)
        {
            int n = ring.Count;
            Vector2[] p = [.. ring];
            Polygon outline = new(Closed(p));
            double total = Area(ring);

            List<(double Error, double Reach, int Start, int End)> cuts = [];
            for (int i = 0; i < n; i++)
            {
                double area = 0, x = 0, y = 0;
                List<(double Error, double Reach, int End)> ends = [];
                for (int step = 2; step <= n - 2; step++)
                {
                    int j = (i + step) % n;
                    Vector2 a = p[(j + n - 1) % n] - p[i], b = p[j] - p[i];
                    double cross = (a.X * b.Y - a.Y * b.X) / 2;
                    area += cross;
                    x += cross * (a.X + b.X) / 3;
                    y += cross * (a.Y + b.Y) / 3;
                    if (area <= 0 || area >= total)
                        continue;
                    ends.Add((Math.Abs(area / total - share), Vector2.Dot(new Vector2(x / area, y / area) + p[i], direction), j));
                }

                foreach ((double error, double reach, int j) in ends.OrderBy(e => e.Error))
                {
                    if (IsInside(p, outline, i, j) == false)
                        continue;
                    cuts.Add((error, reach, i, j));
                    break;
                }
            }

            start = end = -1;
            if (cuts.Count == 0)
                return false;

            //Cuts end on contour vertices, so the area can be matched only to within the step between two of them.  Among the
            //better half in area, the direction decides.
            double tolerance = cuts.Select(c => c.Error).Order().ElementAt(cuts.Count / 2);
            var best = cuts.Where(c => c.Error <= tolerance).MaxBy(c => c.Reach);
            start = best.Start;
            end = best.End;
            return true;
        }

        private static bool IsInside(Vector2[] p, Polygon outline, int i, int j)
        {
            int n = p.Length;
            if (outline.Contains((p[i] + p[j]) / 2.0) == false)
                return false;

            static double Side(Vector2 a, Vector2 b, Vector2 c) => (b.X - a.X) * (c.Y - a.Y) - (b.Y - a.Y) * (c.X - a.X);
            for (int k = 0; k < n; k++)
            {
                int next = (k + 1) % n;
                if (k == i || k == j || next == i || next == j)
                    continue;
                if (Side(p[i], p[j], p[k]) * Side(p[i], p[j], p[next]) <= 0 && Side(p[k], p[next], p[i]) * Side(p[k], p[next], p[j]) <= 0)
                    return false;
            }

            for (int k = 0; k < n; k++)
            {
                if (k != i && k != j && Side(p[i], p[j], p[k]) == 0 && Vector2.Dot(p[k] - p[i], p[k] - p[j]) < 0)
                    return false;
            }

            return true;
        }
    }
}
