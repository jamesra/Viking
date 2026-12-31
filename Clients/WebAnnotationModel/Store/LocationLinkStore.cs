using AnnotationService.Types;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Linq;
using System.ServiceModel;
using Viking.AnnotationServiceTypes;
using WebAnnotationModel.Service;

namespace WebAnnotationModel
{
    public class LocationLinkStore : StoreBaseWithKey<AnnotateLocationsClient, IAnnotateLocations, LocationLinkKey, LocationLinkObj, LocationLink>
    {
        protected override string LoadNoun => "location links";

        readonly ConcurrentDictionary<long, ConcurrentDictionary<LocationLinkKey, LocationLinkObj>> SectionToLocationLinks = new();

        public LocationLinkStore()
        {
            channelFactory =
                new ChannelFactory<IAnnotateLocations>("Annotation.Service.Interfaces.IAnnotateLocations-Binary");

            channelFactory.Credentials.UserName.UserName = State.UserCredentials.UserName;
            channelFactory.Credentials.UserName.Password = State.UserCredentials.Password;
        }

        public override void Init() => Store.Locations.OnCollectionChanged += new NotifyCollectionChangedEventHandler(OnLocationsStoreChanged);

        protected override LocationLink ProxyGetByID(IAnnotateLocations proxy, LocationLinkKey ID) => throw new NotImplementedException();

        protected override LocationLink[] ProxyGetByIDs(IAnnotateLocations proxy, LocationLinkKey[] IDs) => throw new NotImplementedException();

        protected override LocationLinkKey[] ProxyUpdate(IAnnotateLocations proxy, LocationLink[] objects) => throw new NotImplementedException();

        public void CreateLink(long A, long B)
        {
            //lock (LockObject)
            {
                IClientChannel proxy = (IClientChannel)CreateProxy();
                {
                    try
                    {
                        IAnnotateLocations client = (IAnnotateLocations)proxy;
                        client.CreateLocationLink(A, B);
                    }
                    catch (Exception e)
                    {
                        Trace.WriteLine("Error creating link between locations, link not created: " + e);
                        if (!LinkExistsOnServer(A, B))
                            throw new InvalidOperationException(CreateLinkFailureMessage(A, B, e), e);

                        // The server already has this link (this view had not loaded it), so the request is met.
                        Trace.WriteLine($"Link {A}-{B} already exists on the server; added to this view.");
                    }
                }

                ChangeInventory<LocationLinkObj> inventory = InternalAdd(new LocationLinkObj(A, B));
                CallOnCollectionChanged(inventory);
            }
        }

