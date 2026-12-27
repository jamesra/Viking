#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.SqlServer.Types;
using WebAnnotation.UI.CellOverlap;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// A regular grid of samples over a volume-space rectangle, row 0 at the top (world Y is up), the frame every step of
    /// overlap settling works on: the 4-pixel SAM2 logit lattice at the tiles' downsample, aligned to multiples of
    /// <see cref="Step"/> so its samples sit where the server's logit samples do. Volume space, <c>double</c> throughout
    /// (<c>coordinate-precision.mdc</c>). Immutable; every method is pure and thread-safe.
    /// </summary>
    internal sealed class OverlapLattice
    {
        /// <param name="left">World X of the left edge of column 0's footprint.</param>
        /// <param name="top">World Y of the top edge of row 0's footprint.</param>
        /// <param name="step">World units per sample, both axes.</param>
        /// <param name="width">Columns.</param>
        /// <param name="height">Rows.</param>
        public OverlapLattice(double left, double top, double step, int width, int height)
        {
            if (!(step > 0))
                throw new ArgumentOutOfRangeException(nameof(step));
            if (width <= 0 || height <= 0)
                throw new ArgumentOutOfRangeException(nameof(width), "A lattice has at least one sample.");

            Left = left;
            Top = top;
            Step = step;
            Width = width;
            Height = height;
        }

        public double Left { get; }

        public double Top { get; }

        public double Step { get; }

        public int Width { get; }

        public int Height { get; }

        public int Count => Width * Height;

        /// <summary>World area of one sample.</summary>
        public double SampleArea => Step * Step;

        /// <summary>The rectangle the samples' footprints cover.</summary>
        public Rectangle Footprint => new(Left, Left + (Width * Step), Top - (Height * Step), Top);

        /// <summary>The lattice of <paramref name="step"/> whose footprint is the smallest one aligned to multiples of the step that covers <paramref name="area"/>.</summary>
        public static OverlapLattice Covering(Rectangle area, double step)
        {
            double left = Math.Floor(area.Left / step) * step;
            double right = Math.Ceiling(area.Right / step) * step;
            double bottom = Math.Floor(area.Bottom / step) * step;
            double top = Math.Ceiling(area.Top / step) * step;
            int width = Math.Max(1, (int)Math.Round((right - left) / step));
            int height = Math.Max(1, (int)Math.Round((top - bottom) / step));
            return new OverlapLattice(left, top, step, width, height);
        }

        /// <summary>World centre of sample <paramref name="index"/>.</summary>
        public Vector2 Center(int index) => Center(index % Width, index / Width);

        /// <summary>World centre of column <paramref name="column"/>, row <paramref name="row"/>.</summary>
        public Vector2 Center(int column, int row) => new(Left + ((column + 0.5) * Step), Top - ((row + 0.5) * Step));

        /// <summary>True for the samples on the outermost rows and columns.</summary>
        public bool IsOnBorder(int index)
        {
            int column = index % Width;
            int row = index / Width;
            return column == 0 || row == 0 || column == Width - 1 || row == Height - 1;
        }

        /// <summary>
        /// <paramref name="field"/> at <paramref name="point"/>, interpolated bilinearly between sample centres; beyond the
        /// outermost centres the nearest sample's value (as SciPy's <c>map_coordinates</c>, order 1, mode "nearest").
        /// </summary>
        public double Interpolate(double[] field, Vector2 point)
        {
            double fx = Math.Max(0, Math.Min(Width - 1, ((point.X - Left) / Step) - 0.5));
            double fy = Math.Max(0, Math.Min(Height - 1, ((Top - point.Y) / Step) - 0.5));
            int x0 = Math.Min(Width - 2, (int)Math.Floor(fx));
            int y0 = Math.Min(Height - 2, (int)Math.Floor(fy));
            if (Width == 1 || Height == 1)
            {
                x0 = Math.Max(0, Math.Min(Width - 1, (int)Math.Round(fx)));
                y0 = Math.Max(0, Math.Min(Height - 1, (int)Math.Round(fy)));
                return field[(y0 * Width) + x0];
            }

            x0 = Math.Max(0, x0);
            y0 = Math.Max(0, y0);
            double tx = fx - x0;
            double ty = fy - y0;
            int i = (y0 * Width) + x0;
            double top = (field[i] * (1 - tx)) + (field[i + 1] * tx);
            double bottom = (field[i + Width] * (1 - tx)) + (field[i + Width + 1] * tx);
            return (top * (1 - ty)) + (bottom * ty);
        }

        /// <summary>
        /// The signed world distance from every sample centre to the outline of <paramref name="cell"/>, positive inside,
        /// exact up to <paramref name="reach"/> and capped at it beyond. An empty cell is -<paramref name="reach"/> everywhere.
        /// </summary>
        public double[] SignedDistance(IReadOnlyList<Polygon> cell, double reach)
        {
            double[] signed = new double[Count];
            bool[] inside = new bool[Count];
            List<(Vector2 P, Vector2 Q)> segments = [];
            Rectangle near = Rectangle.Pad(Footprint, reach);
            foreach (Polygon part in cell)
            {
                bool[] raster = Rasterize(part);
                for (int i = 0; i < inside.Length; i++)
                    inside[i] ^= raster[i];
                foreach (Vector2[] ring in new[] { part.ExteriorRing }.Concat(part.InteriorRings))
                {
                    for (int i = 0; i < ring.Length - 1; i++)
                    {
                        Vector2 p = ring[i];
                        Vector2 q = ring[i + 1];
                        if (Math.Max(p.X, q.X) >= near.Left && Math.Min(p.X, q.X) <= near.Right &&
                            Math.Max(p.Y, q.Y) >= near.Bottom && Math.Min(p.Y, q.Y) <= near.Top)
                            segments.Add((p, q));
                    }
                }
            }

            // Segments are bucketed on a coarse grid over the near rectangle; each sample searches outward ring by ring until
            // no nearer bucket can hold a nearer segment or the reach is passed.
            double bucketSize = Math.Max(Step * 8, reach / 8);
            int bucketsX = Math.Max(1, (int)Math.Ceiling(near.Width / bucketSize));
            int bucketsY = Math.Max(1, (int)Math.Ceiling(near.Height / bucketSize));
            List<int>[] buckets = new List<int>[bucketsX * bucketsY];
            for (int s = 0; s < segments.Count; s++)
            {
                (Vector2 p, Vector2 q) = segments[s];
                int bx0 = Math.Max(0, (int)Math.Floor((Math.Min(p.X, q.X) - near.Left) / bucketSize));
                int bx1 = Math.Min(bucketsX - 1, (int)Math.Floor((Math.Max(p.X, q.X) - near.Left) / bucketSize));
                int by0 = Math.Max(0, (int)Math.Floor((Math.Min(p.Y, q.Y) - near.Bottom) / bucketSize));
                int by1 = Math.Min(bucketsY - 1, (int)Math.Floor((Math.Max(p.Y, q.Y) - near.Bottom) / bucketSize));
                for (int by = by0; by <= by1; by++)
                {
                    for (int bx = bx0; bx <= bx1; bx++)
                        (buckets[(by * bucketsX) + bx] ??= []).Add(s);
                }
            }

            int maxRing = (int)Math.Ceiling(reach / bucketSize) + 1;
            for (int index = 0; index < signed.Length; index++)
            {
                Vector2 c = Center(index);
                int cx = (int)Math.Floor((c.X - near.Left) / bucketSize);
                int cy = (int)Math.Floor((c.Y - near.Bottom) / bucketSize);
                double best = reach * reach;
                for (int r = 0; r <= maxRing; r++)
                {
                    double ringDistance = Math.Max(0, (r - 1) * bucketSize);
                    if (ringDistance * ringDistance > best)
                        break;
                    for (int by = cy - r; by <= cy + r; by++)
                    {
                        if (by < 0 || by >= bucketsY)
                            continue;
                        for (int bx = cx - r; bx <= cx + r; bx++)
                        {
                            if (bx < 0 || bx >= bucketsX || (Math.Abs(bx - cx) != r && Math.Abs(by - cy) != r))
                                continue;
                            if (buckets[(by * bucketsX) + bx] is not List<int> list)
                                continue;
                            foreach (int s in list)
                                best = Math.Min(best, SegmentDistanceSquared(c, segments[s].P, segments[s].Q));
                        }
                    }
                }

                double d = Math.Min(Math.Sqrt(best), reach);
                signed[index] = inside[index] ? d : -d;
            }

            return signed;
        }

        /// <summary>
        /// The samples whose centres lie inside <paramref name="polygon"/> (holes excluded), by an even-odd scanline over
        /// every ring.
        /// </summary>
        public bool[] Rasterize(Polygon? polygon)
        {
            bool[] inside = new bool[Count];
            if (polygon is null)
                return inside;

            List<Vector2[]> rings = [polygon.ExteriorRing, .. polygon.InteriorRings];
            List<double> crossings = [];
            for (int row = 0; row < Height; row++)
            {
                double y = Top - ((row + 0.5) * Step);
                crossings.Clear();
                foreach (Vector2[] ring in rings)
                {
                    for (int i = 0; i < ring.Length - 1; i++)
                    {
                        Vector2 p = ring[i];
                        Vector2 q = ring[i + 1];
                        if ((p.Y > y) == (q.Y > y))
                            continue;

                        crossings.Add(p.X + ((y - p.Y) * (q.X - p.X) / (q.Y - p.Y)));
                    }
                }

                crossings.Sort();
                for (int k = 0; k + 1 < crossings.Count; k += 2)
                {
                    int first = Math.Max(0, (int)Math.Ceiling(((crossings[k] - Left) / Step) - 0.5));
                    int last = Math.Min(Width - 1, (int)Math.Ceiling(((crossings[k + 1] - Left) / Step) - 0.5) - 1);
                    for (int column = first; column <= last; column++)
                        inside[(row * Width) + column] = true;
                }
            }

            return inside;
        }

        /// <summary>
        /// For each sample where <paramref name="where"/> is set (every sample when null), the exact world distance from its centre
        /// to the nearest edge of any ring of <paramref name="polygon"/>, the whole outline and not only the part inside the
        /// lattice; other samples get <see cref="double.PositiveInfinity"/>.
        /// </summary>
        public double[] DistanceToBoundary(Polygon polygon, bool[]? where = null)
        {
            double[] distance = new double[Count];
            List<(Vector2 P, Vector2 Q)> segments = [];
            foreach (Vector2[] ring in new[] { polygon.ExteriorRing }.Concat(polygon.InteriorRings))
            {
                for (int i = 0; i < ring.Length - 1; i++)
                    segments.Add((ring[i], ring[i + 1]));
            }

            for (int index = 0; index < distance.Length; index++)
            {
                if (where is not null && !where[index])
                {
                    distance[index] = double.PositiveInfinity;
                    continue;
                }

                Vector2 c = Center(index);
                double best = double.PositiveInfinity;
                foreach ((Vector2 p, Vector2 q) in segments)
                {
                    double d = SegmentDistanceSquared(c, p, q);
                    if (d < best)
                        best = d;
                }

                distance[index] = Math.Sqrt(best);
            }

            return distance;
        }

        private static double SegmentDistanceSquared(Vector2 c, Vector2 p, Vector2 q)
        {
            double dx = q.X - p.X;
            double dy = q.Y - p.Y;
            double lengthSquared = (dx * dx) + (dy * dy);
            double t = lengthSquared > 0 ? (((c.X - p.X) * dx) + ((c.Y - p.Y) * dy)) / lengthSquared : 0;
            t = Math.Max(0, Math.Min(1, t));
            double ex = p.X + (t * dx) - c.X;
            double ey = p.Y + (t * dy) - c.Y;
            return (ex * ex) + (ey * ey);
        }

        /// <summary>
        /// World distance, centre to centre, from every sample to the nearest set sample of <paramref name="seeds"/> (0 on a
        /// seed, <see cref="double.PositiveInfinity"/> when there is none): an exact Euclidean distance transform on the lattice
        /// (Felzenszwalb and Huttenlocher 2012). Samples outside the lattice are not seeds.
        /// </summary>
        public double[] DistanceTo(bool[] seeds)
        {
            const double Far = 1e20;
            double[] f = new double[Count];
            for (int i = 0; i < f.Length; i++)
                f[i] = seeds[i] ? 0 : Far;

            double[] column = new double[Height];
            double[] columnOut = new double[Height];
            for (int x = 0; x < Width; x++)
            {
                for (int y = 0; y < Height; y++)
                    column[y] = f[(y * Width) + x];
                Transform1D(column, columnOut, Height);
                for (int y = 0; y < Height; y++)
                    f[(y * Width) + x] = columnOut[y];
            }

            double[] row = new double[Width];
            double[] rowOut = new double[Width];
            for (int y = 0; y < Height; y++)
            {
                Array.Copy(f, y * Width, row, 0, Width);
                Transform1D(row, rowOut, Width);
                Array.Copy(rowOut, 0, f, y * Width, Width);
            }

            double[] distance = new double[Count];
            for (int i = 0; i < distance.Length; i++)
                distance[i] = f[i] >= Far / 2 ? double.PositiveInfinity : Math.Sqrt(f[i]) * Step;

            return distance;
        }

        /// <summary>The squared-distance lower envelope of parabolas along one line.</summary>
        private static void Transform1D(double[] f, double[] d, int n)
        {
            int[] v = new int[n];
            double[] z = new double[n + 1];
            int k = 0;
            v[0] = 0;
            z[0] = double.NegativeInfinity;
            z[1] = double.PositiveInfinity;
            for (int q = 1; q < n; q++)
            {
                double s = ((f[q] + (q * (double)q)) - (f[v[k]] + (v[k] * (double)v[k]))) / ((2.0 * q) - (2.0 * v[k]));
                while (s <= z[k])
                {
                    k--;
                    s = ((f[q] + (q * (double)q)) - (f[v[k]] + (v[k] * (double)v[k]))) / ((2.0 * q) - (2.0 * v[k]));
                }

                k++;
                v[k] = q;
                z[k] = s;
                z[k + 1] = double.PositiveInfinity;
            }

            k = 0;
            for (int q = 0; q < n; q++)
            {
                while (z[k + 1] < q)
                    k++;
                double dq = q - v[k];
                d[q] = (dq * dq) + f[v[k]];
            }
        }

        /// <summary>
        /// The 8-connected components of <paramref name="mask"/>: each sample's component number (-1 outside the mask) and
        /// each component's sample count.
        /// </summary>
        public int[] Components(bool[] mask, out List<int> sizes)
        {
            int[] label = Enumerable.Repeat(-1, Count).ToArray();
            sizes = [];
            Stack<int> stack = new();
            for (int start = 0; start < label.Length; start++)
            {
                if (!mask[start] || label[start] >= 0)
                    continue;

                int component = sizes.Count;
                int size = 0;
                label[start] = component;
                stack.Push(start);
                while (stack.Count > 0)
                {
                    int index = stack.Pop();
                    size++;
                    int x = index % Width;
                    int y = index / Width;
                    for (int dy = -1; dy <= 1; dy++)
                    {
                        for (int dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx;
                            int ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= Width || ny >= Height)
                                continue;
                            int next = (ny * Width) + nx;
                            if (mask[next] && label[next] < 0)
                            {
                                label[next] = component;
                                stack.Push(next);
                            }
                        }
                    }
                }

                sizes.Add(size);
            }

            return label;
        }

        /// <summary>
        /// Traces a soft byte field on this lattice (boundary at 127.5, <see cref="SegmentationMaskPolygonizer"/>) into
        /// volume-space polygons, each sample at its centre. No cleanup and no hole is dropped.
        /// </summary>
        public IReadOnlyList<Polygon> Trace(byte[] soft)
        {
            // The polygonizer reads a sample as the left edge of its footprint; CenterSampleBounds moves it to the centre.
            Rectangle bounds = SegmentationMaskPolygonizer.CenterSampleBounds(Footprint, Width, Height, pixelScale: 2);
            return SegmentationMaskPolygonizer.CreatePolygons(soft, Width, Height, 0, 0, Width, Height, bounds,
                holeDropFraction: 0, preserveHolesContainingWorldPoints: [], edgeCleanupRadius: 0, out _);
        }

        /// <summary>Hard soft bytes, 255 where <paramref name="mask"/> is set and 0 elsewhere, for <see cref="Trace"/>.</summary>
        public static byte[] ToSoft(bool[] mask) => [.. mask.Select(set => set ? (byte)255 : (byte)0)];
    }

    /// <summary>
    /// Where one overlap part is settled (prototype <c>settle_part</c>, first block): the overlap grown by the stretches where
    /// the two outlines run close beside it, padded by its own depth, and the crop around that.
    /// </summary>
    /// <param name="Part">The overlap part I.</param>
    /// <param name="Padded">I with its near-touching stretches, grown by <see cref="Pad"/>: everything in it is reassigned.</param>
    /// <param name="Pad">World padding: the depth of I (the diameter of its largest inscribed circle), at least <see cref="OverlapSettleRule.NearTouchPixels"/>.</param>
    /// <param name="Crop">The padded overlap's bounding box grown by <see cref="OverlapSettleRule.CropPaddingPixels"/>.</param>
    internal sealed record OverlapPlan(Polygon Part, SqlGeometry Padded, double Pad, Rectangle Crop);

    /// <summary>
    /// The first step of settling an overlap: the parts of the overlap I = A_drawn ∩ B, the crop each is settled in, and the
    /// tiles the segmentation server is asked for. Pure.
    /// </summary>
    internal static class OverlapCrop
    {
        /// <summary>Grid pixels per SAM2 logit sample.</summary>
        public const int LogitPixels = OverlapSettleRule.LogitPixels;

        /// <summary>The connected parts of A_drawn ∩ B larger than <see cref="CellOverlapGeometry.MinRegionArea"/>, largest first.</summary>
        public static IReadOnlyList<Polygon> Parts(Polygon aDrawn, Polygon b) => [.. CellOverlapGeometry.Intersection(aDrawn, b).OrderByDescending(p => p.Area)];

        /// <summary>
        /// The plan for settling <paramref name="part"/> of <paramref name="a"/> ∩ <paramref name="b"/> at <paramref name="downsample"/>.
        /// </summary>
        /// <remarks>
        /// Near-touching counts (James, 2026-12-16, q001999): where the outlines run within
        /// <see cref="OverlapSettleRule.NearTouchPixels"/> of each other next to I, that stretch joins I before padding; only pieces
        /// that touch I count. The padding is I's depth (James, 2026-12-21: how far the disputed strip reaches into a cell depends
        /// on its depth); switched off, the reviewed borders scored 4.51 / 9.34 px instead of 4.09 / 7.71.
        /// </remarks>
        public static OverlapPlan Plan(Polygon a, Polygon b, Polygon part, int downsample)
        {
            double halfTouch = OverlapSettleRule.NearTouchPixels * downsample / 2;
            SqlGeometry overlap = OverlapGeometry.Valid(part);
            SqlGeometry near = overlap;
            try
            {
                SqlGeometry touching = OverlapGeometry.Valid(OverlapGeometry.Valid(a).STBuffer(halfTouch).STIntersection(OverlapGeometry.Valid(b).STBuffer(halfTouch)));
                foreach (SqlGeometry piece in AutoPolygonizeSelection.EnumeratePolygons(touching))
                {
                    if (piece.STIntersects(overlap).IsTrue)
                        near = OverlapGeometry.Valid(near.STUnion(piece));
                }
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                near = overlap;
            }

            double pad = Math.Max(OverlapSettleRule.NearTouchPixels * downsample, 2 * InscribedRadius(OverlapGeometry.Parts(near), downsample / 2.0));
            SqlGeometry padded = OverlapGeometry.Valid(near.STBuffer(pad));
            Rectangle box = OverlapGeometry.Bounds(padded) ?? part.BoundingBox;
            return new OverlapPlan(part, padded, pad, Rectangle.Pad(box, OverlapSettleRule.CropPaddingPixels * downsample));
        }

        /// <summary>
        /// The radius of the largest circle inside <paramref name="parts"/>, to within <paramref name="resolution"/> (world): the
        /// largest distance from a sample inside to the outline, on a lattice of that step.
        /// </summary>
        internal static double InscribedRadius(IReadOnlyList<Polygon> parts, double resolution)
        {
            double best = 0;
            foreach (Polygon part in parts)
            {
                OverlapLattice lattice = OverlapLattice.Covering(part.BoundingBox, resolution);
                bool[] inside = lattice.Rasterize(part);
                foreach (double d in lattice.DistanceToBoundary(part, inside))
                {
                    if (!double.IsInfinity(d))
                        best = Math.Max(best, d);
                }
            }

            return best;
        }

        /// <summary>
        /// The logit lattice over <paramref name="crop"/> at <paramref name="downsample"/>, one sample wider on every side so the
        /// outermost sample centres lie outside the crop: a trace reaches its samples' centres only, and the crop edge must lie
        /// inside what is traced, or a strip along it would change hands.
        /// </summary>
        public static OverlapLattice Lattice(Rectangle crop, int downsample)
        {
            double step = LogitPixels * (double)downsample;
            return OverlapLattice.Covering(new Rectangle(crop.Left - step, crop.Right + step, crop.Bottom - step, crop.Top + step), step);
        }

        /// <summary>
        /// The grid cells under <paramref name="crop"/>, named in the request as normal cells so the client's and the server's tile
        /// caches apply. No window is chosen here: the server already walks 1024-pixel windows at a 512-pixel stride from every
        /// cell the prompt touches (prototype, 40 real pairs, 2026-12-10).
        /// </summary>
        public static List<TileCell> Tiles(Rectangle crop, int downsample) =>
            SegmentationTileGrid.CellsCovering(crop.Left, crop.Bottom, crop.Right, crop.Top, downsample);
    }
}
