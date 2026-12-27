#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Geometry;
using Microsoft.SqlServer.Types;
using SqlGeometryUtils;
using Viking.AnnotationServiceTypes.Interfaces;
using Viking.UI.Controls;
using Viking.VolumeModel;
using WebAnnotation.ReviewFeed;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotation.ViewModel;
using WebAnnotationModel;

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// Settles outline overlaps with the segmentation server after the trim (plan overlap-segmentation-resolution, James
    /// 2026-12-10). <see cref="OutlineOverlapClip.ClipBeforeSave"/> trims an edit as before, so the database never holds an
    /// overlap, and enqueues it here with the outline as drawn. Once the edit is saved the queue asks the server, off the UI
    /// thread, how the contested area divides between the edited cell A and each same-type neighbour B, and saves both
    /// outlines as one Ctrl+Z step ("Settle Overlap with …"). Every failure leaves the trim as it is and says why on the
    /// status line.
    /// </summary>
    /// <remarks>
    /// UI thread except the settle itself (<see cref="OverlapSettler.RunAsync"/>). A new edit of either cell cancels a settle
    /// in flight, and a result whose cells changed meanwhile (another <c>MosaicShape</c> instance) is dropped and traced.
    /// Scope (q001392, q001393): only polygon outlines of the same structure type as A, not locked
    /// (<see cref="StructureLockPolicy"/>) and not gold standard (<see cref="IOverlapSettlingExclusions"/>); circles,
    /// other types and excluded neighbours keep the trim. The static seams below are replaced by tests; call
    /// <see cref="ResetForTests"/> around them.
    /// </remarks>
    internal static class OverlapResolutionQueue
    {
        /// <summary>An enqueued settle as <see cref="OutlineOverlapClip"/> captured it.</summary>
        /// <param name="Location">The edited location (for a new one, the object that was saved, which the store may replace).</param>
        /// <param name="SavedShape">The <c>MosaicShape</c> the trim left (or the drawn one when the trim could not be stored).</param>
        /// <param name="DrawnVolume">A's outline as drawn, volume control polygon.</param>
        /// <param name="DrawnMosaic">The same in mosaic space.</param>
        /// <param name="NeighbourIds">The neighbours to settle against, in order.</param>
        internal sealed record Request(
            LocationObj Location,
            long StructureId,
            int Section,
            SqlGeometry SavedShape,
            Polygon DrawnVolume,
            Polygon DrawnMosaic,
            IReadOnlyList<long> NeighbourIds,
            IVolumeToSectionTransform Transform,
            IWin32Window? Owner);

        private sealed class Job(Request request)
        {
            public Request Request { get; } = request;

            public CancellationTokenSource Cancellation { get; } = new();

            public LocationObj? A { get; set; }

            public SqlGeometry? AStartShape { get; set; }

            public IReadOnlyList<long> InvolvedIds => [Request.Location.ID, A?.ID ?? Request.Location.ID, .. Request.NeighbourIds];

            public ResegmentPendingView? Pending { get; set; }

            public Task? Work { get; set; }
        }

        private static readonly List<Job> Jobs = [];

        /// <summary>The undo step's name; the neighbours' names follow it.</summary>
        public const string UndoDescription = "Settle Overlap";

        /// <summary>How often, and how long apart, the start looks for a new location the store has not saved yet.</summary>
        internal const int StartAttempts = 20;

        internal const int StartRetryMilliseconds = 500;

        /// <summary>True when settling is on (the "Settle overlaps with segmentation" preference).</summary>
        internal static Func<bool> Enabled = () => Global.AnnotationSettings.SettleOverlapsWithSegmentation;

        /// <summary>Runs an action later on the UI thread.</summary>
        internal static Action<Action> Post = action => Viking.UI.State.MainThreadDispatcher?.BeginInvoke(action);

        /// <summary>Runs <paramref name="milliseconds"/> later on the UI thread.</summary>
        internal static Action<int, Action> PostLater = (milliseconds, action) => Task.Delay(milliseconds).ContinueWith(_ => Post(action));

        /// <summary>Starts the settle off the UI thread.</summary>
        internal static Func<Func<Task>, Task> RunWork = work => Task.Run(work);

        /// <summary>A location by id from the local store; null when unknown.</summary>
        internal static Func<long, LocationObj?> FindLocation = id => Store.Locations.Contains(id) ? Store.Locations.GetObjectByID(id, false) : null;

        /// <summary>A structure's type id; null when unknown.</summary>
        internal static Func<long, long?> StructureTypeOf = id => Store.Structures.GetObjectByID(id, false)?.TypeID;

        /// <summary>Neighbours that must keep the trim.</summary>
        internal static IOverlapSettlingExclusions Exclusions = new OverlapSettlingExclusions();

        /// <summary>The segmenter for a viewer and the tile downsample its runs will use; null when there is no server.</summary>
        internal static Func<IWin32Window?, IVolumeToSectionTransform, IReadOnlyList<LocationObj>, (IOverlapSegmenter Segmenter, int Downsample)?> SegmenterFor =
            CreateSessionSegmenter;

        /// <summary>Saves the location store, telling the user about a failure.</summary>
        internal static Func<bool> Save = AnnotationOverlay.SaveLocationsWithMessageBoxOnError;

        /// <summary>Creates a new location on the server; returns the stored object.</summary>
        internal static Func<LocationObj, LocationObj?> CreateLocation = location => Store.Locations.Create(location);

        /// <summary>Records the undo step.</summary>
        internal static Action<string, IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)>, IVolumeToSectionTransform, IReadOnlyList<LocationObj>> PushUndo =
            UndoManager.PushLocationEdits;

        /// <summary>Tells the review feed a location changed.</summary>
        internal static Action<LocationObj> PushUpsert = ReviewChangeFeedIngress.PushUpsert;

        /// <summary>The settle in flight, for tests that wait for it; null when idle.</summary>
        internal static Task? LastWork { get; private set; }

        /// <summary>Cancels every settle and restores the seams' defaults' state (not the seams themselves).</summary>
        internal static void ResetForTests()
        {
            foreach (Job job in Jobs.ToList())
                End(job, "reset");
            Jobs.Clear();
            LastWork = null;
        }

        /// <summary>
        /// The neighbours of <paramref name="location"/> a settle may change: polygon outlines on its section of another
        /// structure of the same type, unrelated to its own, not excluded, that overlap <paramref name="drawnVolume"/>.
        /// </summary>
        internal static List<LocationObj> SelectNeighbours(LocationObj location, long structureId, Polygon drawnVolume, IEnumerable<LocationObj> candidates,
            IVolumeToSectionTransform transform)
        {
            List<LocationObj> neighbours = [];
            long? type = StructureTypeOf(structureId);
            if (type is null)
                return neighbours;

            foreach (LocationObj other in candidates)
            {
                if (other is null || other.ID == location.ID || other.Section != location.Section || other.ParentID is not long otherStructure)
                    continue;
                if (other.TypeCode is not (LocationType.POLYGON or LocationType.CURVEPOLYGON))
                    continue;
                if (!OutlineOverlapClip.IsOtherUnrelatedStructure(otherStructure, structureId, OutlineOverlapClip.StructureParentLookup))
                    continue;
                if (StructureTypeOf(otherStructure) != type || Exclusions.IsExcluded(other.ID, otherStructure))
                    continue;
                if (!AutoPolygonizeSelection.TryGetVolumePolygon(other, transform, out Polygon? volume) || volume is null)
                    continue;
                if (OverlapCrop.Parts(drawnVolume, volume).Count == 0)
                    continue;

                neighbours.Add(other);
            }

            return neighbours;
        }

        /// <summary>
        /// Called by <see cref="OutlineOverlapClip.ClipBeforeSave"/> once it has trimmed (or kept as drawn) an outline that
        /// overlapped other structures, before the caller saves. Queues a settle against the same-type neighbours, to start
        /// after the save; does nothing when settling is off or no neighbour qualifies. A settle already running for
        /// <paramref name="location"/> or one of those neighbours is cancelled.
        /// </summary>
        internal static void Enqueue(LocationObj location, long structureId, IVolumeToSectionTransform transform, Polygon drawnVolume, Polygon drawnMosaic,
            IEnumerable<LocationObj> candidates, IWin32Window? owner)
        {
            CancelInvolving([location.ID]);
            if (!Enabled() || location.MosaicShape is null)
                return;

            List<LocationObj> neighbours = SelectNeighbours(location, structureId, drawnVolume, candidates, transform);
            if (neighbours.Count == 0)
                return;

            CancelInvolving([.. neighbours.Select(n => n.ID)]);
            Job job = new(new Request(location, structureId, location.Section, location.MosaicShape, drawnVolume, drawnMosaic,
                [.. neighbours.Select(n => n.ID)], transform, owner));
            Jobs.Add(job);
            Post(() => Start(job, 1));
        }

        private static void CancelInvolving(IReadOnlyCollection<long> ids)
        {
            foreach (Job job in Jobs.Where(job => job.InvolvedIds.Any(ids.Contains)).ToList())
                End(job, "a newer edit");
        }

        /// <summary>
        /// Starts a queued settle once its location is saved with the shape the trim wrote. A new location is found again by
        /// its stored shape (the store replaces the object on create), retrying while the create is pending.
        /// </summary>
        private static void Start(Job job, int attempt)
        {
            if (job.Cancellation.IsCancellationRequested)
                return;

            Request request = job.Request;
            LocationObj? a = ResolveSaved(request);
            if (a is null)
            {
                if (attempt < StartAttempts)
                    PostLater(StartRetryMilliseconds, () => Start(job, attempt + 1));
                else
                    Drop(job, $"location {request.Location.ID} was not saved with its trimmed outline");
                return;
            }

            job.A = a;
            job.AStartShape = a.MosaicShape;
            List<OverlapNeighbour> neighbours = [];
            foreach (long id in request.NeighbourIds)
            {
                LocationObj? other = FindLocation(id);
                if (other?.MosaicShape is null || other.ParentID is not long otherStructure)
                    continue;
                if (!AutoPolygonizeSelection.TryGetVolumePolygon(other, request.Transform, out Polygon? volume) || volume is null)
                    continue;
                try
                {
                    neighbours.Add(new OverlapNeighbour(id, otherStructure, volume, other.MosaicShape.ToPolygon(), other.MosaicShape));
                }
                catch (ArgumentException)
                {
                }
            }

            if (neighbours.Count == 0)
            {
                Drop(job, "no neighbour left to settle with");
                return;
            }

            string names = OutlineOverlapClip.Names([.. neighbours.Select(n => n.StructureId).Distinct()]);
            List<LocationObj> nearby = [.. OutlineOverlapClip.NearbyLocations(request.Section, Rectangle.Pad(request.DrawnVolume.BoundingBox, SegmentationTileGrid.TileSize))
                .Where(location => location.ID != a.ID && !request.NeighbourIds.Contains(location.ID))];
            if (SegmenterFor(request.Owner, request.Transform, nearby) is not (IOverlapSegmenter segmenter, int downsample))
            {
                Jobs.Remove(job);
                OutlineOverlapClip.ShowStatus(request.Owner, $"Overlap with {names} kept as trimmed: no segmentation server is set.");
                return;
            }

            OverlapSettleInput input = new(a.ID, request.StructureId, request.DrawnVolume, request.DrawnMosaic, neighbours, request.Transform, downsample,
                Global.AnnotationSettings.SegmentationSmoothingSigma, Global.AnnotationSettings.SegmentationMaskThreshold);
            ShowPending(job, neighbours, downsample);
            OutlineOverlapClip.ShowStatus(request.Owner, $"Settling overlap with {names}…");
            CancellationToken token = job.Cancellation.Token;
            job.Work = LastWork = RunWork(async () =>
            {
                try
                {
                    OverlapSettleOutcome outcome = await OverlapSettler.RunAsync(input, segmenter, token).ConfigureAwait(false);
                    Post(() => Apply(job, outcome, names, null));
                }
                catch (OperationCanceledException)
                {
                    Post(() => End(job, "cancelled"));
                }
                catch (Exception ex)
                {
                    Post(() => Apply(job, null, names, ex.Message));
                }
            });
        }

        /// <summary>The saved location for <paramref name="request"/>, or null while it is not saved with the trimmed shape.</summary>
        private static LocationObj? ResolveSaved(Request request)
        {
            LocationObj? stored = request.Location.ID > 0 ? FindLocation(request.Location.ID) : null;
            if (stored is not null)
                return SameShape(stored.MosaicShape, request.SavedShape) ? stored : null;

            return OutlineOverlapClip.NearbyLocations(request.Section, request.DrawnVolume.BoundingBox)
                .FirstOrDefault(location => location.ID > 0 && location.ParentID is long && SameShape(location.MosaicShape, request.SavedShape));
        }

        private static bool SameShape(SqlGeometry? shape, SqlGeometry expected)
        {
            if (shape is null)
                return false;
            if (ReferenceEquals(shape, expected))
                return true;
            try
            {
                return shape.STEquals(expected).IsTrue;
            }
            catch (ArgumentException)
            {
                return false;
            }
        }

        /// <summary>
        /// Saves a settle's outcome when neither cell changed since it started: A as settled, then clipped against every other
        /// structure it was not settled with; each settled neighbour; the pieces a split left as new locations. One save, one
        /// undo step; on any failure everything goes back to the trim.
        /// </summary>
        private static void Apply(Job job, OverlapSettleOutcome? outcome, string names, string? error)
        {
            if (job.Cancellation.IsCancellationRequested)
                return;

            End(job, "result");
            Request request = job.Request;
            IWin32Window? owner = request.Owner;
            if (error is not null || outcome?.A is null)
            {
                string why = error ?? outcome?.Failures.FirstOrDefault() ?? "nothing to settle";
                System.Diagnostics.Trace.WriteLine($"Location {job.A?.ID}: overlap with {names} kept as trimmed: {why}", "WebAnnotation");
                OutlineOverlapClip.ShowStatus(owner, $"Overlap with {names} kept as trimmed: {why}.");
                return;
            }

            LocationObj? a = job.A is null ? null : FindLocation(job.A.ID) ?? job.A;
            List<(LocationObj Location, SettledOutline Outline)> writes = [];
            if (a is null || !ReferenceEquals(a.MosaicShape, job.AStartShape))
            {
                System.Diagnostics.Trace.WriteLine($"Location {job.A?.ID}: settle with {names} dropped, the outline changed meanwhile", "WebAnnotation");
                return;
            }

            foreach ((OverlapNeighbour neighbour, SettledOutline outline) in outcome.Settled)
            {
                LocationObj? b = FindLocation(neighbour.LocationId);
                if (b is null || !ReferenceEquals(b.MosaicShape, neighbour.StartShape))
                {
                    System.Diagnostics.Trace.WriteLine($"Location {a.ID}: settle with {names} dropped, location {neighbour.LocationId} changed meanwhile", "WebAnnotation");
                    return;
                }

                writes.Add((b, outline));
            }

            IVolumeToSectionTransform transform = request.Transform;
            List<long> settledIds = [.. outcome.Settled.Select(s => s.Neighbour.LocationId)];
            SettledOutline? finalA = ClipAgainstOthers(a, request, outcome.A, settledIds);
            if (finalA is null)
            {
                OutlineOverlapClip.ShowStatus(owner, $"Overlap with {names} kept as trimmed: the settled outline lies under other structures.");
                return;
            }

            writes.Insert(0, (a, finalA));
            List<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> edited = [.. writes.Select(w => (w.Location, w.Location.MosaicShape, w.Location.TypeCode))];
            List<LocationObj> pieces = [];
            try
            {
                foreach ((LocationObj location, SettledOutline outline) in writes)
                {
                    foreach (Polygon extra in outline.Extras)
                    {
                        LocationObj piece = new(location.Parent, location.Section, LocationType.CURVEPOLYGON);
                        LocationShapeUpdate.AssignVolumePolygon(piece, extra, transform);
                        pieces.Add(piece);
                    }
                }

                foreach ((LocationObj location, SettledOutline outline) in writes)
                {
                    if (outline.Mosaic is not null)
                        location.SetShapeFromGeometryInSection(transform, outline.Mosaic.ToSqlGeometry());
                    else
                        LocationShapeUpdate.AssignVolumePolygon(location, outline.Volume, transform);
                }
            }
            catch (ArgumentException ex)
            {
                Restore(edited, transform);
                OutlineOverlapClip.ShowStatus(owner, $"Overlap with {names} kept as trimmed: {ex.Message}");
                return;
            }

            if (!Save())
            {
                Restore(edited, transform);
                return;
            }

            foreach ((LocationObj location, _, _) in edited)
                PushUpsert(location);

            List<LocationObj> created = [];
            foreach (LocationObj piece in pieces)
            {
                if (CreateLocation(piece) is LocationObj stored)
                    created.Add(stored);
            }

            PushUndo($"{UndoDescription} with {names}", edited, transform, created);
            string partly = outcome.Failures.Count > 0 ? " Part of it kept the trim." : string.Empty;
            OutlineOverlapClip.ShowStatus(owner, $"Overlap with {names} settled by segmentation (Ctrl+Z returns to the trim).{partly}");
            (owner as Control)?.Invalidate();
        }

        /// <summary>
        /// A's settled outline minus every other structure it still overlaps (those it was not settled with: other types,
        /// circles, excluded or failed neighbours), as the trim does; its extra pieces likewise. Null when nothing is left.
        /// </summary>
        private static SettledOutline? ClipAgainstOthers(LocationObj a, Request request, SettledOutline outline, IReadOnlyList<long> settledIds)
        {
            List<long> exclude = [a.ID, request.Location.ID, .. settledIds];
            OutlineOverlapClip.ClipResult clip = OutlineOverlapClip.ClipVolume(outline.Volume, request.StructureId,
                OutlineOverlapClip.NearbyLocations(request.Section, outline.Volume.BoundingBox), request.Transform, request.Section, exclude,
                OutlineOverlapClip.StructureParentLookup);
            if (clip.Volume is null)
                return null;

            List<Polygon> extras = [];
            foreach (Polygon extra in outline.Extras)
            {
                OutlineOverlapClip.ClipResult piece = OutlineOverlapClip.ClipVolume(extra, request.StructureId,
                    OutlineOverlapClip.NearbyLocations(request.Section, extra.BoundingBox), request.Transform, request.Section, exclude,
                    OutlineOverlapClip.StructureParentLookup);
                if (piece.Volume is not null)
                    extras.Add(piece.Volume);
            }

            return clip.Clipped ? new SettledOutline(clip.Volume, null, extras) : new SettledOutline(outline.Volume, outline.Mosaic, extras);
        }

        private static void Restore(IReadOnlyList<(LocationObj Location, SqlGeometry OldShape, LocationType OldType)> edited, IVolumeToSectionTransform transform)
        {
            foreach ((LocationObj location, SqlGeometry oldShape, LocationType oldType) in edited)
            {
                location.TypeCode = oldType;
                if (!ReferenceEquals(location.MosaicShape, oldShape))
                    location.SetShapeFromGeometryInSection(transform, oldShape);
            }
        }

        private static void Drop(Job job, string why)
        {
            End(job, why);
            System.Diagnostics.Trace.WriteLine($"Location {job.Request.Location.ID}: overlap settle dropped: {why}", "WebAnnotation");
        }

        /// <summary>Cancels <paramref name="job"/> if it is running, removes its pending overlay and forgets it.</summary>
        private static void End(Job job, string reason)
        {
            if (!job.Cancellation.IsCancellationRequested)
                job.Cancellation.Cancel();
            if (job.Pending?.End(reason) == true)
                (job.Request.Owner as Control)?.Invalidate();
            Jobs.Remove(job);
        }

        /// <summary>Shows the contested areas dimmed while the server works; only on a real viewer.</summary>
        private static void ShowPending(Job job, IReadOnlyList<OverlapNeighbour> neighbours, int downsample)
        {
            if (job.Request.Owner is not SectionViewerControl viewer)
                return;

            List<Polygon> parts = [.. neighbours.SelectMany(n => OverlapCrop.Parts(job.Request.DrawnVolume, n.Volume))];
            if (parts.Count == 0)
                return;

            Rectangle bounds = parts.Select(p => p.BoundingBox).Aggregate((x, y) => Rectangle.Union(x, y));
            OverlapLattice lattice = OverlapLattice.Covering(bounds, OverlapCrop.LogitPixels * (double)downsample);
            bool[] inside = new bool[lattice.Count];
            foreach (Polygon part in parts)
            {
                bool[] raster = lattice.Rasterize(part);
                for (int i = 0; i < inside.Length; i++)
                    inside[i] |= raster[i];
            }

            RasterMask mask = new(downsample, (int)Math.Round(lattice.Left / downsample), (int)Math.Round(lattice.Top / downsample) - 1,
                lattice.Width, lattice.Height, OverlapLattice.ToSoft(inside), OverlapCrop.LogitPixels);
            job.Pending = new ResegmentPendingView(mask, [.. parts.Select(p => p.ExteriorRing)]);
            viewer.Invalidate();
        }

        /// <summary>Draws the pending overlays of the settles running on <paramref name="section"/>. Render thread (the UI thread).</summary>
        internal static void DrawPending(Microsoft.Xna.Framework.Graphics.GraphicsDevice graphicsDevice, VikingXNA.Scene scene, int section)
        {
            foreach (Job job in Jobs)
            {
                if (job.Request.Section == section)
                    job.Pending?.Draw(graphicsDevice, scene, scene.Camera.Downsample);
            }
        }

        private static readonly ConditionalWeakTable<SectionViewerControl, SegmentationViewportSession> Sessions = new();

        /// <summary>The viewer's dedicated settle session, its gRPC client started; null without a viewer or a server.</summary>
        private static (IOverlapSegmenter Segmenter, int Downsample)? CreateSessionSegmenter(IWin32Window? owner, IVolumeToSectionTransform transform,
            IReadOnlyList<LocationObj> nearby)
        {
            if (owner is not SectionViewerControl viewer || viewer.IsDisposed)
                return null;

            SegmentationViewportSession session = Sessions.GetValue(viewer, control => new SegmentationViewportSession(control));
            if (!session.HasClient && !session.TryInitializeClient())
                return null;

            int downsample = SegmentationViewportSession.ResolveTileDownsample(viewer.Camera?.Downsample ?? viewer.Downsample);
            return (new SessionOverlapSegmenter(session, transform, nearby, OutlineOverlapClip.StructureParentLookup), downsample);
        }
    }
}
