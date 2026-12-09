using AnnotationService.Types;
using System;
using System.Collections;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.ServiceModel;
using System.Text;
using WebAnnotationModel.Objects;

namespace WebAnnotationModel
{

    public class GetObjectBySectionCallbackState<PROXY, T>(PROXY proxy, long number, DateTime lastQueryExecutedTime, Action<ICollection<T>> LoadCompletedCallback) : IEquatable<GetObjectBySectionCallbackState<PROXY, T>>
    {
        public readonly PROXY Proxy = proxy;
        public readonly long SectionNumber = number;
        public readonly DateTime LastQueryExecutedTime = lastQueryExecutedTime;
        public readonly DateTime StartTime = DateTime.UtcNow;
        public readonly Action<ICollection<T>> OnLoadCompletedCallBack = LoadCompletedCallback;

        /// <summary>
        /// The registration that aborts this call's channel when its section load is cancelled. The completion
        /// callback disposes it before the channel goes back to the pool, so a late cancellation cannot abort a
        /// channel another call has rented.
        /// </summary>
        public IDisposable CancellationRegistration { get; set; }

        public override string ToString() => SectionNumber.ToString() + " : " + StartTime.TimeOfDay.ToString();

        public bool Equals(GetObjectBySectionCallbackState<PROXY, T> other)
        {
            if (other is null)
                return false;

            return SectionNumber == other.SectionNumber;
        }
    }

