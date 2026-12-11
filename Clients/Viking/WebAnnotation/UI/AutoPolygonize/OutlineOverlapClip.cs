#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotation.View;
using WebAnnotation.ViewModel;
using WebAnnotationModel;
using WebAnnotation.UI.AutoPolygonize.OverlapResolution;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// Clips an outline the user drew or edited (pen outline, pen contour change, polygon move, vertex edit, hole removal)
    /// against the outlines and circle disks of every other structure on its section, of any type: the rule segmentation
    /// proposals follow (review q001009, then q001160, James, 2026-12-07). Same-structure locations and parent or child
    /// structures are exempt (<see cref="AutoPolygonizeSelection.IsRelatedStructure"/>). Clipping is done in
    /// volume space, on the geometry the user sees, with the auto-polygonize clipper; the result is mapped back to mosaic by
    /// the inverse owner. A whole-outline move that would be clipped asks first; a clip that leaves nothing refuses the edit.
    /// </summary>
    internal static class OutlineOverlapClip
    {
        /// <summary>What happened to an outline: the clipped volume polygon (null when nothing is left) and whose outlines cut it.</summary>
        internal readonly record struct ClipResult(Polygon? Volume, bool Clipped, IReadOnlyList<long> OverlappedStructureIds);

        /// <summary>What the caller does with a <see cref="ClipResult"/>.</summary>
        internal enum ClipDecision
        {
            /// <summary>Nothing overlapped: save the outline as drawn.</summary>
            SaveAsDrawn,
            /// <summary>Save the clipped outline without asking.</summary>
            SaveClipped,
            /// <summary>A whole-outline move would be clipped: ask before saving the clipped outline.</summary>
            AskThenSaveClipped,
            /// <summary>Other outlines cover all of it: refuse the edit.</summary>
            Refuse,
        }

        /// <summary>The decision for <paramref name="result"/>; <paramref name="wholeOutlineMove"/> is a translate of the entire outline.</summary>
        internal static ClipDecision Decide(ClipResult result, bool wholeOutlineMove)
        {
            if (!result.Clipped)
                return ClipDecision.SaveAsDrawn;
            if (result.Volume is null)
                return ClipDecision.Refuse;
            return wholeOutlineMove ? ClipDecision.AskThenSaveClipped : ClipDecision.SaveClipped;
        }

        /// <summary>
        /// True when <paramref name="candidateStructureId"/> is a structure other than <paramref name="structureId"/>, its
        /// ancestors and its descendants, whatever its type.
        /// </summary>
        internal static bool IsOtherUnrelatedStructure(long? candidateStructureId, long structureId, Func<long, long?>? structureParentLookup = null) =>
            candidateStructureId.HasValue && !AutoPolygonizeSelection.IsRelatedStructure(candidateStructureId, structureId, structureParentLookup);

        /// <summary>
        /// <paramref name="volume"/> minus the overlapping outlines and circle disks of the other unrelated structures among
        /// <paramref name="candidates"/> on <paramref name="sectionNumber"/>. When the clip splits the outline the largest part is kept.
        /// </summary>
        /// <param name="excludeLocationIds">Locations the outline stands for (the one being edited).</param>
        internal static ClipResult ClipVolume(Polygon volume, long structureId, IEnumerable<LocationObj> candidates,
            IVolumeToSectionTransform transform, int sectionNumber, IReadOnlyCollection<long> excludeLocationIds,
            Func<long, long?>? structureParentLookup = null)
        {
            List<Polygon> existing = [];
            List<long> overlapped = [];
            foreach (LocationObj other in candidates)
            {
                if (other is null || other.Section != sectionNumber || excludeLocationIds.Contains(other.ID)
                    || !IsOtherUnrelatedStructure(other.ParentID, structureId, structureParentLookup))
                    continue;

                List<Polygon> pieces = AutoPolygonizeSelection.CollectOverlappingExistingPolygons(
                    [other], volume, transform, excludeLocationIds, sectionNumber, structureId, structureParentLookup);
                pieces.AddRange(AutoPolygonizeSelection.CollectOverlappingCircleDisks(
                    AutoPolygonizeSelection.ToCircleFootprints([other], transform), volume, excludeLocationIds, sectionNumber, structureId,
                    ownCenter: null, structureParentLookup));
                if (pieces.Count == 0)
                    continue;

                existing.AddRange(pieces);
                if (other.ParentID is long otherStructure && !overlapped.Contains(otherStructure))
                    overlapped.Add(otherStructure);
            }

            if (existing.Count == 0)
                return new ClipResult(volume, false, []);

            Polygon? clipped = AutoPolygonizeSelection.SubtractOverlappingPolygons(volume, existing);
            bool changed = !ReferenceEquals(clipped, volume);
            return new ClipResult(clipped, changed, changed ? overlapped : []);
        }

        /// <summary>A structure's parent id; null uses the local annotation store. Tests replace it.</summary>
        internal static Func<long, long?>? StructureParentLookup = null;

        /// <summary>"Cell 12" for a cached structure; tests replace it.</summary>
        internal static Func<long, string> StructureName = id =>
        {
            StructureObj? structure = Store.Structures.GetObjectByID(id, false);
            return StructureDeletePrompt.Name(structure?.Type?.Name, id, structure?.Label);
        };

        /// <summary>The locations drawn on <paramref name="sectionNumber"/> whose views meet <paramref name="bounds"/>.</summary>
        internal static Func<int, Rectangle, IEnumerable<LocationObj>> NearbyLocations = (sectionNumber, bounds) =>
        {
            SectionAnnotationsView? sectionView = AnnotationOverlay.GetOrCreateAnnotationsForSection(sectionNumber);
            if (sectionView is null)
                return [];

            return sectionView.GetLocations(bounds)
                .Select(view => Store.Locations.GetObjectByID(view.ID, false))
                .Where(location => location is not null)
                .ToList();
        };

        /// <summary>Asks a Yes/No question over <c>owner</c>; tests replace it.</summary>
        internal static Func<IWin32Window?, string, string, bool> AskYesNo = (owner, text, caption) =>
            MessageBox.Show(owner, text, caption, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button1) == DialogResult.Yes;

        internal const string Caption = "Outline overlaps another structure";

        /// <summary>
        /// Clips <paramref name="location"/>'s outline, already set but not yet saved, against the other unrelated structures on its
        /// section (see the class summary) and writes the clipped outline onto it. Only polygon outlines are clipped; other shapes
        /// pass unchanged. When the edit is refused (nothing left, a declined move, a clipped outline that does not map back) the
        /// location gets <paramref name="undoShape"/> and <paramref name="undoType"/> back (a new location with no undo shape is
        /// left as it is) and the user is told why.
        /// </summary>
        /// <param name="wholeOutlineMove">True for a translate of the entire outline: a clip is asked about first.</param>
        /// <returns>False when the edit must not be saved.</returns>
        internal static bool ClipBeforeSave(LocationObj location, IVolumeToSectionTransform transform, SqlGeometry? undoShape, LocationType undoType,
            IWin32Window? owner, bool wholeOutlineMove = false)
        {
            if (location?.MosaicShape is null || location.ParentID is not long structureId)
                return true;
            if (location.TypeCode is not (LocationType.POLYGON or LocationType.CURVEPOLYGON))
                return true;

            Polygon? volume;
            Polygon drawnMosaic;
            try
            {
                drawnMosaic = location.MosaicShape.ToPolygon();
                volume = LocationVolumeGeometry.TryMapPolygon(drawnMosaic, transform);
            }
            catch (ArgumentException)
            {
                return true;
            }

            if (volume is null)
                return true;

            List<LocationObj> nearby = [.. NearbyLocations(location.Section, volume.BoundingBox)];
            ClipResult result = ClipVolume(volume, structureId, nearby, transform, location.Section, [location.ID], StructureParentLookup);
            if (ClipResultForTests is not null)
                result = ClipResultForTests(result);

            ClipDecision decision = Decide(result, wholeOutlineMove);
            switch (decision)
            {
                case ClipDecision.SaveAsDrawn:
                    // Nothing overlaps, so nothing is settled; the call still cancels a settle this edit made stale.
                    OverlapResolutionQueue.Enqueue(location, structureId, transform, volume, drawnMosaic, nearby, owner);
                    return true;
                case ClipDecision.Refuse:
                    Restore(location, transform, undoShape, undoType);
                    LocationActions.ShowWarning(owner!, $"The outline lies entirely inside {Names(result.OverlappedStructureIds)}, so it was not saved. " +
                        "Outlines of different structures never overlap.", Caption);
                    return false;
                case ClipDecision.AskThenSaveClipped:
                    if (!AskYesNo(owner, $"At its new place the outline overlaps {Names(result.OverlappedStructureIds)}. " +
                        "Outlines of different structures never overlap, so the overlapping part will be cut off.\n\nMove it and cut off the overlap?", Caption))
                    {
                        Restore(location, transform, undoShape, undoType);
                        return false;
                    }

                    break;
            }

            // A clipped outline that cannot be saved must not cost the user the edit (Slack, Becca, Test 1.2.161: every such
            // edit failed). The outline is saved as drawn, overlapping, and the status line says it was not trimmed.
            if (!TrySetClipped(location, transform, result.Volume!, out string? failure))
            {
                System.Diagnostics.Trace.WriteLine($"Location {location.ID}: clipped outline not saved, kept as drawn: {failure}", "WebAnnotation");
                ShowStatus(owner, $"Outline not trimmed where it overlaps {Names(result.OverlappedStructureIds)}: the trimmed outline was not a valid shape.");
                OverlapResolutionQueue.Enqueue(location, structureId, transform, volume, drawnMosaic, nearby, owner);
                return true;
            }

            System.Diagnostics.Trace.WriteLine($"Location {location.ID}: outline clipped against {string.Join(", ", result.OverlappedStructureIds)}", "WebAnnotation");
            // A clip saved without asking (a vertex edit, a pen stroke) says why the edge stops short; the asked move already said so.
            if (decision == ClipDecision.SaveClipped)
                ShowStatus(owner, $"Outline cut back where it overlapped {Names(result.OverlappedStructureIds)}.");

            // Same-type neighbours may give way: once the trimmed edit is saved, the overlap is settled by segmentation
            // (plan overlap-segmentation-resolution). Until then, and whenever that fails, the trim stands.
            OverlapResolutionQueue.Enqueue(location, structureId, transform, volume, drawnMosaic, nearby, owner);
            return true;
        }

        /// <summary>Replaces the clip's result; null except in tests, which use it to hand the save a clipped outline it cannot store.</summary>
        internal static Func<ClipResult, ClipResult>? ClipResultForTests = null;

        /// <summary>
        /// Sets <paramref name="location"/>'s shape to the clipped volume outline mapped back to mosaic, or leaves the shape as
        /// it was and returns false when the clipped outline does not map or is not a valid polygon in the section.
        /// </summary>
        private static bool TrySetClipped(LocationObj location, IVolumeToSectionTransform transform, Polygon clippedVolume, out string? failure)
        {
            if (!LocationVolumeGeometry.TryMapPolygonToMosaic(clippedVolume, transform, out Polygon? mosaic, out failure) || mosaic is null)
                return false;

            SqlGeometry mosaicShape = mosaic.ToSqlGeometry();
            if (!mosaicShape.STIsValid().IsTrue)
            {
                failure = "the trimmed outline is not a valid polygon in section coordinates";
                return false;
            }

            SqlGeometry asDrawn = location.MosaicShape;
            try
            {
                location.SetShapeFromGeometryInSection(transform, mosaicShape);
                return true;
            }
            catch (ArgumentException e)
            {
                failure = e.Message;
                if (!ReferenceEquals(location.MosaicShape, asDrawn))
                    location.SetShapeFromGeometryInSection(transform, asDrawn);
                return false;
            }
        }

        /// <summary>Shows a passing status line on the viewer that owns the edit; tests replace it.</summary>
        internal static Action<IWin32Window?, string> ShowStatus = (owner, text) =>
            (owner as Viking.UI.Controls.SectionViewerControl)?.ShowTransientStatus(text);

        private static void Restore(LocationObj location, IVolumeToSectionTransform transform, SqlGeometry? undoShape, LocationType undoType)
        {
            if (undoShape is null)
                return;

            location.TypeCode = undoType;
            location.SetShapeFromGeometryInSection(transform, undoShape);
        }

        /// <summary>"Cell 12 and Cell 15", from the cached structures.</summary>
        internal static string Names(IReadOnlyList<long> structureIds)
        {
            List<string> names = [.. structureIds.Select(StructureName)];

            return names.Count switch
            {
                0 => "other structures",
                1 => names[0],
                _ => string.Join(", ", names.Take(names.Count - 1)) + " and " + names[names.Count - 1],
            };
        }
    }
}
