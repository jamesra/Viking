using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotationModel;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// Eligibility, hit-test, line-width, and overlap-carve helpers for auto-polygonize
    /// proposals. Circles must sit inside a 5% inset, lie entirely on the visible view, and
    /// meet the min radius in nanometers. Fitting in the scene is the only large-annotation
    /// gate. After SAM2 polygonize, other-structure POLYGON/CURVEPOLYGON annotations are
    /// subtracted from the proposed ring. Same-cell siblings are grouped and resubmitted
    /// instead of carved, including already-saved polygons of that structure.
    /// </summary>
    internal static class AutoPolygonizeSelection
    {
        public const double EdgeMarginFraction = 0.05;
        public const double HitTestPixels = 10.0;

        /// <summary>
        /// Matches <c>LocationCircleView</c> resize grab: SCALE when distance is at least 7/8 of radius,
        /// so the detection band is radius/8. Hollow proposal lines use half of that band.
        /// </summary>
        public const double CircleResizeBandFraction = 1.0 / 8.0;
        public const double LineWidthVsResizeBand = 0.5;
        public const double OriginalLineWidthPixels = 2.0;
        public const double MinLineWidthMultiplier = 2.0;
        public const double MaxLineWidthMultiplier = 6.0;

        /// <summary>
        /// Backstop on how many times a group may be merged into a larger one. It is not what ends the
        /// regrouping: every round replaces at least two proposals with one, so groups of groups of groups
        /// keep merging until nothing overlaps. The cap only stops a runaway if that ever fails to hold.
        /// </summary>
        public const int MaxOverlapResubmitRound = 32;

        /// <summary>
        /// Ignore boundary-only touches when deciding whether an existing annotation occupies
        /// area of the proposal. Matches SqlGeometry coordinate rounding (two decimal places).
        /// </summary>
        public const double MinOverlapArea = 1e-2;

        /// <summary>
        /// World-space polyline width: half the circle-resize grab band, clamped to
        /// 2×–6× the original hollow-line width (<c>downsample * 2</c>).
        /// </summary>
        public static double ProposalLineWidth(double circleRadius, double downsample)
        {
            double safeDownsample = downsample > 0 ? downsample : 1.0;
            double originalWidth = safeDownsample * OriginalLineWidthPixels;
            double minWidth = originalWidth * MinLineWidthMultiplier;
            double maxWidth = originalWidth * MaxLineWidthMultiplier;
            double target = Math.Max(0, circleRadius) * CircleResizeBandFraction * LineWidthVsResizeBand;
            if (target < minWidth)
                return minWidth;
            if (target > maxWidth)
                return maxWidth;
            return target;
        }

        /// <summary>
        /// Shrinks the viewport by <see cref="EdgeMarginFraction"/> on each side so a circle
        /// whose center is closer than 5% to an edge is not auto-segmented.
        /// </summary>
        public static Rectangle InsetBounds(Rectangle viewBounds, double marginFraction = EdgeMarginFraction)
        {
            double marginX = viewBounds.Width * marginFraction;
            double marginY = viewBounds.Height * marginFraction;
            return new Rectangle(
                viewBounds.Left + marginX,
                viewBounds.Right - marginX,
                viewBounds.Bottom + marginY,
                viewBounds.Top - marginY);
        }

        /// <summary>
        /// True when <paramref name="structure"/> is a cell: a structure with no parent. Only cells are auto-polygonized;
        /// child structures (synapses, caveolae and other organelles) keep their circles. False while the structure is
        /// not loaded yet; a later pass picks the circle up once it is.
        /// </summary>
        public static bool IsCell(StructureObj? structure) => structure is not null && !structure.ParentID.HasValue;

        /// <summary>0 = every cell; read on the auto-polygonize worker, so it is a plain long read with Interlocked.</summary>
        private static long targetCellId;

        /// <summary>
        /// The one cell auto-polygonize is limited to (Annotation menu "Auto Polygonize One Cell…", Becca Pfeiffer,
        /// 2026-12-16: on a tablet every circle in view is too many, Muller cells especially), or null for every cell.
        /// Kept for this session only; turning auto-polygonize off clears it.
        /// </summary>
        public static long? TargetCellId
        {
            get
            {
                long id = Interlocked.Read(ref targetCellId);
                return id > 0 ? id : null;
            }
            set => Interlocked.Exchange(ref targetCellId, value is long id && id > 0 ? id : 0);
        }

        /// <summary>True when no target cell is set, or <paramref name="structure"/> is the target cell.</summary>
        public static bool IsTargetCell(StructureObj? structure, long? target) =>
            target is not long id || (structure is not null && structure.ID == id);

        /// <summary>
        /// True for a circle whose volume center is inside the inset bounds.
        /// </summary>
        public static bool IsEligibleCircle(LocationType typeCode, Vector2 volumeCenter, Rectangle inset)
        {
            return typeCode == LocationType.CIRCLE && inset.Covers(volumeCenter);
        }

        /// <summary>
        /// True when the disk of <paramref name="radius"/> around <paramref name="volumeCenter"/>
        /// lies entirely inside <paramref name="bounds"/>. Used so a clipped circle is not submitted.
        /// </summary>
        public static bool IsCircleEntirelyInside(Vector2 volumeCenter, double radius, Rectangle bounds)
        {
            if (radius < 0)
                return false;

            return bounds.Covers(new Rectangle(volumeCenter, radius));
        }

        /// <summary>
        /// Eligible when the center is at least 5% from each view edge, the disk is fully on
        /// <paramref name="viewBounds"/>, and the radius is at least
        /// <paramref name="minRadiusNanometers"/>. A circle that fits in the visible scene
        /// is sent regardless of how much of the capture it covers.
        /// <paramref name="mosaicRadius"/> and <paramref name="viewBounds"/> must share
        /// the same world space as <see cref="IsCircleEntirelyInside"/>.
        /// </summary>
        public static bool IsEligibleCircle(
            LocationType typeCode,
            Vector2 volumeCenter,
            Rectangle inset,
            Rectangle viewBounds,
            double mosaicRadius,
            double nanometersPerWorldUnit,
            double minRadiusNanometers)
        {
            return IsEligibleCircle(typeCode, volumeCenter, inset) &&
                   IsCircleEntirelyInside(volumeCenter, mosaicRadius, viewBounds) &&
                   MeetsMinRadiusNanometers(mosaicRadius, nanometersPerWorldUnit, minRadiusNanometers);
        }

        /// <summary>
        /// True when <paramref name="mosaicRadius"/> × <paramref name="nanometersPerWorldUnit"/>
        /// is at least <paramref name="minRadiusNanometers"/>. 0 accepts any positive radius.
        /// </summary>
        public static bool MeetsMinRadiusNanometers(
            double mosaicRadius,
            double nanometersPerWorldUnit,
            double minRadiusNanometers)
        {
            if (mosaicRadius <= 0)
                return false;
            if (minRadiusNanometers <= 0)
                return true;
            if (nanometersPerWorldUnit <= 0)
                return true;

            return mosaicRadius * nanometersPerWorldUnit >= minRadiusNanometers;
        }

        /// <summary>
        /// Shortest distance to the exterior or any hole ring. Used for hollow-line hit testing.
        /// </summary>
        public static double DistanceToAnyRing(Polygon polygon, Vector2 worldPosition)
        {
            double distance = polygon.Distance(worldPosition);
            if (polygon.InteriorPolygons is null)
                return distance;

            foreach (Polygon hole in polygon.InteriorPolygons)
            {
                double holeDistance = hole.Distance(worldPosition);
                if (holeDistance < distance)
                    distance = holeDistance;
            }

            return distance;
        }

        /// <summary>
        /// Single-click / hover <c>ObjectAtPosition</c> result when both an annotation and a
        /// proposal ring are candidates. The annotation wins so circles under rings stay
        /// editable; a lone proposal remains selectable for help. Double-click accept/dismiss
        /// does not use this — it goes through <c>IHandleOverlayMouseDoubleClick</c>.
        /// </summary>
        public static object? PreferAnnotationForSingleClick(object? annotationOrNull, object? proposalOrNull)
            => annotationOrNull ?? proposalOrNull;

        /// <summary>
        /// Screen-pixel travel for autoseg preview rings when zoomed out. Never used alone when
        /// zoomed in: <see cref="CreatedShapeSimplifyWorld"/> floors at
        /// <see cref="Global.PenSimplifyThreshold"/> so SAM rings match pen / Simplify Polygon fidelity.
        /// </summary>
        internal const double CreatedShapeSimplifyPixels = 2.0;

        /// <summary>
        /// World-unit travel for autoseg preview rings:
        /// <c>max(2 × camera downsample, PenSimplifyThreshold)</c>.
        /// Floors at the pen threshold so zooming in cannot keep denser control points than pen strokes.
        /// Reads the setting from <see cref="Properties.Settings"/> (same value as
        /// <see cref="Global.PenSimplifyThreshold"/>) so unit tests need not initialize <see cref="Global"/>.
        /// </summary>
        public static double CreatedShapeSimplifyWorld(double downsample)
        {
            double screenBudget = CreatedShapeSimplifyPixels * (downsample > 0 ? downsample : 1);
            int penFloor = Properties.Settings.Default.PenSimplifyThreshold;
            if (penFloor < 1)
                penFloor = 1;
            else if (penFloor > 100)
                penFloor = 100;
            return Math.Max(screenBudget, penFloor);
        }

        /// <summary>
        /// Fits a closed CURVEPOLYGON to a dense auto-segmentation ring by choosing Catmull-Rom
        /// control points that stay within <paramref name="tolerance"/> of the input (both ways),
        /// using the full budget on that fit alone.
        /// </summary>
        /// <remarks>
        /// Distinct from <see cref="SimplifyProposal"/>, which first Douglas-Peucker–reduces the ring
        /// at half tolerance and then fits Catmull-Rom at the other half. This path skips the DP
        /// pre-pass so the curve tracks the SAM / edge-snap samples directly under one max-error
        /// budget (<see cref="CatmullRomControlPointSimplification.IdentifyControlPoints"/>).
        /// Kept as its own entry point so the two results can be compared; SAM preview uses this one.
        /// </remarks>
        public static Polygon FitMinErrorCurvePolygon(
            Polygon polygon,
            double tolerance,
            IReadOnlyList<Vector2>? mustContain = null)
        {
            if (polygon is null || tolerance <= 0)
                return polygon;

            return RetryWithHalvedTolerance(polygon, tolerance, mustContain, FitMinErrorCurvePolygonAt);
        }

        /// <summary>
        /// Attempts up to four simplifications, halving <paramref name="startTolerance"/> after each attempt that
        /// fails to cover a required point. Returns the first result that passes
        /// <see cref="KeepsCoveredPoints"/>, or <paramref name="polygon"/> when all four fail.
        /// </summary>
        /// <param name="polygon">The polygon to simplify; callers must check for null before calling.</param>
        /// <param name="startTolerance">Initial tolerance passed to <paramref name="simplifyAt"/>.</param>
        /// <param name="mustContain">Points that must remain covered after each attempt; null skips the check.</param>
        /// <param name="simplifyAt">
        /// Called with the polygon and the current tolerance. Must not return null when given a non-null polygon.
        /// Shared by <see cref="FitMinErrorCurvePolygon"/>, <see cref="SimplifyProposal"/>, and
        /// <see cref="SimplifyForSave"/>; each supplies its own <c>*At</c> delegate.
        /// </param>
        private static Polygon RetryWithHalvedTolerance(
            Polygon polygon,
            double startTolerance,
            IReadOnlyList<Vector2>? mustContain,
            Func<Polygon, double, Polygon> simplifyAt)
        {
            double current = startTolerance;
            for (int attempt = 0; attempt < 4; attempt++, current /= 2.0)
            {
                Polygon reduced = simplifyAt(polygon, current);
                if (KeepsCoveredPoints(polygon, reduced, mustContain))
                    return reduced;
            }

            return polygon;
        }

        private static Polygon FitMinErrorCurvePolygonAt(Polygon polygon, double tolerance)
        {
            Polygon fitted = FitCurveControlPoints(polygon, tolerance);
            if (fitted is not null &&
                fitted.ExteriorRing.Length >= 4 &&
                !fitted.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed))
            {
                return fitted;
            }

            return polygon;
        }

        /// <summary>
        /// Autoseg preview / created-shape fit at <see cref="CreatedShapeSimplifyWorld"/> via
        /// <see cref="FitMinErrorCurvePolygon"/>. Persist still uses <see cref="SimplifyForSave"/>.
        /// </summary>
        public static Polygon SimplifyForCreatedShape(
            Polygon polygon,
            double downsample,
            IReadOnlyList<Vector2>? mustContain = null) =>
            FitMinErrorCurvePolygon(polygon, CreatedShapeSimplifyWorld(downsample), mustContain);

        /// <summary>
        /// True when every point of <paramref name="required"/> that <paramref name="original"/> covers is still covered
        /// by <paramref name="result"/>. A point the original never covered is not the result's to keep.
        /// </summary>
        internal static bool KeepsCoveredPoints(Polygon original, Polygon? result, IReadOnlyList<Vector2>? required)
        {
            if (required is null || required.Count == 0 || original is null)
                return true;
            foreach (Vector2 point in required)
            {
                if (original.Covers(point) && (result is null || !result.Covers(point)))
                    return false;
            }

            return true;
        }

        /// <summary>
        /// Same reduction as the "Simplify Polygon" context menu: exterior at
        /// <see cref="Global.PenSimplifyThreshold"/>, holes at half of it. Applied once when a
        /// segmented polygon is persisted (<see cref="ViewModel.LocationShapeUpdate"/>), so the
        /// user no longer has to simplify by hand. The input should not already have been through
        /// this method; the preview rings only use the finer <see cref="SimplifyForCreatedShape"/>.
        /// Returns the input unchanged if a reduced ring self-intersects.
        /// Reads the setting from <see cref="Properties.Settings"/> (same value as
        /// <see cref="Global.PenSimplifyThreshold"/>) so unit tests need not initialize <see cref="Global"/>.
        /// </summary>
        public static Polygon SimplifyForSave(Polygon polygon, IReadOnlyList<Vector2>? mustContain = null)
        {
            if (polygon is null)
                return polygon;

            // The user's green points are certain to be part of the cell, so the reduction may not cut one off:
            // retry finer, and keep the unreduced ring if even that loses one.
            // Read from Properties.Settings.Default directly (same backing store as Global.PenSimplifyThreshold)
            // to avoid triggering the outer Global class type initializer in test isolation.
            int penThreshold = Properties.Settings.Default.PenSimplifyThreshold;
            if (penThreshold < 1) penThreshold = 1;
            else if (penThreshold > 100) penThreshold = 100;

            return RetryWithHalvedTolerance(polygon, penThreshold, mustContain, SimplifyForSaveAt);
        }

        private static Polygon SimplifyForSaveAt(Polygon polygon, double tolerance)
        {
            try
            {
                Polygon result = new(polygon.ExteriorRing);
                Polygon simpleOuter = result.Simplify(tolerance);
                if (simpleOuter.ExteriorRing.Length < 4 ||
                    simpleOuter.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed))
                {
                    return polygon;
                }

                result = new Polygon(simpleOuter.ExteriorRing);
                foreach (Polygon hole in polygon.InteriorPolygons)
                {
                    Polygon simpleHole = hole.Simplify(tolerance / 2.0);
                    result.AddInteriorRing(simpleHole.ExteriorRing.Length >= 4 ? simpleHole.ExteriorRing : hole.ExteriorRing);
                }

                return result;
            }
            catch (ArgumentException)
            {
                return polygon;
            }
        }

        /// <summary>
        /// Fits a CURVEPOLYGON to the mask contour within <paramref name="tolerance"/>.
        /// Douglas-Peucker and Catmull-Rom each get half the budget so they do not stack to
        /// ~2× drift (DP spent the full travel, then the curve fit spent it again).
        /// Falls back to full-budget Douglas-Peucker when the curve fit fails.
        /// </summary>
        public static Polygon SimplifyProposal(Polygon polygon, double tolerance, IReadOnlyList<Vector2>? mustContain = null)
        {
            if (polygon is null || tolerance <= 0)
                return polygon;

            // A reduction may not cut off a point the user placed as certainly inside: retry finer, else keep the input.
            return RetryWithHalvedTolerance(polygon, tolerance, mustContain, SimplifyProposalAt);
        }

        private static Polygon SimplifyProposalAt(Polygon polygon, double tolerance)
        {
            double stage = tolerance * 0.5;
            Polygon reduced = SegmentationMaskPolygonizer.SimplifyRings(polygon, stage);
            Polygon fitted = FitCurveControlPoints(reduced, stage);
            if (fitted is not null &&
                fitted.ExteriorRing.Length >= 4 &&
                !fitted.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed))
            {
                return fitted;
            }

            return SegmentationMaskPolygonizer.SimplifyRings(polygon, tolerance);
        }

        /// <summary>
        /// Catmull-Rom control points whose interpolated curve stays within
        /// <paramref name="tolerance"/> of <paramref name="polygon"/>.
        /// </summary>
        internal static Polygon FitCurveControlPoints(Polygon polygon, double tolerance)
        {
            if (polygon is null || tolerance <= 0)
                return polygon;

            try
            {
                Polygon fitted = polygon.Simplify(tolerance);
                if (fitted.ExteriorSegments.SelfIntersects(LineSetOrdering.Closed))
                    return polygon;

                return fitted;
            }
            catch (ArgumentException)
            {
                return polygon;
            }
        }

        /// <summary>
        /// Index of the item nearest <paramref name="point"/>, or -1 when <paramref name="items"/> is empty.
        /// The first of equal distances wins. The auto-polygonize queue calls this before every request so a
        /// moved cursor or view changes which circle goes next.
        /// </summary>
        public static int IndexOfNearest<T>(
            IReadOnlyList<T> items,
            Func<T, Vector2> position,
            Vector2 point)
        {
            int best = -1;
            double bestDistance = double.MaxValue;
            for (int i = 0; i < items.Count; i++)
            {
                double distance = Vector2.DistanceSquared(position(items[i]), point);
                if (distance < bestDistance)
                {
                    best = i;
                    bestDistance = distance;
                }
            }

            return best;
        }

        /// <summary>
        /// The cursor when it is over the visible bounds, otherwise their centre. Auto-polygonize orders its queue
        /// nearest this point first.
        /// </summary>
        public static Vector2 QueuePriorityPoint(Vector2? cursor, Rectangle viewBounds)
        {
            return cursor is Vector2 point && viewBounds.Covers(point) ? point : viewBounds.Center;
        }

        /// <summary>
        /// True when a location property change is geometry for auto-polygonize, matching
        /// <see cref="LocationObj.IsGeometryProperty"/> so section views and this cache cannot diverge.
        /// </summary>
        public static bool IsGeometryProperty(string? propertyName) =>
            LocationObj.IsGeometryProperty(propertyName);

        /// <summary>
        /// Same-cell, same-section proposals that nested-contain or cross <paramref name="seed"/>,
        /// including A–B–C chains. Edge-only contact is not grouped. Orphans without
        /// <see cref="OverlapCandidate.ParentID"/> stay a singleton.
        /// Called after a proposal is published to decide whether to resubmit as one SAM2 request.
        /// </summary>
        public static List<OverlapCandidate> CollectOverlappingSameCellComponent(
            OverlapCandidate seed,
            IReadOnlyList<OverlapCandidate> candidates)
        {
            if (seed.Polygon is null)
                return [];
            if (!seed.ParentID.HasValue)
                return [seed];

            List<OverlapCandidate> result = [seed];
            HashSet<long> seenIds = [.. seed.LocationIds];
            Queue<OverlapCandidate> pending = new();
            pending.Enqueue(seed);

            IReadOnlyList<OverlapCandidate> pool = candidates ?? [];
            while (pending.Count > 0)
            {
                OverlapCandidate current = pending.Dequeue();
                foreach (OverlapCandidate other in pool)
                {
                    if (other.Polygon is null || !other.ParentID.HasValue)
                        continue;
                    if (other.ParentID != seed.ParentID || other.SectionNumber != seed.SectionNumber)
                        continue;
                    if (other.LocationIds.All(seenIds.Contains))
                        continue;
                    if (!ShouldGroupSiblingPolygons(current.Polygon, other.Polygon))
                        continue;

                    foreach (long id in other.LocationIds)
                        seenIds.Add(id);
                    result.Add(other);
                    pending.Enqueue(other);
                }
            }

            return result;
        }

        /// <summary>
        /// Merge when rings area-overlap. Uses <see cref="Polygon.Intersects"/> (the original
        /// sibling-merge criterion) so noisy SAM2 rings still group when
        /// <see cref="Polygon.GetRelation(in Polygon)"/> under-classifies the overlap.
        /// A ring nested against the other's boundary, including an identical ring, is a group.
        /// Bare edge contact from outside is not.
        /// </summary>
        internal static bool ShouldGroupSiblingPolygons(Polygon a, Polygon b)
        {
            if (a is null || b is null)
                return false;

            if (!a.Intersects(b))
                return false;

            ShapeRelation ab = a.GetRelation(b);
            ShapeRelation ba = b.GetRelation(a);
            if (ShouldGroupSiblingRelation(ab) || ShouldGroupSiblingRelation(ba))
                return true;

            // Shared edge/vertex only: Intersects can still be true via segment contact. External contact is reported as
            // Touching | Exterior; plain Touching (nested) was grouped above.
            if ((ab & ShapeRelation.Touching) != 0 || (ba & ShapeRelation.Touching) != 0)
                return false;

            // Intersects without Contained/Intersecting/Touching — trust Intersects.
            return true;
        }

        /// <summary>
        /// Contained or Intersecting, or Touching without Exterior: GetRelation reports a ring that lies inside the
        /// other and shares part of its boundary (every vertex on it for identical rings) as plain Touching.
        /// </summary>
        private static bool ShouldGroupSiblingRelation(ShapeRelation relation) =>
            (relation & (ShapeRelation.Contained | ShapeRelation.Intersecting)) != 0 ||
            (relation & (ShapeRelation.Touching | ShapeRelation.Exterior)) == ShapeRelation.Touching;

        /// <summary>
        /// Volume-space polygon for a saved POLYGON or CURVEPOLYGON: the forward owner's control polygon (what
        /// LocationPolygonView outlines), never the stored VolumeShape. Circles and curves are skipped, as is a polygon
        /// the owner cannot map exactly.
        /// </summary>
        public static bool TryGetVolumePolygon(
            LocationObj? location,
            IVolumeToSectionTransform transform,
            out Polygon? polygon)
        {
            if (transform is null)
                throw new ArgumentNullException(nameof(transform));

            polygon = null;
            if (location is null || !location.TypeCode.AllowsInteriorHoles())
                return false;

            try
            {
                if (location.MosaicShape is null || location.MosaicShape.IsNull)
                    return false;

                LocationVolumeGeometry geometry = LocationVolumeGeometry.For(location, transform);
                if (!geometry.IsExact)
                    return false;

                polygon = geometry.ControlPolygon();
                return true;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// True when <paramref name="candidateStructureId"/> is <paramref name="structureId"/>, a descendant of it
        /// (child, grandchild, ...) or an ancestor of it (parent, grandparent, ...). A child sits inside its parent, so
        /// subtracting the child would cut holes in the parent and subtracting the parent would erase the child.
        /// </summary>
        /// <param name="structureParentLookup">Defaults to the local annotation store; a structure it cannot resolve has no ancestors.</param>
        internal static bool IsRelatedStructure(long? candidateStructureId, long structureId, Func<long, long?>? structureParentLookup = null)
        {
            if (!candidateStructureId.HasValue)
                return false;
            if (candidateStructureId.Value == structureId)
                return true;

            Func<long, long?> lookup = structureParentLookup ?? CircleSegmentationPrompts.StoreStructureParent;
            return CircleSegmentationPrompts.IsDescendantStructure(candidateStructureId.Value, structureId, lookup) ||
                   CircleSegmentationPrompts.IsDescendantStructure(structureId, candidateStructureId.Value, lookup);
        }

        /// <summary>
        /// Same-section POLYGON/CURVEPOLYGON annotations whose area overlaps
        /// <paramref name="proposed"/>. Used before publishing or accepting a proposal.
        /// Pass <paramref name="excludeParentId"/> so same-cell siblings are merged, not carved, and so annotations of
        /// its child structures (an organelle inside the cell) and of its parent structures (the cell around an
        /// organelle) are left alone.
        /// </summary>
        /// <param name="structureParentLookup">Maps a structure id to its parent's id; defaults to the local annotation store.</param>
        public static List<Polygon> CollectOverlappingExistingPolygons(
            IEnumerable<LocationObj>? annotations,
            Polygon proposed,
            IVolumeToSectionTransform transform,
            IReadOnlyCollection<long>? excludeLocationIds = null,
            int? sectionNumber = null,
            long? excludeParentId = null,
            Func<long, long?>? structureParentLookup = null)
        {
            List<Polygon> result = [];
            if (proposed is null || annotations is null)
                return result;

            foreach (LocationObj location in annotations)
            {
                if (location is null)
                    continue;
                if (excludeLocationIds is not null && excludeLocationIds.Contains(location.ID))
                    continue;
                if (excludeParentId.HasValue && IsRelatedStructure(location.ParentID, excludeParentId.Value, structureParentLookup))
                    continue;
                if (sectionNumber.HasValue && location.Section != sectionNumber.Value)
                    continue;
                if (!TryGetVolumePolygon(location, transform, out Polygon? existing) || existing is null)
                    continue;
                if (!proposed.Intersects(existing))
                    continue;

                result.Add(existing);
            }

            return result;
        }

        /// <summary>
        /// A circle annotation reduced to what carving needs: where it is and how big, in volume space.
        /// </summary>
        /// <param name="Id">Location ID.</param>
        /// <param name="ParentId">Structure the circle belongs to.</param>
        /// <param name="Section">Section number.</param>
        /// <param name="Center">Volume position of the center.</param>
        /// <param name="Radius">Radius in the same units the auto-segmentation uses for the disk.</param>
        internal readonly record struct CircleFootprint(long Id, long? ParentId, int Section, Vector2 Center, double Radius);

        /// <summary>
        /// The circle annotations among <paramref name="annotations"/> as footprints in volume space. Other shapes are skipped.
        /// <see cref="LocationObj.Radius"/> is a mosaic radius, so each footprint is the location's mosaic circle mapped through
        /// <paramref name="mapper"/> (centre and scale, see <c>.cursor/rules/circle-mapping-scale.mdc</c>); a circle that cannot be mapped is skipped.
        /// </summary>
        /// <param name="mapper">Section-to-volume transform of the section the annotations are on.</param>
        internal static List<CircleFootprint> ToCircleFootprints(IEnumerable<LocationObj>? annotations, IVolumeToSectionTransform mapper)
        {
            List<CircleFootprint> result = [];
            if (annotations is null)
                return result;

            foreach (LocationObj location in annotations)
            {
                if (location is not null && location.TypeCode == LocationType.CIRCLE
                    && LocationActions.TryGetVolumeCircle(location, mapper) is Circle volume)
                    result.Add(new CircleFootprint(location.ID, location.ParentID, location.Section, volume.Center, volume.Radius));
            }

            return result;
        }

        /// <summary>
        /// The disks of other structures' circle annotations that overlap or lie inside <paramref name="proposed"/>, to be
        /// subtracted from it. Annotations already in the database always win, so a circle is subtracted whatever its size.
        /// </summary>
        /// <param name="circles">Candidate circles, usually from <see cref="ToCircleFootprints"/>.</param>
        /// <param name="proposed">The outline being proposed or accepted.</param>
        /// <param name="excludeLocationIds">The locations the proposal stands for.</param>
        /// <param name="sectionNumber">Only circles on this section count.</param>
        /// <param name="excludeParentId">Circles of this structure are siblings of the proposal, and circles of its child or parent structures contain or sit inside it, not other cells.</param>
        /// <param name="structureParentLookup">Maps a structure id to its parent's id; defaults to the local annotation store.</param>
        /// <param name="ownCenter">
        /// The proposal's own seed center. A circle that encloses it belongs to a larger cell around this one, so it is
        /// left alone: subtracting it would delete the proposal for being inside something.
        /// </param>
        internal static List<Polygon> CollectOverlappingCircleDisks(
            IEnumerable<CircleFootprint>? circles,
            Polygon proposed,
            IReadOnlyCollection<long>? excludeLocationIds = null,
            int? sectionNumber = null,
            long? excludeParentId = null,
            Vector2? ownCenter = null,
            Func<long, long?>? structureParentLookup = null)
        {
            List<Polygon> result = [];
            if (proposed is null || circles is null)
                return result;

            foreach (CircleFootprint circle in circles)
            {
                if (!(circle.Radius > 0))
                    continue;
                if (excludeLocationIds is not null && excludeLocationIds.Contains(circle.Id))
                    continue;
                if (excludeParentId.HasValue && IsRelatedStructure(circle.ParentId, excludeParentId.Value, structureParentLookup))
                    continue;
                if (sectionNumber.HasValue && circle.Section != sectionNumber.Value)
                    continue;
                if (ownCenter.HasValue && Vector2.Distance(circle.Center, ownCenter.Value) <= circle.Radius)
                    continue;

                Polygon disk = CircleToPolygon(circle.Center, circle.Radius);
                if (!proposed.Intersects(disk))
                    continue;

                result.Add(disk);
            }

            return result;
        }

        /// <summary>
        /// The average diameter of a result: that of the circle with the same area. 0 for an empty polygon.
        /// </summary>
        internal static double AverageDiameter(Polygon polygon) =>
            polygon is null || polygon.Area <= 0 ? 0 : 2 * Math.Sqrt(polygon.Area / Math.PI);

        /// <summary>
        /// The circles of the same structure that may be part of the same cell as <paramref name="result"/>: on its section,
        /// not among <paramref name="excludeLocationIds"/>, and whose disk lies within the result's
        /// <see cref="AverageDiameter"/> of its outline (a circle that overlaps or lies inside it is at distance 0).
        /// Anywhere in the section counts, on screen or not, because a missed merge is only found by segmenting it.
        /// </summary>
        /// <param name="result">The segmentation result, in volume coordinates.</param>
        /// <param name="structureId">The structure the result belongs to; null finds nothing.</param>
        /// <param name="sectionNumber">Only circles on this section count.</param>
        /// <param name="circles">Every circle of the structure that is known, from <see cref="ToCircleFootprints"/>.</param>
        /// <param name="excludeLocationIds">The locations the result stands for.</param>
        internal static List<CircleFootprint> CollectMergeCandidates(
            Polygon result,
            long? structureId,
            int sectionNumber,
            IEnumerable<CircleFootprint>? circles,
            IReadOnlyCollection<long> excludeLocationIds)
        {
            List<CircleFootprint> found = [];
            if (result is null || structureId is null || circles is null)
                return found;

            double reach = AverageDiameter(result);
            foreach (CircleFootprint circle in circles)
            {
                if (circle.ParentId != structureId || circle.Section != sectionNumber || excludeLocationIds.Contains(circle.Id))
                    continue;

                double gap = result.Contains(circle.Center)
                    ? 0
                    : Math.Max(0, DistanceToAnyRing(result, circle.Center) - circle.Radius);
                if (gap <= reach)
                    found.Add(circle);
            }

            return found;
        }

        /// <summary>
        /// A counter-clockwise polygon of <paramref name="segments"/> corners on the circle, closed.
        /// </summary>
        internal static Polygon CircleToPolygon(Vector2 center, double radius, int segments = 64)
        {
            Vector2[] ring = new Vector2[segments + 1];
            for (int i = 0; i < segments; i++)
            {
                double angle = 2 * Math.PI * i / segments;
                ring[i] = new Vector2(center.X + (radius * Math.Cos(angle)), center.Y + (radius * Math.Sin(angle)));
            }

            ring[segments] = ring[0];
            return new Polygon(ring);
        }

        /// <summary>
        /// Saved POLYGON/CURVEPOLYGON locations of one cell on one section, as overlap
        /// candidates. Called by overlap resubmit so already-accepted siblings join the
        /// group instead of remaining as stacked fills. IDs in
        /// <paramref name="excludeLocationIds"/> (in-flight proposals) are skipped.
        /// </summary>
        public static List<OverlapCandidate> CollectSavedSameCellPolygonCandidates(
            IEnumerable<LocationObj>? annotations,
            long parentId,
            int sectionNumber,
            IReadOnlyCollection<long>? excludeLocationIds,
            IVolumeToSectionTransform transform)
        {
            List<OverlapCandidate> result = [];
            if (annotations is null)
                return result;

            foreach (LocationObj location in annotations)
            {
                if (location is null || location.ParentID != parentId || location.Section != sectionNumber)
                    continue;
                if (excludeLocationIds is not null && excludeLocationIds.Contains(location.ID))
                    continue;
                if (!TryGetVolumePolygon(location, transform, out Polygon? polygon) || polygon is null)
                    continue;

                result.Add(new OverlapCandidate([location.ID], parentId, sectionNumber, polygon));
            }

            return result;
        }

        /// <summary>
        /// Every same-cell overlap component with at least two location IDs.
        /// Used to find stacked saved siblings when no new circle proposal exists.
        /// </summary>
        public static List<List<OverlapCandidate>> CollectOverlappingSameCellComponents(
            IReadOnlyList<OverlapCandidate> candidates)
        {
            List<List<OverlapCandidate>> components = [];
            if (candidates is null || candidates.Count == 0)
                return components;

            HashSet<long> assigned = [];
            foreach (OverlapCandidate seed in candidates)
            {
                if (seed.LocationIds.All(assigned.Contains))
                    continue;

                List<OverlapCandidate> component = CollectOverlappingSameCellComponent(seed, candidates);
                foreach (long id in component.SelectMany(item => item.LocationIds))
                    assigned.Add(id);

                if (component.SelectMany(item => item.LocationIds).Distinct().Count() >= 2)
                    components.Add(component);
            }

            return components;
        }

        /// <summary>
        /// Boolean OR of proposal rings (SqlGeometry <c>STUnion</c>). Used when same-cell
        /// siblings overlap: keep every original SAM2 footprint and any successful group
        /// remask so a <c>NO_MATCHING_MASK</c> remask still yields one merged overlay.
        /// Null/empty inputs are skipped. Returns null when nothing usable remains.
        /// MultiPolygon results keep the part containing <paramref name="keepPoint"/>, else the largest.
        /// </summary>
        public static Polygon? UnionPolygons(
            IEnumerable<Polygon?>? polygons,
            Vector2? keepPoint = null)
        {
            if (polygons is null)
                return null;

            SqlGeometry? combined = null;
            Polygon? lastGood = null;
            try
            {
                foreach (Polygon? polygon in polygons)
                {
                    if (polygon is null)
                        continue;

                    SqlGeometry next;
                    try
                    {
                        next = EnsureValid(polygon.ToSqlGeometry());
                    }
                    catch (Exception ex)
                    {
                        Debug.WriteLine($"Auto polygonize union skipped invalid geometry ({ex.Message})");
                        continue;
                    }

                    if (next is null || next.IsNull || next.STIsEmpty().IsTrue)
                        continue;

                    if (combined is null || combined.IsNull || combined.STIsEmpty().IsTrue)
                    {
                        combined = next;
                        lastGood = polygon;
                        continue;
                    }

                    combined = EnsureValid(combined.STUnion(next));
                    if (combined is null || combined.IsNull || combined.STIsEmpty().IsTrue)
                        continue;

                    Polygon? converted = TrySelectPolygonPart(combined, keepPoint);
                    if (converted is not null)
                        lastGood = converted;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Auto polygonize union failed: {ex.Message}");
                return lastGood;
            }

            return lastGood;
        }

        /// <summary>
        /// Boolean difference: proposed minus every overlapping existing polygon.
        /// When difference splits the ring, keeps the part that contains
        /// <paramref name="keepPoint"/>, otherwise the largest leftover.
        /// Returns the original instance when nothing occupies area; null when
        /// the existing annotations cover the proposal. STDifference failures
        /// leave the last successful remainder so a preview is not dropped.
        /// A subtraction that would cut off a point of <paramref name="mustContain"/> (the user's green points) is not
        /// made: the proposal overlaps that annotation there rather than lose a point the user called part of the cell.
        /// </summary>
        public static Polygon? SubtractOverlappingPolygons(
            Polygon? proposed,
            IEnumerable<Polygon>? existingPolygons,
            Vector2? keepPoint = null,
            IReadOnlyList<Vector2>? mustContain = null)
        {
            if (proposed is null)
                return null;

            IEnumerable<Polygon> existing = existingPolygons ?? [];
            SqlGeometry remaining;
            try
            {
                remaining = EnsureValid(proposed.ToSqlGeometry());
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Auto polygonize subtract skipped: proposed is not valid SQL geometry ({ex.Message})");
                return proposed;
            }

            if (remaining is null || remaining.IsNull || remaining.STIsEmpty().IsTrue)
                return proposed;

            Polygon lastGood = proposed;
            try
            {
                foreach (Polygon existingPolygon in existing)
                {
                    if (existingPolygon is null)
                        continue;

                    SqlGeometry other = EnsureValid(existingPolygon.ToSqlGeometry());
                    if (other is null || other.IsNull || other.STIsEmpty().IsTrue)
                        continue;
                    if (remaining.STIntersects(other).IsFalse)
                        continue;
                    if (!HasPositiveAreaOverlap(remaining, other))
                        continue;

                    SqlGeometry difference = EnsureValid(remaining.STDifference(other));
                    if (difference is null || difference.IsNull || difference.STIsEmpty().IsTrue)
                    {
                        // Covering the whole proposal only matters when a green point would go with it.
                        if (mustContain is { Count: > 0 } && KeepsCoveredPoints(lastGood, null, mustContain) is false)
                            continue;
                        return null;
                    }

                    Polygon? converted = TrySelectPolygonPart(difference, keepPoint);
                    // A remainder with area that Polygon cannot hold (a hole pinched at a vertex) is a failed subtraction, not a
                    // covered proposal: skip this one, as other STDifference failures are skipped, so the edit is not refused as
                    // lying inside the other cell.
                    if (converted is null && difference.STArea().Value > MinOverlapArea)
                    {
                        Debug.WriteLine("Auto polygonize subtract skipped: the remainder is not a Polygon (pinched ring)");
                        continue;
                    }

                    if (!KeepsCoveredPoints(lastGood, converted, mustContain))
                        continue;
                    if (converted is null)
                        return null;

                    remaining = difference;
                    lastGood = converted;
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Auto polygonize subtract failed: {ex.Message}");
                return lastGood;
            }

            return lastGood;
        }

        private static bool HasPositiveAreaOverlap(SqlGeometry a, SqlGeometry b)
        {
            try
            {
                SqlGeometry intersection = a.STIntersection(b);
                if (intersection is null || intersection.IsNull || intersection.STIsEmpty().IsTrue)
                    return false;

                return intersection.STArea().Value > MinOverlapArea;
            }
            catch (Exception)
            {
                return false;
            }
        }

        internal static SqlGeometry EnsureValid(SqlGeometry geometry)
        {
            if (geometry is null || geometry.IsNull)
                return geometry;
            if (geometry.STIsValid().IsTrue)
                return geometry;
            return geometry.MakeValid();
        }

        /// <summary>
        /// Flattens MultiPolygon / GeometryCollection and picks the keep-point part, else the largest.
        /// </summary>
        internal static Polygon? TrySelectPolygonPart(SqlGeometry geometry, Vector2? keepPoint)
        {
            List<(Polygon Shape, double Area)> parts = [];
            foreach (SqlGeometry part in EnumeratePolygons(geometry))
            {
                try
                {
                    Polygon shape = part.ToPolygon();
                    double area = part.STArea().Value;
                    if (area <= MinOverlapArea)
                        continue;
                    parts.Add((shape, area));
                }
                catch (ArgumentException)
                {
                }
            }

            if (parts.Count == 0)
                return null;
            if (parts.Count == 1)
                return parts[0].Shape;

            if (keepPoint.HasValue)
            {
                foreach ((Polygon shape, double _) in parts)
                {
                    if (shape.Covers(keepPoint.Value))
                        return shape;
                }
            }

            return parts.OrderByDescending(part => part.Area).First().Shape;
        }

        internal static IEnumerable<SqlGeometry> EnumeratePolygons(SqlGeometry geometry)
        {
            if (geometry is null || geometry.IsNull || geometry.STIsEmpty().IsTrue)
                yield break;

            string type = geometry.STGeometryType().Value;
            if (type.Equals("Polygon", StringComparison.OrdinalIgnoreCase) ||
                type.Equals("CurvePolygon", StringComparison.OrdinalIgnoreCase))
            {
                yield return geometry;
                yield break;
            }

            if (!type.Equals("MultiPolygon", StringComparison.OrdinalIgnoreCase) &&
                !type.Equals("GeometryCollection", StringComparison.OrdinalIgnoreCase))
            {
                yield break;
            }

            int count = geometry.STNumGeometries().Value;
            for (int i = 0; i < count; i++)
            {
                foreach (SqlGeometry child in EnumeratePolygons(geometry.GetGeometry(i)))
                    yield return child;
            }
        }
    }

    /// <summary>
    /// One published overlay (single location or already-grouped siblings) for overlap search.
    /// </summary>
    internal readonly struct OverlapCandidate
    {
        public OverlapCandidate(
            IReadOnlyList<long> locationIds,
            long? parentId,
            int sectionNumber,
            Polygon polygon)
        {
            LocationIds = locationIds ?? [];
            ParentID = parentId;
            SectionNumber = sectionNumber;
            Polygon = polygon;
        }

        public IReadOnlyList<long> LocationIds { get; }
        public long? ParentID { get; }
        public int SectionNumber { get; }
        public Polygon Polygon { get; }
    }
}
