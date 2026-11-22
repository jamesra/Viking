using System.Collections.Generic;
using System.Collections.Specialized;
using System.Linq;
using System.Threading.Tasks;
using NUnit.Framework;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins the root set of <see cref="StoreBaseWithKeyAndParent{KEY,OBJECT,SERVER_OBJECT,CREATION_DATA_PARAM,CREATION_RESULT}"/>:
    /// TryAddRootObject and TryRemoveRootObject return true only when they change
    /// <see cref="StoreBaseWithKeyAndParent{KEY,OBJECT,SERVER_OBJECT,CREATION_DATA_PARAM,CREATION_RESULT}.RootObjects"/>,
    /// never duplicate a key, raise PropertyChanged(RootObjects) and CollectionChanged once per change and never
    /// otherwise, and pick exactly one winner per key when callers race. Runs without a server.
    /// </summary>
    [TestFixture]
    public class StoreRootObjectsTests
    {
        /// <summary>Exposes the protected root-set methods of the store the client uses.</summary>
        private sealed class RootProbeStore : StructureStore
        {
            public RootProbeStore() : base(null, null, null, null, null, null, null)
            {
            }

            public bool AddRoot(long key) => TryAddRootObject(key);

            public bool RemoveRoot(long key) => TryRemoveRootObject(key);
        }

        private RootProbeStore _store;
        private List<string> _propertyChanges;
        private List<NotifyCollectionChangedAction> _collectionChanges;

        [SetUp]
        public void SetUp()
        {
            _store = new RootProbeStore();
            _propertyChanges = new List<string>();
            _collectionChanges = new List<NotifyCollectionChangedAction>();
            _store.PropertyChanged += (_, e) => _propertyChanges.Add(e.PropertyName);
            ((INotifyCollectionChanged)_store.RootObjects).CollectionChanged += (_, e) => _collectionChanges.Add(e.Action);
        }

        private void ClearEvents()
        {
            _propertyChanges.Clear();
            _collectionChanges.Clear();
        }

        [Test]
        public void Add_AbsentKeys_AddsEachOnceInOrderAndNotifiesEach()
        {
            Assert.That(_store.AddRoot(3), Is.True);
            Assert.That(_store.AddRoot(1), Is.True);
            Assert.That(_store.AddRoot(2), Is.True);

            Assert.That(_store.RootObjects, Is.EqualTo(new[] { 3L, 1L, 2L }));
            Assert.That(_propertyChanges, Is.EqualTo(Enumerable.Repeat(nameof(StructureStore.RootObjects), 3)));
            Assert.That(_collectionChanges, Is.EqualTo(Enumerable.Repeat(NotifyCollectionChangedAction.Add, 3)));
        }

        [Test]
        public void Add_PresentKey_ReturnsFalseWithoutDuplicateOrNotify()
        {
            _store.AddRoot(5);
            ClearEvents();

            Assert.That(_store.AddRoot(5), Is.False);

            Assert.That(_store.RootObjects, Is.EqualTo(new[] { 5L }));
            Assert.That(_propertyChanges, Is.Empty);
            Assert.That(_collectionChanges, Is.Empty);
        }

        [Test]
        public void Remove_PresentKey_RemovesOnlyThatKeyAndNotifies()
        {
            _store.AddRoot(5);
            _store.AddRoot(6);
            ClearEvents();

            Assert.That(_store.RemoveRoot(5), Is.True);

            Assert.That(_store.RootObjects, Is.EqualTo(new[] { 6L }));
            Assert.That(_propertyChanges, Is.EqualTo(new[] { nameof(StructureStore.RootObjects) }));
            Assert.That(_collectionChanges, Is.EqualTo(new[] { NotifyCollectionChangedAction.Remove }));
        }

        [Test]
        public void Remove_AbsentKey_ReturnsFalseWithoutChangeOrNotify()
        {
            _store.AddRoot(6);
            ClearEvents();

            Assert.That(_store.RemoveRoot(5), Is.False);

            Assert.That(_store.RootObjects, Is.EqualTo(new[] { 6L }));
            Assert.That(_propertyChanges, Is.Empty);
            Assert.That(_collectionChanges, Is.Empty);
        }

        [Test]
        public void RemovedKey_CanBeAddedAgain()
        {
            _store.AddRoot(5);
            _store.RemoveRoot(5);

            Assert.That(_store.AddRoot(5), Is.True);
            Assert.That(_store.RootObjects, Is.EqualTo(new[] { 5L }));
        }

        /// <summary>
        /// Several threads add, then remove, the same keys at once: each key is added by exactly one caller and
        /// removed by exactly one caller, the set never holds a duplicate, and it ends empty.
        /// </summary>
        [Test, Repeat(5)]
        public void ConcurrentAddsAndRemoves_OneWinnerPerKey()
        {
            const int keyCount = 2000;
            const int threads = 8;
            long[] keys = Enumerable.Range(0, keyCount).Select(i => (long)i).ToArray();
            // A fresh store: the fixture's event lists are not thread-safe.
            var store = new RootProbeStore();

            int addWins = RaceOver(keys, threads, store.AddRoot);

            Assert.That(addWins, Is.EqualTo(keyCount));
            Assert.That(store.RootObjects.Count, Is.EqualTo(keyCount));
            Assert.That(store.RootObjects.Distinct().Count(), Is.EqualTo(keyCount));

            int removeWins = RaceOver(keys, threads, store.RemoveRoot);

            Assert.That(removeWins, Is.EqualTo(keyCount));
            Assert.That(store.RootObjects, Is.Empty);
        }

        /// <summary>Runs <paramref name="op"/> on every key from each of <paramref name="threads"/> tasks at once; returns how many calls returned true.</summary>
        private static int RaceOver(long[] keys, int threads, System.Func<long, bool> op)
        {
            var start = new System.Threading.Barrier(threads);
            Task<int>[] tasks = Enumerable.Range(0, threads).Select(_ => Task.Factory.StartNew(() =>
            {
                start.SignalAndWait();
                int wins = 0;
                foreach (long key in keys)
                {
                    if (op(key))
                        wins++;
                }

                return wins;
            }, TaskCreationOptions.LongRunning)).ToArray();

            Task.WaitAll(tasks);
            return tasks.Sum(t => t.Result);
        }
    }
}
