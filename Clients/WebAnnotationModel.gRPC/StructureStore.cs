using Geometry;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;
using ProtoLocationPositionOnly = Viking.AnnotationServiceTypes.gRPC.V1.Protos.LocationPositionOnly;

namespace WebAnnotationModel.gRPC
{
    /// <summary>
    /// Client cache of structures.
    /// </summary>
    public class StructureStore : StoreBaseWithKeyAndParent<long, StructureObj, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>, IRegionQuery<long, StructureObj>, IStructureStore
    {
        private readonly IStructureLinkStore StructureLinkStore;
        private readonly IServerAnnotationsClientFactory<IStructureRepository> StructureClientFactory;
        private readonly IObjectConverter<ILocation, LocationObj> ServerLocationObjToObjConverter;

        public StructureStore( 
                 IServerAnnotationsClientFactory<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>> clientFactory,
                  IServerAnnotationsClientFactory<IStructureRepository> structureClientFactory,
                  IObjectConverter<StructureObj, IStructure> objToServerObjConverter,
                IObjectConverter<IStructure, StructureObj> serverObjToObjConverter,
                IObjectUpdater<StructureObj, IStructure> objUpdater,
                IObjectConverter<ILocation, LocationObj> serverLocationObjToObjConverter,
                IStructureLinkStore structureLinkStore)
            : base(clientFactory, null, objToServerObjConverter, serverObjToObjConverter, objUpdater)
        {
            StructureClientFactory = structureClientFactory;
            ServerLocationObjToObjConverter = serverLocationObjToObjConverter;
            StructureLinkStore = structureLinkStore;
        }

        /// <summary>
        /// Get the location ID's for branches that are incomplete
        /// </summary>
        /// <returns></returns>
        public async Task<long[]> GetUnfinishedBranches(long structureID)
        {
            var client = StructureClientFactory.GetOrCreate();
            return await client.GetUnfinishedLocations(structureID).ConfigureAwait(false);
        }

        /// <summary>
        /// Unfinished branch tips of the structure, loaded from the server, with mosaic position and radius.
        /// A tip the server sends without a position is placed at (0, 0) on its section.
        /// </summary>
        /// <returns>One entry per tip; Z is the section number.</returns>
        public async Task<WebAnnotationModel.LocationPositionOnly[]> GetUnfinishedBranchesWithPosition(long structureID)
        {
            var client = StructureClientFactory.GetOrCreate();
            ProtoLocationPositionOnly[] tips = await client.GetUnfinishedLocationsWithPosition(structureID).ConfigureAwait(false);
            return tips.Select(t =>
            {
                var pos = t.Position == null
                    ? new Vector3(0, 0, t.Section)
                    : new Vector3(t.Position.X, t.Position.Y, t.Section);
                return new WebAnnotationModel.LocationPositionOnly(t.Id, pos, t.Radius);
            }).ToArray();
        }

        /// <summary>
        /// Fire-and-forget request to delete the structure on the server if it has no locations.
        /// </summary>
        public Task CheckForOrphan(long ID) => TryRemoveIfOrphan(ID);
           
        /// <summary>
        /// Structures are not warmed at startup. They arrive from region/section queries after the view exists.
        /// </summary>
        protected override Task Init()
        {
            
#if DEBUG
            //            GetAllStructures(); 
#else
//            GetAllStructures(); 
#endif
            return Task.CompletedTask;
        }

        /// <summary>
        /// Full table load. Uses this.CallOnCollectionChanged so Parent.Children is wired; EndBatch would skip that.
        /// </summary>
        public async Task<ICollection<StructureObj>> GetAll()
        {
            Trace.WriteLine("GetAllStructures, Begin", "WebAnnotation");

            var client = StructureClientFactory.GetOrCreate();
            var result = await client.GetAll();
            var changes = await MergeServerStructuresAsync(result, Array.Empty<long>(), DateTime.UtcNow);
            return changes.ObjectsInStore;
        }

