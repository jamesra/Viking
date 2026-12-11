#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using WebAnnotation.UI.CellOverlap;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// The new shares of A and B inside one crop: P_A and P_B, which together are exactly (A_drawn ∪ B) ∩ crop and meet along
    /// one line, P_B being computed from P_A by polygon operations.
    /// </summary>
    internal sealed record OverlapShares(SqlGeometry ShareA, SqlGeometry ShareB);

    /// <summary>
    /// Assigns every sample of (A ∪ B) in the crop to A or B from the two runs' logits (plan "Assign pixels"), and traces the
    /// boundary between them. Pure; the labels are +1 for A, -1 for B and 0 outside A ∪ B.
    /// </summary>
    internal static class OverlapLogitAssignment
    {
        /// <summary>Logit for a sample no island of a run covers: SAM2's confident background.</summary>
        public const float MissingLogit = -20f;

        /// <summary>D = L_A − L_B above this goes to A, below its negative to B; in between is a tie.</summary>
        public const float DecisionMargin = 0.5f;

        /// <summary>An overlap thinner than this many grid pixels is split by nearer core without asking the server.</summary>
        public const double ThinOverlapPixels = 8;

        /// <summary>
        /// The run's logit at each lattice sample: the largest over its islands, <see cref="MissingLogit"/> where none covers it.
        /// Only samples of the lattice (the crop) are read, whatever the server sent beyond it.
        /// </summary>
        public static float[] Sample(OverlapLattice lattice, IReadOnlyList<SegmentLogits> islands, int downsample)
        {
            float[] values = new float[lattice.Count];
            for (int i = 0; i < values.Length; i++)
            {
                Vector2 centre = lattice.Center(i);
                float best = MissingLogit;
                bool any = false;
                foreach (SegmentLogits island in islands)
                {
                    if (island.At(centre.X, centre.Y, downsample) is float value && !float.IsNaN(value))
                    {
                        best = any ? Math.Max(best, value) : value;
                        any = true;
                    }
                }

                values[i] = any ? best : MissingLogit;
            }

            return values;
        }

        /// <summary>
        /// D = L_A − L_B, smoothed as <see cref="SegmentationLogitField.Decode"/> smooths a field before tracing.
        /// </summary>
        public static float[] Difference(OverlapLattice lattice, float[] logitsA, float[] logitsB, double sigma)
        {
            float[] d = new float[lattice.Count];
            for (int i = 0; i < d.Length; i++)
                d[i] = logitsA[i] - logitsB[i];

            return SegmentationLogitField.Smooth(d, lattice.Width, lattice.Height, sigma);
        }

        /// <summary>
        /// Labels the samples of <paramref name="inUnion"/>: D above <see cref="DecisionMargin"/> is A, below its negative is
        /// B, and a tie goes to the nearer core (B, the existing outline, when equally near).
        /// </summary>
        public static sbyte[] Label(OverlapLattice lattice, bool[] inUnion, float[] d, bool[] coreA, bool[] coreB)
        {
            double[] toA = lattice.DistanceTo(coreA);
            double[] toB = lattice.DistanceTo(coreB);
            sbyte[] labels = new sbyte[lattice.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                if (!inUnion[i])
                    continue;
                if (d[i] > DecisionMargin)
                    labels[i] = 1;
                else if (d[i] < -DecisionMargin)
                    labels[i] = -1;
                else
                    labels[i] = toA[i] < toB[i] ? (sbyte)1 : (sbyte)-1;
            }

            return labels;
        }

        /// <summary>Labels every sample of <paramref name="inUnion"/> by the nearer core, B when equally near: the split for a thin overlap.</summary>
        public static sbyte[] SplitByNearerCore(OverlapLattice lattice, bool[] inUnion, bool[] coreA, bool[] coreB)
        {
            double[] toA = lattice.DistanceTo(coreA);
            double[] toB = lattice.DistanceTo(coreB);
            sbyte[] labels = new sbyte[lattice.Count];
            for (int i = 0; i < labels.Length; i++)
            {
                if (inUnion[i])
                    labels[i] = toA[i] < toB[i] ? (sbyte)1 : (sbyte)-1;
            }

            return labels;
        }

        /// <summary>
        /// True when <paramref name="part"/>, a part of I, is thinner than <see cref="ThinOverlapPixels"/>: no point of it is
        /// farther than half that from its outline (tested at the lattice samples and at its centroid).
        /// </summary>
        public static bool IsThin(OverlapLattice lattice, Polygon part, double pixel)
        {
            double half = ThinOverlapPixels * pixel / 2;
            bool[] inside = lattice.Rasterize(part);
            double[] distance = lattice.DistanceToBoundary(part, inside);
            for (int i = 0; i < inside.Length; i++)
            {
                if (inside[i] && distance[i] >= half)
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Gives each stray piece to the other cell: a connected piece of one label that holds none of its core and does not
        /// reach the crop's edge through the cell's own (uncontested) samples is not attached to the cell, so it changes side.
        /// </summary>
        public static void ReassignStrays(OverlapLattice lattice, sbyte[] labels, bool[] coreA, bool[] coreB, bool[] inA, bool[] inB)
        {
            foreach (sbyte side in new sbyte[] { 1, -1 })
            {
                bool[] mask = [.. labels.Select(label => label == side)];
                int[] component = lattice.Components(mask, out List<int> sizes);
                bool[] keep = new bool[sizes.Count];
                bool[] core = side == 1 ? coreA : coreB;
                bool[] own = side == 1 ? inA : inB;
                bool[] other = side == 1 ? inB : inA;
                for (int i = 0; i < labels.Length; i++)
                {
                    if (component[i] < 0)
                        continue;
                    if (core[i] || (lattice.IsOnBorder(i) && own[i] && !other[i]))
                        keep[component[i]] = true;
                }

                for (int i = 0; i < labels.Length; i++)
                {
                    if (component[i] >= 0 && !keep[component[i]])
                        labels[i] = (sbyte)-side;
                }
            }
        }

        /// <summary>
        /// The soft field whose 127.5 contour is the boundary: the zero contour of D where the label agrees with D's sign,
        /// pushed to the label's side where a tie or a stray changed it, and outside A ∪ B the label of the nearest labelled
        /// sample, so the trace does not shrink back from the cells' outer edges.
        /// </summary>
        internal static byte[] BoundaryField(OverlapLattice lattice, sbyte[] labels, float[] d)
        {
            sbyte[] filled = FillOutside(lattice, labels);
            byte[] soft = new byte[labels.Length];
            for (int i = 0; i < soft.Length; i++)
            {
                if (labels[i] == 0)
                {
                    soft[i] = filled[i] > 0 ? (byte)255 : (byte)0;
                    continue;
                }

                byte value = SegmentationLogitField.ToSoftByte(d[i], 0);
                soft[i] = labels[i] > 0 ? Math.Max(value, SegmentationMaskPolygonizer.SoftMaskForeground) : Math.Min(value, (byte)(SegmentationMaskPolygonizer.SoftMaskForeground - 1));
            }

            return soft;
        }

        /// <summary>Each unlabelled sample takes the label of the nearest labelled one (breadth first, 8-connected).</summary>
        private static sbyte[] FillOutside(OverlapLattice lattice, sbyte[] labels)
        {
            sbyte[] filled = (sbyte[])labels.Clone();
            Queue<int> queue = new();
            for (int i = 0; i < filled.Length; i++)
            {
                if (filled[i] != 0)
                    queue.Enqueue(i);
            }

            while (queue.Count > 0)
            {
                int index = queue.Dequeue();
                int x = index % lattice.Width;
                int y = index / lattice.Width;
                for (int dy = -1; dy <= 1; dy++)
                {
                    for (int dx = -1; dx <= 1; dx++)
                    {
                        int nx = x + dx;
                        int ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= lattice.Width || ny >= lattice.Height)
                            continue;
                        int next = (ny * lattice.Width) + nx;
                        if (filled[next] != 0)
                            continue;
                        filled[next] = filled[index];
                        queue.Enqueue(next);
                    }
                }
            }

            return filled;
        }

        /// <summary>
        /// P_A, A's share of (A_drawn ∪ B) ∩ crop: the traced A side of the boundary, clipped to that union; P_B is the rest of
        /// the union, by polygon difference, so both share one line exactly. Specks below
        /// <see cref="CellOverlapGeometry.MinRegionArea"/> are dropped from each. Null when the geometry fails or a share is empty.
        /// </summary>
        public static OverlapShares? Shares(OverlapLattice lattice, sbyte[] labels, float[] d, Polygon aDrawn, Polygon b, Rectangle crop)
        {
            try
            {
                SqlGeometry union = OverlapGeometry.Valid(aDrawn).STUnion(OverlapGeometry.Valid(b));
                SqlGeometry inCrop = OverlapGeometry.Valid(union.STIntersection(OverlapGeometry.Rect(crop)));
                SqlGeometry? traced = null;
                foreach (Polygon piece in lattice.Trace(BoundaryField(lattice, labels, d)))
                {
                    SqlGeometry valid = OverlapGeometry.Valid(piece);
                    traced = traced is null ? valid : traced.STUnion(valid);
                }

                if (traced is null)
                    return null;

                SqlGeometry shareA = OverlapGeometry.DropSpecks(OverlapGeometry.Valid(traced.STIntersection(inCrop)));
                SqlGeometry shareB = OverlapGeometry.DropSpecks(OverlapGeometry.Valid(inCrop.STDifference(shareA)));
                if (shareA.IsNull || shareB.IsNull || shareA.STIsEmpty().IsTrue || shareB.STIsEmpty().IsTrue)
                    return null;

                return new OverlapShares(shareA, shareB);
            }
            catch (Exception ex) when (ex is ArgumentException or FormatException or InvalidOperationException)
            {
                System.Diagnostics.Trace.WriteLine($"Overlap shares failed: {ex.Message}", "WebAnnotation");
                return null;
            }
        }
    }

    /// <summary>SqlGeometry helpers shared by the overlap settling steps; volume space.</summary>
    internal static class OverlapGeometry
    {
        public static SqlGeometry Valid(Polygon polygon) => AutoPolygonizeSelection.EnsureValid(polygon.ToSqlGeometry());

        public static SqlGeometry Valid(SqlGeometry geometry) => AutoPolygonizeSelection.EnsureValid(geometry);

        public static SqlGeometry Rect(Rectangle r) => new Polygon(
        [
            new Vector2(r.Left, r.Bottom), new Vector2(r.Right, r.Bottom), new Vector2(r.Right, r.Top), new Vector2(r.Left, r.Top),
            new Vector2(r.Left, r.Bottom)
        ]).ToSqlGeometry();

        /// <summary>The polygon parts of <paramref name="geometry"/>; parts that cannot be read as a <see cref="Polygon"/> are skipped.</summary>
        public static List<Polygon> Parts(SqlGeometry geometry)
        {
            List<Polygon> parts = [];
            if (geometry is null || geometry.IsNull)
                return parts;

            foreach (SqlGeometry part in AutoPolygonizeSelection.EnumeratePolygons(geometry))
            {
                try
                {
                    parts.Add(part.ToPolygon());
                }
                catch (ArgumentException)
                {
                }
            }

            return parts;
        }

        /// <summary><paramref name="geometry"/> without polygon parts smaller than <see cref="CellOverlapGeometry.MinRegionArea"/>.</summary>
        public static SqlGeometry DropSpecks(SqlGeometry geometry)
        {
            SqlGeometry? kept = null;
            foreach (SqlGeometry part in AutoPolygonizeSelection.EnumeratePolygons(geometry))
            {
                if (part.STArea().Value <= CellOverlapGeometry.MinRegionArea)
                    continue;
                kept = kept is null ? part : kept.STUnion(part);
            }

            return kept ?? SqlGeometry.STGeomFromText(new System.Data.SqlTypes.SqlChars("POLYGON EMPTY"), 0);
        }

        public static double Area(SqlGeometry geometry) => geometry is null || geometry.IsNull ? 0 : geometry.STArea().Value;
    }
}
