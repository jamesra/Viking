using Grpc.Core;
using gRPCAnnotationService.Protos;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.DataModel.Annotation;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using EfPermittedStructureLink = Viking.DataModel.Annotation.PermittedStructureLink;
using ProtoPermittedStructureLink = Viking.AnnotationServiceTypes.gRPC.V1.Protos.PermittedStructureLink;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Allowed type-to-type link rules. Composite key is SourceTypeId+TargetTypeId, not a long ID.
    /// Clients load this after StructureTypes so the updater can attach rules to types already in cache.
    /// </summary>
    public class PermittedStructureLinksService : Viking.AnnotationServiceTypes.gRPC.V1.Protos.PermittedStructureLinks.PermittedStructureLinksBase
    {
        private readonly AnnotationContext _context;
        private readonly ILogger<PermittedStructureLinksService> _logger;
        public PermittedStructureLinksService(AnnotationContext context, ILogger<PermittedStructureLinksService> logger)
        {
            _logger = logger;
            _context = context;
        }

        /// <summary>Full table. No incremental watermark.</summary>
        public override async Task<GetPermittedStructureLinksResponse> GetPermittedStructureLinks(GetPermittedStructureLinksRequest request, ServerCallContext context)
        {
            try
            {
                var rows = await _context.PermittedStructureLinks.AsNoTracking()
                    .ToListAsync(context.CancellationToken);
                var response = new GetPermittedStructureLinksResponse();
                response.PermittedLinks.AddRange(rows.Select(p => p.ToProtobufMessage()));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetPermittedStructureLinks), e, context); }
        }

        /// <summary>
        /// Inserts one permitted link and returns the stored row. Throws InvalidArgument when the request carries no
        /// link, NotFound, naming the missing type IDs and saving nothing, when the source or target structure type does
        /// not exist, and then AlreadyExists, naming the pair and leaving the stored row unchanged, when a link with
        /// that source and target is stored. The key is directional: the reverse pair is a different link.
        /// </summary>
        public override async Task<CreatePermittedStructureLinkResponse> CreatePermittedStructureLink(CreatePermittedStructureLinkRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                if (request.NewObj == null)
                    throw new RpcException(new Status(StatusCode.InvalidArgument, "A permitted structure link is required"));
                var named = new[] { request.NewObj.SourceTypeId, request.NewObj.TargetTypeId };
                var live = await LiveStructureTypeIdsAsync(named, ct);
                var missing = named.Distinct().Where(id => !live.Contains(id)).ToArray();
                if (missing.Length > 0)
                    throw new RpcException(new Status(StatusCode.NotFound, $"Structure types not found: {string.Join(", ", missing)}"));

                if (await FindLiveAsync(request.NewObj, ct) != null)
                    throw new RpcException(new Status(StatusCode.AlreadyExists,
                        $"Permitted structure link already exists: {request.NewObj.SourceTypeId} -> {request.NewObj.TargetTypeId}"));

                var new_obj = request.NewObj.ToPermittedStructureLink();
                var ef_result = await _context.PermittedStructureLinks.AddAsync(new_obj, ct);
                await _context.SaveChangesAsync(ct);

                return new CreatePermittedStructureLinkResponse
                {
                    Result = ef_result.Entity.ToProtobufMessage()
                };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(CreatePermittedStructureLink), e, context); }
        }

        /// <summary>
        /// Applies a batch of insert, update, and delete changes in order, in one save. Each change sees
        /// the changes before it: <c>Sucess</c> is false, and only that row is skipped, for an insert whose
        /// row (keyed by source and target type) already exists or is queued, or that names a source or
        /// target type that does not exist (see <see cref="LiveStructureTypeIdsAsync"/>), and for an update
        /// or delete whose row does not exist or was deleted earlier in the batch. Only <c>Bidirectional</c>
        /// can change on update. A delete echoes the request key. A change whose action is not a <see cref="DBAction"/>
        /// value fails its own row.
        /// </summary>
        public override async Task<UpdatePermittedStructureLinksResponse> UpdatePermittedStructureLinks(UpdatePermittedStructureLinksRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var response = new UpdatePermittedStructureLinksResponse();
                var liveTypes = await LiveStructureTypeIdsAsync(request.Changes.Where(c => c.Action == DBAction.Insert)
                    .SelectMany(c => new[] { c.Result.SourceTypeId, c.Result.TargetTypeId }), ct);

                foreach (var r in request.Changes)
                {
                    var row_response = r.Action switch
                    {
                        DBAction.None => new PermittedStructureLinkChangeResponse { Sucess = true },
                        DBAction.Insert => await QueueInsertAsync(r.Result, liveTypes, ct),
                        DBAction.Update => await QueueUpdateAsync(r.Result, ct),
                        DBAction.Delete => await QueueDeleteAsync(r.Result, ct),
                        _ => new PermittedStructureLinkChangeResponse { Sucess = false },
                    };
                    row_response.Action = r.Action;
                    response.Changes.Add(row_response);
                }

                await _context.SaveChangesAsync(ct);

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(UpdatePermittedStructureLinks), e, context); }
        }

        /// <summary>
        /// Adds one insert of an <see cref="UpdatePermittedStructureLinks"/> batch to the change tracker and replies with
        /// the queued row. Fails the row, adding nothing, when its source or target type is outside
        /// <paramref name="liveTypes"/> or a link with its key exists as the batch so far leaves it.
        /// </summary>
        private async Task<PermittedStructureLinkChangeResponse> QueueInsertAsync(ProtoPermittedStructureLink link,
            HashSet<long> liveTypes, CancellationToken ct)
        {
            if (!liveTypes.Contains(link.SourceTypeId) || !liveTypes.Contains(link.TargetTypeId)
                || await FindLiveAsync(link, ct) != null)
                return new PermittedStructureLinkChangeResponse { Sucess = false };

            var inserted = await _context.PermittedStructureLinks.AddAsync(link.ToPermittedStructureLink(), ct);
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = inserted.Entity.ToProtobufMessage() };
        }

        /// <summary>
        /// Sets <c>Bidirectional</c> on the link with this key, the only field an update of an
        /// <see cref="UpdatePermittedStructureLinks"/> batch changes, and replies with the row. Fails the row when the link
        /// is absent as the batch so far leaves it.
        /// </summary>
        private async Task<PermittedStructureLinkChangeResponse> QueueUpdateAsync(ProtoPermittedStructureLink link, CancellationToken ct)
        {
            var psl = await FindLiveAsync(link, ct);
            if (psl == null)
                return new PermittedStructureLinkChangeResponse { Sucess = false };

            // Tracked (stored, or queued by this batch), so change tracking saves the new value.
            psl.Bidirectional = link.Bidirectional;
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = psl.ToProtobufMessage() };
        }

        /// <summary>
        /// Marks the link with this key for removal by the <see cref="UpdatePermittedStructureLinks"/> batch's save. Fails
        /// the row when the link is absent as the batch so far leaves it.
        /// </summary>
        private async Task<PermittedStructureLinkChangeResponse> QueueDeleteAsync(ProtoPermittedStructureLink link, CancellationToken ct)
        {
            var EF_remove_row = await FindLiveAsync(link, ct);
            if (EF_remove_row == null)
                return new PermittedStructureLinkChangeResponse { Sucess = false };

            _context.PermittedStructureLinks.Remove(EF_remove_row);
            // Echo the request key so clients can reconcile DeletedIDs without a row read.
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = link };
        }

        /// <summary>
        /// The stored types among the source and target types <paramref name="ids"/> names.
        /// FK_PermittedStructureLink_SourceType and _TargetType would fail the save of a link naming any other
        /// type as a generic Unknown failure (and roll back a whole batch), so callers refuse that link first.
        /// No IDs cost no query.
        /// </summary>
        private async Task<HashSet<long>> LiveStructureTypeIdsAsync(IEnumerable<long> ids, CancellationToken ct)
        {
            var named = ids.ToArray();

            var live = new HashSet<long>();
            if (named.Length == 0)
                return live;

            foreach (var chunk in named.DistinctChunk())
                live.UnionWith(await _context.StructureTypes.AsNoTracking()
                    .Where(t => chunk.Contains(t.Id)).Select(t => t.Id).ToListAsync(ct));

            return live;
        }

        /// <summary>
        /// The link with this key as the batch so far leaves it: Find looks in the change tracker before the
        /// database, so a row queued by an earlier insert is found, and one queued for delete counts as absent.
        /// </summary>
        private async Task<EfPermittedStructureLink> FindLiveAsync(ProtoPermittedStructureLink key, CancellationToken ct)
        {
            var row = await _context.PermittedStructureLinks.FindAsync(new object[] { key.SourceTypeId, key.TargetTypeId }, ct);
            return row == null || _context.Entry(row).State == EntityState.Deleted ? null : row;
        }
    }
}