        /// <inheritdoc/>
        public async Task<long> NumberOfLocations(long ID) => await StructureClientFactory.GetOrCreate().NumberOfLocations(ID);

        /// <summary>Most GetChildStructures calls <see cref="NumberOfDescendantStructures"/> keeps in flight at once.</summary>
        internal const int MaxConcurrentChildQueries = 8;

        /// <inheritdoc/>
        public Task<long> NumberOfDescendantStructures(long ID)
        {
            var client = StructureClientFactory.GetOrCreate();
            return CountDescendantsAsync(ID, async parent => (await client.GetChildStructures(parent)).Select(s => s.ID));
        }

        /// <summary>
        /// Counts the structures under <paramref name="rootId"/> level by level, asking <paramref name="childIds"/> for the
        /// children of every structure found, at most <see cref="MaxConcurrentChildQueries"/> at a time. Each structure is
        /// counted and asked about once, so a repeated child or a cycle in bad data cannot loop or double-count; the root
        /// itself is never counted.
        /// </summary>
        internal static async Task<long> CountDescendantsAsync(long rootId, Func<long, Task<IEnumerable<long>>> childIds)
        {
            var seen = new HashSet<long> { rootId };
            List<long> level = new List<long> { rootId };
            // Not disposed: its wait handle is never created, so there is nothing to release.
            var gate = new SemaphoreSlim(MaxConcurrentChildQueries);
            while (level.Count > 0)
            {
                IEnumerable<long>[] children = await Task.WhenAll(level.Select(async id =>
                {
                    await gate.WaitAsync().ConfigureAwait(false);
                    try
                    {
                        return await childIds(id).ConfigureAwait(false);
                    }
                    finally
                    {
                        gate.Release();
                    }
                })).ConfigureAwait(false);

                level = children.SelectMany(c => c).Where(seen.Add).ToList();
            }

            return seen.Count - 1;
        }

        /// <summary>
        /// Asks the server how many locations the structure has and, when there are none, deletes the structure on the server.
        /// Does not touch the local cache. Server errors propagate, including a failed delete. A structure with child structures
        /// is kept: the database refuses to delete a parent (FK_Structure_Structure has no cascade).
        /// </summary>
        public async Task TryRemoveIfOrphan(long ID)
        {
            var client = StructureClientFactory.GetOrCreate();
            var numLocs = await NumberOfLocations(ID);

            if (numLocs == 0)
            {
                if ((await client.GetChildStructures(ID)).Any())
                {
                    Trace.WriteLine($"Keeping structure without locations, it has child structures: {ID}", "WebAnnotation");
                    return;
                }

                try
                {
                    await client.Delete(ID, CancellationToken.None);
                    Trace.WriteLine($"Removing childless structure: {ID}", "WebAnnotation");
                }
                catch (Exception)
                {
                    throw;
                }
            }
        }

        /// <summary>
        /// Creates the structure and its first location on the server in one call, then adds the structure to this store and
        /// the location to the location store, each with its added notification.
        /// </summary>
        /// <returns>The cached structure and location; <c>Location</c> is null when the server returned none.</returns>
        public async Task<(StructureObj Structure, LocationObj Location)> Create(StructureObj newStruct, LocationObj newLocation)
        {
            var client = StructureClientFactory.GetOrCreate();

            var serverResult = await client.Create(new CreateStructureRequestParameter(newStruct, newLocation), CancellationToken.None);
            
            var obj = await Add(ServerObjConverter.Convert(serverResult.Structure));

            // The location goes into the location store after its parent structure, raising its Add event so
            // section and adjacent-section views, and the section index, see it at once. A detached copy waited
            // for a later server poll, so a new polygon had no marker on the next section.
            ILocation createdLocation = serverResult.Location;
            LocationObj location = createdLocation is null
                ? null
                : await Store.Locations.GetOrAdd(createdLocation.ID, _ => ServerLocationObjToObjConverter.Convert(createdLocation), out _);

            return (obj, location);
        }

