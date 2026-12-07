using AnnotationService.Types;
using Geometry;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.ServiceModel;
using System.Threading;
using Viking.AnnotationServiceTypes;
using WebAnnotationModel.Service;

namespace WebAnnotationModel
{
    public class CreateStructureAndLocationRetval
    {
        public readonly StructureObj structure;
        public readonly LocationObj location;

        internal CreateStructureAndLocationRetval(StructureObj s, LocationObj l)
        {
            structure = s;
            location = l;
        }
    }

    public class StructureStore : StoreBaseWithIndexKeyAndParent<AnnotateStructuresClient, IAnnotateStructures, long, LongIndexGenerator, StructureObj, Structure>, IRegionQuery<long, StructureObj>
    {
        protected override string LoadNoun => "structures";

        public StructureStore()
        {
            channelFactory =
                new ChannelFactory<IAnnotateStructures>("Annotation.Service.Interfaces.IAnnotateStructures-Binary");

            channelFactory.Credentials.UserName.UserName = State.UserCredentials.UserName;
            channelFactory.Credentials.UserName.Password = State.UserCredentials.Password;
        }

        #region Proxy

        protected override long[] ProxyUpdate(IAnnotateStructures proxy, Structure[] objects) => proxy.UpdateStructures(objects);

        protected override Structure ProxyGetByID(IAnnotateStructures proxy, long ID) => proxy.GetStructureByID(ID, false);

        protected override Structure[] ProxyGetByIDs(IAnnotateStructures proxy, long[] IDs)
        {
            Structure[] structures = proxy.GetStructuresByIDs(IDs, false);
            if (structures != null)
                return [.. structures];

            return [];
        }


        /// <summary>
        /// Get the location ID's for branches that are incomplete
        /// </summary>
        /// <returns></returns>
        public long[] GetUnfinishedBranches(long structureID)
        {
            var proxy = CreateProxy();
            {
                long[] ids = ((IAnnotateStructures)proxy).GetUnfinishedLocations(structureID);
                return ids;
            }
        }

        /// <summary>
        /// Get the location ID's and positions for branches that are incomplete
        /// </summary>
        /// <returns></returns>
        public LocationPositionOnly[] GetUnfinishedBranchesWithPosition(long structureID)
        {
            var proxy = CreateProxy();
            {
                return ((IAnnotateStructures)proxy).GetUnfinishedLocationsWithPosition(structureID);
            }
        }

        public override ConcurrentDictionary<long, StructureObj> GetLocalObjectsForSection(long SectionNumber) => new ConcurrentDictionary<long, StructureObj>();

        protected override Structure[] ProxyGetBySection(IAnnotateStructures proxy, long SectionNumber, DateTime LastQuery, out long TicksAtQueryExecute, out long[] DeletedLocations) => proxy.GetStructuresForSection(out TicksAtQueryExecute, out DeletedLocations, SectionNumber, LastQuery.Ticks);

        protected override Structure[] ProxyGetBySectionRegion(IAnnotateStructures proxy, long SectionNumber, BoundingRectangle BBox, double MinRadius, DateTime LastQuery, out long TicksAtQueryExecute, out long[] DeletedLocations) => proxy.GetStructuresForSectionInMosaicRegion(out TicksAtQueryExecute, out DeletedLocations, SectionNumber, BBox, MinRadius, LastQuery.Ticks);

        protected override IAsyncResult ProxyBeginGetBySectionRegion(IAnnotateStructures proxy, long SectionNumber, BoundingRectangle BBox, double MinRadius, DateTime LastQuery, AsyncCallback callback, object asynchState) => proxy.BeginGetStructuresForSectionInMosaicRegion(SectionNumber, BBox, MinRadius, LastQuery.Ticks, callback, asynchState);

        protected override Structure[] ProxyGetBySectionRegionCallback(out long TicksAtQueryExecute, out long[] DeletedObjects, GetObjectBySectionCallbackState<IAnnotateStructures, StructureObj> state, IAsyncResult result) => state.Proxy.EndGetStructuresForSectionInMosaicRegion(out TicksAtQueryExecute, out DeletedObjects, result);

