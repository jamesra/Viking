using Microsoft.SqlServer.Types;
using System;
using System.Collections.Generic;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.VolumeModel;
using WebAnnotationModel;

namespace WebAnnotation
{
    /// <summary>
    /// A bounded stack of reversible annotation edits.  Edits push an entry after the server accepted them,
    /// and Ctrl+Z pops the newest entry and runs its inverse.
    /// Only in-place edits of an existing location (same ID) are recorded; creating or deleting rows is not undoable.
    /// </summary>
    internal static class UndoManager
    {
        private const int MaxEntries = 50;

        private sealed record UndoEntry(string Description, Action Undo);

        private static readonly LinkedList<UndoEntry> Entries = new();

        public static bool CanUndo => Entries.Count > 0;

        /// <summary>
        /// Description of the edit Ctrl+Z would revert, or null if there is nothing to undo
        /// </summary>
        public static string NextUndoDescription => Entries.Last?.Value.Description;

        /// <summary>Restores of locations an edit changed on the side, waiting for that edit's own step (<see cref="AddToNextStep"/>).</summary>
        private static readonly List<Action> Riders = new();

        /// <summary>
        /// Adds the restore of <paramref name="edited"/>, locations an edit changed on the side before its save (a circle that
        /// shrank to clear an edited outline), to the next step pushed, so one Ctrl+Z reverts the edit and them. An edit that
        /// pushes no step of its own leaves them to <see cref="PushUnclaimed"/>.
        /// </summary>
        public static void AddToNextStep(IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> edited, IVolumeToSectionTransform transform)
        {
            if (edited.Count > 0)
                Riders.Add(() => RestoreShapes(edited, transform));
        }

        /// <summary>Pushes the restores no step took (<see cref="AddToNextStep"/>) as a step of their own.</summary>
        public static void PushUnclaimed(string description)
        {
            if (Riders.Count > 0)
                Push(description, () => { });
        }

        /// <summary>Forgets restores no step took, for an edit that was not saved.</summary>
        public static void DropUnclaimed() => Riders.Clear();

        public static void Push(string description, Action undo)
        {
            if (Riders.Count > 0)
            {
                Action[] riders = [.. Riders];
                Riders.Clear();
                Action own = undo;
                undo = () =>
                {
                    own();
                    foreach (Action rider in riders)
                        rider();
                };
            }

            Entries.AddLast(new UndoEntry(description, undo));
            while (Entries.Count > MaxEntries)
            {
                Entries.RemoveFirst();
            }
        }

        /// <summary>
        /// Record that <paramref name="location"/> had <paramref name="oldShape"/> and <paramref name="oldType"/>
        /// before an edit that has already been saved.  Pass the mosaic shape captured before the edit.
        /// </summary>
        /// <param name="oldWidth">The mosaic width before the edit, for line and curve edits that can change it; null keeps the width.</param>
        public static void PushLocationShape(string description, LocationObj location, IVolumeToSectionTransform transform, SqlGeometry oldShape, LocationType oldType,
            double? oldWidth = null)
        {
            long id = location.ID;
            Push(description, () => RestoreLocation(id, location, loc =>
            {
                loc.TypeCode = oldType;
                if (oldWidth.HasValue)
                    loc.Width = oldWidth;
                else if (!oldType.HasWidth())
                    loc.Width = null; // a shape without a width (circle, polygon) may not keep the width of a line it became
                loc.SetShapeFromGeometryInSection(transform, oldShape);
            }));
        }

        /// <summary>
        /// Record one edit that changed several locations and created others, as a single Ctrl+Z step: the created
        /// locations are removed first, then every edited location gets its old shape and type back.
        /// </summary>
        public static void PushLocationEdits(
            string description,
            IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> edited,
            IVolumeToSectionTransform transform,
            IReadOnlyList<LocationObj> created)
        {
            Push(description, () =>
            {
                foreach (LocationObj location in created)
                {
                    LocationObj current = Store.Locations.Contains(location.ID) ? Store.Locations.GetObjectByID(location.ID, false) : null;
                    if (current is not null)
                        Store.Locations.Remove(current);
                }

                RestoreShapes(edited, transform);
            });
        }

        /// <summary>Gives every location in <paramref name="edited"/> its old shape and type back, saving each.</summary>
        private static void RestoreShapes(IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> edited, IVolumeToSectionTransform transform)
        {
            foreach ((LocationObj location, SqlGeometry oldShape, LocationType oldType) in edited)
            {
                RestoreLocation(location.ID, location, loc =>
                {
                    loc.TypeCode = oldType;
                    loc.SetShapeFromGeometryInSection(transform, oldShape);
                });
            }
        }

        /// <summary>
        /// Record that <paramref name="location"/> had the given terminal/off-edge flags before an edit that has already been saved.
        /// </summary>
        public static void PushLocationFlags(string description, LocationObj location, bool oldTerminal, bool oldOffEdge)
        {
            long id = location.ID;
            Push(description, () => RestoreLocation(id, location, loc =>
            {
                loc.Terminal = oldTerminal;
                loc.OffEdge = oldOffEdge;
            }));
        }

        /// <summary>
        /// Reverts the newest recorded edit.  Returns false if there was nothing to undo or the undo failed.
        /// </summary>
        public static bool UndoLast()
        {
            if (Entries.Last is null)
            {
                return false;
            }

            UndoEntry entry = Entries.Last.Value;
            Entries.RemoveLast();

            try
            {
                entry.Undo();
                return true;
            }
            catch (Exception e) when (e is System.ServiceModel.FaultException || e is UndoNotSavedException)
            {
                // Keep the step so Ctrl+Z can try it again once the server answers.
                Entries.AddLast(entry);
                AnnotationOverlay.ShowFaultExceptionMsgBox(e.InnerException ?? e);
                return false;
            }
        }

        /// <summary>The restored annotation could not be saved; the store reported it by returning false, not by throwing.</summary>
        private sealed class UndoNotSavedException(Exception cause) : Exception("The undo was not saved: " + cause.Message, cause) { }

        /// <summary>
        /// The location object may have been replaced by a refresh since the edit, so look it up again by ID.
        /// </summary>
        private static void RestoreLocation(long id, LocationObj originalReference, Action<LocationObj> restore)
        {
            LocationObj loc = Store.Locations.Contains(id) ? Store.Locations.GetObjectByID(id, false) : originalReference;
            if (loc is null)
            {
                return;
            }

            restore(loc);
            if (ViewModel.StructureDeletePrompt.SaveFailure(Store.Locations.Save, () => Store.Locations.LastSaveFault) is Exception failure)
                throw new UndoNotSavedException(failure);
            // Global.LastEditedAnnotationID is left alone: only placing a location starts or continues an Enter chain, and
            // the edits undone here (reshape, move, width, type) never set it (Docs RC, 2026-12-08).
            AnnotationOverlay.CurrentOverlay?.InvalidateParent();
        }
    }
}