        /// <summary>
        /// Marks the structure <c>DBACTION.DELETE</c> and drops it from the cache through the base implementation.
        /// The server delete is sent by the next <c>Save</c>.
        /// </summary>
        /// <returns>False when the structure was not cached.</returns>
        public override Task<bool> Remove(StructureObj obj)
        {
            // Match LocationStore / StoreBaseWithKey: mark DELETE, drop from the local index,
            // and queue for Save() so DeepDeleteStructure runs on the next flush.
            return base.Remove(obj);
        }

        /// <summary>
        /// Loads the child structures of <paramref name="ID"/> from the server and merges them into the cache (notifications,
        /// missing parents fetched, embedded structure links hydrated).
        /// </summary>
        /// <returns>The cached instances for the structures the server returned.</returns>
        public async Task<ICollection<StructureObj>> GetChildStructures(long ID)
        {
            var client = StructureClientFactory.GetOrCreate();
            var result = await client.GetChildStructures(ID);
            var changes = await MergeServerStructuresAsync(result, Array.Empty<long>(), DateTime.UtcNow);
            return changes.ObjectsInStore;
        }

        /// <summary>
        /// Merges structure <paramref name="MergeID"/> into <paramref name="KeepID"/> on the server, reloads the cached locations
        /// of the merged structure (they now belong to the kept one), forgets the merged structure locally and
        /// refreshes the kept structure from the server.
        /// </summary>
        /// <returns>The kept structure ID reported by the server.</returns>
        public async Task<long> Merge(long KeepID, long MergeID)
        {
            var client = StructureClientFactory.GetOrCreate();
            var keptId = await client.MergeStructures(KeepID, MergeID);

            LocationObj[] mergedLocations = Store.Locations.GetLocalObjectsForStructure(MergeID);
            if (mergedLocations.Length > 0)
            {
                await Store.Locations.Refresh(mergedLocations.Select(l => l.ID).ToArray(), CancellationToken.None);
            }

            ForgetLocally(MergeID);
            await Refresh(KeepID, CancellationToken.None);

            return keptId;
        }

        /// <summary>
        /// Splits the structure at the link between the two locations on the server, reloads the locations of both resulting
        /// structures from the server and forgets the cached link between the two locations.
        /// </summary>
        /// <returns>The ID of the new structure that holds the split side.</returns>
        public async Task<long> SplitStructureAtLocationLink(long KeepLocID, long SplitLocID)
        {
            var client = StructureClientFactory.GetOrCreate();
            var splitStructureID = await client.SplitStructureAtLocationLink(KeepLocID, SplitLocID);

            LocationObj keepLoc = await Store.Locations.GetObjectByID(KeepLocID, CancellationToken.None);
            if (keepLoc?.ParentID != null)
            {
                var keepLocations = await Store.Locations.GetStructureLocations(keepLoc.ParentID.Value, QueryTargets.Server);
                await Store.Locations.Refresh(keepLocations.Select(l => l.ID).ToArray(), CancellationToken.None);
            }

            var splitLocations = await Store.Locations.GetStructureLocations(splitStructureID, QueryTargets.Server);
            await Store.Locations.Refresh(splitLocations.Select(l => l.ID).ToArray(), CancellationToken.None);

            Store.LocationLinks.ForgetLocally(new LocationLinkKey(KeepLocID, SplitLocID));

            return splitStructureID;
        }

        /// <summary>
        /// Loads every structure of the given type from the server and merges them into the cache (notifications, missing
        /// parents fetched, embedded structure links hydrated).
        /// </summary>
        /// <returns>The cached instances for the structures the server returned.</returns>
        public async Task<ICollection<StructureObj>> GetStructuresOfType(long StructureTypeID)
        {
            var client = StructureClientFactory.GetOrCreate();
            var result = await client.GetStructuresOfType(StructureTypeID);
            var changes = await MergeServerStructuresAsync(result, Array.Empty<long>(), DateTime.UtcNow);
            return changes.ObjectsInStore;
        }