        /// <summary>
        /// This currently always returns the empty result because its main purpose is to populate the cache so locations can determine thier type
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="SectionNumber"></param>
        /// <param name="LastQuery"></param>
        /// <param name="callback"></param>
        /// <param name="asynchState"></param>
        /// <returns></returns>
        protected override IAsyncResult ProxyBeginGetBySection(IAnnotateStructures proxy,
                                                                                            long SectionNumber,
                                                                                            DateTime LastQuery,
                                                                                            AsyncCallback callback,
                                                                                            object asynchState)
        {
            Debug.WriteLine("Get Structures for section: ", SectionNumber.ToString());

            return proxy.BeginGetStructuresForSection(SectionNumber, LastQuery.Ticks, callback, asynchState);
        }

        protected override Structure[] ProxyGetBySectionCallback(out long TicksAtQueryExecute, out long[] DeletedIDs, GetObjectBySectionCallbackState<IAnnotateStructures, StructureObj> state, IAsyncResult result) => state.Proxy.EndGetStructuresForSection(out TicksAtQueryExecute, out DeletedIDs, result);

        public override bool RemoveSection(int SectionNumber) =>
            //Section store never deletes structures, but we return true so queries in flight can be aborted
            true;

        #endregion

        public override void Init()
        {

#if DEBUG
            //            GetAllStructures(); 
#else
            //            GetAllStructures(); 
#endif

        }

        public void GetAllStructures()
        {
            Trace.WriteLine("GetAllStructures, Begin", "WebAnnotation");

            Structure[] structures = [];

            try
            {
                IClientChannel proxy = CreateProxy();
                {
                    //Cache all the structures at startup
                    structures = ((IAnnotateStructures)proxy).GetStructures();
                }
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                return;
            }

            ChangeInventory<StructureObj> inventory = ParseQuery(structures, [], null);
            CallOnCollectionChanged(inventory);

            Trace.WriteLine("GetAllStructures, End", "WebAnnotation");
        }

        /// <summary>
        /// Deletes the cached structure <paramref name="ID"/> without asking when the server reports it has no locations left.
        /// Called after a location is deleted. Does nothing when neither the cache nor the server knows the structure; a failed location count
        /// shows the standard error message and deletes nothing. A structure with child structures is kept: the database refuses
        /// to delete a parent (FK_Structure_Structure has no cascade), so the delete would only fail with a foreign-key error.
        /// </summary>
        /// <returns>False only when the empty structure's delete was not saved (cause in <c>LastSaveFault</c>).</returns>
        public bool CheckForOrphan(long ID)
        {
            StructureObj obj = GetObjectByID(ID);
            if (obj is null)
                return true;

            if (NumberOfLocations(ID) == 0)
            {
                if (HasChildStructures(ID) is not false)
                {
                    Trace.WriteLine("Keeping structure without locations, it has child structures: " + obj.ToString(), "WebAnnotation");
                    return true;
                }

                Remove(obj);
                if (!Save())
                    return false;
                Trace.WriteLine("Removing childless structure: " + obj.ToString(), "WebAnnotation");
            }

            return true;
        }

        /// <summary>
        /// Asks the server how many locations structure <paramref name="ID"/> has. Returns null, after showing the standard
        /// error message, when the call fails. Called by <see cref="CheckForOrphan"/> and by the structure Delete confirmation.
        /// </summary>
        public long? NumberOfLocations(long ID)
        {
            try
            {
                IClientChannel proxy = CreateProxy();
                return ((IAnnotateStructures)proxy).NumberOfLocationsForStructure(ID);
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                return null;
            }
        }

