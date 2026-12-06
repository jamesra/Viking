using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using Viking.AnnotationServiceTypes.Interfaces;
using WebAnnotationModel.Objects;
using WebAnnotationModel.ServerInterface;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins what the keyed store's cache-only <c>Remove(KEY)</c> and <c>Remove(OBJECT)</c> do to the object, the cache,
    /// the dirty set Save drains, and the Remove notification, including the cases where the two differ: the object
    /// passed to <c>Remove(OBJECT)</c> is marked DELETE even when it is not cached, and it is the one queued for Save when
    /// the cache holds another instance with the same key. Runs without a server.
    /// </summary>
    [TestFixture]
    public class StoreRemoveTests
    {
        private bool _savedUseAsynchEvents;
        private StructureStore _structures;
        private ConcurrentDictionary<long, StructureObj> _changed;
        private List<StructureObj> _removedNotified;

        [SetUp]
        public void SetUp()
        {
            _savedUseAsynchEvents = State.UseAsynchEvents;
            State.UseAsynchEvents = false;

            var factory = StructureStoreRegionQueryTests.FakeInterface<IServerAnnotationsClientFactory<IServerAnnotationsClient<long, IStructure, ICreateStructureAndLocationRequestParameter, ICreateStructureResponseParameter>>>
                .Create("GetOrCreate", _ => throw new InvalidOperationException("no server in this test"));
            _structures = new StructureStore(factory, null, null, null, null, null, null);
            _changed = (ConcurrentDictionary<long, StructureObj>)typeof(StructureStore)
                .GetField("ChangedObjects", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(_structures);

            _removedNotified = new List<StructureObj>();
            _structures.OnCollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Remove)
                {
                    foreach (StructureObj obj in e.OldItems)
                        _removedNotified.Add(obj);
                }
            };
        }

        [TearDown]
        public void TearDown() => State.UseAsynchEvents = _savedUseAsynchEvents;

        /// <summary>A structure the store holds, as after a load: DBAction NONE and nothing queued.</summary>
        private StructureObj Loaded(long id)
        {
            var obj = ((IStoreEditor<long, StructureObj>)_structures).GetOrAdd(id, key => new StructureObj(key, 1));
            obj.DBAction = DBACTION.NONE;
            Assert.That(_changed, Is.Empty, "the test needs an empty dirty set before Remove");
            return obj;
        }

        [Test]
        public async Task RemoveByKey_OfCachedObject_MarksQueuesAndNotifiesTheCachedInstance()
        {
            var cached = Loaded(7);

            StructureObj removed = await _structures.Remove(7L);

            Assert.That(removed, Is.SameAs(cached));
            Assert.That(cached.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(_structures.Contains(7L), Is.False);
            Assert.That(_changed.Keys, Is.EqualTo(new[] { 7L }));
            Assert.That(_changed[7L], Is.SameAs(cached));
            Assert.That(_removedNotified, Is.EqualTo(new[] { cached }));
        }

        [Test]
        public async Task RemoveByKey_OfUncachedKey_ReturnsNullAndChangesNothing()
        {
            var other = Loaded(7);

            StructureObj removed = await _structures.Remove(8L);

            Assert.That(removed, Is.Null);
            Assert.That(other.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(_structures.Contains(7L), Is.True);
            Assert.That(_changed, Is.Empty);
            Assert.That(_removedNotified, Is.Empty);
        }

        [Test]
        public async Task RemoveObject_OfCachedInstance_MarksQueuesAndNotifiesIt()
        {
            var cached = Loaded(7);

            bool removed = await _structures.Remove(cached);

            Assert.That(removed, Is.True);
            Assert.That(cached.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(_structures.Contains(7L), Is.False);
            Assert.That(_changed.Keys, Is.EqualTo(new[] { 7L }));
            Assert.That(_changed[7L], Is.SameAs(cached));
            Assert.That(_removedNotified, Is.EqualTo(new[] { cached }));
        }

        [Test]
        public async Task RemoveObject_OfUncachedObject_ReturnsFalseButStillMarksItDeleted()
        {
            var other = Loaded(7);
            var uncached = new StructureObj(8, 1) { DBAction = DBACTION.NONE };

            bool removed = await _structures.Remove(uncached);

            Assert.That(removed, Is.False);
            Assert.That(uncached.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(other.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(_structures.Contains(7L), Is.True);
            Assert.That(_changed, Is.Empty);
            Assert.That(_removedNotified, Is.Empty);
        }

        [Test]
        public async Task RemoveObject_OfOtherInstanceWithCachedKey_QueuesThePassedObjectAndNotifiesTheCachedOne()
        {
            var cached = Loaded(7);
            var passed = new StructureObj(7, 1) { DBAction = DBACTION.NONE };

            bool removed = await _structures.Remove(passed);

            Assert.That(removed, Is.True);
            Assert.That(passed.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(cached.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(_structures.Contains(7L), Is.False);
            Assert.That(_changed[7L], Is.SameAs(passed));
            Assert.That(_removedNotified, Has.Count.EqualTo(1));
            Assert.That(_removedNotified[0], Is.SameAs(cached));
        }

        [Test]
        public async Task RemoveByKey_QueuesTheDeleteBeforeTheListenersRun()
        {
            var cached = Loaded(7);
            StructureObj queuedWhenNotified = null;
            _structures.OnCollectionChanged += (_, _) => _changed.TryGetValue(7L, out queuedWhenNotified);

            await _structures.Remove(7L);

            Assert.That(queuedWhenNotified, Is.SameAs(cached));
        }

        /// <summary>
        /// The passed instance is not the cached one, so the store never subscribed to its DBAction change: only
        /// Remove's own queueing puts it in the dirty set, and a listener must already find it there.
        /// </summary>
        [Test]
        public async Task RemoveObject_OfOtherInstanceWithCachedKey_QueuesThePassedObjectBeforeTheListenersRun()
        {
            Loaded(7);
            var passed = new StructureObj(7, 1) { DBAction = DBACTION.NONE };
            StructureObj queuedWhenNotified = null;
            _structures.OnCollectionChanged += (_, _) => _changed.TryGetValue(7L, out queuedWhenNotified);

            await _structures.Remove(passed);

            Assert.That(queuedWhenNotified, Is.SameAs(passed));
        }
    }

    /// <summary>
    /// <c>LocationStore</c> deletes through the keyed store's <c>Remove(OBJECT)</c>: a view model holding a location
    /// instance that a refresh has since replaced in the cache must still get its delete queued for Save, and removing a
    /// location that is not cached must not raise a Remove notification carrying null. Runs without a server.
    /// </summary>
    [TestFixture]
    public class LocationStoreRemoveTests
    {
        private bool _savedUseAsynchEvents;
        private LocationStore _locations;
        private ConcurrentDictionary<long, LocationObj> _changed;
        private List<object> _removedNotified;

        [SetUp]
        public void SetUp()
        {
            _savedUseAsynchEvents = State.UseAsynchEvents;
            State.UseAsynchEvents = false;

            _locations = new LocationStore(null, null, null, null,
                new StructureStore(null, null, null, null, null, null, null), new LocationLinkStore(null, null, null, null));
            _changed = (ConcurrentDictionary<long, LocationObj>)typeof(StoreBaseWithKey<long, LocationObj, ILocation, ILocation, ILocation>)
                .GetField("ChangedObjects", BindingFlags.Instance | BindingFlags.NonPublic)
                .GetValue(_locations);

            _removedNotified = new List<object>();
            _locations.OnCollectionChanged += (_, e) =>
            {
                if (e.Action == NotifyCollectionChangedAction.Remove)
                {
                    foreach (object obj in e.OldItems)
                        _removedNotified.Add(obj);
                }
            };
        }

        [TearDown]
        public void TearDown() => State.UseAsynchEvents = _savedUseAsynchEvents;

        /// <summary>A location the store holds, as after a load: DBAction NONE and nothing queued.</summary>
        private LocationObj Loaded(long id)
        {
            var obj = ((IStoreEditor<long, LocationObj>)_locations).GetOrAdd(id, key => new LocationObj(key, 2));
            obj.DBAction = DBACTION.NONE;
            Assert.That(_changed, Is.Empty, "the test needs an empty dirty set before Remove");
            return obj;
        }

        [Test]
        public async Task RemoveObject_OfCachedInstance_MarksQueuesAndNotifiesIt()
        {
            var cached = Loaded(5);

            bool removed = await _locations.Remove(cached);

            Assert.That(removed, Is.True);
            Assert.That(cached.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(_locations.Contains(5L), Is.False);
            Assert.That(_changed[5L], Is.SameAs(cached));
            Assert.That(_removedNotified, Is.EqualTo(new object[] { cached }));
        }

        /// <summary>
        /// The passed instance is not the cached one (a refresh replaced it), so the store never subscribed to its
        /// DBAction change: unless Remove queues it, the location vanishes from the views but Save never deletes it.
        /// </summary>
        [Test]
        public async Task RemoveObject_OfOtherInstanceWithCachedKey_QueuesTheDeleteForSave()
        {
            var cached = Loaded(5);
            var stale = new LocationObj(5, 2) { DBAction = DBACTION.NONE };

            bool removed = await _locations.Remove(stale);

            Assert.That(removed, Is.True);
            Assert.That(_locations.Contains(5L), Is.False);
            Assert.That(_changed.TryGetValue(5L, out LocationObj queued), Is.True, "the delete must be queued for Save");
            Assert.That(queued, Is.SameAs(stale));
            Assert.That(queued.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(_removedNotified, Is.EqualTo(new object[] { cached }));
        }

        /// <summary>
        /// The cached instance already has an unsaved edit queued under the key. The delete must replace it: Save
        /// would otherwise send the edit of a location that has left the views and never delete it.
        /// </summary>
        [Test]
        public async Task RemoveObject_OfOtherInstance_WhenCachedInstanceHasQueuedEdit_QueuesTheDeleteInstead()
        {
            var cached = Loaded(5);
            cached.DBAction = DBACTION.UPDATE;
            Assert.That(_changed[5L], Is.SameAs(cached), "the test needs the cached instance's edit queued");
            var stale = new LocationObj(5, 2) { DBAction = DBACTION.NONE };

            await _locations.Remove(stale);

            Assert.That(_changed.Count, Is.EqualTo(1));
            Assert.That(_changed[5L], Is.SameAs(stale));
            Assert.That(_changed[5L].DBAction, Is.EqualTo(DBACTION.DELETE));
        }

        /// <summary>
        /// The location left the cache (its section was unloaded) while a window or tool kept its instance. Deleting it
        /// must still queue the delete for Save, for that location only, and raise no Remove notification carrying null.
        /// </summary>
        [Test]
        public async Task RemoveObject_OfUncachedLocation_QueuesOnlyItsDeleteAndRaisesNoNotification()
        {
            var other = Loaded(5);
            var uncached = new LocationObj(6, 2) { DBAction = DBACTION.NONE };

            bool removed = await _locations.Remove(uncached);

            Assert.That(removed, Is.False);
            Assert.That(uncached.DBAction, Is.EqualTo(DBACTION.DELETE));
            Assert.That(other.DBAction, Is.EqualTo(DBACTION.NONE));
            Assert.That(_locations.Contains(5L), Is.True);
            Assert.That(_locations.Contains(6L), Is.False, "the delete must not put the location back in the cache");
            Assert.That(_changed.Keys, Is.EqualTo(new[] { 6L }), "the delete must be queued for Save, and nothing else");
            Assert.That(_changed[6L], Is.SameAs(uncached));
            Assert.That(_removedNotified, Is.Empty, "a Remove notification must not carry null");
        }

        /// <summary>
        /// An unsaved edit of the location stays queued after the location leaves the cache. A delete through another
        /// instance must replace it, or Save sends the edit and never deletes the location.
        /// </summary>
        [Test]
        public async Task RemoveObject_OfUncachedLocation_WithAnEditStillQueued_QueuesTheDeleteInstead()
        {
            var edited = Loaded(6);
            edited.DBAction = DBACTION.UPDATE;
            ((IStoreEditor<long, LocationObj>)_locations).TryRemoveObject(6L);
            Assert.That(_changed[6L], Is.SameAs(edited), "the test needs the evicted instance's edit still queued");
            var stale = new LocationObj(6, 2) { DBAction = DBACTION.NONE };

            await _locations.Remove(stale);

            Assert.That(_changed.Count, Is.EqualTo(1));
            Assert.That(_changed[6L], Is.SameAs(stale));
            Assert.That(_changed[6L].DBAction, Is.EqualTo(DBACTION.DELETE));
        }
    }
}
