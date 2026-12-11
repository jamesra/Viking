#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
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
    /// The first step of settling an overlap: the parts of the overlap I = A_drawn ∩ B, the crop each is settled in, and the
    /// tiles the segmentation server is asked for (plan <c>overlap-segmentation-resolution.md</c>, "Crop and tile"). Pure.
    /// </summary>
    internal static class OverlapCrop
    {
        /// <summary>Grid pixels the crop reaches past the overlap's bounding box on every side.</summary>
        public const double PaddingPixels = 64;

        /// <summary>Grid pixels per SAM2 logit sample.</summary>
        public const int LogitPixels = 4;

        /// <summary>The connected parts of A_drawn ∩ B larger than <see cref="CellOverlapGeometry.MinRegionArea"/>; each is settled on its own.</summary>
        public static IReadOnlyList<Polygon> Parts(Polygon aDrawn, Polygon b) => CellOverlapGeometry.Intersection(aDrawn, b);

        /// <summary>The bounding box of <paramref name="part"/> padded by <see cref="PaddingPixels"/> grid pixels at <paramref name="downsample"/>.</summary>
        public static Rectangle Crop(Polygon part, int downsample)
        {
            Rectangle box = part.BoundingBox;
            double pad = PaddingPixels * downsample;
            return new Rectangle(box.Left - pad, box.Right + pad, box.Bottom - pad, box.Top + pad);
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
        /// The 1024-pixel window, at whole or half (512-pixel) steps of the segmentation grid, whose centre is nearest
        /// <paramref name="crop"/>'s centre among those that contain the whole crop; null when none does (the crop is larger
        /// than one tile).
        /// </summary>
        public static Rectangle? ChooseWindow(Rectangle crop, int downsample)
        {
            double size = SegmentationTileGrid.TileSize * (double)downsample;
            double half = size / 2;
            Vector2 centre = crop.Center;
            int firstColumn = (int)Math.Floor((centre.X - size) / half) - 1;
            int lastColumn = (int)Math.Ceiling(centre.X / half) + 1;
            int firstRow = (int)Math.Floor((centre.Y - size) / half) - 1;
            int lastRow = (int)Math.Ceiling(centre.Y / half) + 1;
            Rectangle? best = null;
            double bestDistance = double.PositiveInfinity;
            for (int column = firstColumn; column <= lastColumn; column++)
            {
                for (int row = firstRow; row <= lastRow; row++)
                {
                    Rectangle window = new(column * half, (column * half) + size, row * half, (row * half) + size);
                    if (window.Left > crop.Left || window.Right < crop.Right || window.Bottom > crop.Bottom || window.Top < crop.Top)
                        continue;

                    double distance = Vector2.Distance(window.Center, centre);
                    if (distance < bestDistance)
                    {
                        best = window;
                        bestDistance = distance;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// The grid cells to name in the request: those under the chosen window (a half-step window lies across two or four
        /// cells), or, for an overlap larger than one tile, those under the crop. Normal cells, so the client's and the server's
        /// tile caches apply.
        /// </summary>
        public static List<TileCell> Tiles(Rectangle crop, int downsample)
        {
            Rectangle area = ChooseWindow(crop, downsample) ?? crop;
            return SegmentationTileGrid.CellsCovering(area.Left, area.Bottom, area.Right, area.Top, downsample);
        }
    }
}
