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
    /// The table is a copy of the VikingShared catalog (DBVersion 112): every write goes through
    /// <see cref="ISharedStructureTypeCatalog"/>, which copies it into every annotation database.
    /// </summary>
    public class PermittedStructureLinksService : Viking.AnnotationServiceTypes.gRPC.V1.Protos.PermittedStructureLinks.PermittedStructureLinksBase
    {
        private readonly AnnotationContext _context;
        private readonly ISharedStructureTypeCatalog _catalog;
        private readonly ILogger<PermittedStructureLinksService> _logger;

        /// <summary><paramref name="catalog"/> defaults to the procedures on <paramref name="context"/>'s database.</summary>
        public PermittedStructureLinksService(AnnotationContext context, ILogger<PermittedStructureLinksService> logger,
            ISharedStructureTypeCatalog catalog = null)
        {
            _logger = logger;
            _context = context;
            _catalog = catalog ?? new SqlSharedStructureTypeCatalog(context);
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
        /// Inserts one permitted link in every annotation database and returns the stored row. Throws InvalidArgument
        /// when the request carries no link; the catalog's refusals map through <see cref="SharedCatalogRefusal"/>:
        /// NotFound ("Structure types not found: ...") when the source or target type does not exist, AlreadyExists
        /// when a link with that source and target exists. The key is directional: the reverse pair is a different link.
        /// </summary>
        public override async Task<CreatePermittedStructureLinkResponse> CreatePermittedStructureLink(CreatePermittedStructureLinkRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var link = request.NewObj
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "A permitted structure link is required"));
                await _catalog.InsertLinkAsync(link.SourceTypeId, link.TargetTypeId, link.Bidirectional, ct);
                return new CreatePermittedStructureLinkResponse { Result = (await StoredAsync(link, ct)).ToProtobufMessage() };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(CreatePermittedStructureLink), e, context); }
        }

        /// <summary>
        /// Applies the batch in order, one catalog call per row, each committed on its own (in every annotation
        /// database). <c>Sucess</c> is false, and only that row is skipped, when the catalog refuses it
        /// (<see cref="SharedCatalogRefusal"/>): an insert whose link exists or names a type that does not exist, an
        /// update or delete whose link does not exist. Only <c>Bidirectional</c> can change on update. A delete echoes
        /// the request key. A change whose action is not a <see cref="DBAction"/> value fails its own row. Any other
        /// failure ends the batch with the rows before it applied.
        /// </summary>
        public override async Task<UpdatePermittedStructureLinksResponse> UpdatePermittedStructureLinks(UpdatePermittedStructureLinksRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var response = new UpdatePermittedStructureLinksResponse();

                foreach (var r in request.Changes)
                {
                    PermittedStructureLinkChangeResponse rowResponse;
                    try
                    {
                        rowResponse = r.Action switch
                        {
                            DBAction.None => new PermittedStructureLinkChangeResponse { Sucess = true },
                            DBAction.Insert => await InsertRowAsync(r.Result, ct),
                            DBAction.Update => await UpdateRowAsync(r.Result, ct),
                            DBAction.Delete => await DeleteRowAsync(r.Result, ct),
                            _ => new PermittedStructureLinkChangeResponse { Sucess = false },
                        };
                    }
                    catch (SharedCatalogRefusal refusal)
                    {
                        _logger.LogWarning("UpdatePermittedStructureLinks row refused by the shared structure type catalog ({Number}): {Reason}",
                            refusal.Number, refusal.Message);
                        rowResponse = new PermittedStructureLinkChangeResponse { Sucess = false };
                    }

                    rowResponse.Action = r.Action;
                    response.Changes.Add(rowResponse);
                }

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(UpdatePermittedStructureLinks), e, context); }
        }

        private async Task<PermittedStructureLinkChangeResponse> InsertRowAsync(ProtoPermittedStructureLink link, CancellationToken ct)
        {
            await _catalog.InsertLinkAsync(link.SourceTypeId, link.TargetTypeId, link.Bidirectional, ct);
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = (await StoredAsync(link, ct)).ToProtobufMessage() };
        }

        private async Task<PermittedStructureLinkChangeResponse> UpdateRowAsync(ProtoPermittedStructureLink link, CancellationToken ct)
        {
            await _catalog.UpdateLinkAsync(link.SourceTypeId, link.TargetTypeId, link.Bidirectional, ct);
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = (await StoredAsync(link, ct)).ToProtobufMessage() };
        }

        private async Task<PermittedStructureLinkChangeResponse> DeleteRowAsync(ProtoPermittedStructureLink link, CancellationToken ct)
        {
            await _catalog.DeleteLinkAsync(link.SourceTypeId, link.TargetTypeId, ct);
            // Echo the request key so clients can reconcile DeletedIDs without a row read.
            return new PermittedStructureLinkChangeResponse { Sucess = true, Result = link };
        }

        /// <summary>The stored link with this key, read after a catalog call committed it.</summary>
        private Task<EfPermittedStructureLink> StoredAsync(ProtoPermittedStructureLink key, CancellationToken ct) =>
            _context.PermittedStructureLinks.AsNoTracking()
                .FirstAsync(p => p.SourceTypeId == key.SourceTypeId && p.TargetTypeId == key.TargetTypeId, ct);
    }
}