    /// <summary>
    /// This base class implements the basic functionality to talk to a WCF Service
    /// </summary>
    public abstract class StoreBaseWithKey<PROXY, INTERFACE, KEY, OBJECT, WCFOBJECT> : StoreBase<PROXY, INTERFACE, OBJECT, WCFOBJECT>, ISectionQuery<KEY, OBJECT>, IReadOnlyDictionary<KEY, OBJECT>
        where INTERFACE : class
        where KEY : struct, IEquatable<KEY>
        where PROXY : System.ServiceModel.ClientBase<INTERFACE>
        where WCFOBJECT : AnnotationService.Types.DataObject, new()
        where OBJECT : WCFObjBaseWithKey<KEY, WCFOBJECT>, new()
    {
        /// <summary>
        /// Maps IDs to the corresponding object
        /// </summary>
        protected ConcurrentDictionary<KEY, OBJECT> IDToObject = new();

        /// <summary>
        /// When we query the database for objects on a section we store the query time for the section
        /// That way on the next query we only need to store the updates.
        /// </summary>
        private readonly ConcurrentDictionary<long, DateTime> LastQueryForSection = new();

        /// <summary>
        /// A collection of values indicating which sections have an outstanding query. 
        /// The existence of a key indicates a query is in progress
        /// </summary>
        private readonly ConcurrentDictionary<long, GetObjectBySectionCallbackState<INTERFACE, OBJECT>> OutstandingSectionQueries = new();

        protected ConcurrentDictionary<KEY, OBJECT> ChangedObjects = new();

        /// <summary>
        /// How many objects have edits, inserts or deletes the next <see cref="Save()"/> sends. Read-only; safe from
        /// any thread. A failed save puts its objects back, so they count again.
        /// </summary>
        public int PendingChangeCount => ChangedObjects.Count;

        /// <summary>The keys of the objects <see cref="PendingChangeCount"/> counts, as a snapshot.</summary>
        public KEY[] PendingChangeKeys => [.. ChangedObjects.Keys];

        protected System.ComponentModel.PropertyChangedEventHandler OnOBJECTPropertyChangedEventHandler;

        public StoreBaseWithKey()
        {
            OnOBJECTPropertyChangedEventHandler = new System.ComponentModel.PropertyChangedEventHandler(OnObjectPropertyChanged);
        }

        /// <summary>
        /// Keeps <see cref="ChangedObjects"/>, the set the next <see cref="Save()"/> sends, in step with an object's
        /// <see cref="WCFObjBase{T}.DBAction"/>: NONE drops the object, any other value queues it. The store
        /// subscribes this (through <see cref="OnOBJECTPropertyChangedEventHandler"/>) to every object it holds, so it
        /// sees only changes made after the object joined the store, and it runs on the thread that set the property.
        /// The event's name is matched exactly, case included, against <c>nameof(DBAction)</c>, which is what the
        /// <see cref="WCFObjBase{T}.DBAction"/> setter raises. An event raised under another spelling is ignored, and
        /// that object's edit is then never saved.
        /// </summary>
        protected void OnObjectPropertyChanged(object sender, System.ComponentModel.PropertyChangedEventArgs e)
        {
            if (e.PropertyName == nameof(WCFObjBase<WCFOBJECT>.DBAction))
            {
                if (sender is not OBJECT obj)
                    return;

                if (obj.DBAction == DBACTION.NONE)
                {
                    ChangedObjects.TryRemove(obj.ID, out OBJECT removedObj);
                }
                else
                {
                    ChangedObjects.TryAdd(obj.ID, obj);
                }
            }
        }

        #region Proxy Calls

        protected abstract WCFOBJECT ProxyGetByID(INTERFACE proxy, KEY ID);
        protected abstract WCFOBJECT[] ProxyGetByIDs(INTERFACE proxy, KEY[] IDs);

        /// <summary>
        /// Synchronous query for objects on the section
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="SectionNumber"></param>
        /// <param name="LastQuery"></param>
        /// <returns></returns>
        protected abstract WCFOBJECT[] ProxyGetBySection(INTERFACE proxy,
                                                             long SectionNumber,
                                                             DateTime LastQuery,
                                                             out long TicksAtQueryExecute,
                                                             out KEY[] DeletedLocations);

        /// <summary>
        /// Asynchronous query for objects on the section
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="SectionNumber"></param>
        /// <param name="LastQuery"></param>
        /// <param name="callback"></param>
        /// <param name="asynchState"></param>
        /// <returns></returns>
        protected abstract IAsyncResult ProxyBeginGetBySection(INTERFACE proxy,
                                                             long SectionNumber,
                                                             DateTime LastQuery,
                                                             AsyncCallback callback,
                                                             object asynchState);


        /// <summary>
        /// Synchronous query for objects on the section
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="SectionNumber"></param>
        /// <param name="LastQuery"></param>
        /// <returns></returns>
        protected abstract WCFOBJECT[] ProxyGetBySectionRegion(INTERFACE proxy,
                                                             long SectionNumber,
                                                             BoundingRectangle BBox,
                                                             double MinRadius,
                                                             DateTime LastQuery,
                                                             out long TicksAtQueryExecute,
                                                             out KEY[] DeletedLocations);

        /// <summary>
        /// Synchronous query for objects on the section
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="SectionNumber"></param>
        /// <param name="LastQuery"></param>
        /// <returns></returns>
        protected abstract IAsyncResult ProxyBeginGetBySectionRegion(INTERFACE proxy,
                                                             long SectionNumber,
                                                             BoundingRectangle BBox,
                                                             double MinRadius,
                                                             DateTime LastQuery,
                                                             AsyncCallback callback,
                                                             object asynchState);

        protected abstract WCFOBJECT[] ProxyGetBySectionCallback(out long TicksAtQueryExecute,
                                                                out KEY[] DeletedLocations,
                                                                GetObjectBySectionCallbackState<INTERFACE, OBJECT> state,
                                                                IAsyncResult result);

        protected abstract WCFOBJECT[] ProxyGetBySectionRegionCallback(out long TicksAtQueryExecute,
                                                                out KEY[] DeletedLocations,
                                                                GetObjectBySectionCallbackState<INTERFACE, OBJECT> state,
                                                                IAsyncResult result);


        /// <summary>
        /// Update the server with the new values
        /// </summary>
        /// <param name="proxy"></param>
        /// <param name="objects"></param>
        /// <returns></returns>
        protected abstract KEY[] ProxyUpdate(INTERFACE proxy, WCFOBJECT[] objects);

        #endregion



        /// <summary>
        /// Add an item to the store and send notification events
        /// The item should already exist on the server
        /// 
        /// Each store took a different set of parameters so I removed this, but it belongs here in spirit
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public override OBJECT Add(OBJECT obj)
        {
            //Default implementation
            ChangeInventory<OBJECT> inventory = InternalAdd(obj);
            CallOnCollectionChanged(inventory);
            if (inventory.ObjectsInStore.Count > 0)
            {
                return inventory.ObjectsInStore[0];
            }

            return null;
        }

        public OBJECT GetOrAdd(KEY key, Func<KEY, OBJECT> createFunc, out bool added) => this.InternalGetOrAdd(key, createFunc, out added);

        /// <summary>
        /// Add an item to the store and send notification events
        /// The item should already exist on the server
        /// 
        /// Each store took a different set of parameters so I removed this, but it belongs here in spirit
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public override ICollection<OBJECT> Add(ICollection<OBJECT> objs)
        {
            //Default implementation
            ChangeInventory<OBJECT> inventory = InternalAdd([.. objs]);
            CallOnCollectionChanged(inventory);
            return inventory.ObjectsInStore;
        }

        public virtual bool Contains(KEY key) => this.IDToObject.ContainsKey(key);

        /// <summary>
        /// Remove the passed object from the store. The item will be
        /// deleted from the server until save is called
        /// </summary>
        /// <param name="ID"></param>
        /// <returns></returns>
        public virtual bool Remove(KEY ID)
        {
            //Default implementation
            if (IDToObject.TryGetValue(ID, out OBJECT obj))
            {
                obj.DBAction = DBACTION.DELETE;
                OBJECT deleted_obj = InternalDelete(obj.ID);
                ChangedObjects.TryAdd(obj.ID, obj);
                CallOnCollectionChangedForDelete(new OBJECT[] { deleted_obj });
                return true;
            }

            return false;
        }

        /// <summary>
        /// Remove the passed object from the store. The item will be
        /// deleted from the server until save is called
        /// </summary>
        /// <param name="obj"></param>
        /// <returns></returns>
        public override bool Remove(OBJECT obj)
        {
            //Default implementation
            obj.DBAction = DBACTION.DELETE;
            OBJECT deleted_obj = InternalDelete(obj.ID);
            ChangedObjects.TryAdd(obj.ID, obj);
            CallOnCollectionChangedForDelete(new OBJECT[] { deleted_obj });
            return true;
        }




        #region Internal Add/Update/Remove methods

        /// <summary>
        /// Used to populate cache when a call returns from the server. 
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="newObj"></param>
        /// <returns></returns>
        protected ChangeInventory<OBJECT> InternalAdd(OBJECT newObj)
        {
            ChangeInventory<OBJECT> retVal = InternalAdd([newObj]);
            return retVal;
        }

        /// <summary>
        /// Used to populate cache when a call returns from the server
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="newObj"></param>
        /// <returns></returns>
        internal OBJECT InternalUpdate(OBJECT newObj)
        {
            OBJECT[] retVal = InternalUpdate([newObj]);
            if (retVal != null && retVal.Length > 0)
                return retVal[0];
            return null;
        }

        /// <summary>
        /// Used to populate cache when a call returns from the server
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="ID"></param>
        /// <returns></returns>
        protected OBJECT InternalDelete(KEY ID)
        {
            List<OBJECT> listDeleted = InternalDelete([ID]);
            if (listDeleted.Count == 0)
                return null;

            return listDeleted[0];
        }


        /// <summary>
        /// Replace the object entirely with the new object
        /// </summary>
        /// <param name="ID"></param>
        /// <param name="newObj"></param>
        protected ChangeInventory<OBJECT> InternalReplace(KEY ID, OBJECT newObj) => InternalReplace([ID], [newObj]);

        /*
        /// <summary>
        /// Used to populate cache when a call returns from the server. 
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="newObjs"></param>
        /// <returns></returns>
        internal abstract OBJECT[] InternalAdd(OBJECT[] newObjs);

        /// <summary>
        /// Used to populate cache when a call returns from the server
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// InternalUpdate returns an array containing every object which
        /// accepted the update
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="newObjs"></param>
        /// <returns></returns>
        internal abstract OBJECT[] InternalUpdate(OBJECT[] newObjs);

        /// <summary>
        /// Used to populate cache when a call returns from the server
        /// These internal add/update/remove functions should not change
        /// the DBAction of the object unless the passed object already 
        /// has those changes
        /// 
        /// These methods should fire collection changed notifications
        /// </summary>
        /// <param name="updateObj"></param>
        /// <returns></returns>
        internal abstract void InternalDelete(KEY[] IDs);
        */

        #endregion

        #region Queries

        /// <summary>
        /// Gets the requested location, first checking locally, then asking the server
        /// </summary>
        /// <param name="ID"></param>
        /// <returns></returns>
        public OBJECT GetObjectByID(KEY ID) => GetObjectByID(ID, true);

        bool IReadOnlyDictionary<KEY, OBJECT>.ContainsKey(KEY key) => this.Contains(key);

        /// <summary>
        /// Attempt to read value from local store.  Will not request object from server if not found.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="value"></param>
        /// <returns>True if key in local store, otherwise false</returns>
        public bool TryGetValue(KEY key, out OBJECT value) => this.IDToObject.TryGetValue(key, out value);

        public OBJECT this[KEY index] => IDToObject[index];
        public IEnumerable<KEY> Keys => IDToObject.Keys;
        public IEnumerable<OBJECT> Values => IDToObject.Values;

        /// <summary>
        /// Failure from the last <see cref="GetObjectByID(KEY, bool, bool)"/> server fetch.
        /// Null after a fetch that returned a row or a clean miss. A cache hit does not change it.
        /// Goto Location reads this so a <see cref="System.ServiceModel.Security.SecurityAccessDeniedException"/>
        /// is not reported as a missing ID.
        /// </summary>
        public Exception LastServerFetchError { get; private set; }

        /// <summary>
        /// Gets the requested location, first checking locally, then asking the server
        /// </summary>
        /// <param name="ID"></param>
        /// <param name="AskServer">If false only the local cache is checked</param>
        /// <param name="ForceRefreshFromServer">If true we ignore local data and refresh from the server</param>
        /// <returns></returns>
        public OBJECT GetObjectByID(KEY ID, bool AskServer, bool ForceRefreshFromServer = false)
        {
            OBJECT newObj = null;

            if (ForceRefreshFromServer)
                AskServer = true;

            if (!ForceRefreshFromServer)
            {
                if (IDToObject.TryGetValue(ID, out var existingObj))
                    return existingObj;
            }

            if (!AskServer)
                return null;

            //If not check if the server knows what we're asking for
            WCFOBJECT data = null;
            Exception fetchError = null;
            try
            {
                var proxy = CreateProxy();
                {
                    Trace.WriteLine("Going to server to retrieve " + this.ToString() + " parent with ID: " + ID.ToString(), "WebAnnotation");
                    INTERFACE client = (INTERFACE)proxy;
                    data = ProxyGetByID(client, ID);
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine(e.ToString(), "WebAnnotation");
                Trace.WriteLine(e.Message, "WebAnnotation");
                fetchError = e;
                data = null;
            }

            LastServerFetchError = fetchError;

            if (data != null)
            {
                newObj = new OBJECT();
                newObj.Synch(data);
                newObj = Add(newObj);
            }

            return newObj;
        }

        /// <summary>
        /// Get objects with the specified ID.  Change notifications are sent for objects fetched from server.
        /// </summary>
        /// <param name="IDs"></param>
        /// <param name="AskServer"></param>
        /// <returns></returns>
        public List<OBJECT> GetObjectsByIDs(ICollection<KEY> IDs, bool AskServer)
        {
            ChangeInventory<OBJECT> inventory = InternalGetObjectsByIDs(IDs, AskServer);

            CallOnCollectionChanged(inventory);

            return inventory.ObjectsInStore;
        }


        /// <summary>
        /// Does not fire collection change events
        /// </summary>
        /// <param name="IDs"></param>
        /// <param name="AskServer"></param>
        /// <returns></returns>
        protected ChangeInventory<OBJECT> InternalGetObjectsByIDs(ICollection<KEY> IDs, bool AskServer)
        {
            //Objects not cached locally

            //Objects we've already fetched
            List<OBJECT> listLocalObjs = GetLocalObjects(IDs, out var listRemoteObjs);

            if (!AskServer || listRemoteObjs.Count == 0)
            {
                ChangeInventory<OBJECT> inventory = new(IDs.Count);
                inventory.UnchangedObjects.AddRange(listLocalObjs);
                return inventory;
            }

            //If not check if the server knows what we're asking for
            WCFOBJECT[] listServerObjs = null;
            try
            {
                var proxy = CreateProxy();
                {
                    //Trace.WriteLine("Going to server to retrieve " + this.ToString() + " parent with ID: " + ID.ToString(), "WebAnnotation");

                    listServerObjs = ProxyGetByIDs((INTERFACE)proxy, [.. listRemoteObjs]);
                }
            }
            catch (Exception e)
            {
                Trace.WriteLine(e.ToString(), "WebAnnotation");
                Trace.WriteLine(e.Message, "WebAnnotation");
                listServerObjs = null;
            }

            ChangeInventory<OBJECT> server_inventory = ParseQuery(listServerObjs, [], null);

            server_inventory.UnchangedObjects.AddRange(listLocalObjs);

            return server_inventory;
        }


        /// <summary>
        /// Returns a list of objects that we have locally and a list of objects which are not local
        /// </summary>
        /// <param name="IDs"></param>
        /// <param name="listKeysNotFound"></param>
        /// <returns></returns>
        private List<OBJECT> GetLocalObjects(ICollection<KEY> IDs, out List<KEY> listKeysNotFound)
        {
            List<OBJECT> localObjs = new(IDs.Count);
            listKeysNotFound = new List<KEY>(IDs.Count);
            foreach (KEY ID in IDs)
            {
                bool Success = IDToObject.TryGetValue(ID, out var obj);
                if (Success)
                {
                    localObjs.Add(obj);
                }
                else
                {
                    listKeysNotFound.Add(ID);
                }
            }

            return localObjs;
        }


        public abstract ConcurrentDictionary<KEY, OBJECT> GetLocalObjectsForSection(long SectionNumber);


        public virtual ConcurrentDictionary<KEY, OBJECT> GetObjectsForSection(long SectionNumber)
        {
            GetObjectBySectionCallbackState<INTERFACE, OBJECT> state = new(null, SectionNumber, GetLastQueryTimeForSection(SectionNumber), null);

            WCFOBJECT[] objects = [];
            KEY[] deleted_objects = [];
            DateTime StartTime = DateTime.UtcNow;

            try
            {

                var proxy = CreateProxy();
                {

                    objects = ProxyGetBySection((INTERFACE)proxy,
                                                        SectionNumber,
                                                        state.LastQueryExecutedTime,
                                                        out long QueryExecutedTime,
                                                        out deleted_objects);
                }
            }
            catch (Exception e)
            {
                ReportLoadFailure(SectionNumber, e);
            }

            DateTime TraceQueryEnd = DateTime.UtcNow;

            ChangeInventory<OBJECT> inventory = ParseQuery(objects, deleted_objects, state);

            DateTime TraceParseEnd = DateTime.UtcNow;

#if DEBUG
            TraceQueryDetails(SectionNumber, inventory.ObjectsInStore.Count, StartTime, TraceQueryEnd, TraceParseEnd);
#endif

            //Trace.WriteLine(sb.ToString());

            CallOnCollectionChanged(inventory);

            return GetLocalObjectsForSection(SectionNumber);
        }





        /// <summary>
        /// Get objects appearing on the section asynchronously.  Locally cached objects may be returned first.  Objects
        /// returned remotely can be detected with the OnCollectionChanged notification
        /// </summary>
        /// <param name="SectionNumber"></param>
        /// <returns></returns>
        public virtual MixedLocalAndRemoteQueryResults<KEY, OBJECT> GetObjectsForSectionAsynch(long SectionNumber, Action<ICollection<OBJECT>> OnLoadCompletedCallBack)
        {
            ConcurrentDictionary<KEY, OBJECT> knownObjects = GetLocalObjectsForSection(SectionNumber);

            bool OutstandingRequest = OutstandingSectionQueries.TryGetValue(SectionNumber, out GetObjectBySectionCallbackState<INTERFACE, OBJECT> requestState);
            if (OutstandingRequest)
            {
                return new MixedLocalAndRemoteQueryResults<KEY, OBJECT>(null, knownObjects.Values);
            }

            IAsyncResult result = null;
            IClientChannel proxy = null;
            bool queryRegistered = false;
            bool queryStarted = false;
            try
            {
                proxy = RentAsyncProxy();
                GetObjectBySectionCallbackState<INTERFACE, OBJECT> newState = new((INTERFACE)proxy, SectionNumber, GetLastQueryTimeForSection(SectionNumber), OnLoadCompletedCallBack);
                queryRegistered = OutstandingSectionQueries.TryAdd(SectionNumber, newState);
                if (queryRegistered)
                {
                    //Build list of Locations to check
                    result = ProxyBeginGetBySection((INTERFACE)proxy,
                                            SectionNumber,
                                            newState.LastQueryExecutedTime,
                                            new AsyncCallback(GetObjectsBySectionCallback),
                                            newState);
                    queryStarted = true;
                }
            }

            catch (Exception e)
            {
                ReportLoadFailure(SectionNumber, e);
            }
            finally
            {
                //Once the query has started, the callback releases the channel.  Otherwise it is released here, and
                //a registration that never started must not leave the section marked as loading.
                if (!queryStarted && proxy is not null)
                {
                    if (queryRegistered)
                        OutstandingSectionQueries.TryRemove(SectionNumber, out _);

                    ReleaseAsyncProxy(proxy, completedNormally: !queryRegistered);
                }
            }

            return new MixedLocalAndRemoteQueryResults<KEY, OBJECT>(result, knownObjects.Values);
        }

        private RTree.Rectangle BuildRTreeRectangle(long SectionNumber, Geometry.Rectangle bounds) => new RTree.Rectangle(bounds.Left, bounds.Bottom, bounds.Right, bounds.Top, SectionNumber, SectionNumber);



        protected bool IsProxyBroken(IClientChannel proxy)
        {
            return proxy.State == CommunicationState.Closed ||
                   proxy.State == CommunicationState.Closing ||
                   proxy.State == CommunicationState.Faulted;
        }

        private string PrepareQueryDetails(long SectionNumber, long numObjects, DateTime StartTime, DateTime QueryEndTime, DateTime ParseEndTime)
        {
            StringBuilder sb = new();
            sb.AppendFormat("Sxn {0} finished {1} query, {2} returned\n", SectionNumber, typeof(OBJECT), numObjects);
            sb.AppendFormat("\tQuery time: {0} (sec)\n", new TimeSpan(QueryEndTime.Ticks - StartTime.Ticks).TotalSeconds);
            sb.AppendFormat("\tParse time: {0} (sec)\n", new TimeSpan(ParseEndTime.Ticks - QueryEndTime.Ticks).TotalSeconds);

            return sb.ToString();
        }

        private string PrepareQueryDetails(long SectionNumber, long numObjects, DateTime StartTime, DateTime QueryEndTime, DateTime ParseEndTime, DateTime EventsEndTime)
        {
            StringBuilder sb = new(PrepareQueryDetails(SectionNumber, numObjects, StartTime, QueryEndTime, ParseEndTime));
            sb.AppendFormat("\tEvents Time: {0} (sec)\n", new TimeSpan(EventsEndTime.Ticks - ParseEndTime.Ticks).TotalSeconds);
            return sb.ToString();
        }

        protected void TraceQueryDetails(long SectionNumber, long numObjects, DateTime StartTime, DateTime QueryEndTime, DateTime ParseEndTime)
        {
#if DEBUG
            //Trace.WriteLine(PrepareQueryDetails(SectionNumber, numObjects, StartTime, QueryEndTime, ParseEndTime));
#endif
        }

        protected void TraceQueryDetails(long SectionNumber, long numObjects, DateTime StartTime, DateTime QueryEndTime, DateTime ParseEndTime, DateTime EventsEndTime)
        {
#if DEBUG
            //Trace.WriteLine(PrepareQueryDetails(SectionNumber, numObjects, StartTime, QueryEndTime, ParseEndTime, EventsEndTime));
#endif
        }

        protected void GetObjectsBySectionCallback(IAsyncResult result)
        {
            //Remove the entry from outstanding queries so we can query again.  It also prevents the proxy from being aborted if too many 
            //queries are in-flight
            GetObjectBySectionCallbackState<INTERFACE, OBJECT> state = result.AsyncState as GetObjectBySectionCallbackState<INTERFACE, OBJECT>;

            if (!OutstandingSectionQueries.TryRemove(state.SectionNumber, out GetObjectBySectionCallbackState<INTERFACE, OBJECT> unused))
                //We aren't in the outstanding queries collection.  Currently the only reason would be we are about to be aborted
                return;

            INTERFACE client = state.Proxy;
            IClientChannel channel = (IClientChannel)client;
            bool completedNormally = false;

            //This happens if we called abort
            if (IsProxyBroken(channel))
            {
                ReleaseAsyncProxy(channel, completedNormally: false);
                return;
            }

            Debug.Assert(client != null);

            KEY[] DeletedLocations = [];
            long TicksAtQueryExecute = 0;

            WCFOBJECT[] objs;
            try
            {
                objs = ProxyGetBySectionCallback(out TicksAtQueryExecute, out DeletedLocations, state, result);
                completedNormally = true;
            }
            catch (Exception e)
            {
                ReportLoadFailure(state.SectionNumber, e);
                return;
            }
            finally
            {
                ReleaseAsyncProxy(channel, completedNormally);
            }

            DateTime TraceQueryEnd = DateTime.Now;

            //Don't update if we've got results from a query executed after this one
            if (TrySetLastQueryTimeForSection(state.SectionNumber, TicksAtQueryExecute, state.LastQueryExecutedTime))
            {
                ChangeInventory<OBJECT> inventory = ParseQuery(objs, DeletedLocations, state);

                CallOnCollectionChanged(inventory);

                DateTime TraceParseEnd = DateTime.Now;
                TraceQueryDetails(state.SectionNumber, objs.Length, state.StartTime, TraceQueryEnd, TraceParseEnd);

                if (state.OnLoadCompletedCallBack != null)
                {
                    if (State.UseAsynchEvents)
                    {
                        System.Threading.Tasks.Task.Run(() => state.OnLoadCompletedCallBack(inventory.ObjectsInStore));
                        //state.OnLoadCompletedCallBack.BeginInvoke(inventory.ObjectsInStore, null, null);
                    }
                    else
                    {
                        state.OnLoadCompletedCallBack.Invoke(inventory.ObjectsInStore);
                    }
                }
            }
            else
                Trace.WriteLine(this.GetType().ToString() + " ignoring stale query results for section: " + state.SectionNumber.ToString(), "WebAnnotation");
        }

        /*
        protected void GetObjectsBySectionRegionCallback(IAsyncResult result)
        {
            //Remove the entry from outstanding queries so we can query again.  It also prevents the proxy from being aborted if too many 
            //queries are in-flight
            GetObjectBySectionCallbackState<PROXY, OBJECT> state = result.AsyncState as GetObjectBySectionCallbackState<PROXY, OBJECT>;
            
            PROXY proxy = state.Proxy;

            //This happens if we called abort
            if (IsProxyBroken(state.Proxy))
                return;

            Debug.Assert(proxy != null);

            KEY[] DeletedLocations = new KEY[0];
            long TicksAtQueryExecute = 0;

            WCFOBJECT[] objs;
            try
            {
                objs = ProxyGetBySectionRegionCallback(out TicksAtQueryExecute, out DeletedLocations, state, result);
            }
            catch (TimeoutException)
            {
                Debug.Write("Timeout waiting for server results");
                return;
            }
            catch (EndpointNotFoundException)
            {
                Debug.Write("GetLocationChangesCallback - Endpoint not found exception");
                return;
            }
            catch (Exception e)
            {
                ShowStandardExceptionMessage(e);
                return;
            }
            finally
            {
                if (proxy != null)
                    proxy.Close();
            }

            DateTime TraceQueryEnd = DateTime.Now;

            //Don't update if we've got results from a query executed after this one 
            ChangeInventory<OBJECT> inventory = ParseQuery(objs, DeletedLocations, state);

            CallOnCollectionChanged(inventory);

            DateTime TraceParseEnd = DateTime.Now;
            TraceQueryDetails(state.SectionNumber, objs.Length, state.StartTime, TraceQueryEnd, TraceParseEnd);

            if(state.OnLoadCompletedCallBack != null)
            {
                if (State.UseAsynchEvents)
                {
                    System.Threading.Tasks.Task.Run(() => state.OnLoadCompletedCallBack(inventory.ObjectsInStore));
                    //state.OnLoadCompletedCallBack.BeginInvoke(inventory.ObjectsInStore, null, null);
                }
                else
                {
                    state.OnLoadCompletedCallBack.Invoke(inventory.ObjectsInStore);
                }
            }
        }
        */

        /// <summary>
        /// This function is called on objects returned from a server call that we wish to add to our local store
        /// </summary>
        /// <param name="serverObjects">Objects which have been added or modified since the last query</param>
        /// <param name="serverDeletedObjects">Objects which have been deleted since the last query</param>
        public virtual ChangeInventory<OBJECT> ParseQuery(WCFOBJECT[] serverObjects, KEY[] serverDeletedObjects, GetObjectBySectionCallbackState<INTERFACE, OBJECT> state)
        {
            if (serverObjects is null)
                return new ChangeInventory<OBJECT>();

            OBJECT[] listObj = [];
            List<OBJECT> deleted = new(serverDeletedObjects.Length);
            if (serverDeletedObjects != null)
            {
                deleted = InternalDelete(serverDeletedObjects);
            }

            OBJECT[] listNewObj = new OBJECT[serverObjects.Length];
            System.Threading.Tasks.Parallel.For(0, serverObjects.Length, (i) =>
            {
                OBJECT newObj = new();
                newObj.Synch(serverObjects[i]);
                listNewObj[i] = newObj;
            });

            ChangeInventory<OBJECT> inventory = InternalAdd(listNewObj);
            inventory.DeletedObjects = deleted;
            return inventory;
        }

        #endregion

        /// <summary>
        /// Last successful section watermark, or <see cref="DateTime.MinValue"/> when unset.
        /// Does not insert a dictionary entry — <c>GetOrAdd(MinValue)</c> used to inflate
        /// <see cref="LastQueryForSection"/> and make <see cref="FreeExcessSections"/> evict too eagerly.
        /// </summary>
        public DateTime GetLastQueryTimeForSection(long SectionNumber) =>
            LastQueryForSection.TryGetValue(SectionNumber, out DateTime last) ? last : DateTime.MinValue;

        /// <summary>
        /// True while <see cref="GetObjectsForSectionAsynch"/> has an in-flight WCF request for this section.
        /// The 30s visible-section poll skips those sections so it does not stack duplicate change queries.
        /// </summary>
        public bool HasOutstandingSectionQuery(long SectionNumber) => OutstandingSectionQueries.ContainsKey(SectionNumber);

        /// <summary>
        /// Advances the section watermark when the server reports a later <paramref name="TicksAtQueryExecute"/>.
        /// Region/FOV loads use this because they do not participate in the full-section CAS below.
        /// </summary>
        protected void AdvanceLastQueryTimeForSection(long SectionNumber, long TicksAtQueryExecute)
        {
            if (TicksAtQueryExecute <= 0)
                return;

            LastQueryForSection.AddOrUpdate(
                SectionNumber,
                _ => new DateTime(TicksAtQueryExecute, DateTimeKind.Utc),
                (_, existing) => SectionLocationPollPolicy.MergeWatermark(existing, TicksAtQueryExecute));
        }

        private bool TrySetLastQueryTimeForSection(long SectionNumber, long TicksAtQueryExecute, DateTime OldQueryExecuteTime)
        {
            DateTime QueryExecuteTime = new(TicksAtQueryExecute, DateTimeKind.Utc);
            if (!LastQueryForSection.TryAdd(SectionNumber, QueryExecuteTime))
            {
                return LastQueryForSection.TryUpdate(SectionNumber, QueryExecuteTime, OldQueryExecuteTime);
            }
            return true;

        }

        private static int CompareCallbacksByTime(GetObjectBySectionCallbackState<INTERFACE, OBJECT> x, GetObjectBySectionCallbackState<INTERFACE, OBJECT> y)
        {
            if (x is null)
            {
                if (y is null)
                    return 0;
                else
                    return -1;
            }
            else
            {
                if (y is null)
                    return 1;
                else
                {
                    return x.StartTime.CompareTo(y.StartTime);
                }
            }
        }

        /// <summary>
        /// This is called to instruct the store to eliminate objects from the oldest section query.
        /// This is done to save memory
        /// </summary>
        /// <param name="LoadedSectionLimit">Number of loaded sections we want in memory</param>
        /// <param name="LoadingSectionLimit">Number of sections we want to be actively loading</param>
        /// <param name="keepSections">
        /// Sections on screen (the current one and the adjacent ones drawn with it), never evicted: a section whose regions
        /// were already loaded is not queried again, so its last query time can be the oldest while it is drawn, and evicting
        /// it dropped its annotations and its links to the current section from the view.
        /// </param>
        public virtual void FreeExcessSections(int LoadedSectionLimit, int LoadingSectionLimit, IReadOnlyCollection<int> keepSections = null)
        {
            if (OutstandingSectionQueries.Count > LoadingSectionLimit)
            {
                //Sort the outstanding queries and kill the oldest
                List<GetObjectBySectionCallbackState<INTERFACE, OBJECT>> stateList = [.. OutstandingSectionQueries.Values];
                stateList.Sort(CompareCallbacksByTime);

                int indexOfCutoff = stateList.Count - (LoadingSectionLimit + 1);
                if (indexOfCutoff >= 0)
                {
                    for (int iCut = 0; iCut <= indexOfCutoff; iCut++)
                    {
                        GetObjectBySectionCallbackState<INTERFACE, OBJECT> state = stateList[iCut];
                        bool success = OutstandingSectionQueries.TryRemove(state.SectionNumber, out state);
                        if (success == false)
                            continue;

                        ((IClientChannel)state.Proxy).Abort();
                    }
                }
            }

            //Return if we are under the limit
            if (LastQueryForSection.Count >= LoadedSectionLimit)
            {
                List<DateTime> listQueryTimes = [.. LastQueryForSection.Values];
                listQueryTimes.Sort();

                // Index the snapshot by its own count: sections added by a concurrent load after the
                // snapshot would push a fresh count past its end (or the cutoff one entry too late).
                int indexOfCutoff = listQueryTimes.Count - (LoadedSectionLimit + 1);
                if (indexOfCutoff >= 0)
                {

                    DateTime CutoffTime = listQueryTimes[indexOfCutoff];

                    foreach (int SectionNumber in LastQueryForSection.Keys.Select(v => (int)v))
                    {
                        bool success = LastQueryForSection.TryGetValue(SectionNumber, out var lastQuery);
                        if (!success)
                            continue;

                        //If it was queried after the cutoff time it lives
                        if (lastQuery > CutoffTime)
                            continue;

                        //If it has an outstanding query it lives
                        if (OutstandingSectionQueries.ContainsKey(SectionNumber))
                            continue;

                        //If it is on screen it lives
                        if (keepSections != null && keepSections.Contains(SectionNumber))
                            continue;

                        //OK, remove the loaded annotations
                        if (RemoveSection(SectionNumber))
                        {
                            LastQueryForSection.TryRemove(SectionNumber, out lastQuery);
                        }

                    }
                }
            }
        }

        /// <summary>
        /// Return true if section was successfully removed
        /// </summary>
        /// <param name="SectionNumber"></param>
        /// <returns></returns>
        public virtual bool RemoveSection(int SectionNumber) => throw new NotImplementedException();

        /// <summary>
        /// Puts failed saves back on the dirty set so a later Save retries them.
        /// INSERT rows already rolled back to NONE are left out.
        /// </summary>
        protected void RestoreChangedObjects(IEnumerable<OBJECT> objects)
        {
            foreach (OBJECT obj in objects)
            {
                if (obj.DBAction != DBACTION.NONE)
                    ChangedObjects.TryAdd(obj.ID, obj);
            }
        }

        /// <summary>
        /// The exception behind the most recent <see cref="Save()"/> that returned false, or null when it succeeded.
        /// Set by the save implementation on the calling thread; callers such as the volume-position job read it right after Save() to show users the cause.
        /// </summary>
        public Exception LastSaveFault { get; protected set; }

        public virtual bool Save()
        {
            LastSaveFault = null;
            List<OBJECT> changed = new(ChangedObjects.Count);

            while (ChangedObjects.Count > 0)
            {
                KeyValuePair<KEY, OBJECT> KeyValue = ChangedObjects.FirstOrDefault();

                bool success = ChangedObjects.TryRemove(KeyValue.Key, out var obj);
                if (!success)
                    continue;
                if (obj.DBAction == DBACTION.NONE)
                    continue;

                changed.Add(obj);
            }

            return Save(changed);
        }


        /// <summary>
        /// Save all changes to locations, returns true if the method completed without errors, otherwise false
        /// This implementation assumes that the user/programmer provides a key which is either unique in the database
        /// or repeatable and that the database does not update the key value on insert.
        /// </summary>
        /// <exception cref="FaultException"></exception>
        protected virtual bool Save(List<OBJECT> changedObjects)
        {
            /*Don't make the call if there are no changes */
            if (changedObjects.Count == 0)
                return true;

            if (RecordingWrites.KeepInMemory)
                return KeepUpdatesInMemory(changedObjects);

            Trace.WriteLine("Saving this number of objects: " + changedObjects.Count, "WebAnnotation");

            List<WCFOBJECT> changedDBObj = new(changedObjects.Count);
            KEY[] keys;

            try
            {
                foreach (OBJECT dbObj in changedObjects)
                {
                    changedDBObj.Add(dbObj.GetData());
                }

                try
                {
                    IClientChannel proxy = CreateProxy();
                    keys = ProxyUpdate((INTERFACE)proxy, [.. changedDBObj]);
                }
                catch (Exception e)
                {
                    Trace.WriteLine("An error occurred during the update:\n" + e.Message);
                    RestoreChangedObjects(changedObjects);
                    throw;
                }

                List<OBJECT> addObjList = new(changedDBObj.Count);
                List<OBJECT> updateObjList = new(changedDBObj.Count);
                List<KEY> delObjList = new(changedDBObj.Count);

                //Reset DBAction of each object, fire events
                for (int iObj = 0; iObj < changedDBObj.Count; iObj++)
                {
                    WCFOBJECT data = changedDBObj[iObj];
                    DBACTION lastAction = data.DBAction;
                    data.DBAction = DBACTION.NONE;

                    if (data is not WCFObjBaseWithKey<KEY, WCFOBJECT> keyObj)
                        continue;

                    OBJECT obj = IDToObject[keys[iObj]];

                    switch (lastAction)
                    {
                        case DBACTION.INSERT:
                            //keyObj.FireAfterSaveEvent();
                            addObjList.Add(obj);
                            break;
                        case DBACTION.UPDATE:
                            updateObjList.Add(obj);
                            //keyObj.FireAfterSaveEvent();
                            break;
                        case DBACTION.DELETE:
                            //keyObj.FireAfterDeleteEvent();
                            //this.InternalDelete(keyObj.ID); 
                            delObjList.Add(keyObj.ID);
                            break;
                    }
                }

                ChangeInventory<OBJECT> inventory = InternalAdd([.. addObjList]);
                inventory.DeletedObjects.AddRange(InternalDelete([.. delObjList]));
                inventory.OldObjectsReplaced = updateObjList;
                inventory.NewObjectReplacements = updateObjList;
                inventory.UpdatedObjects = updateObjList;
                CallOnCollectionChanged(inventory);
            }
            catch (FaultException e)
            {
                //  System.Windows.Forms.MessageBox.Show("An exception occurred while saving structure types.  Viking is pretending none of the changes happened.  Exception Data: " + e.Message, "Error");
                System.Diagnostics.Trace.WriteLine(string.Format("Exception saving: {0}", e));
                if (changedDBObj != null)
                {
                    //Remove new objects and rescue deleted objects
                    for (int iObj = 0; iObj < changedDBObj.Count; iObj++)
                    {
                        WCFOBJECT data = changedDBObj[iObj];
                        DBACTION action = data.DBAction;
                        if (action != DBACTION.INSERT)
                            continue;

                        data.DBAction = DBACTION.NONE;
                        if (data is not WCFObjBaseWithKey<KEY, WCFOBJECT> keyObj)
                            continue;

                        InternalDelete(keyObj.ID);
                    }
                }

                RestoreChangedObjects(changedObjects);
                throw;
            }

            //CallOnAllUpdatesCompleted(new OnAllUpdatesCompletedEventArgs(output.ToArray()));

            return true;
        }

        /// <summary>
        /// <see cref="RecordingWrites.KeepInMemory"/>: the updates stay in memory as if saved (clean, change events raised);
        /// nothing reaches the server. Any insert or delete is put back unsaved and throws.
        /// </summary>
        protected bool KeepUpdatesInMemory(List<OBJECT> changedObjects)
        {
            if (changedObjects.Any(obj => obj.DBAction != DBACTION.UPDATE))
            {
                RestoreChangedObjects(changedObjects);
                throw new InvalidOperationException("Record mode keeps only edits of existing objects in memory; this step would create or delete one.");
            }

            List<OBJECT> updated = [];
            foreach (OBJECT obj in changedObjects)
            {
                obj.GetData().DBAction = DBACTION.NONE;
                updated.Add(obj);
            }

            Trace.WriteLine($"Record mode: kept {updated.Count} updated object(s) in memory, not saved", "WebAnnotation");
            CallOnCollectionChanged(new ChangeInventory<OBJECT>(0)
            {
                OldObjectsReplaced = updated,
                NewObjectReplacements = updated,
                UpdatedObjects = updated,
            });
            return true;
        }

        /// <summary>
        /// A workaround used when another store has objects for us to add.  In this case we are resposible for firing events and should
        /// replace any passed objects with local copies if they already existed
        /// </summary>
        /// <param name="newObjs"></param>
        /// <returns></returns>
        internal List<OBJECT> AddFromFriend(OBJECT[] newObjs)
        {
            ChangeInventory<OBJECT> inventory = InternalAdd(newObjs);

            CallOnCollectionChanged(inventory);

            return inventory.ObjectsInStore;
        }

        protected virtual ChangeInventory<OBJECT> InternalAdd(OBJECT[] newObjs)
        {
            List<OBJECT> listAddedObj = new(newObjs.Length);

            //This list records objects we can't add which must be updated instead
            List<OBJECT> listUpdateObj = new(newObjs.Length);

            for (int iObj = 0; iObj < newObjs.Length; iObj++)
            {
                OBJECT newObj = newObjs[iObj];

                bool added = TryAddObject(newObj);
                if (false == added)
                {
                    listUpdateObj.Add(newObj);
                }
                else
                {
                    listAddedObj.Add(newObj);
                }
            }

            ChangeInventory<OBJECT> changeInventory = new(newObjs.Length)
            {
                AddedObjects = listAddedObj
            };

            if (listUpdateObj.Count > 0)
            {
                changeInventory.UpdatedObjects.AddRange(InternalUpdate([.. listUpdateObj]));
            }

            return changeInventory;
        }

        protected virtual OBJECT InternalGetOrAdd(KEY key, Func<KEY, OBJECT> createFunc, out bool added)
        {
            bool func_called = false;
            OBJECT value = IDToObject.GetOrAdd(key, obj =>
                {
                    func_called = true;
                    OBJECT new_obj = createFunc(key);
                    new_obj.PropertyChanged += this.OnOBJECTPropertyChangedEventHandler;
                    return new_obj;
                });

            added = func_called;
            return value;
        }

        protected virtual OBJECT[] InternalUpdate(OBJECT[] updateObjs)
        {
            List<OBJECT> listUpdatedObjs = new(updateObjs.Length);
            //List<OBJECT> listOldObjs = new List<OBJECT>(updateObjs.Length);

            for (int iObj = 0; iObj < updateObjs.Length; iObj++)
            {
                OBJECT updateObj = updateObjs[iObj];
                bool Success = IDToObject.TryGetValue(updateObj.ID, out var existingObj);
                if (Success)
                {
                    existingObj.Update(updateObj.GetData());

                    listUpdatedObjs.Add(existingObj);
                }
            }

            //            if(listUpdatedObjs.Count > 0)
            //                CallOnCollectionChanged(new NotifyCollectionChangedEventArgs(NotifyCollectionChangedAction.Replace, listUpdatedObjs, listOldObjs));

            return [.. listUpdatedObjs];
        }


        /// <summary>
        /// Delete the specified keys.  Return the objects removed from the store.
        /// </summary>
        /// <param name="Keys"></param>
        /// <returns></returns>
        protected virtual List<OBJECT> InternalDelete(KEY[] Keys)
        {
            List<OBJECT> listDeleted = new(Keys.Length);

            for (int iObj = 0; iObj < Keys.Length; iObj++)
            {
                KEY Key = Keys[iObj];
                OBJECT removedObj = TryRemoveObject(Key);
                if (removedObj != null)
                {
                    listDeleted.Add(removedObj);
                }
            }

            //CallOnCollectionChangedForDelete(listDeleted);

            return listDeleted;
        }

        protected virtual ChangeInventory<OBJECT> InternalReplace(KEY[] Keys, OBJECT[] newObjs)
        {
            ChangeInventory<OBJECT> output = new(Keys.Length);
            Debug.Assert(Keys.Length == newObjs.Length);
            List<KEY> listReplacedObjects = new(Keys.Length);
            List<OBJECT> listAddedObjects = [];
            for (int iObj = 0; iObj < Keys.Length; iObj++)
            {
                KEY Key = Keys[iObj];
                OBJECT inserted_object = newObjs[iObj];
                OBJECT old_object = TryReplaceObject(Key, inserted_object, out var ObjectAdded);
                if (old_object != null && ObjectAdded)
                {
                    //Everything is OK
                    output.OldObjectsReplaced.Add(old_object);
                    output.NewObjectReplacements.Add(inserted_object);
                }
                else if (ObjectAdded)
                {
                    listAddedObjects.Add(inserted_object);
                }
            }

            return output;

            //CallOnCollectionChangedForReplace(listReplacedObjects, newObjs);
            //CallOnCollectionChangedForAdd(listAddedObjects); 
        }


        /// <summary>
        /// Add the object to our collection.  Return true if the object was not already in the collection. 
        /// PropertyChanged events should be subscribed to.
        /// </summary>
        /// <param name="newObj"></param>
        /// <returns></returns>
        protected virtual bool TryAddObject(OBJECT newObj)
        {
            bool added = IDToObject.TryAdd(newObj.ID, newObj);
            if (added)
            {
                newObj.PropertyChanged += this.OnOBJECTPropertyChangedEventHandler;
            }

            return added;
        }

        /// <summary>
        /// Delete data for an object from our client and request new data from the server
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public virtual OBJECT Refresh(KEY key)
        {
            List<OBJECT> listForgotten = Refresh([key]);
            return listForgotten.First();
        }

        /// <summary>
        /// Delete data for an object from our client and request new data from the server
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public virtual List<OBJECT> Refresh(KEY[] keys)
        {

            List<OBJECT> listForgotten = InternalDelete(keys);
            CallOnCollectionChangedForDelete(listForgotten);

            return this.GetObjectsByIDs(keys, true);
        }

        /// <summary>
        /// Forget everything we know on the client about an object.  This will force a refresh from the
        /// server for the next request.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public virtual OBJECT ForgetLocally(KEY key)
        {
            List<OBJECT> listForgotten = ForgetLocally([key]);
            if (listForgotten.Count == 0)
                return null;

            return listForgotten.First();
        }

        /// <summary>
        /// Forget everything we know on the client about an object.  This will force a refresh from the
        /// server for the next request.
        /// </summary>
        /// <param name="key"></param>
        /// <returns></returns>
        public virtual List<OBJECT> ForgetLocally(KEY[] keys)
        {

            List<OBJECT> listForgotten = InternalDelete(keys);
            CallOnCollectionChangedForDelete(listForgotten);
            return listForgotten;
        }

        /// <summary>
        /// Remove our local cache for an object.  Delete event subscriptions on the object.
        /// Return object reference if the object was found an removed.
        /// </summary>
        protected virtual OBJECT TryRemoveObject(KEY key)
        {
            bool success = IDToObject.TryRemove(key, out var existingObj);
            if (success)
            {
                existingObj.PropertyChanged -= this.OnOBJECTPropertyChangedEventHandler;
                //existingObj.Dispose(); 
            }
            else
            {
                existingObj = null;
            }

            return existingObj;
        }

        /// <summary>
        /// Replace an existing object with a new object.
        /// </summary>
        /// <param name="key"></param>
        /// <param name="newObj"></param>
        /// /// <param name="ObjectAdded">Return true if the new object was added</param>
        /// <returns></returns>
        protected virtual OBJECT TryReplaceObject(KEY key, OBJECT newObj, out bool ObjectAdded)
        {
            //InternalUpdate(keyObj); 
            //Remove from our old spot in the database 
            OBJECT ExistingObj = TryRemoveObject(key);
            ObjectAdded = TryAddObject(newObj);

            return ExistingObj;
        }


        public IEnumerator<KeyValuePair<KEY, OBJECT>> GetEnumerator() => this.IDToObject.GetEnumerator();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public int Count => this.IDToObject.Count;
    }
}