        /// <summary>
        /// Distinct parent structures of cached locations on <paramref name="SectionNumber"/> whose mosaic
        /// bounding box intersects <paramref name="bounds"/> (closed test, so a shared edge counts) and whose
        /// radius is at least <paramref name="MinRadius"/>. Reads only the local location cache; no server call.
        /// </summary>
        /// <remarks>
        /// Matches the WCF client, which answers this from an R-tree of each location's mosaic bounding box:
        /// a location whose centre lies outside a region cell but whose shape reaches into it still yields
        /// its structure. Locations without a mosaic shape or a cached parent are skipped.
        /// </remarks>
        public Task<ICollection<StructureObj>> GetLocalObjectsInRegion(long SectionNumber, Rectangle bounds, double MinRadius)
        {
            var structures = Store.Locations.GetLocalObjectsForSection(SectionNumber).Values
                .Where(l => l.MosaicShape != null && l.Radius >= MinRadius && bounds.Intersects(l.MosaicShape.BoundingBox) && l.Parent != null)
                .Select(l => l.Parent)
                .Distinct()
                .ToList();
            return Task.FromResult<ICollection<StructureObj>>(structures);
        }

        /// <summary>
        /// Asks the server for the structures of a section region, incrementally when <paramref name="LastQueryUtc"/> is set,
        /// and merges the result and any deleted IDs into the cache. Server counterpart of
        /// <see cref="GetLocalObjectsInRegion"/>.
        /// </summary>
        /// <returns>The cached instances for the returned structures and the server query time, for the next incremental query.</returns>
        public async Task<(ICollection<StructureObj> Objects, DateTime QueryCompletedTime)> GetServerObjectsInRegion(long SectionNumber, Rectangle bounds, double MinRadius, DateTime? LastQueryUtc)
        {
            var client = StructureClientFactory.GetOrCreate();
            var update = await ((IServerSpatialAnnotationsClient<long, IStructure>)client)
                .GetAsync(SectionNumber, bounds, MinRadius, LastQueryUtc, CancellationToken.None, null)
                .ConfigureAwait(false);

            var changes = await MergeServerStructuresAsync(update.NewOrUpdated, update.DeletedIDs, update.QueryTime).ConfigureAwait(false);
            return (changes.ObjectsInStore, update.QueryTime);
        }

        /// <summary>
        /// Applies one structure query result: merges it into the cache, runs the notify step (which wires parents
        /// and RootObjects), fetches parents still missing (as the WCF InternalAdd did), then hydrates embedded links.
        /// </summary>
        private async Task<ChangeInventory<StructureObj>> MergeServerStructuresAsync(IStructure[] structures, long[] deletedIds, DateTime queryTime)
        {
            var changes = await ServerQueryResultsHandler.ProcessServerUpdate(new ServerUpdate<long, IStructure[]>(queryTime, structures, deletedIds));
            await CallOnCollectionChanged(changes).ConfigureAwait(false);
            await FetchMissingParentsAsync(changes).ConfigureAwait(false);
            await OnServerObjectsLoaded(structures, queryTime).ConfigureAwait(false);
            return changes;
        }

        /// <summary>
        /// Hydrate StructureLinkStore from Structure.Links embedded on section/region/by-ID responses.
        /// </summary>
        protected override Task OnServerObjectsLoaded(IEnumerable<IStructure> objs, DateTime queryTime)
        {
            return StructureLinkStore.MergeServerLinksAsync(
                objs.Where(s => s != null).SelectMany(s => s.Links ?? Array.Empty<IStructureLink>()),
                queryTime);
        }

        /// <summary>
        /// Legacy interface member without a structure ID; returns null. Prefer StructureLinks.GetLinks(structureId).
        /// </summary>
        public Task<StructureLinkObj> GetLinksForStructure() =>
            Task.FromResult<StructureLinkObj>(null);
    }
}