        /// <summary>
        /// True when the server lists B among the locations linked to A. False when it does not, or when it cannot be
        /// asked (the caller then reports the original failure).
        /// </summary>
        private bool LinkExistsOnServer(long A, long B)
        {
            try
            {
                IAnnotateLocations client = (IAnnotateLocations)CreateProxy();
                return client.GetLinkedLocations(A).Contains(B);
            }
            catch (Exception e)
            {
                Trace.WriteLine($"Could not check whether link {A}-{B} exists: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// The message shown when the server refuses a link. A fault the service raised on purpose carries its reason; the
        /// generic "internal error" fault does not, so the message says what was ruled out and where the reason is.
        /// </summary>
        private static string CreateLinkFailureMessage(long A, long B, Exception e)
        {
            string serverReason = e is FaultException fault && !IsGenericInternalFault(fault)
                ? fault.Message
                : "The annotation service gave no reason. It is in the service's own log.";
            return $"The server did not link location {A} to location {B}. The link is not on the server. {serverReason}";
        }

        /// <summary>The fault WCF sends in place of an exception the service did not turn into a fault itself.</summary>
        private static bool IsGenericInternalFault(FaultException fault) =>
            fault.Code?.Name == InternalServiceFaultCode || fault.Code?.SubCode?.Name == InternalServiceFaultCode;

        /// <summary>WCF's fault code for an unhandled service exception (SOAP 1.1 code, SOAP 1.2 subcode).</summary>
        private const string InternalServiceFaultCode = "InternalServiceFault";

        /// <summary>
        /// Deletes the link A-B on the server, then drops it from the store and raises the delete event so views update.
        /// Returns false when the server call failed (the error is traced, not thrown, and the store is left unchanged), so a
        /// caller that tells the user what happened can say the link is still there.
        /// </summary>
        public bool DeleteLink(long A, long B)
        {
            bool deleted = false;
            //lock (LockObject)
            {
                LocationLinkObj deletedLink = null;

                //                LocationObj AObj = Store.Locations.GetObjectByID(A);
                //                LocationObj BObj = Store.Locations.GetObjectByID(B);


                {
                    try
                    {
                        var client = CreateProxy();
                        ((IAnnotateLocations)client).DeleteLocationLink(A, B);
                        deleted = true;

                        deletedLink = InternalDelete(new LocationLinkKey(A, B));
                    }
                    catch (Exception e)
                    {
                        //TODO: Better Error message
                        Trace.WriteLine("Error deleting link between locations, link not created: " + e.Message);
                    }
                }

                if (deletedLink != null)
                {
                    CallOnCollectionChangedForDelete(new LocationLinkObj[] { deletedLink });
                }
            }

            return deleted;
        }

        #region GetLocationLinksForSection

        public override ConcurrentDictionary<LocationLinkKey, LocationLinkObj> GetLocalObjectsForSection(long SectionNumber)
        {
            bool Success = SectionToLocationLinks.TryGetValue(SectionNumber, out var SectionLocationLinks);
            if (Success)
            {
                return SectionLocationLinks;
            }

            return new ConcurrentDictionary<LocationLinkKey, LocationLinkObj>();
        }

        protected override LocationLink[] ProxyGetBySection(IAnnotateLocations proxy, long SectionNumber, DateTime LastQuery, out long TicksAtQueryExecute, out LocationLinkKey[] DeletedLinkKeys)
        {
            LocationLink[] links = proxy.GetLocationLinksForSection(out TicksAtQueryExecute, out var deleted_links, SectionNumber, LastQuery.Ticks);

            DeletedLinkKeys = deleted_links is null ? [] : [.. deleted_links.Select(link => new LocationLinkKey(link.SourceID, link.TargetID))];

            return links;
        }

        protected override LocationLink[] ProxyGetBySectionRegion(IAnnotateLocations proxy, long SectionNumber, BoundingRectangle BBox, double MinRadius, DateTime LastQuery, out long TicksAtQueryExecute, out LocationLinkKey[] DeletedLinkKeys)
        {
            LocationLink[] links = proxy.GetLocationLinksForSectionInMosaicRegion(out TicksAtQueryExecute, out var deleted_links, SectionNumber, BBox, MinRadius, LastQuery.Ticks);

            DeletedLinkKeys = deleted_links is null ? [] : [.. deleted_links.Select(link => new LocationLinkKey(link.SourceID, link.TargetID))];

            return links;
        }

        protected override IAsyncResult ProxyBeginGetBySectionRegion(IAnnotateLocations proxy, long SectionNumber, BoundingRectangle BBox, double MinRadius, DateTime LastQuery, AsyncCallback callback, object asynchState) => proxy.BeginGetLocationLinksForSectionInMosaicRegion(SectionNumber, BBox, MinRadius, LastQuery.Ticks, callback, asynchState);

        protected override IAsyncResult ProxyBeginGetBySection(IAnnotateLocations proxy, long SectionNumber, DateTime LastQuery, AsyncCallback callback, object asynchState)
        {
            return proxy.BeginGetLocationLinksForSection(SectionNumber,
                                                 LastQuery.Ticks,
                                                 GetObjectsBySectionCallback,
                                                 asynchState);
        }

        protected override LocationLink[] ProxyGetBySectionCallback(out long TicksAtQueryExecute,
                                                                    out LocationLinkKey[] DeletedLinkKeys,
                                                                    GetObjectBySectionCallbackState<IAnnotateLocations, LocationLinkObj> state,
                                                                    IAsyncResult result)
        {
            LocationLink[] links = state.Proxy.EndGetLocationLinksForSection(out TicksAtQueryExecute, out var deleted_links, result);

            DeletedLinkKeys = [.. deleted_links.Select(link => new LocationLinkKey(link.SourceID, link.TargetID))];

            return links;
        }

        /// <summary>
        /// We override this because if the Locations are not loaded the only information we have about which sections locationLinks belong to is with the query state
        /// </summary>
        /// <param name="newLinks"></param>
        /// <param name="state"></param>
        /// <param name="DeletedLocations"></param>
        public override ChangeInventory<LocationLinkObj> ParseQuery(LocationLink[] newLinks,
                                           LocationLinkKey[] DeletedLocations,
                                           GetObjectBySectionCallbackState<IAnnotateLocations, LocationLinkObj> state)
        {
            ConcurrentDictionary<LocationLinkKey, LocationLinkObj> SectionLocationLinks = new();
            SectionLocationLinks = SectionToLocationLinks.GetOrAdd(state.SectionNumber, SectionLocationLinks);
            ChangeInventory<LocationLinkObj> change_inventory = new();
            List<LocationLinkObj> deleted_objects = null;
            if (SectionLocationLinks != null)
            {
                if (DeletedLocations != null)
                {
                    foreach (LocationLinkKey key in DeletedLocations)
                    {
                        SectionLocationLinks.TryRemove(key, out LocationLinkObj value);
                    }

                    deleted_objects = InternalDelete(DeletedLocations);
                }

                LocationLinkObj[] listNewObj = new LocationLinkObj[newLinks.Length];
                System.Threading.Tasks.Parallel.For(0, newLinks.Length, (iLink) =>
                {
                    listNewObj[iLink] = new LocationLinkObj(newLinks[iLink]);
                    SectionLocationLinks.TryAdd(new LocationLinkKey(listNewObj[iLink].A, listNewObj[iLink].B), listNewObj[iLink]);
                });

                change_inventory = InternalAdd(listNewObj);
            }

            if (deleted_objects != null)
                change_inventory.DeletedObjects = deleted_objects;

            return change_inventory;
        }

        #endregion

        #region Internal Add/Update/Delete

        /// <summary>
        /// Add a link, updating the corresponding objects
        /// </summary>
        /// <param name="newObj"></param>
        /// <returns></returns>
        protected override ChangeInventory<LocationLinkObj> InternalAdd(LocationLinkObj[] newObj)
        {
            //Make sure the LocationObjects know about the new links we've pulled from the database
            foreach (LocationLinkObj link in newObj)
            {
                LocationObj AObj = Store.Locations.GetObjectByID(link.A, false);
                AObj?.AddLink(link.B);

                LocationObj BObj = Store.Locations.GetObjectByID(link.B, false);
                BObj?.AddLink(link.A);
            }

            return base.InternalAdd(newObj);
        }

        /// <summary>
        /// Add links from objects, no object update needed
        /// </summary>
        /// <param name="newObjs"></param>
        /// <returns></returns>
        protected ChangeInventory<LocationLinkObj> InternalAdd(IEnumerable<LocationObj> newObjs)
        {
            List<LocationLinkObj> links = [];
            foreach (LocationObj obj in newObjs)
            {
                if (obj.NumLinks == 0)
                    continue;

                foreach (long linkID in obj.Links)
                {
                    //obj.AddLink(linkID);
                    links.Add(new LocationLinkObj(obj.ID, linkID));
                }
            }

            return InternalAdd(links.ToArray());
        }

        protected override List<LocationLinkObj> InternalDelete(LocationLinkKey[] keys)
        {

            List<LocationLinkObj> deletedLinks = base.InternalDelete(keys);

            foreach (LocationLinkObj link in deletedLinks)
            {
                LocationObj AObj = Store.Locations.GetObjectByID(link.A, false);
                AObj?.RemoveLink(link.B);

                LocationObj BObj = Store.Locations.GetObjectByID(link.B, false);
                BObj?.RemoveLink(link.A);
            }

            return deletedLinks;
        }

        /// <summary>
        /// Add links from objects, no object update needed.  The object is being deleted.
        /// </summary>
        /// <param name="delObjs"></param>
        /// <returns></returns>
        protected List<LocationLinkObj> InternalDelete(IEnumerable<LocationObj> delObjs)
        {
            List<LocationLinkKey> links = [];
            List<LocationLinkKey> evictedLinks = [];
            foreach (LocationObj obj in delObjs)
            {
                if (obj is null)
                    continue;

                foreach (long linkID in obj.LinksCopy)
                {
                    (obj.Evicted ? evictedLinks : links).Add(new LocationLinkKey(obj.ID, linkID));
                }
            }

            // An evicted location's links leave the store with it, but the location at the other end keeps them: they
            // still exist, and dropping them made its link count depend on which sections were cached (a cell's label
            // turned orange, "unverified terminal", after a section two away was evicted).
            List<LocationLinkObj> deleted = base.InternalDelete(evictedLinks.ToArray());
            deleted.AddRange(InternalDelete(links.ToArray()));
            return deleted;
        }

        #endregion


        /// <summary>
        /// Events from the location store are listened to because locations can arrive with Link information. 
        /// When that occurs we add those links to our own store.
        /// This is a symptom of passing location links with both location objects and location link objects.
        /// To make the code cleaner I could not pass the links with the locations, and query them directly instead.
        /// </summary>
        /// <param name="sender"></param>
        /// <param name="e"></param>
        public void OnLocationsStoreChanged(object sender, NotifyCollectionChangedEventArgs e)
        {
            switch (e.Action)
            {
                case NotifyCollectionChangedAction.Add:
                    ChangeInventory<LocationLinkObj> inventory = InternalAdd(e.NewItems.Cast<LocationObj>());
                    CallOnCollectionChanged(inventory);
                    break;

                case NotifyCollectionChangedAction.Replace:
                    // Debug.Assert(false, "Locations links are created or deleted, but never replaced...");
                    //TODO: We don't care about updates, but since links come with locations this means we will miss new links from the server
                    //unless we query for them directly,
                    InternalDelete(e.OldItems.Cast<LocationObj>());
                    InternalAdd(e.NewItems.Cast<LocationObj>());
                    break;


                case NotifyCollectionChangedAction.Remove:
                    List<LocationLinkObj> listDeleted = InternalDelete(e.OldItems.Cast<LocationObj>());
                    CallOnCollectionChangedForDelete(listDeleted);
                    break;

                default:
                    Debug.Assert(false, "Unexpected change action in OnStoreAddRemoveKey");
                    break;
            }
        }

        protected override LocationLink[] ProxyGetBySectionRegionCallback(out long TicksAtQueryExecute, out LocationLinkKey[] DeletedLocations, GetObjectBySectionCallbackState<IAnnotateLocations, LocationLinkObj> state, IAsyncResult result) => throw new NotImplementedException();
    }
}
