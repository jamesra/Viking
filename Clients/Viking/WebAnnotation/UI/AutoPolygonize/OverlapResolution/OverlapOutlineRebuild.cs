#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.SqlServer.Types;
using WebAnnotation.UI.CellOverlap;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>The fields one outline rebuild reads, on a one-grid-pixel lattice over the crop.</summary>
    /// <param name="Grid">The lattice: one sample per grid pixel over the crop.</param>
    /// <param name="Weight">1 within <see cref="OverlapSettleRule.BlendInPixels"/> of the reassigned area, 0 from <see cref="OverlapSettleRule.BlendOutPixels"/>.</param>
    /// <param name="Pixel">World units per grid pixel.</param>
    /// <param name="WorkBox">
    /// Where outline edges are sampled densely: the reassigned area's box grown by <see cref="OverlapSettleRule.BlendOutPixels"/>
    /// (where the weight ends) and twice the smoothing kernel's reach (4 sigma for the active window, 4 sigma for the kernel), so
    /// every sample that can move or feed a moving one is dense.
    /// </param>
    internal sealed record OverlapRebuildFields(OverlapLattice Grid, double[] Weight, double Pixel, Rectangle WorkBox)
    {
        /// <summary>The fade weight at <paramref name="point"/>; 0 outside the crop, so nothing outside it moves.</summary>
        public double WeightAt(Vector2 point)
        {
            Rectangle box = Grid.Footprint;
            if (point.X < box.Left || point.X > box.Right || point.Y < box.Bottom || point.Y > box.Top)
                return 0;

            return Grid.Interpolate(Weight, point);
        }
    }

    /// <summary>
    /// Rebuilds a cell's outline toward its new area as a normal graph over its old outline (prototype <c>graph_ring</c>,
    /// James, 2026-12-11, q001891: "We don't want to introduce switchbacks when we repair the merge. Need a robust fix with a
    /// mathematical basis"):
    /// r_new(t) = r(t) + w(t) h(t) n(t), with r the old outline (smoothed in proportion to w), n its outward normal, w the fade
    /// weight and h the offset along n to the cell's target edge. h is bounded to the part of each normal whose nearest outline
    /// point is r(t), up to the medial axis; those normal segments are pairwise disjoint, so the outline cannot cross itself
    /// and its projection onto the old outline is monotone: no switchbacks or hooks by construction (tubular neighbourhood;
    /// Federer 1959, "Curvature measures", reach). Switched off, the reviewed pairs had 7 switchbacks instead of 5. Pure.
    /// </summary>
    internal static class OverlapOutlineRebuild
    {
        /// <summary>The fields for a crop: the one-pixel grid and the fade weight around <paramref name="reassigned"/>.</summary>
        public static OverlapRebuildFields Fields(Rectangle crop, SqlGeometry reassigned, double pixel)
        {
            OverlapLattice grid = OverlapLattice.Covering(crop, pixel);
            double blendIn = OverlapSettleRule.BlendInPixels * pixel;
            double blendOut = OverlapSettleRule.BlendOutPixels * pixel;
            double[] signed = grid.SignedDistance(OverlapGeometry.Parts(reassigned), blendOut);
            double[] weight = new double[signed.Length];
            for (int i = 0; i < weight.Length; i++)
            {
                double distance = Math.Max(0, -signed[i]);
                double w = Math.Max(0, Math.Min(1, (blendOut - distance) / (blendOut - blendIn)));
                weight[i] = w * w * (3 - (2 * w));  // smoothstep: no kink where the fade starts or ends
            }

            Rectangle box = OverlapGeometry.Bounds(reassigned) ?? crop;
            double reach = (OverlapSettleRule.BlendOutPixels + (2 * 4 * OverlapSettleRule.GraphSmoothPixels)) * pixel;
            return new OverlapRebuildFields(grid, weight, pixel, Rectangle.Pad(box, reach));
        }

        /// <summary>
        /// The targets of the two cells: each cell's new area kept <see cref="OverlapSettleRule.MinSeparationPixels"/> from the
        /// other's, as signed distances (positive inside) on the grid.
        /// </summary>
        public static (double[] A, double[] B) Targets(OverlapRebuildFields fields, OverlapAssignment assignment)
        {
            double reach = OverlapSettleRule.SignedReachPixels * fields.Pixel;
            double separation = OverlapSettleRule.MinSeparationPixels * fields.Pixel;
            double[] a = fields.Grid.SignedDistance(OverlapGeometry.Parts(assignment.A), reach);
            double[] b = fields.Grid.SignedDistance(OverlapGeometry.Parts(assignment.B), reach);
            double[] targetA = new double[a.Length];
            double[] targetB = new double[a.Length];
            for (int i = 0; i < a.Length; i++)
            {
                targetA[i] = Math.Min(a[i], -b[i] - separation);
                targetB[i] = Math.Min(b[i], -a[i] - separation);
            }

            return (targetA, targetB);
        }

        /// <summary>
        /// <paramref name="cell"/> rebuilt toward <paramref name="target"/>. Where the target lies past the medial axis one bounded
        /// step cannot reach it, so further passes follow, each again a bounded normal graph over the current outline, up to
        /// <see cref="OverlapSettleRule.GraphPasses"/>; the reference curve is smoothed on the first pass only. A lobe the rebuild
        /// cut off is deleted (James, 2026-12-21, q001998: "collapse"): the cell keeps its largest piece. Null when nothing is left.
        /// </summary>
        /// <param name="collapsedArea">World area of the pieces deleted.</param>
        public static Polygon? Rebuild(Polygon cell, double[] target, OverlapRebuildFields fields, out double collapsedArea)
        {
            collapsedArea = 0;
            double reach = OverlapSettleRule.SignedReachPixels * fields.Pixel;
            List<Polygon> current = [cell];
            for (int pass = 0; pass < OverlapSettleRule.GraphPasses; pass++)
            {
                double[] signed = fields.Grid.SignedDistance(current, reach);
                int stoppedShort = 0;
                SqlGeometry? rebuilt = null;
                foreach (Polygon part in current)
                {
                    if (part.Area < CellOverlapGeometry.MinRegionArea)
                        continue;

                    List<Vector2[]> rings = [];
                    foreach ((Vector2[] ring, bool exterior) in new[] { (part.ExteriorRing, true) }.Concat(part.InteriorRings.Select(r => (r, false))))
                    {
                        Vector2[] samples = Segmentize(Oriented(ring, exterior), fields);
                        rings.Add(GraphRing(samples, target, signed, fields, smooth: pass == 0, ref stoppedShort));
                    }

                    if (Build(rings) is SqlGeometry built)
                        rebuilt = rebuilt is null ? built : OverlapGeometry.Valid(rebuilt.STUnion(built));
                }

                current = rebuilt is null ? [] : OverlapGeometry.Parts(rebuilt);
                if (current.Count == 0)
                    return null;
                if (stoppedShort == 0)
                    break;
            }

            Polygon largest = current.OrderByDescending(p => p.Area).First();
            collapsedArea = current.Where(p => !ReferenceEquals(p, largest)).Sum(p => p.Area);
            return largest;
        }

        /// <summary>
        /// <paramref name="rebuilt"/> with its moved stretches thinned (Douglas-Peucker, <see cref="OverlapSettleRule.SaveSimplifyPixels"/>)
        /// and the sample points left on <paramref name="old"/>'s edges removed; every vertex of <paramref name="old"/> that did
        /// not move is kept, so the unchanged outline is the stored one.
        /// </summary>
        public static Polygon Thin(Polygon rebuilt, Polygon old, double pixel)
        {
            HashSet<Vector2> keep = [.. new[] { old.ExteriorRing }.Concat(old.InteriorRings).SelectMany(r => r)];
            double tolerance = OverlapSettleRule.SaveSimplifyPixels * pixel;
            Vector2[] ThinRing(Vector2[] ring)
            {
                List<int> preserve = [.. Enumerable.Range(0, ring.Length).Where(i => keep.Contains(ring[i]))];
                Vector2[] thinned = [.. ring.DouglasPeuckerReduction(tolerance, preserve)];
                return thinned.Length >= 4 ? thinned : ring;
            }

            try
            {
                return new Polygon(ThinRing(rebuilt.ExteriorRing), rebuilt.InteriorRings.Select(ThinRing).ToList());
            }
            catch (ArgumentException)
            {
                return rebuilt;
            }
        }

        /// <summary>The ring (closed) as open samples, counter-clockwise for the exterior and clockwise for a hole, so the outward normal is on the right.</summary>
        private static Vector2[] Oriented(Vector2[] ring, bool exterior)
        {
            Vector2[] open = [.. ring.Take(ring.Length - 1)];
            double twiceArea = 0;
            for (int i = 0; i < open.Length; i++)
            {
                Vector2 p = open[i];
                Vector2 q = open[(i + 1) % open.Length];
                twiceArea += (p.X * q.Y) - (q.X * p.Y);
            }

            bool counterClockwise = twiceArea > 0;
            return counterClockwise == exterior ? open : [.. Enumerable.Reverse(open)];
        }

        /// <summary>Edges that reach the work box split into pieces of at most <see cref="OverlapSettleRule.GraphStepPixels"/>; other edges as they are.</summary>
        private static Vector2[] Segmentize(Vector2[] ring, OverlapRebuildFields fields)
        {
            double step = OverlapSettleRule.GraphStepPixels * fields.Pixel;
            Rectangle box = fields.WorkBox;
            List<Vector2> samples = [];
            for (int i = 0; i < ring.Length; i++)
            {
                Vector2 p = ring[i];
                Vector2 q = ring[(i + 1) % ring.Length];
                samples.Add(p);
                if (Math.Max(p.X, q.X) < box.Left || Math.Min(p.X, q.X) > box.Right || Math.Max(p.Y, q.Y) < box.Bottom || Math.Min(p.Y, q.Y) > box.Top)
                    continue;

                double length = Math.Sqrt(((q.X - p.X) * (q.X - p.X)) + ((q.Y - p.Y) * (q.Y - p.Y)));
                int pieces = (int)Math.Ceiling(length / step);
                for (int k = 1; k < pieces; k++)
                {
                    double t = k / (double)pieces;
                    samples.Add(new Vector2(p.X + (t * (q.X - p.X)), p.Y + (t * (q.Y - p.Y))));
                }
            }

            return [.. samples];
        }

        /// <summary>One ring rebuilt as a normal graph (see the class summary); counts the samples that stopped at the medial axis short of the target.</summary>
        private static Vector2[] GraphRing(Vector2[] p, double[] target, double[] signedCell, OverlapRebuildFields fields, bool smooth, ref int stoppedShort)
        {
            int n = p.Length;
            double pixel = fields.Pixel;
            double[] w = [.. p.Select(fields.WeightAt)];
            if (w.Max() <= 0)
                return p;

            // Sigma in samples: the moved stretch is sampled at GraphStepPixels.
            double sigma = OverlapSettleRule.GraphSmoothPixels / OverlapSettleRule.GraphStepPixels;
            Vector2[] s = GaussianWrap(p, sigma, derivative: false);
            Vector2[] t = GaussianWrap(p, sigma, derivative: true);
            Vector2[] normal = new Vector2[n];
            Vector2[] r = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                double length = Math.Max(Math.Sqrt((t[i].X * t[i].X) + (t[i].Y * t[i].Y)), 1e-9);
                normal[i] = new Vector2(t[i].Y / length, -t[i].X / length);  // right of the direction of travel = outward
                r[i] = smooth ? new Vector2(p[i].X + (w[i] * (s[i].X - p[i].X)), p[i].Y + (w[i] * (s[i].Y - p[i].Y))) : p[i];
            }

            int window = (int)(6 * sigma) + 1;
            bool[] active = new bool[n];
            for (int i = 0; i < n; i++)
            {
                if (w[i] <= 0)
                    continue;
                for (int k = -(window / 2); k <= window / 2; k++)
                    active[(((i + k) % n) + n) % n] = true;
            }

            double rayStep = OverlapSettleRule.RayStepPixels * pixel;
            int half = (int)Math.Round(OverlapSettleRule.BlendOutPixels / OverlapSettleRule.RayStepPixels);
            double tolerance = OverlapSettleRule.GraphTolerancePixels * pixel;
            double[] h = new double[n];
            double[] lo = new double[n];
            double[] hi = new double[n];
            int rays = (2 * half) + 1;
            bool[] own = new bool[rays];
            double[] g = new double[rays];
            for (int i = 0; i < n; i++)
            {
                if (!active[i])
                    continue;

                double dx = r[i].X - p[i].X;
                double dy = r[i].Y - p[i].Y;
                double shift = Math.Sqrt((dx * dx) + (dy * dy));
                for (int k = 0; k < rays; k++)
                {
                    double along = (k - half) * rayStep;
                    Vector2 q = new(r[i].X + (along * normal[i].X), r[i].Y + (along * normal[i].Y));
                    own[k] = Math.Abs(fields.Grid.Interpolate(signedCell, q)) >= Math.Abs(along) - tolerance - shift;
                    g[k] = fields.Grid.Interpolate(target, q);
                }

                int up = 0;
                while (half + up < rays && own[half + up])
                    up++;
                int down = 0;
                while (half - down >= 0 && own[half - down])
                    down++;
                hi[i] = (Math.Max(up - 1, 0)) * rayStep;
                lo[i] = -(Math.Max(down - 1, 0)) * rayStep;

                int outRun = 0;
                while (half + outRun < rays && g[half + outRun] > 0 && outRun < up)
                    outRun++;
                int inRun = 0;
                while (half - inRun >= 0 && g[half - inRun] <= 0 && inRun < down)
                    inRun++;
                double hOut = Math.Min(half + outRun, rays - 1) - half;
                double hIn = Math.Max(half - inRun, 0) - half;
                hOut *= rayStep;
                hIn *= rayStep;
                bool inside = g[half] > 0;
                h[i] = inside ? Math.Min(hOut, hi[i]) : Math.Max(hIn, lo[i]);
                if (!inside && hIn <= lo[i] && w[i] > 0.99)
                    stoppedShort++;
            }

            // Offsets smoothed along the outline: removed together with the deleted slope limit, the 40 pairs had 24 switchbacks
            // and 7 hairpins instead of 6 and 0 (q002312 review).
            double[] hs = GaussianWrap(h, sigma);
            Vector2[] result = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                double offset = w[i] * Math.Max(lo[i], Math.Min(hi[i], hs[i]));
                result[i] = new Vector2(r[i].X + (offset * normal[i].X), r[i].Y + (offset * normal[i].Y));
            }

            return result;
        }

        /// <summary>Gaussian kernel of <paramref name="sigma"/> samples, truncated at 4 sigma (SciPy's <c>gaussian_filter1d</c> default).</summary>
        private static double[] Kernel(double sigma, bool derivative)
        {
            int radius = (int)((4 * sigma) + 0.5);
            double[] kernel = new double[(2 * radius) + 1];
            double total = 0;
            for (int k = -radius; k <= radius; k++)
            {
                double weight = Math.Exp(-(k * k) / (2 * sigma * sigma));
                kernel[k + radius] = weight;
                total += weight;
            }

            for (int k = -radius; k <= radius; k++)
                kernel[k + radius] = derivative ? kernel[k + radius] * k / (sigma * sigma * total) : kernel[k + radius] / total;

            return kernel;
        }

        private static double[] GaussianWrap(double[] values, double sigma)
        {
            double[] kernel = Kernel(sigma, derivative: false);
            int radius = kernel.Length / 2;
            int n = values.Length;
            double[] result = new double[n];
            for (int i = 0; i < n; i++)
            {
                double sum = 0;
                for (int k = -radius; k <= radius; k++)
                    sum += kernel[k + radius] * values[(((i + k) % n) + n) % n];
                result[i] = sum;
            }

            return result;
        }

        /// <summary>The ring smoothed (or its derivative along the ring, pointing in the direction of travel), wrapping around.</summary>
        private static Vector2[] GaussianWrap(Vector2[] points, double sigma, bool derivative)
        {
            double[] kernel = Kernel(sigma, derivative);
            int radius = kernel.Length / 2;
            int n = points.Length;
            Vector2[] result = new Vector2[n];
            for (int i = 0; i < n; i++)
            {
                double x = 0;
                double y = 0;
                for (int k = -radius; k <= radius; k++)
                {
                    Vector2 q = points[(((i + k) % n) + n) % n];
                    x += kernel[k + radius] * q.X;
                    y += kernel[k + radius] * q.Y;
                }

                result[i] = new Vector2(x, y);
            }

            return result;
        }

        /// <summary>A polygon from open rings (exterior first), made valid; null when the exterior has fewer than three points.</summary>
        private static SqlGeometry? Build(List<Vector2[]> rings)
        {
            if (rings.Count == 0 || rings[0].Length < 3)
                return null;

            SqlGeometryBuilder builder = new();
            builder.SetSrid(0);
            builder.BeginGeometry(OpenGisGeometryType.Polygon);
            foreach (Vector2[] ring in rings.Where(r => r.Length >= 3))
            {
                builder.BeginFigure(ring[0].X, ring[0].Y);
                for (int i = 1; i < ring.Length; i++)
                    builder.AddLine(ring[i].X, ring[i].Y);
                builder.AddLine(ring[0].X, ring[0].Y);
                builder.EndFigure();
            }

            builder.EndGeometry();
            try
            {
                return OverlapGeometry.Valid(builder.ConstructedGeometry);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                return null;
            }
        }
    }
}
