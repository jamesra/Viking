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
    /// The new areas of A and B near one overlap, before their outlines are rebuilt: who gets each pixel of the reassigned
    /// area from the two runs' logits (prototype <c>settle_part</c>, "Who gets a pixel"). Volume space.
    /// </summary>
    /// <param name="A">A's new area: its old area outside the reassigned area, and what it wins inside it.</param>
    /// <param name="B">B's new area.</param>
    internal sealed record OverlapAssignment(SqlGeometry A, SqlGeometry B);

    /// <summary>
    /// Decides who gets each pixel of the reassigned area from the two runs' logits. Only the reassigned area changes (James,
    /// 2026-12-14, q001997). In it:
    /// <list type="bullet">
    /// <item>a cell takes a pixel when its run claims it (logit above the user's mask threshold, James, 2026-12-21, q002262)
    /// and its probability is higher than the other run's (q002217);</item>
    /// <item>where both runs claim it and their probabilities differ by less than <see cref="OverlapSettleRule.TieToOlder"/>,
    /// the older outline B keeps it (q002312 review);</item>
    /// <item>where only one cell was drawn, that cell keeps what its own run claims (q002217);</item>
    /// <item>a cell never takes area its outline did not have (shrink only, James, 2026-12-17, q002085);</item>
    /// <item>a pixel neither run saw keeps its old owner; anything else goes to neither (a gap).</item>
    /// </list>
    /// Pure.
    /// </summary>
    internal static class OverlapLogitAssignment
    {
        /// <summary>Logit for a sample no island of a run covers: SAM2's confident background.</summary>
        public const float MissingLogit = -20f;

        /// <summary>A sample counts as seen by a run when its logit is above <see cref="MissingLogit"/> by more than this.</summary>
        public const float SeenMargin = 1f;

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

        /// <summary>A run's logits smoothed as <see cref="SegmentationLogitField.Decode"/> smooths a field before tracing.</summary>
        public static float[] Smooth(OverlapLattice lattice, float[] logits, double sigma) =>
            SegmentationLogitField.Smooth(logits, lattice.Width, lattice.Height, sigma);

        private static bool Seen(float logit) => logit > MissingLogit + SeenMargin;

        /// <summary>The share of the samples inside both cells that neither run saw.</summary>
        public static double UnseenInOverlap(float[] logitsA, float[] logitsB, bool[] inA, bool[] inB)
        {
            int both = 0;
            int unseen = 0;
            for (int i = 0; i < logitsA.Length; i++)
            {
                if (!inA[i] || !inB[i])
                    continue;
                both++;
                if (!Seen(logitsA[i]) && !Seen(logitsB[i]))
                    unseen++;
            }

            return both == 0 ? 0 : unseen / (double)both;
        }

        private static double Probability(float logit) => 1 / (1 + Math.Exp(-Math.Max(-60, Math.Min(60, logit))));

        /// <summary>
        /// The new areas of A and B (see the class summary).
        /// </summary>
        /// <param name="logitsA">A's run, smoothed, on <paramref name="lattice"/>.</param>
        /// <param name="claimLogit">The logit a run must exceed to claim a pixel: the user's mask threshold.</param>
        /// <param name="reassigned">The area that may change: every overlap in the crop plus the padded overlap, within the crop.</param>
        /// <param name="part">The overlap part, used as the reassigned area where the runs saw nothing of it.</param>
        public static OverlapAssignment Assign(OverlapLattice lattice, float[] logitsA, float[] logitsB, double claimLogit,
            Polygon a, Polygon b, SqlGeometry reassigned, Polygon part)
        {
            int n = lattice.Count;
            float[] scoreA = new float[n];
            float[] scoreB = new float[n];
            float[] ownA = new float[n];
            float[] ownB = new float[n];
            float[] seen = new float[n];
            for (int i = 0; i < n; i++)
            {
                float la = logitsA[i];
                float lb = logitsB[i];
                double dP = Probability(la) - Probability(lb);
                bool tie = la > claimLogit && lb > claimLogit && Math.Abs(dP) < OverlapSettleRule.TieToOlder;
                scoreA[i] = tie ? -1f : (float)Math.Min(la - claimLogit, dP);
                scoreB[i] = tie ? 1f : (float)Math.Min(lb - claimLogit, -dP);
                ownA[i] = (float)(la - claimLogit);
                ownB[i] = (float)(lb - claimLogit);
                seen[i] = Seen(la) || Seen(lb) ? 0.5f : -0.5f;
            }

            SqlGeometry a0 = OverlapGeometry.Valid(a);
            SqlGeometry b0 = OverlapGeometry.Valid(b);
            SqlGeometry? seenRegion = Region(lattice, seen);
            SqlGeometry z = seenRegion is null ? OverlapGeometry.Empty : OverlapGeometry.Valid(reassigned.STIntersection(seenRegion));
            if (OverlapGeometry.Area(z) <= 0)
                z = OverlapGeometry.Valid(part);

            SqlGeometry newA = NewArea(a0, b0, z, Region(lattice, scoreA), Region(lattice, ownA));
            SqlGeometry newB = NewArea(b0, a0, z, Region(lattice, scoreB), Region(lattice, ownB));
            return new OverlapAssignment(newA, newB);
        }

        /// <summary>(old − Z) ∪ (claimed ∩ Z), where claimed = (won ∩ old) ∪ (own run's claim ∩ (old − other)).</summary>
        private static SqlGeometry NewArea(SqlGeometry old, SqlGeometry other, SqlGeometry z, SqlGeometry? won, SqlGeometry? ownClaim)
        {
            SqlGeometry claimed = won is null ? OverlapGeometry.Empty : OverlapGeometry.Valid(won.STIntersection(old));
            if (ownClaim is not null)
                claimed = OverlapGeometry.Valid(OverlapGeometry.Valid(ownClaim.STIntersection(OverlapGeometry.Valid(old.STDifference(other)))).STUnion(claimed));

            return OverlapGeometry.Valid(OverlapGeometry.Valid(old.STDifference(z)).STUnion(OverlapGeometry.Valid(claimed.STIntersection(z))));
        }

        /// <summary>
        /// Where <paramref name="field"/> is at least 0, traced between sample centres (linear interpolation, as the prototype's
        /// contour). Null when no sample is.
        /// </summary>
        internal static SqlGeometry? Region(OverlapLattice lattice, float[] field)
        {
            if (!field.Any(v => v >= 0))
                return null;

            // The tracer reads soft bytes with the boundary at 127.5; scaling by the field's own range keeps the interpolation
            // linear in the field instead of clipping it.
            double range = field.Max(v => Math.Abs(v));
            double scale = range > 0 ? 127 / range : 1;
            byte[] soft = [.. field.Select(v => (byte)Math.Max(0, Math.Min(255, Math.Round(127.5 + (v * scale), MidpointRounding.AwayFromZero))))];
            SqlGeometry? region = null;
            foreach (Polygon piece in lattice.Trace(soft))
            {
                SqlGeometry valid = OverlapGeometry.Valid(piece);
                region = region is null ? valid : OverlapGeometry.Valid(region.STUnion(valid));
            }

            return region;
        }
    }

    /// <summary>SqlGeometry helpers shared by the overlap settling steps; volume space.</summary>
    internal static class OverlapGeometry
    {
        public static SqlGeometry Empty => SqlGeometry.STGeomFromText(new System.Data.SqlTypes.SqlChars("POLYGON EMPTY"), 0);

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

        /// <summary>The bounding box of <paramref name="geometry"/>, null when it is empty.</summary>
        public static Rectangle? Bounds(SqlGeometry geometry)
        {
            if (geometry is null || geometry.IsNull || geometry.STIsEmpty().IsTrue)
                return null;

            SqlGeometry envelope = geometry.STEnvelope();
            double left = double.PositiveInfinity, right = double.NegativeInfinity, bottom = double.PositiveInfinity, top = double.NegativeInfinity;
            for (int i = 1; i <= envelope.STNumPoints().Value; i++)
            {
                SqlGeometry point = envelope.STPointN(i);
                left = Math.Min(left, point.STX.Value);
                right = Math.Max(right, point.STX.Value);
                bottom = Math.Min(bottom, point.STY.Value);
                top = Math.Max(top, point.STY.Value);
            }

            return new Rectangle(left, right, bottom, top);
        }

        public static double Area(SqlGeometry geometry) => geometry is null || geometry.IsNull ? 0 : geometry.STArea().Value;
    }
}
