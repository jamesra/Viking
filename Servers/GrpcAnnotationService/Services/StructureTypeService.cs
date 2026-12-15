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
using EfStructureType = Viking.DataModel.Annotation.StructureType;
using ProtoStructureType = Viking.AnnotationServiceTypes.gRPC.V1.Protos.StructureType;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Structure-type table. Clients load it in full at startup (GetStructureTypes); there is no
    /// incremental DeletedIds API. ParentId 0 in proto is "no parent" — converters use HasParentId.
    /// The table is a copy of the VikingShared catalog (DBVersion 112): every write goes through
    /// <see cref="ISharedStructureTypeCatalog"/>, which gives the ID and copies the change into every annotation
    /// database. Types are never deleted; a delete marks the type obsolete.
    /// </summary>
    public class StructureTypeService : Viking.AnnotationServiceTypes.gRPC.V1.Protos.AnnotateStructureTypes.AnnotateStructureTypesBase
    {
        private readonly AnnotationContext _context;
        private readonly ISharedStructureTypeCatalog _catalog;
        private readonly ILogger<StructureTypeService> _logger;

        /// <summary><paramref name="catalog"/> defaults to the procedures on <paramref name="context"/>'s database.</summary>
        public StructureTypeService(AnnotationContext context, ILogger<StructureTypeService> logger,
            ISharedStructureTypeCatalog catalog = null)
        {
            _logger = logger;
            _context = context;
            _catalog = catalog ?? new SqlSharedStructureTypeCatalog(context);
        }

        /// <summary>
        /// Creates one type in every annotation database, stamped with the caller's name; the catalog sets
        /// Created/LastModified. The response carries the stored row with the ID the catalog allocated. Throws
        /// InvalidArgument when the request carries no structure type; the catalog's refusals map through
        /// <see cref="SharedCatalogRefusal"/>: NotFound ("Structure Type ID n not found") for a missing parent,
        /// AlreadyExists for a name already used (case-insensitive), FailedPrecondition when this database does not
        /// share types.
        /// </summary>
        public override async Task<CreateStructureTypeResponse> CreateStructureType(CreateStructureTypeRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var row = (request.Obj
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "A structure type is required"))).ToStructureType();
                row.Username = AnnotationRpc.CallerName(context);

                var id = await _catalog.CreateAsync(row, ct);
                return new CreateStructureTypeResponse { Result = (await StoredAsync(id, ct)).ToProtobufMessage() };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(CreateStructureType), e, context); }
        }

        /// <summary>Single type by Id; throws RpcException NotFound (not Internal) when it does not exist.</summary>
        public override async Task<GetStructureTypeByIDResponse> GetStructureTypeByID(GetStructureTypeByIDRequest request, ServerCallContext context)
        {
            try
            {
                var obj = await _context.StructureTypes.AsNoTracking()
                    .FirstOrDefaultAsync(t => t.Id == request.Id, context.CancellationToken);
                if (obj == null)
                    throw new RpcException(new Status(StatusCode.NotFound, $"Structure Type ID {request.Id} not found"));

                return new GetStructureTypeByIDResponse { Result = obj.ToProtobufMessage() };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetStructureTypeByID), e, context); }
        }

        /// <summary>Entire type table. Clients must CallOnCollectionChanged so RootObjects/Children wire.</summary>
        public override async Task<GetStructureTypesResponse> GetStructureTypes(GetStructureTypesRequest request, ServerCallContext context)
        {
            try
            {
                var rows = await _context.StructureTypes.AsNoTracking().ToListAsync(context.CancellationToken);
                var response = new GetStructureTypesResponse();
                response.Results.AddRange(rows.Select(t => t.ToProtobufMessage()));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetStructureTypes), e, context); }
        }

        /// <summary>Types for the requested Ids, queried in chunks; Ids that do not exist are silently omitted.</summary>
        public override async Task<GetStructureTypesByIDsResponse> GetStructureTypesByIDs(GetStructureTypesByIDsRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var response = new GetStructureTypesByIDsResponse();
                foreach (var chunk in request.Ids.DistinctChunk())
                {
                    var rows = await _context.StructureTypes.AsNoTracking()
                        .Where(t => chunk.Contains(t.Id)).ToListAsync(ct);
                    response.Results.AddRange(rows.Select(t => t.ToProtobufMessage()));
                }

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetStructureTypesByIDs), e, context); }
        }

        /// <summary>
        /// Applies the batch in order, one catalog call per row, each committed on its own (in every annotation
        /// database) before the next row runs. A row the catalog refuses (<see cref="SharedCatalogRefusal"/>: missing
        /// parent or type, duplicate name, a move under the type itself or a descendant) sets Success=false and leaves
        /// the other rows applied. A create replies with the stored row and its new ID. An update replies with the
        /// stored row; when its Obsolete differs from the stored one it also marks the type obsolete or current. A
        /// delete marks the type obsolete (types are never deleted) and replies with the stored row in Updated.
        /// Any other failure (connection, cancellation) ends the batch with the rows before it applied.
        /// </summary>
        public override async Task<UpdateStructureTypesResponse> Update(UpdateStructureTypesRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var username = AnnotationRpc.CallerName(context);
                var response = new UpdateStructureTypesResponse();

                foreach (var req in request.Objs)
                {
                    try
                    {
                        response.Results.Add(req.ActionCase switch
                        {
                            StructureTypeChangeRequest.ActionOneofCase.Create => await CreateRowAsync(req.Create, username, ct),
                            StructureTypeChangeRequest.ActionOneofCase.Update => await UpdateRowAsync(req.Update, username, ct),
                            StructureTypeChangeRequest.ActionOneofCase.Delete => await ObsoleteRowAsync(req.Delete, username, ct),
                            _ => new StructureTypeChangeResponse { Success = false },
                        });
                    }
                    catch (SharedCatalogRefusal refusal)
                    {
                        _logger.LogWarning("Update row refused by the shared structure type catalog ({Number}): {Reason}",
                            refusal.Number, refusal.Message);
                        response.Results.Add(new StructureTypeChangeResponse { Success = false });
                    }
                }

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(Update), e, context); }
        }

        /// <summary>One create of an <see cref="Update"/> batch: the stored row, with its new ID, in Created.</summary>
        private async Task<StructureTypeChangeResponse> CreateRowAsync(ProtoStructureType create, string username, CancellationToken ct)
        {
            var row = create.ToStructureType();
            row.Username = username;
            var id = await _catalog.CreateAsync(row, ct);
            return new StructureTypeChangeResponse { Success = true, Created = (await StoredAsync(id, ct)).ToProtobufMessage() };
        }

        /// <summary>
        /// One update of an <see cref="Update"/> batch: the proto's fields over the stored row, then Obsolete when it
        /// changes. Fails the row when the type does not exist.
        /// </summary>
        private async Task<StructureTypeChangeResponse> UpdateRowAsync(ProtoStructureType update, string username, CancellationToken ct)
        {
            var row = await _context.StructureTypes.AsNoTracking().FirstOrDefaultAsync(t => t.Id == update.Id, ct);
            if (row == null)
                return new StructureTypeChangeResponse { Success = false };

            var wasObsolete = row.Obsolete;
            update.Sync(ref row);
            row.Username = username;
            await _catalog.UpdateAsync(row, ct);
            if (update.Obsolete != wasObsolete)
                await _catalog.SetObsoleteAsync(row.Id, update.Obsolete, username, ct);

            return new StructureTypeChangeResponse { Success = true, Updated = (await StoredAsync(row.Id, ct)).ToProtobufMessage() };
        }

        /// <summary>One delete of an <see cref="Update"/> batch: the type is marked obsolete and replied in Updated.</summary>
        private async Task<StructureTypeChangeResponse> ObsoleteRowAsync(long id, string username, CancellationToken ct)
        {
            await _catalog.SetObsoleteAsync(id, true, username, ct);
            return new StructureTypeChangeResponse { Success = true, Updated = (await StoredAsync(id, ct)).ToProtobufMessage() };
        }

        /// <summary>The stored row, read after a catalog call committed it.</summary>
        private Task<EfStructureType> StoredAsync(long id, CancellationToken ct) =>
            _context.StructureTypes.AsNoTracking().FirstAsync(t => t.Id == id, ct);
    }
}
