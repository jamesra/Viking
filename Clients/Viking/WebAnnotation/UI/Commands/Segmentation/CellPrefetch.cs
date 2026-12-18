#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Viking.gRPC.SegmentationServiceTypes.V1;
using TileGrid = Viking.gRPC.Geometry.V1.TileGrid;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// Asks the segmentation server to warm the cells of the structure (cell) the user is segmenting (<c>PrefetchCell</c>),
    /// so the clicks on the sections that follow find their tiles and embeddings held.
    /// </summary>
    /// <remarks>
    /// <list type="bullet">
    /// <item><see cref="Begin"/> runs when a segmentation command starts on an existing structure; the server works outward in
    /// Z from the current section.</item>
    /// <item>A section change re-sends the same structure from the new section (<see cref="OnSectionChanged"/>), debounced by
    /// <see cref="SectionDebounceMs"/> so a wheel scroll through sections sends one call. It stops re-sending
    /// <see cref="IdleLimit"/> after the last segmentation on the structure; the server's own idle limit then ends the queue.</item>
    /// <item>The structure stays active after the command ends, so the warming continues while the user moves on; a new
    /// structure replaces it and <see cref="Cancel"/> (closing the viewer) clears it with structure 0.</item>
    /// <item>Every call carries a higher <c>generation</c>, so the server applies only the latest.</item>
    /// <item>The call is best effort: failures are logged, never retried. A server without the RPC (UNIMPLEMENTED) is logged
    /// once and not called again in this run.</item>
    /// </list>
    /// </remarks>
    internal sealed class CellPrefetch
    {
        /// <summary>Quiet time after the last section change before the new start section is sent.</summary>
        public const int SectionDebounceMs = 300;

        /// <summary>How long after the last segmentation on the structure section changes still re-send it.</summary>
        public static readonly TimeSpan IdleLimit = TimeSpan.FromMinutes(10);

        private const int CallDeadlineSeconds = 30;

        /// <summary>The one instance the viewer uses.</summary>
        public static CellPrefetch Shared { get; } = new(SectionDebounceMs, () => DateTime.UtcNow);

        private readonly object gate = new();

        /// <summary>
        /// Names this viewer to the server (<c>client_id</c>), picked once for the instance's lifetime. The server keeps one
        /// queue and one generation per client id, since every user behind the proxy shares one peer address.
        /// </summary>
        public string ClientId { get; } = Guid.NewGuid().ToString("N");

        private readonly int debounceMs;
        private readonly Func<DateTime> utcNow;
        private Func<PrefetchCellRequest, Task<PrefetchCellResponse>>? send;
        private long generation;
        private long annotationContextId;
        private long structureId;
        private TileGrid? grid;
        private DateTime lastSegmentationUtc;
        private int? pendingSection;
        private Timer? debounceTimer;
        private bool unimplemented;

        /// <param name="debounceMs">Quiet time before a section change is sent; <see cref="Timeout.Infinite"/> sends only on
        /// <see cref="SendPendingSectionAsync"/> (tests).</param>
        /// <param name="utcNow">The clock the idle limit is measured with.</param>
        internal CellPrefetch(int debounceMs, Func<DateTime> utcNow)
        {
            this.debounceMs = debounceMs;
            this.utcNow = utcNow;
        }

        /// <summary>The structure being warmed, 0 when none.</summary>
        public long StructureId
        {
            get { lock (gate) return structureId; }
        }

        /// <summary>The <c>PrefetchCell</c> call for <paramref name="client"/>, with this class's deadline.</summary>
        public static Func<PrefetchCellRequest, Task<PrefetchCellResponse>> SenderFor(SegmentationService.SegmentationServiceClient client) =>
            request => client.PrefetchCellAsync(request, deadline: DateTime.UtcNow.AddSeconds(CallDeadlineSeconds)).ResponseAsync;

        /// <summary>
        /// Starts (or refreshes) warming <paramref name="structure"/> from <paramref name="section"/>. Called when a segmentation
        /// command starts on it; counts as a segmentation for the idle limit.
        /// </summary>
        /// <param name="sender">The <c>PrefetchCell</c> call (<see cref="SenderFor"/>).</param>
        /// <param name="contextId">The annotation context the structure is in.</param>
        /// <param name="structure">The structure whose own locations are warmed.</param>
        /// <param name="tileGrid">The grid a click on this section would send in mosaic space (volume, channel, transform).</param>
        /// <param name="section">The section to work out from.</param>
        public Task Begin(Func<PrefetchCellRequest, Task<PrefetchCellResponse>> sender, long contextId, long structure, TileGrid tileGrid, int section)
        {
            if (structure <= 0 || contextId <= 0)
                return Task.CompletedTask;

            PrefetchCellRequest request;
            lock (gate)
            {
                if (unimplemented)
                    return Task.CompletedTask;

                send = sender;
                annotationContextId = contextId;
                structureId = structure;
                grid = tileGrid;
                lastSegmentationUtc = utcNow();
                pendingSection = null;
                request = NextRequestUnlocked(section);
            }

            return SendAsync(sender, request);
        }

        /// <summary>
        /// The viewer moved to <paramref name="section"/>: re-send the active structure from there after the debounce, unless
        /// the idle limit has passed.
        /// </summary>
        public void OnSectionChanged(int section)
        {
            lock (gate)
            {
                if (!IsLiveUnlocked())
                    return;

                pendingSection = section;
                if (debounceMs == Timeout.Infinite)
                    return;

                debounceTimer ??= new Timer(_ => _ = SendPendingSectionAsync(), null, Timeout.Infinite, Timeout.Infinite);
                debounceTimer.Change(debounceMs, Timeout.Infinite);
            }
        }

        /// <summary>Sends the section change waiting on the debounce, if any.</summary>
        internal Task SendPendingSectionAsync()
        {
            Func<PrefetchCellRequest, Task<PrefetchCellResponse>>? sender;
            PrefetchCellRequest request;
            lock (gate)
            {
                if (pendingSection is not int section || !IsLiveUnlocked())
                {
                    pendingSection = null;
                    return Task.CompletedTask;
                }

                pendingSection = null;
                sender = send!;
                request = NextRequestUnlocked(section);
            }

            return SendAsync(sender, request);
        }

        /// <summary>Stops the warming: sends structure 0 when a structure is active. Called when the viewer closes.</summary>
        public Task Cancel()
        {
            Func<PrefetchCellRequest, Task<PrefetchCellResponse>>? sender;
            PrefetchCellRequest request;
            lock (gate)
            {
                pendingSection = null;
                debounceTimer?.Change(Timeout.Infinite, Timeout.Infinite);
                if (structureId == 0 || send is null || unimplemented)
                {
                    structureId = 0;
                    return Task.CompletedTask;
                }

                sender = send;
                request = new PrefetchCellRequest
                {
                    AnnotationContextId = annotationContextId,
                    StructureId = 0,
                    Generation = ++generation,
                    ClientId = ClientId,
                };
                structureId = 0;
                grid = null;
            }

            return SendAsync(sender, request);
        }

        private bool IsLiveUnlocked() =>
            !unimplemented && structureId != 0 && send is not null && grid is not null && utcNow() - lastSegmentationUtc <= IdleLimit;

        private PrefetchCellRequest NextRequestUnlocked(int section) => new()
        {
            AnnotationContextId = annotationContextId,
            StructureId = structureId,
            Grid = grid!.Clone(),
            StartSection = section,
            Generation = ++generation,
            ClientId = ClientId,
        };

        private async Task SendAsync(Func<PrefetchCellRequest, Task<PrefetchCellResponse>> sender, PrefetchCellRequest request)
        {
            string what = $"PrefetchCell context={request.AnnotationContextId} structure={request.StructureId} " +
                          $"start={(request.HasStartSection ? request.StartSection.ToString() : "-")} gen={request.Generation}";
            try
            {
                PrefetchCellResponse reply = await sender(request).ConfigureAwait(false);
                SegmentationDiag.Log(
                    $"{what} superseded={reply.Superseded} locations={reply.Locations} sections={reply.Sections} " +
                    $"queued={reply.TilesQueued} held={reply.TilesHeld} skipped={reply.TilesSkipped}");
            }
            catch (RpcException ex) when (ex.StatusCode == StatusCode.Unimplemented)
            {
                lock (gate)
                {
                    if (unimplemented)
                        return;
                    unimplemented = true;
                    structureId = 0;
                }

                SegmentationDiag.Log($"{what}: the server does not offer PrefetchCell; not called again in this run");
            }
            catch (RpcException ex)
            {
                SegmentationDiag.Log($"{what} failed: {ex.StatusCode} {ex.Status.Detail}");
            }
            catch (Exception ex)
            {
                SegmentationDiag.Log($"{what} failed: {ex.Message}");
            }
        }
    }
}