        /// <summary>
        /// Creates the structure and its first location on the server. Returns null when that fails, with the cause in
        /// <see cref="StoreBaseWithKey{PROXY, INTERFACE, KEY, OBJECT, WCFOBJECT}.LastSaveFault"/> for the caller to show.
        /// </summary>
        public StructureObj Create(StructureObj newStruct, LocationObj newLocation, out LocationObj created_loc)
        {
            LastSaveFault = null;

            created_loc = null;
            try
            {
                var proxy = CreateProxy();
                {

                    CreateStructureRetval retval = ((IAnnotateStructures)proxy).CreateStructure(newStruct.GetData(), newLocation.GetData());

                    //We should not insert created objects into the store before they are created on the server
                    Debug.Assert(this.GetObjectByID(newStruct.ID, false) is null);

                    StructureObj created_struct = new(retval.structure);

                    ChangeInventory<StructureObj> inventory = InternalAdd(created_struct);
                    created_loc = new LocationObj(retval.location);

                    CallOnCollectionChangedForAdd(new StructureObj[] { created_struct });
                    Store.Locations.AddFromFriend([created_loc]);

                    return created_struct;
                }
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                LastSaveFault = e;
                StructureObj deletedObj = InternalDelete(newStruct.ID);
                if (deletedObj != null)
                    CallOnCollectionChangedForDelete(new StructureObj[] { deletedObj });

                return null;
            }
        }

        public override bool Remove(StructureObj obj)
        {
            obj.DBAction = DBACTION.DELETE;

            return true;
        }

        /// <summary>
        /// Asks the server whether structure <paramref name="ID"/> has child structures. Returns null, after showing the standard
        /// error message, when the call fails. Called by <see cref="CheckForOrphan"/>.
        /// </summary>
        public bool? HasChildStructures(long ID)
        {
            try
            {
                IClientChannel proxy = CreateProxy();
                Structure data = ((IAnnotateStructures)proxy).GetStructureByID(ID, true);
                return data?.ChildIDs?.Length > 0;
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                return null;
            }
        }

        public ICollection<StructureObj> GetChildStructuresForStructure(long ID)
        {
            IClientChannel proxy = null;
            try
            {
                proxy = CreateProxy();

                Structure data = ((IAnnotateStructures)proxy).GetStructureByID(ID, true);
                if (data is not null && data.ChildIDs is not null)
                {
                    if (data.ChildIDs?.Length > 0)
                    {
                        ICollection<StructureObj> list_structures = this.GetObjectsByIDs(data.ChildIDs, true);
                        ChangeInventory<StructureObj> inventory = InternalAdd([.. list_structures]);
                        CallOnCollectionChanged(inventory);
                        return inventory.ObjectsInStore;
                    }
                }
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
            }

            return new StructureObj[0];
        }

        /// <summary>
        /// Merges MergeID into KeepID on the server, then updates locally cached locations and
        /// child structures so the UI shows the surviving parent. The stored procedure remaps
        /// ParentID in bulk and does not return the affected children, so the client must
        /// apply that change to objects already in the cache.
        /// </summary>
        public long Merge(long KeepID, long MergeID)
        {
            IClientChannel proxy = null;
            try
            {
                proxy = CreateProxy();

                ((IAnnotateStructures)proxy).Merge(KeepID, MergeID);

                LocationObj[] locations = Store.Locations.GetLocalObjectsForStructure(MergeID);
                Store.Locations.Refresh([.. locations.Select(l => l.ID)]);

                ReparentLocalChildren(MergeID, KeepID);

                this.ForgetLocally(MergeID);

                return KeepID;
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                throw;
            }
        }

        /// <summary>
        /// Moves locally cached children of <paramref name="oldParentID"/> onto
        /// <paramref name="newParentID"/> without marking them for a server update.
        /// The server already applied the ParentID change during merge.
        /// </summary>
        private void ReparentLocalChildren(long oldParentID, long newParentID)
        {
            StructureObj[] children = GetLocalObjectsForParent(oldParentID);
            if (children.Length == 0)
                return;

            StructureObj newParent = GetObjectByID(newParentID, true);
            foreach (StructureObj child in children)
            {
                DBACTION originalAction = child.DBAction;
                if (newParent != null)
                    child.Parent = newParent;
                else
                    child.ParentID = newParentID;

                if (originalAction == DBACTION.NONE)
                    child.DBAction = DBACTION.NONE;
            }
        }

