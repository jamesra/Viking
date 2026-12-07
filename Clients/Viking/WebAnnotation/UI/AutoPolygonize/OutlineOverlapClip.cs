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

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// Clips an outline the user drew or edited (pen outline, pen contour change, polygon move, vertex edit, hole removal)
    /// against the outlines and circle disks of other structures of the same structure type on its section (review q001009,
    /// James, 2026-12-07): a cell gives way to other cells, a glial process to other glial processes. Same-structure locations
    /// and parent or child structures are exempt (<see cref="AutoPolygonizeSelection.IsRelatedStructure"/>). Clipping is done in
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
        /// True when <paramref name="candidateStructureId"/> is another structure of the type <paramref name="structureTypeId"/>
        /// and is not <paramref name="structureId"/>, one of its ancestors or one of its descendants.
        /// </summary>
        internal static bool IsOtherStructureOfSameType(long? candidateStructureId, long structureId, long structureTypeId,
            Func<long, long?> structureTypeLookup, Func<long, long?>? structureParentLookup = null)
        {
            if (!candidateStructureId.HasValue)
                return false;
            if (AutoPolygonizeSelection.IsRelatedStructure(candidateStructureId, structureId, structureParentLookup))
                return false;
            return structureTypeLookup(candidateStructureId.Value) == structureTypeId;
        }

        /// <summary>
        /// <paramref name="volume"/> minus the overlapping outlines and circle disks of the other same-type structures among
        /// <paramref name="candidates"/> on <paramref name="sectionNumber"/>. When the clip splits the outline the largest part is kept.
        /// </summary>
        /// <param name="excludeLocationIds">Locations the outline stands for (the one being edited).</param>
        internal static ClipResult ClipVolume(Polygon volume, long structureId, long structureTypeId, IEnumerable<LocationObj> candidates,
            IVolumeToSectionTransform transform, int sectionNumber, IReadOnlyCollection<long> excludeLocationIds,
            Func<long, long?> structureTypeLookup, Func<long, long?>? structureParentLookup = null)
        {
            List<Polygon> existing = [];
            List<long> overlapped = [];
            foreach (LocationObj other in candidates)
            {
                if (other is null || other.Section != sectionNumber || excludeLocationIds.Contains(other.ID)
                    || !IsOtherStructureOfSameType(other.ParentID, structureId, structureTypeId, structureTypeLookup, structureParentLookup))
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

        /// <summary>The structure type of a cached structure, or null; tests replace it.</summary>
        internal static Func<long, long?> StructureTypeLookup = structureId => Store.Structures.GetObjectByID(structureId, false)?.TypeID;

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
        /// Clips <paramref name="location"/>'s outline, already set but not yet saved, against the other same-type structures on its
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

            // A structure not yet saved (a new pen outline) is not in the store; its location holds it.
            if ((StructureTypeLookup(structureId) ?? location.Parent?.TypeID) is not long structureTypeId)
                return true;

            Polygon? volume;
            try
            {
                volume = LocationVolumeGeometry.TryMapPolygon(location.MosaicShape.ToPolygon(), transform);
            }
            catch (ArgumentException)
            {
                return true;
            }

            if (volume is null)
                return true;

            ClipResult result = ClipVolume(volume, structureId, structureTypeId,NearbyLocations(location.Section, volume.BoundingBox),
                transform, location.Section, [location.ID], StructureTypeLookup, StructureParentLookup);

            switch (Decide(result, wholeOutlineMove))
            {
                case ClipDecision.SaveAsDrawn:
                    return true;
                case ClipDecision.Refuse:
                    Restore(location, transform, undoShape, undoType);
                    LocationActions.ShowWarning(owner!, $"The outline lies entirely inside {Names(result.OverlappedStructureIds)}, so it was not saved. " +
                        "Outlines of structures of one type never overlap.", Caption);
                    return false;
                case ClipDecision.AskThenSaveClipped:
                    if (!AskYesNo(owner, $"At its new place the outline overlaps {Names(result.OverlappedStructureIds)}. " +
                        "Outlines of structures of one type never overlap, so the overlapping part will be cut off.\n\nMove it and cut off the overlap?", Caption))
                    {
                        Restore(location, transform, undoShape, undoType);
                        return false;
                    }

                    break;
            }

            if (!LocationVolumeGeometry.TryMapPolygonToMosaic(result.Volume!, transform, out Polygon? mosaic, out string? failure) || mosaic is null)
            {
                Restore(location, transform, undoShape, undoType);
                LocationActions.ShowUnmappedEdit(owner!, failure ?? "The clipped outline could not be mapped to the section.", Caption);
                return false;
            }

            try
            {
                location.SetShapeFromGeometryInSection(transform, mosaic.ToSqlGeometry());
            }
            catch (ArgumentException e)
            {
                Restore(location, transform, undoShape, undoType);
                LocationActions.ShowWarning(owner!, "The clipped outline is not valid, so the edit was not saved. Details: " + e.Message, Caption);
                return false;
            }

            System.Diagnostics.Trace.WriteLine($"Location {location.ID}: outline clipped against {string.Join(", ", result.OverlappedStructureIds)}", "WebAnnotation");
            return true;
        }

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
