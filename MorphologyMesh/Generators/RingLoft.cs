using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// Joins two closed outlines with a band of triangles.  Used for a pair of circles and for the tubes of a split fork.
    /// Both outlines run counter-clockwise, and each triangle then runs counter-clockwise seen from outside the band.
    /// </summary>
    internal static class RingLoft
    {
        /// <summary>Triangles a band should not pass through, with their bounds, so that most are ruled out without a test.</summary>
        public sealed class Obstacles
        {
            private readonly Vector3[][] _faces;
            private readonly Vector3[] _min, _max;

            public Obstacles(IEnumerable<Vector3[]> faces)
            {
                _faces = [.. faces];
                _min = [.. _faces.Select(f => Min(f[0], f[1], f[2]))];
                _max = [.. _faces.Select(f => Max(f[0], f[1], f[2]))];
            }

            /// <summary>True when the triangle passes through one of these.  Touching at a shared point or edge does not count.</summary>
            public bool Meet(Vector3 a, Vector3 b, Vector3 c)
            {
                Vector3 min = Min(a, b, c), max = Max(a, b, c);
                for (int i = 0; i < _faces.Length; i++)
                {
                    if (_max[i].X <= min.X || _min[i].X >= max.X || _max[i].Y <= min.Y || _min[i].Y >= max.Y || _max[i].Z < min.Z || _min[i].Z > max.Z)
                        continue;
                    Vector3[] f = _faces[i];
                    if (Pierces(a, b, f[0], f[1], f[2]) || Pierces(b, c, f[0], f[1], f[2]) || Pierces(c, a, f[0], f[1], f[2])
                        || Pierces(f[0], f[1], a, b, c) || Pierces(f[1], f[2], a, b, c) || Pierces(f[2], f[0], a, b, c))
                        return true;
                }

                return false;
            }

            private static Vector3 Min(Vector3 a, Vector3 b, Vector3 c) => new(Math.Min(a.X, Math.Min(b.X, c.X)), Math.Min(a.Y, Math.Min(b.Y, c.Y)), Math.Min(a.Z, Math.Min(b.Z, c.Z)));

            private static Vector3 Max(Vector3 a, Vector3 b, Vector3 c) => new(Math.Max(a.X, Math.Max(b.X, c.X)), Math.Max(a.Y, Math.Max(b.Y, c.Y)), Math.Max(a.Z, Math.Max(b.Z, c.Z)));
        }

        /// <summary>
        /// The band of triangles between two closed rings.  The rings are matched after moving them to one centre and one size, so
        /// the match depends on the outlines and not on how far apart they lie.  Outlines of very different shape that lie over
        /// each other can fold that way; when the band cuts through itself, matching them where they lie is tried too.
        /// Triangles that pass through <paramref name="others"/> are taken only when nothing else closes the band.
        /// </summary>
        public static List<(bool OnUpper, int Index)[]> Band(Vector3[] upper, Vector3[] lower, Obstacles others = null)
        {
            List<(bool OnUpper, int Index)[]> band = Match(Normalize(upper), Normalize(lower));
            int folds = Folds(band);
            if (folds == 0)
                return band;

            List<(bool OnUpper, int Index)[]> inPlace = Match([.. upper.Select(p => p.XY())], [.. lower.Select(p => p.XY())]);
            return Folds(inPlace) < folds ? inPlace : band;

            //Avoiding the obstacles means testing every possible triangle, so it is done only for a band that meets one.
            List<(bool OnUpper, int Index)[]> Match(Vector2[] u, Vector2[] l)
            {
                List<(bool OnUpper, int Index)[]> shortest = Shortest(u, l, null);
                return others is null || shortest.All(t => others.Meet(At(t[0]), At(t[1]), At(t[2])) == false)
                    ? shortest
                    : Shortest(u, l, (a, b, c) => others.Meet(At(a), At(b), At(c)));
            }

            Vector3 At((bool OnUpper, int Index) corner) => corner.OnUpper ? upper[corner.Index] : lower[corner.Index];

            int Folds(List<(bool OnUpper, int Index)[]> triangles)
            {
                //A band that goes round one whole ring at a single point of the other uses the edge at that point twice.
                bool closes = triangles.Select(t => t.GroupBy(c => c.OnUpper).Single(g => g.Count() == 1).Single())
                    .GroupBy(c => c).All(g => g.Count() < (g.Key.OnUpper ? lower : upper).Length);
                if (closes == false)
                    return int.MaxValue;

                Obstacles itself = new(triangles.Select(t => t.Select(At).ToArray()));
                return triangles.Count(t => itself.Meet(At(t[0]), At(t[1]), At(t[2])));
            }
        }

        /// <summary>
        /// The closed band whose cross edges, measured between <paramref name="u"/> and <paramref name="l"/>, are shortest in total
        /// (Fuchs, Kedem and Uselton 1977): every start on the lower ring is tried, each by dynamic programming.
        /// </summary>
        private static List<(bool OnUpper, int Index)[]> Shortest(Vector2[] u, Vector2[] l,
            Func<(bool, int), (bool, int), (bool, int), bool> avoid)
        {
            int n = u.Length, m = l.Length;
            double[,] distance = new double[n, m], stepUpper = new double[n, m], stepLower = new double[n, m];
            double longest = 0;
            for (int i = 0; i < n; i++)
                for (int j = 0; j < m; j++)
                    longest = Math.Max(longest, distance[i, j] = Vector2.Distance(u[i], l[j]));

            //More than any band without an avoided triangle can cost.
            double detour = longest * (n + m);
            for (int i = 0; i < n && avoid is not null; i++)
                for (int j = 0; j < m; j++)
                {
                    stepUpper[i, j] = avoid((true, (i + n - 1) % n), (true, i), (false, j)) ? detour : 0;
                    stepLower[i, j] = avoid((false, (j + m - 1) % m), (false, j), (true, i)) ? detour : 0;
                }

            double[] row = new double[m + 1];
            double best = double.PositiveInfinity;
            int start = 0;
            for (int s = 0; s < m; s++)
            {
                double cost = Walk(s, null);
                if (cost < best)
                    (best, start) = (cost, s);
            }

            bool[,] fromUpper = new bool[n + 1, m + 1];
            Walk(start, fromUpper);
            List<(bool, int)[]> band = [];
            for (int i = n, j = m; i > 0 || j > 0;)
            {
                (bool, int) uv = (true, i % n), lv = (false, (start + j) % m);
                if (fromUpper[i, j])
                    band.Add([(true, --i), lv, uv]);
                else
                    band.Add([uv, (false, (start + --j) % m), lv]);
            }

            return band;

            double Walk(int s, bool[,] choice)
            {
                for (int i = 0; i <= n; i++)
                {
                    int ui = i == n ? 0 : i;
                    for (int j = 0; j <= m; j++)
                    {
                        if (i == 0 && j == 0)
                        {
                            row[0] = 0;
                            continue;
                        }

                        int lj = s + j;
                        if (lj >= m)
                            lj -= m;
                        if (lj >= m)
                            lj -= m;
                        //One ring may not be walked to its end while the other stands at its start: the closing edge would be used twice.
                        double viaUpper = i > 0 && !(j == 0 && i == n) && !(j == m && i == 1) ? row[j] + stepUpper[ui, lj] : double.PositiveInfinity;
                        double viaLower = j > 0 && !(i == 0 && j == m) && !(i == n && j == 1) ? row[j - 1] + stepLower[ui, lj] : double.PositiveInfinity;
                        if (choice is not null)
                            choice[i, j] = viaUpper <= viaLower;
                        row[j] = Math.Min(viaUpper, viaLower) + distance[ui, lj];
                    }
                }

                return row[m];
            }
        }

        private static Vector2[] Normalize(Vector3[] ring)
        {
            Vector2 centre = SplitForkCutSearch.Centroid([.. ring.Select(p => p.XY())]);
            Vector2[] p = [.. ring.Select(q => q.XY() - centre)];
            double size = Math.Sqrt(p.Average(q => Vector2.Dot(q, q)));
            return [.. p.Select(q => q / size)];
        }

        /// <summary>
        /// How far inside a triangle, and from the ends of a segment, a point must lie to count as a crossing: a fraction of their
        /// lengths.  Faces that share a point or an edge meet at exactly 0, give or take rounding; the coordinates carry about
        /// 1e-12 of their size, so this is far above rounding, and on a 10 um face it is 0.01 nm.
        /// </summary>
        private const double TouchFraction = 1e-6;

        /// <summary>True when the segment goes through the inside of the triangle.</summary>
        private static bool Pierces(in Vector3 p, in Vector3 q, in Vector3 a, in Vector3 b, in Vector3 c)
        {
            if (p == a || p == b || p == c || q == a || q == b || q == c)
                return false;
            double length = Vector3.Distance(p, q);
            return length > 0
                && RayIntersection.TryIntersectTriangle(new Ray3D(p, q - p), a, b, c, out double distance, out double u, out double v)
                && u > TouchFraction && v > TouchFraction && u + v < 1 - TouchFraction
                && distance > TouchFraction * length && distance < (1 - TouchFraction) * length;
        }
    }
}