        public long SplitAtLocationLink(long KeepLocID, long SplitLocID)
        {
            IClientChannel proxy = null;
            try
            {
                proxy = CreateProxy();

                long SplitStructureID = ((IAnnotateStructures)proxy).SplitAtLocationLink(KeepLocID, SplitLocID);

                LocationObj keepLoc = Store.Locations.GetObjectByID(KeepLocID);
                LocationObj[] locations = Store.Locations.GetLocalObjectsForStructure(keepLoc.ParentID.Value);
                Store.Locations.Refresh([.. locations.Select(l => l.ID)]);

                LocationObj[] SplitLocations = Store.Locations.GetLocalObjectsForStructure(SplitStructureID);
                Store.Locations.Refresh([.. SplitLocations.Select(l => l.ID)]);

                Store.LocationLinks.ForgetLocally(new LocationLinkKey(KeepLocID, SplitLocID));

                return SplitStructureID;
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                throw;
            }
        }


        public ICollection<StructureObj> GetStructuresOfType(long StructureTypeID)
        {
            Structure[] data = null;
            IClientChannel proxy = null;
            try
            {
                proxy = CreateProxy();

                data = ((IAnnotateStructures)proxy).GetStructuresOfType(StructureTypeID);
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                data = null;
            }

            if (null == data)
                return new StructureObj[0];

            List<StructureObj> listStructures = new(data.Length);
            foreach (Structure s in data)
            {
                Debug.Assert(s != null);

                StructureObj newObj = new(s);
                listStructures.Add(newObj);
            }

            ChangeInventory<StructureObj> output = InternalAdd([.. listStructures]); //Add might return an existing object, which we should use instead
            CallOnCollectionChanged(output);
            return output.ObjectsInStore;
        }

        public ICollection<StructureObj> GetObjectsInRegion(long SectionNumber, Rectangle bounds, double MinRadius, DateTime? LastQueryUtc)
        {
            ICollection<LocationObj> known_locations = Store.Locations.GetObjectsInRegion(SectionNumber, bounds, MinRadius, LastQueryUtc);

            return [.. known_locations.Select(l => l.Parent).Distinct()];
        }

        public MixedLocalAndRemoteQueryResults<long, StructureObj> GetObjectsInRegionAsync(long SectionNumber, Rectangle bounds, double MinRadius, DateTime? LastQueryUtc, Action<ICollection<StructureObj>> OnLoadedCallback, CancellationToken token = default)
        {
            MixedLocalAndRemoteQueryResults<long, LocationObj> locResults = Store.Locations.GetObjectsInRegionAsync(SectionNumber,
                                                                                                                    bounds,
                                                                                                                    MinRadius,
                                                                                                                    LastQueryUtc,
                                                                                                                    (locs) => OnLoadedCallback(locs is null
                                                                                                                        ? []
                                                                                                                        : [.. locs.Where(l => l?.Parent != null).Select(l => l.Parent)]),
                                                                                                                    token);
            ICollection<LocationObj> known_locations = Store.Locations.GetObjectsInRegion(SectionNumber, bounds, MinRadius, LastQueryUtc);

            ICollection<StructureObj> known_structs = [.. known_locations.Select(l => l.Parent)];

            return new MixedLocalAndRemoteQueryResults<long, StructureObj>(locResults.ServerRequestResult, known_structs);
        }

        public ICollection<StructureObj> GetLocalObjectsInRegion(long SectionNumber, Rectangle bounds, double MinRadius) => [.. Store.Locations.GetLocalObjectsInRegion(SectionNumber, bounds, MinRadius).Select(l => l.Parent).Distinct()];
    }
}
