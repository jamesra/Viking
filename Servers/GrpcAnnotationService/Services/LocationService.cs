using Google.Protobuf.WellKnownTypes;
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
using EfLocation = Viking.DataModel.Annotation.Location;
using EfLocationLink = Viking.DataModel.Annotation.LocationLink;
using EfStructureLink = Viking.DataModel.Annotation.StructureLink;
using ProtoLocation = Viking.AnnotationServiceTypes.gRPC.V1.Protos.Location;
using ProtoLocationLink = Viking.AnnotationServiceTypes.gRPC.V1.Protos.LocationLink;
using ProtoRectangle = Viking.gRPC.Geometry.V1.Rectangle;
using ProtoStructure = Viking.AnnotationServiceTypes.gRPC.V1.Protos.Structure;
using ProtoStructureLink = Viking.AnnotationServiceTypes.gRPC.V1.Protos.StructureLink;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Location and location-link RPCs. Links ride on Location.Links (AttachLocationLinksAsync);
    /// by-ID reads have no DeletedIds — a requested ID absent from Results is missing.
    /// Incremental *Changes* RPCs stamp QueryExecutedTime before the read and return DeletedIds
    /// only when ModifiedAfter is set.
    /// </summary>
    public class LocationService : Viking.AnnotationServiceTypes.gRPC.V1.Protos.AnnotateLocations.AnnotateLocationsBase
    {
        private readonly AnnotationContext _context;
        private readonly ILogger<LocationService> _logger;

        public LocationService(AnnotationContext context, ILogger<LocationService> logger)
        {
            _logger = logger;
            _context = context;
        }

        #region Reads

        /// <summary>
        /// One location by ID, with its links attached. Throws NotFound when the ID does not exist.
        /// </summary>
        public override async Task<GetLocationByIDResponse> GetLocationByID(GetLocationByIDRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var obj = await _context.Locations.AsNoTracking()
                    .FirstOrDefaultAsync(l => l.Id == request.Id, ct);
                if (obj == null)
                    throw new RpcException(new Status(StatusCode.NotFound, $"Location ID {request.Id} not found"));

                var result = obj.ToProtobufMessage();
                await AttachLocationLinksAsync(new[] { result }, ct);
                return new GetLocationByIDResponse { Result = result };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationByID), e, context); }
        }

        /// <summary>
        /// Found rows only. IDs not in Results were deleted or never existed — there is no DeletedIds field.
        /// </summary>
        public override async Task<GetLocationsByIDResponse> GetLocationsByID(GetLocationsByIDRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var response = new GetLocationsByIDResponse();
                foreach (var chunk in request.Ids.DistinctChunk())
                {
                    var rows = await _context.Locations.AsNoTracking()
                        .Where(l => chunk.Contains(l.Id)).ToListAsync(ct);
                    response.Results.AddRange(rows.Select(l => l.ToProtobufMessage()));
                }

                await AttachLocationLinksAsync(response.Results, ct);
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationsByID), e, context); }
        }

        /// <summary>
        /// Newest row by LastModified. Does not attach links — callers that need Links must fetch by ID.
        /// </summary>
        public override async Task<GetLastModifiedLocationResponse> GetLastModifiedLocation(GetLastModifiedLocationRequest request, ServerCallContext context)
        {
            try
            {
                var obj = await _context.Locations.AsNoTracking()
                    .OrderByDescending(l => l.LastModified)
                    .FirstOrDefaultAsync(context.CancellationToken);

                if (obj == null)
                    throw new RpcException(new Status(StatusCode.NotFound, "The volume contains no locations"));

                return new GetLastModifiedLocationResponse { Result = obj.ToProtobufMessage() };
            }
            catch (RpcException) { throw; }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLastModifiedLocation), e, context); }
        }

        /// <summary>
        /// IDs of the locations linked to the requested location, in either link direction.
        /// </summary>
        public override async Task<GetLinkedLocationsResponse> GetLinkedLocations(GetLinkedLocationsRequest request, ServerCallContext context)
        {
            try
            {
                var response = new GetLinkedLocationsResponse();
                response.Results.AddRange(await LinkedIdsOf(request.Id, context.CancellationToken));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLinkedLocations), e, context); }
        }

        /// <summary>
        /// All locations on a section (Z), with links attached. QueryExecutedTime is stamped before the read so a polling caller cannot miss a concurrent write.
        /// </summary>
        public override async Task<GetLocationsForSectionResponse> GetLocationsForSection(GetLocationsForSectionRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                // Stamp the time before reading so a caller polling for changes cannot miss a
                // write that lands while this query runs.
                var queryStart = DateTime.UtcNow;

                var rows = await _context.Locations.AsNoTracking()
                    .Where(l => l.Z == request.Section).ToListAsync(ct);

                var response = new GetLocationsForSectionResponse
                {
                    QueryExecutedTime = Timestamp.FromDateTime(queryStart)
                };
                response.Results.AddRange(rows.Select(l => l.ToProtobufMessage()));
                await AttachLocationLinksAsync(response.Results, ct);
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationsForSection), e, context); }
        }

        /// <summary>
        /// All locations belonging to a structure (ParentId), with links attached.
        /// </summary>
        public override async Task<GetStructureLocationsResponse> GetStructureLocations(GetStructureLocationsRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var rows = await _context.Locations.AsNoTracking()
                    .Where(l => l.ParentId == request.StructureId).ToListAsync(ct);

                var response = new GetStructureLocationsResponse();
                response.Results.AddRange(rows.Select(l => l.ToProtobufMessage()));
                await AttachLocationLinksAsync(response.Results, ct);
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetStructureLocations), e, context); }
        }

        /// <summary>
        /// Section delta. DeletedIds is empty when ModifiedAfter is unset (full section load).
        /// </summary>
        public override async Task<GetLocationChangesResponse> GetLocationChanges(GetLocationChangesRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var (_, queryExecutedTime, modifiedAfter) = BeginIncrementalQuery(request.ModifiedAfterThisUtcTime);

                var query = _context.Locations.AsNoTracking().Where(l => l.Z == request.Section);
                if (modifiedAfter.HasValue)
                    query = query.Where(l => l.LastModified > modifiedAfter.Value);

                var rows = await query.ToListAsync(ct);

                var response = new GetLocationChangesResponse
                {
                    QueryExecutedTime = queryExecutedTime
                };
                response.Results.AddRange(rows.Select(l => l.ToProtobufMessage()));
                await AttachLocationLinksAsync(response.Results, ct);
                response.DeletedIds.AddRange(await DeletedIdsSince(request.Section, modifiedAfter, ct));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationChanges), e, context); }
        }

        /// <summary>
        /// Mosaic-bbox delta. DeletedIds is section-scoped (plus rows with null Z so old watermarks stay complete).
        /// </summary>
        public override async Task<GetLocationChangesInMosaicRegionResponse> GetLocationChangesInMosaicRegion(GetLocationChangesInMosaicRegionRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var (_, queryExecutedTime, modifiedAfter) = BeginIncrementalQuery(request.ModifiedAfterThisUtcTime);

                var rows = await MosaicRegionQuery(request.Z, request.Region, request.MinRadius, modifiedAfter)
                    .ToListAsync(ct);

                var response = new GetLocationChangesInMosaicRegionResponse
                {
                    QueryExecutedTime = queryExecutedTime
                };
                response.Results.AddRange(rows.Select(l => l.ToProtobufMessage()));
                await AttachLocationLinksAsync(response.Results, ct);
                response.DeletedIds.AddRange(await DeletedIdsSince(request.Z, modifiedAfter, ct));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationChangesInMosaicRegion), e, context); }
        }

        /// <summary>
        /// Locations, parent structures, and links from SelectSectionAnnotationsInMosaicBounds.
        /// DeletedIds are location IDs only.
        /// </summary>
        public override async Task<GetAnnotationsInMosaicRegionResponse> GetAnnotationsInMosaicRegion(GetAnnotationsInMosaicRegionRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var (_, queryExecutedTime, modifiedAfter) = BeginIncrementalQuery(request.ModifiedAfterThisUtcTime);
                var loaded = await LoadMosaicAnnotationsAsync(request.Z, request.Region, request.MinRadius, modifiedAfter, ct);
                var response = new GetAnnotationsInMosaicRegionResponse
                {
                    Result = ToAnnotationSet(loaded),
                    QueryExecutedTime = queryExecutedTime
                };
                response.DeletedIds.AddRange(await DeletedIdsSince(request.Z, modifiedAfter, ct));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetAnnotationsInMosaicRegion), e, context); }
        }

        /// <summary>
        /// Same payload as GetLocationChangesInMosaicRegion, chunked. QueryExecutedTime is on the first
        /// chunk only; DeletedIds and IsLast are on the last chunk only.
        /// </summary>
        public override async Task StreamLocationChangesInMosaicRegion(
            GetLocationChangesInMosaicRegionRequest request,
            IServerStreamWriter<LocationRegionChunk> responseStream,
            ServerCallContext context)
        {
            try
            {
                var (_, queryExecutedTime, modifiedAfter) = BeginIncrementalQuery(request.ModifiedAfterThisUtcTime);
                var ct = context.CancellationToken;

                var batch = new List<EfLocation>(RegionStreamBatchSize);
                var isFirst = true;

                await foreach (var location in MosaicRegionQuery(request.Z, request.Region, request.MinRadius, modifiedAfter)
                                   .AsAsyncEnumerable()
                                   .WithCancellation(ct))
                {
                    batch.Add(location);
                    if (batch.Count < RegionStreamBatchSize)
                        continue;

                    var chunk = new LocationRegionChunk { IsLast = false };
                    if (isFirst)
                    {
                        chunk.QueryExecutedTime = queryExecutedTime;
                        isFirst = false;
                    }

                    chunk.Locations.AddRange(batch.Select(l => l.ToProtobufMessage()));
                    await AttachLocationLinksAsync(chunk.Locations, ct);
                    await responseStream.WriteAsync(chunk);
                    batch.Clear();
                }

                var final = new LocationRegionChunk { IsLast = true };
                if (isFirst)
                    final.QueryExecutedTime = queryExecutedTime;
                final.Locations.AddRange(batch.Select(l => l.ToProtobufMessage()));
                await AttachLocationLinksAsync(final.Locations, ct);
                final.DeletedIds.AddRange(await DeletedIdsSince(request.Z, modifiedAfter, ct));
                await responseStream.WriteAsync(final);
            }
            catch (OperationCanceledException) { throw; }
            catch (RpcException) { throw; }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(StreamLocationChangesInMosaicRegion), e, context); }
        }

        /// <summary>
        /// Same payload as GetAnnotationsInMosaicRegion, chunked after the stored procedure returns.
        /// QueryExecutedTime on first chunk; DeletedIds and IsLast on the last.
        /// </summary>
        public override async Task StreamAnnotationsInMosaicRegion(
            GetAnnotationsInMosaicRegionRequest request,
            IServerStreamWriter<AnnotationRegionChunk> responseStream,
            ServerCallContext context)
        {
            try
            {
                var (_, queryExecutedTime, modifiedAfter) = BeginIncrementalQuery(request.ModifiedAfterThisUtcTime);
                var ct = context.CancellationToken;

                var loaded = await LoadMosaicAnnotationsAsync(request.Z, request.Region, request.MinRadius, modifiedAfter, ct);
                var structures = loaded.Structures.Select(s => s.ToProtobufMessage()).ToList();
                AttachStructureLinks(structures, loaded.StructureLinks);
                var locations = loaded.Locations.Select(l => l.ToProtobufMessage()).ToList();

                var isFirst = true;
                var offset = 0;
                while (offset < locations.Count)
                {
                    var take = Math.Min(RegionStreamBatchSize, locations.Count - offset);
                    var isLast = offset + take >= locations.Count;
                    var chunk = new AnnotationRegionChunk
                    {
                        IsLast = isLast,
                        Partial = new AnnotationSet()
                    };
                    if (isFirst)
                    {
                        chunk.QueryExecutedTime = queryExecutedTime;
                        chunk.Partial.Structures.AddRange(structures);
                        isFirst = false;
                    }

                    chunk.Partial.Locations.AddRange(locations.Skip(offset).Take(take));
                    if (isLast)
                        chunk.DeletedIds.AddRange(await DeletedIdsSince(request.Z, modifiedAfter, ct));
                    await responseStream.WriteAsync(chunk);
                    offset += take;
                }

                if (isFirst)
                {
                    var empty = new AnnotationRegionChunk
                    {
                        IsLast = true,
                        QueryExecutedTime = queryExecutedTime,
                        Partial = new AnnotationSet()
                    };
                    empty.Partial.Structures.AddRange(structures);
                    empty.DeletedIds.AddRange(await DeletedIdsSince(request.Z, modifiedAfter, ct));
                    await responseStream.WriteAsync(empty);
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (RpcException) { throw; }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(StreamAnnotationsInMosaicRegion), e, context); }
        }

        /// <summary>
        /// Links touching a section, plus links deleted since ModifiedAfterThisTime. Pre-SQL dates mean no lower bound. Deleted is empty when the deleted-links table is missing.
        /// </summary>
        public override async Task<GetLocationLinksForSectionResponse> GetLocationLinksForSection(GetLocationLinksForSectionRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var queryStart = DateTime.UtcNow;
                // Clients pass 0 (or other pre-SQL dates) to mean "no lower bound". SqlDateTime
                // cannot represent DateTime.FromBinary(0), so skip the filter in that case.
                var modifiedAfter = ModifiedAfterOrNull(request.ModifiedAfterThisTime);

                // Use the section TVF (same as WCF). Joining LocationLink → Location.Z goes
                // through the circle-shape interceptor and fails on production CurvePolygons.
                var response = new GetLocationLinksForSectionResponse
                {
                    QueryExecutedTime = Timestamp.FromDateTime(queryStart)
                };
                if (modifiedAfter.HasValue)
                {
                    var rows = await _context.SectionLocationLinksModifiedAfterDate(request.Section, modifiedAfter.Value)
                        .ToListAsync(ct);
                    response.Results.AddRange(rows.Select(l => new ProtoLocationLink { SourceId = l.A, TargetId = l.B }));
                }
                else
                {
                    var rows = await _context.SectionLocationLinks(request.Section).ToListAsync(ct);
                    response.Results.AddRange(rows.Select(l => new ProtoLocationLink { SourceId = l.A, TargetId = l.B }));
                }

                try
                {
                    response.Deleted.AddRange(await DeletedLocationLinksSince(request.Section, modifiedAfter, ct));
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    // WCF always returned an empty deleted list; the table is optional on older DBs.
                    _logger.LogWarning(e, "DeletedLocationLinks unavailable for section {Section}", request.Section);
                }

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationLinksForSection), e, context); }
        }

        /// <summary>
        /// Links touching any location on the section whose position is inside the mosaic bounding box and whose radius is at least MinRadius.
        /// </summary>
        public override async Task<GetLocationLinksForSectionInMosaicRegionResponse> GetLocationLinksForSectionInMosaicRegion(GetLocationLinksForSectionInMosaicRegionRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var bbox = request.Bbox
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "A bounding box is required"));
                // Filter locations on scalar columns only. Joining LocationLink → Location
                // pulled MosaicShape/VolumeShape and broke under the circle interceptor.
                var locationIds = await _context.Locations.AsNoTracking()
                    .Where(l => l.Z == request.Section
                                && l.X >= bbox.XMin && l.X <= bbox.XMax
                                && l.Y >= bbox.YMin && l.Y <= bbox.YMax
                                && l.Radius >= request.MinRadius)
                    .Select(l => l.Id)
                    .ToListAsync(ct);

                var links = await LocationLinksTouchingAsync(locationIds, ct);

                var response = new GetLocationLinksForSectionInMosaicRegionResponse();
                response.Results.AddRange(links.Select(ToProtobufMessage));
                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(GetLocationLinksForSectionInMosaicRegion), e, context); }
        }

        #endregion

        #region Writes

        /// <summary>
        /// Inserts the row, then PersistCircleShapesIfNeededAsync. NTS cannot write SQL CurvePolygon;
        /// circles are stored as POINT until that SQL update. Throws InvalidArgument when the request carries no
        /// location, and NotFound, before anything is saved, when ParentId names no structure or Links name a location
        /// that does not exist.
        /// </summary>
        public override async Task<CreateLocationResponse> CreateLocation(CreateLocationRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var obj = request.Obj
                    ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "A location is required"));
                var username = AnnotationRpc.CallerName(context);
                var row = NewLocationRow(obj, username);
                if (!await _context.Structures.AsNoTracking().AnyAsync(s => s.Id == row.ParentId, ct))
                    throw new RpcException(new Status(StatusCode.NotFound, $"Structure not found: {row.ParentId}"));
                await ThrowIfLocationsMissingAsync(_context, obj.Links.Where(peer => peer != 0), ct);

                await using var tx = await _context.Database.BeginTransactionAsync(ct);

                var added = await _context.Locations.AddAsync(row, ct);
                await _context.SaveChangesAsync(ct);
                await PersistCircleShapesIfNeededAsync(obj, added.Entity, ct);
                await PersistProtoLinksAsync(_context, obj.Links, added.Entity.Id, username, ct);
                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                var result = added.Entity.ToProtobufMessage();
                await AttachLocationLinksAsync(new[] { result }, ct);
                return new CreateLocationResponse { Result = result };
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(CreateLocation), e, context); }
        }

        /// <summary>
        /// Applies a batch of creates, updates and deletes in one transaction, all or nothing; a row whose
        /// location is missing reports Success false without failing the batch. An update of a location an
        /// earlier row of the batch deleted counts as missing, since the delete would discard it. A create, or an
        /// update that moves a location, under a structure that does not exist reports Success false, and so does a
        /// create linked to a location that does not exist or that the batch deletes. A delete
        /// removes the location's links and logs each link and the location once, even when the batch deletes
        /// both ends of a link or the same ID twice.
        /// </summary>
        public override async Task<UpdateLocationsResponse> Update(UpdateLocationsRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var response = new UpdateLocationsResponse();
                var username = AnnotationRpc.CallerName(context);
                var pendingCircles = new List<PendingWrite>();

                await using var tx = await _context.Database.BeginTransactionAsync(ct);

                foreach (var change in request.Locations)
                {
                    response.Results.Add(change.ActionCase switch
                    {
                        LocationChangeRequest.ActionOneofCase.Create => await QueueCreateAsync(change.Create, username, pendingCircles, ct),
                        LocationChangeRequest.ActionOneofCase.Update => await QueueUpdateAsync(change.Update, username, pendingCircles, ct),
                        LocationChangeRequest.ActionOneofCase.Delete => await QueueDeleteAsync(change.Delete, ct),
                        _ => new LocationChangeResponse { Success = false }
                    });
                }

                await FailWritesUnderMissingStructuresAsync(pendingCircles, ct);
                await FailCreatesLinkedToMissingLocationsAsync(pendingCircles, ct);
                await _context.SaveChangesAsync(ct);
                foreach (var (rowResponse, entity, proto, isCreate) in pendingCircles)
                {
                    await PersistCircleShapesIfNeededAsync(proto, entity, ct);
                    if (isCreate)
                        await PersistProtoLinksAsync(_context, proto.Links, entity.Id, username, ct);
                }

                await _context.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);

                foreach (var (rowResponse, entity, proto, isCreate) in pendingCircles)
                {
                    var mapped = entity.ToProtobufMessage();
                    if (isCreate)
                        rowResponse.Created = mapped;
                    else
                        rowResponse.Updated = mapped;
                }

                var createdOrUpdated = pendingCircles
                    .Select(p => p.IsCreate ? p.Response.Created : p.Response.Updated)
                    .Where(p => p != null)
                    .ToList();
                await AttachLocationLinksAsync(createdOrUpdated, ct);

                return response;
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(Update), e, context); }
        }

        /// <summary>
        /// Creates the link between two locations; a link that already exists is left as is. Throws InvalidArgument for
        /// a self-link and NotFound, naming the missing IDs, when either location does not exist; neither saves anything.
        /// </summary>
        public override async Task<CreateLocationLinkResponse> CreateLocationLink(CreateLocationLinkRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                if (await AddLinkIfMissing(_context, request.SourceId, request.TargetId, AnnotationRpc.CallerName(context), ct))
                    await ThrowIfLocationsMissingAsync(_context, new[] { request.SourceId, request.TargetId }, ct);
                await _context.SaveChangesAsync(ct);
                return new CreateLocationLinkResponse();
            }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(CreateLocationLink), e, context); }
        }

        /// <summary>
        /// Deletes the link between two locations, recording it in the deleted-links log. Throws NotFound when no such link exists.
        /// </summary>
        public override async Task<DeleteLocationLinkResponse> DeleteLocationLink(DeleteLocationLinkRequest request, ServerCallContext context)
        {
            try
            {
                var ct = context.CancellationToken;
                var (a, b) = Ordered(request.SourceId, request.TargetId);
                var link = await _context.LocationLinks.FirstOrDefaultAsync(l => l.A == a && l.B == b, ct);
                if (link == null)
                    throw new RpcException(new Status(StatusCode.NotFound,
                        $"No link between locations {request.SourceId} and {request.TargetId}"));

                await LogDeletedLocationLinkAsync(a, b, ct);
                _context.LocationLinks.Remove(link);
                await _context.SaveChangesAsync(ct);
                return new DeleteLocationLinkResponse();
            }
            catch (RpcException) { throw; }
            catch (Exception e) { throw AnnotationRpc.Failure(_logger, nameof(DeleteLocationLink), e, context); }
        }

        #endregion

        /// <summary>
        /// Always Unimplemented: the audit tables are not mapped by the EF Core model.
        /// </summary>
        public override Task<GetLocationChangeLogResponse> GetLocationChangeLog(GetLocationChangeLogRequest request, ServerCallContext context)
        {
            // The change log lives in audit tables the EF Core model does not map. Reporting
            // this plainly beats returning an empty list that looks like "no changes".
            throw new RpcException(new Status(StatusCode.Unimplemented,
                $"{nameof(GetLocationChangeLog)} requires the location audit tables, which are not mapped by the EF Core model."));
        }

        #region Helpers

        /// <summary>Locations per streamed region message. PROVISIONAL: not measured; the largest serialized batch against
        /// gRPC's 4 MB default message limit would settle it. Sets chunking only, not results.</summary>
        private const int RegionStreamBatchSize = 128;

        /// <summary>Mosaic pixels within which two stored points are the same point.</summary>
        private const double PointTolerance = 1e-6;

        /// <summary>
        /// Stamps the time before an incremental query reads, so a caller polling for changes cannot miss a
        /// write that lands while the query runs, and decodes the client's watermark. Shared by
        /// GetLocationChanges, GetLocationChangesInMosaicRegion, GetAnnotationsInMosaicRegion,
        /// StreamLocationChangesInMosaicRegion and StreamAnnotationsInMosaicRegion.
        /// </summary>
        internal static (DateTime QueryStart, Timestamp QueryExecutedTime, DateTime? ModifiedAfter) BeginIncrementalQuery(Timestamp modifiedAfterThisUtcTime)
        {
            var queryStart = DateTime.UtcNow;
            var queryExecutedTime = Timestamp.FromDateTime(DateTime.SpecifyKind(queryStart, DateTimeKind.Utc));
            return (queryStart, queryExecutedTime, TimestampFilters.ModifiedAfterOrNull(modifiedAfterThisUtcTime));
        }

        async Task<SectionAnnotationsInMosaicBoundsResult> LoadMosaicAnnotationsAsync(
            long z, ProtoRectangle region, double minRadius, DateTime? queryDate, CancellationToken ct)
        {
            var bbox = region?.ToNetTopologyGeometry()
                ?? throw new RpcException(new Status(StatusCode.InvalidArgument, "A region is required"));
            return await _context.Procedures
                .SelectSectionAnnotationsInMosaicBoundsFullAsync(z, bbox, minRadius, queryDate, ct);
        }

        static AnnotationSet ToAnnotationSet(SectionAnnotationsInMosaicBoundsResult loaded)
        {
            var set = new AnnotationSet();
            var structures = loaded.Structures.Select(s => s.ToProtobufMessage()).ToList();
            AttachStructureLinks(structures, loaded.StructureLinks);
            set.Structures.AddRange(structures);
            set.Locations.AddRange(loaded.Locations.Select(l => l.ToProtobufMessage()));
            return set;
        }

        static void AttachStructureLinks(IList<ProtoStructure> structures, IReadOnlyList<EfStructureLink> links)
        {
            if (structures.Count == 0 || links.Count == 0)
                return;

            var byId = structures.ToDictionary(s => s.Id);
            foreach (var link in links)
            {
                var proto = new ProtoStructureLink
                {
                    SourceId = link.SourceId,
                    TargetId = link.TargetId,
                    Bidirectional = link.Bidirectional,
                    Tags = link.Tags ?? string.Empty,
                    Username = link.Username ?? string.Empty
                };
                if (byId.TryGetValue(link.SourceId, out var source))
                    source.Links.Add(proto);
                if (link.TargetId != link.SourceId && byId.TryGetValue(link.TargetId, out var target))
                    target.Links.Add(proto);
            }
        }

        private async Task<AnnotationSet> AnnotationSetForLocationBatch(IReadOnlyList<EfLocation> locations, CancellationToken ct)
        {
            var set = new AnnotationSet();
            set.Locations.AddRange(locations.Select(l => l.ToProtobufMessage()));
            await AttachLocationLinksAsync(set.Locations, ct);

            foreach (var parentChunk in locations.Select(l => l.ParentId).DistinctChunk())
            {
                var structures = await _context.Structures.AsNoTracking()
                    .Where(s => parentChunk.Contains(s.Id))
                    .ToListAsync(ct);
                set.Structures.AddRange(structures.Select(s => s.ToProtobufMessage()));
            }

            return set;
        }

        /// <summary>
        /// Decode a DateTime.ToBinary tick payload used by older WCF clients. Zero / values
        /// outside SQL datetime range mean "no lower bound".
        /// </summary>
        private static DateTime? ModifiedAfterOrNull(long binaryTime)
        {
            if (binaryTime == 0)
                return null;

            try
            {
                var value = DateTime.FromBinary(binaryTime);
                var sqlMin = (DateTime)System.Data.SqlTypes.SqlDateTime.MinValue;
                return value < sqlMin ? null : value;
            }
            catch (ArgumentException)
            {
                return null;
            }
        }

        /// <summary>Location links are stored with the lower ID first, so callers may pass either order.</summary>
        private static (long A, long B) Ordered(long x, long y) => x < y ? (x, y) : (y, x);

        private static ProtoLocationLink ToProtobufMessage(EfLocationLink src) =>
            new ProtoLocationLink { SourceId = src.A, TargetId = src.B };

        /// <summary>
        /// FindAsync / AsNoTracking by-ID queries do not load LocationLink navigations.
        /// Batch-fill Location.Links (peer IDs) so clients can hydrate LocationLinkStore.
        /// Chunks ID lists so SQL never sees more than ~2000 parameters.
        /// </summary>
        private async Task AttachLocationLinksAsync(IList<ProtoLocation> locations, CancellationToken ct)
        {
            if (locations.Count == 0)
                return;

            var ids = locations.Select(l => l.Id).ToArray();
            var links = await LocationLinksTouchingAsync(ids, ct);
            if (links.Count == 0)
                return;

            // A batch may repeat an ID (two updates of one location); every copy gets the links.
            var byId = locations.ToLookup(l => l.Id);
            foreach (var link in links)
            {
                foreach (var a in byId[link.A])
                    if (!a.Links.Contains(link.B))
                        a.Links.Add(link.B);
                if (link.B != link.A)
                    foreach (var b in byId[link.B])
                        if (!b.Links.Contains(link.A))
                            b.Links.Add(link.A);
            }
        }

        private async Task<List<EfLocationLink>> LocationLinksTouchingAsync(IReadOnlyList<long> ids, CancellationToken ct)
        {
            var links = new List<EfLocationLink>();
            if (ids.Count == 0)
                return links;

            var seen = new HashSet<(long A, long B)>();
            foreach (var chunk in ids.ToArray().Chunk())
            {
                var rows = await _context.LocationLinks.AsNoTracking()
                    .Where(l => chunk.Contains(l.A) || chunk.Contains(l.B))
                    .ToListAsync(ct);
                foreach (var link in rows)
                {
                    if (seen.Add((link.A, link.B)))
                        links.Add(link);
                }
            }

            return links;
        }

        /// <summary>
        /// Queues a LocationLink from <paramref name="locationId"/> to each peer in a proto's Links (CreateLocation,
        /// Update, and StructureService.CreateStructure), skipping peer 0, the location itself, and any link
        /// <see cref="AddLinkIfMissing"/> finds stored or already queued. The caller saves.
        /// </summary>
        internal static async Task PersistProtoLinksAsync(AnnotationContext db, IEnumerable<long> peerIds, long locationId, string username, CancellationToken ct)
        {
            foreach (var peerId in peerIds)
            {
                if (peerId == 0 || peerId == locationId)
                    continue;
                await AddLinkIfMissing(db, locationId, peerId, username, ct);
            }
        }

        /// <summary>
        /// Queues the link unless it is stored or already queued in this context (a peer listed twice in
        /// Location.Links). Refuses a self-link with InvalidArgument. Returns whether it queued a new link.
        /// </summary>
        private static async Task<bool> AddLinkIfMissing(AnnotationContext db, long source, long target, string username, CancellationToken ct)
        {
            if (source == target)
                throw new RpcException(new Status(StatusCode.InvalidArgument, "A location cannot link to itself"));

            var (a, b) = Ordered(source, target);
            var exists = await db.LocationLinks.FindAsync(new object[] { a, b }, ct) != null;
            if (exists)
                return false;

            await db.LocationLinks.AddAsync(new EfLocationLink
            {
                A = a,
                B = b,
                Username = username,
                Created = DateTime.UtcNow
            }, ct);
            return true;
        }

        /// <summary>
        /// Throws NotFound, naming each of <paramref name="ids"/> that is not a stored location, when there is one:
        /// FK_LocationLink_Location and FK_LocationLink_Location1 would otherwise fail the save of a link naming it as a
        /// generic Unknown failure, and StructureService's split procedures would run on a location that does not
        /// exist. No IDs cost no query.
        /// </summary>
        internal static async Task ThrowIfLocationsMissingAsync(AnnotationContext db, IEnumerable<long> ids, CancellationToken ct)
        {
            var named = ids.Distinct().ToArray();
            if (named.Length == 0)
                return;

            var live = new HashSet<long>();
            foreach (var chunk in named.DistinctChunk())
                live.UnionWith(await db.Locations.AsNoTracking()
                    .Where(l => chunk.Contains(l.Id)).Select(l => l.Id).ToListAsync(ct));

            var missing = named.Where(id => !live.Contains(id)).ToArray();
            if (missing.Length > 0)
                throw new RpcException(new Status(StatusCode.NotFound, $"Locations not found: {string.Join(", ", missing)}"));
        }

        private async Task<List<long>> LinkedIdsOf(long id, CancellationToken ct)
        {
            var links = await _context.LocationLinks.AsNoTracking()
                .Where(l => l.A == id || l.B == id).ToListAsync(ct);
            return links.Select(l => l.A == id ? l.B : l.A).ToList();
        }

        private IQueryable<EfLocation> MosaicRegionQuery(long z, ProtoRectangle region, double minRadius, DateTime? modifiedAfter)
        {
            var bounds = RegionBounds.BoundsOf(region);

            // Filter on the persisted centroid and radius columns rather than the geometry so
            // the predicate stays translatable. Circle CurvePolygons are omitted on read by
            // SqlServerCircleShapeCommandInterceptor.
            var query = _context.Locations.AsNoTracking()
                .Where(l => l.Z == z
                            && l.Radius >= minRadius
                            && l.X >= bounds.MinX && l.X <= bounds.MaxX
                            && l.Y >= bounds.MinY && l.Y <= bounds.MaxY);

            if (modifiedAfter.HasValue)
                query = query.Where(l => l.LastModified > modifiedAfter.Value);

            return query;
        }

        /// <summary>
        /// Deleted location IDs for one section. Rows with null Z were written before section
        /// was stored and are returned for every section so older watermarks stay complete.
        /// </summary>
        private async Task<List<long>> DeletedIdsSince(long section, DateTime? modifiedAfter, CancellationToken ct)
        {
            if (modifiedAfter.HasValue == false)
                return new List<long>();

            return await _context.DeletedLocations.AsNoTracking()
                .Where(d => d.DeletedOn > modifiedAfter.Value
                            && (d.Z == null || d.Z == section))
                .Select(d => d.Id)
                .ToListAsync(ct);
        }

        /// <summary>
        /// A created or updated row of an <see cref="Update"/> batch, waiting for the save that gives it an ID before
        /// its circle shapes (and, for a create, its links) are written and <see cref="Response"/> is filled in.
        /// </summary>
        private readonly record struct PendingWrite(LocationChangeResponse Response, EfLocation Entity, ProtoLocation Proto, bool IsCreate);

        /// <summary>A new row from the proto, authored by <paramref name="username"/> and created now.</summary>
        private static EfLocation NewLocationRow(ProtoLocation proto, string username)
        {
            var row = proto.ToLocation();
            row.Username = username;
            row.Created = DateTime.UtcNow;
            row.LastModified = row.Created;
            return row;
        }

        /// <summary>Queues the insert of one batch row and adds it to <paramref name="pending"/>.</summary>
        private async Task<LocationChangeResponse> QueueCreateAsync(ProtoLocation proto, string username, List<PendingWrite> pending, CancellationToken ct)
        {
            var inserted = await _context.Locations.AddAsync(NewLocationRow(proto, username), ct);
            var rowResponse = new LocationChangeResponse { Success = true };
            pending.Add(new PendingWrite(rowResponse, inserted.Entity, proto, IsCreate: true));
            return rowResponse;
        }

        /// <summary>
        /// Applies one batch row's update to the live location and adds it to <paramref name="pending"/>; Success is
        /// false when the location is missing or an earlier row of the batch deleted it.
        /// </summary>
        private async Task<LocationChangeResponse> QueueUpdateAsync(ProtoLocation proto, string username, List<PendingWrite> pending, CancellationToken ct)
        {
            var existing = await FindLiveAsync(proto.Id, ct);
            if (existing == null)
                return new LocationChangeResponse { Success = false };

            ApplyUpdate(proto, existing, username);
            var rowResponse = new LocationChangeResponse { Success = true };
            pending.Add(new PendingWrite(rowResponse, existing, proto, IsCreate: false));
            return rowResponse;
        }

        /// <summary>
        /// Fails each pending create, and each update that moves a location, whose ParentId names no structure:
        /// FK_Location_StructureBase1 would fail the save and roll back the whole batch, so the row reports
        /// Success = false, its write stops being tracked and it leaves <paramref name="pending"/>. An update that
        /// keeps its stored parent, or that a later row deletes, is not looked up; a batch with neither costs no query.
        /// </summary>
        private async Task FailWritesUnderMissingStructuresAsync(List<PendingWrite> pending, CancellationToken ct)
        {
            var named = pending.Where(p =>
            {
                var entry = _context.Entry(p.Entity);
                return entry.State == EntityState.Added
                    || (entry.State == EntityState.Modified && entry.Property(l => l.ParentId).IsModified);
            }).ToList();
            if (named.Count == 0)
                return;

            var live = new HashSet<long>();
            foreach (var chunk in named.Select(p => p.Entity.ParentId).DistinctChunk())
                live.UnionWith(await _context.Structures.AsNoTracking()
                    .Where(s => chunk.Contains(s.Id)).Select(s => s.Id).ToListAsync(ct));

            FailPendingWrites(pending, named.Where(p => !live.Contains(p.Entity.ParentId)));
        }

        /// <summary>
        /// Fails each pending create whose Links name a location that is not stored or that the batch deletes:
        /// FK_LocationLink_Location would fail the save of its links and roll back the whole batch, so the row reports
        /// Success = false, its insert stops being tracked and it leaves <paramref name="pending"/>. A batch whose
        /// creates name no peers costs no query.
        /// </summary>
        private async Task FailCreatesLinkedToMissingLocationsAsync(List<PendingWrite> pending, CancellationToken ct)
        {
            var linking = pending.Where(p => p.IsCreate && p.Proto.Links.Any(peer => peer != 0)).ToList();
            if (linking.Count == 0)
                return;

            var live = new HashSet<long>();
            foreach (var chunk in linking.SelectMany(p => p.Proto.Links).DistinctChunk())
                live.UnionWith(await _context.Locations.AsNoTracking()
                    .Where(l => chunk.Contains(l.Id)).Select(l => l.Id).ToListAsync(ct));
            live.ExceptWith(_context.ChangeTracker.Entries<EfLocation>()
                .Where(e => e.State == EntityState.Deleted).Select(e => e.Entity.Id));

            FailPendingWrites(pending, linking.Where(p => !p.Proto.Links.All(peer => peer == 0 || live.Contains(peer))));
        }

        /// <summary>Reports each of <paramref name="failed"/> as Success = false, stops tracking its write and drops it from <paramref name="pending"/>.</summary>
        private void FailPendingWrites(List<PendingWrite> pending, IEnumerable<PendingWrite> failed)
        {
            foreach (var (rowResponse, entity, _, _) in failed)
            {
                _context.Entry(entity).State = EntityState.Detached;
                rowResponse.Success = false;
            }
            pending.RemoveAll(p => _context.Entry(p.Entity).State == EntityState.Detached);
        }

        /// <summary>
        /// Queues the delete of one batch row's location and its links, logging each link once; Success is false when
        /// the location does not exist.
        /// </summary>
        private async Task<LocationChangeResponse> QueueDeleteAsync(long id, CancellationToken ct)
        {
            var toDelete = await _context.Locations.FirstOrDefaultAsync(l => l.Id == id, ct);
            if (toDelete == null)
                return new LocationChangeResponse { Success = false };

            // The link rows reference the location, so they have to go first.
            var attached = await _context.LocationLinks
                .Where(link => link.A == toDelete.Id || link.B == toDelete.Id).ToListAsync(ct);
            foreach (var link in attached)
                await LogDeletedLocationLinkAsync(link.A, link.B, ct);
            _context.LocationLinks.RemoveRange(attached);

            // The Location_delete trigger writes the DeletedLocations row (ID, Z)
            // that incremental GetLocationChanges* calls return; queuing one here as well would
            // fail the save on PK_DeletedLocations.
            _context.Locations.Remove(toDelete);
            return new LocationChangeResponse { Success = true, DeletedId = id };
        }

        /// <summary>
        /// The location with this Id as the batch so far leaves it: Find looks in the change tracker before the
        /// database, and a location queued for delete counts as absent.
        /// </summary>
        private async Task<EfLocation> FindLiveAsync(long id, CancellationToken ct)
        {
            var row = await _context.Locations.FindAsync(new object[] { id }, ct);
            return row == null || _context.Entry(row).State == EntityState.Deleted ? null : row;
        }

        /// <summary>
        /// Queues a DeletedLocationLink row with both endpoints' sections, unless one is stored or already
        /// queued in this context (an Update batch deleting both ends of a link reaches it twice).
        /// </summary>
        private async Task LogDeletedLocationLinkAsync(long a, long b, CancellationToken ct)
        {
            var (orderedA, orderedB) = Ordered(a, b);
            var alreadyLogged = await _context.DeletedLocationLinks.FindAsync(new object[] { orderedA, orderedB }, ct) != null;
            if (alreadyLogged)
                return;

            var zs = await _context.Locations.AsNoTracking()
                .Where(l => l.Id == orderedA || l.Id == orderedB)
                .Select(l => new { l.Id, l.Z })
                .ToListAsync(ct);

            await _context.DeletedLocationLinks.AddAsync(new DeletedLocationLink
            {
                A = orderedA,
                B = orderedB,
                Az = zs.FirstOrDefault(z => z.Id == orderedA)?.Z,
                Bz = zs.FirstOrDefault(z => z.Id == orderedB)?.Z,
                DeletedOn = DateTime.UtcNow
            }, ct);
        }

        /// <summary>
        /// Deleted links that touched <paramref name="section"/> (either endpoint's Z at delete
        /// time). Rows with both AZ and BZ null predate those columns and are returned for every
        /// section so older watermarks stay complete.
        /// </summary>
        private async Task<List<ProtoLocationLink>> DeletedLocationLinksSince(long section, DateTime? modifiedAfter, CancellationToken ct)
        {
            if (modifiedAfter.HasValue == false)
                return new List<ProtoLocationLink>();

            var rows = await _context.DeletedLocationLinks.AsNoTracking()
                .Where(d => d.DeletedOn > modifiedAfter.Value
                            && ((d.Az == null && d.Bz == null) || d.Az == section || d.Bz == section))
                .ToListAsync(ct);

            return rows.Select(d => new ProtoLocationLink
            {
                SourceId = d.A,
                TargetId = d.B
            }).ToList();
        }

        private async Task PersistCircleShapesIfNeededAsync(ProtoLocation proto, EfLocation entity, CancellationToken ct)
        {
            if (!proto.IsCircle())
                return;

            var (mosaicWkt, volumeWkt) = proto.CircleShapeWkt();
            await _context.PersistCircleShapesAsync(entity, mosaicWkt, volumeWkt, ct);
        }

        /// <summary>
        /// Copies an update onto the stored row. LastModified always advances so incremental
        /// GetLocationChanges calls deliver the change; Username becomes the caller only when
        /// something other than the volume shape changed, matching the WCF service. A pass that
        /// only remaps VolumeShape (Viking's "Update Volume Positions") therefore keeps the
        /// original author. Called from Update inside its transaction; not thread-safe on
        /// <paramref name="dst"/>.
        /// </summary>
        internal static void ApplyUpdate(ProtoLocation src, EfLocation dst, string username)
        {
            var updated = src.ToLocation();

            bool authorChanged = dst.Username is null;

            // Proto3 defaults missing ParentId to 0; keep the existing parent rather than
            // writing an invalid FK.
            if (updated.ParentId != 0)
            {
                authorChanged |= dst.ParentId != updated.ParentId;
                dst.ParentId = updated.ParentId;
            }

            authorChanged |= dst.Z != updated.Z;
            dst.Z = updated.Z;
            // Closed follows from the mosaic shape (a closed line), compared below.
            dst.Closed = updated.Closed;
            authorChanged |= TagsDiffer(dst.Tags, updated.Tags);
            dst.Tags = updated.Tags;
            authorChanged |= dst.Terminal != updated.Terminal;
            dst.Terminal = updated.Terminal;
            authorChanged |= dst.OffEdge != updated.OffEdge;
            dst.OffEdge = updated.OffEdge;
            authorChanged |= dst.TypeCode != updated.TypeCode;
            dst.TypeCode = updated.TypeCode;
            authorChanged |= ShapesDiffer(dst.MosaicShape, updated.MosaicShape);
            dst.MosaicShape = updated.MosaicShape;
            dst.VolumeShape = updated.VolumeShape;
            authorChanged |= dst.Width != updated.Width;
            dst.Width = updated.Width;

            if (authorChanged)
                dst.Username = username;
            dst.LastModified = DateTime.UtcNow;
        }

        /// <summary>Null and empty tags are the same "no tags"; the WCF service treats them alike.</summary>
        private static bool TagsDiffer(string stored, string incoming)
            => !string.Equals(string.IsNullOrEmpty(stored) ? null : stored, string.IsNullOrEmpty(incoming) ? null : incoming, StringComparison.Ordinal);

        /// <summary>
        /// An identical shape never differs; otherwise topological equality like SQL STEquals decides. Identity is
        /// tested first because NTS reports an invalid geometry (a self-intersecting ring) unequal even to itself,
        /// and a shape NTS cannot compare at all counts as changed. Points (and a circle's rim point, whose stored
        /// copy SQL derives from the curve's area) match within <see cref="PointTolerance"/>.
        /// </summary>
        private static bool ShapesDiffer(NetTopologySuite.Geometries.Geometry stored, NetTopologySuite.Geometries.Geometry incoming)
        {
            if (stored is null || incoming is null)
                return !(stored is null && incoming is null);

            if (stored is NetTopologySuite.Geometries.Point a && incoming is NetTopologySuite.Geometries.Point b)
                return a.Distance(b) > PointTolerance;

            if (stored.EqualsExact(incoming))
                return false;

            try
            {
                return !stored.EqualsTopologically(incoming);
            }
            catch (Exception)
            {
                return true;
            }
        }

        #endregion
    }
}
