using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Concurrent;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Threading;
using System.Threading.Tasks;
using WebAnnotationModel;

namespace WebAnnotationTests
{
    /// <summary>
    /// Covers <c>StoreBaseWithKey.FreeExcessSections</c>'s
    /// loaded-section eviction: it keeps the <c>LoadedSectionLimit</c> most recently queried sections, and
    /// takes the cutoff from one snapshot of the section watermarks, so section loads finishing on other
    /// threads during eviction cannot push the cutoff index past the snapshot's end.
    /// </summary>
    [TestClass]
    public class SectionEvictionPolicyTests
    {
        /// <summary>
        /// A <see cref="StructureStore"/> built without its constructor (which needs a WCF endpoint), with
        /// the two section dictionaries eviction reads. <see cref="StructureStore.RemoveSection"/> always
        /// succeeds, so every section past the cutoff loses its watermark.
        /// </summary>
        private static (StructureStore store, ConcurrentDictionary<long, DateTime> lastQuery) CreateBareStore()
        {
            var store = (StructureStore)FormatterServices.GetUninitializedObject(typeof(StructureStore));
            const BindingFlags flags = BindingFlags.Instance | BindingFlags.NonPublic;
            Type owner = typeof(StructureStore);
            while (owner.GetField("LastQueryForSection", flags) is null)
                owner = owner.BaseType!;

            var lastQuery = new ConcurrentDictionary<long, DateTime>();
            owner.GetField("LastQueryForSection", flags)!.SetValue(store, lastQuery);
            FieldInfo outstanding = owner.GetField("OutstandingSectionQueries", flags)!;
            outstanding.SetValue(store, Activator.CreateInstance(outstanding.FieldType));
            return (store, lastQuery);
        }

        /// <summary>
        /// With more sections loaded than the limit, exactly the limit's worth of most recently queried
        /// sections survive; at or under the limit nothing is evicted.
        /// </summary>
        [DataTestMethod]
        [DataRow(12, 10)]
        [DataRow(11, 10)]
        [DataRow(10, 10)]
        [DataRow(3, 10)]
        [DataRow(2, 1)]
        [DataRow(1, 1)]
        public void FreeExcessSections_KeepsTheMostRecentlyQueriedSections(int loaded, int limit)
        {
            var (store, lastQuery) = CreateBareStore();
            DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            // Section numbers run opposite to query time so key order cannot stand in for time order.
            for (int i = 0; i < loaded; i++)
                lastQuery[1000 - i] = start.AddSeconds(i);

            store.FreeExcessSections(limit, limit);

            long[] expected = Enumerable.Range(0, loaded)
                .Skip(Math.Max(0, loaded - limit))
                .Select(i => (long)(1000 - i))
                .OrderBy(k => k)
                .ToArray();
            CollectionAssert.AreEqual(expected, lastQuery.Keys.OrderBy(k => k).ToArray());
        }

        /// <summary>
        /// Regression: a section on screen (current or adjacent) whose regions were loaded long ago has the oldest query
        /// time; it was evicted while drawn, and its links to the current section vanished from the view.
        /// </summary>
        [TestMethod]
        public void FreeExcessSections_KeepsSectionsOnScreen()
        {
            var (store, lastQuery) = CreateBareStore();
            DateTime start = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 12; i++)
                lastQuery[i] = start.AddSeconds(i);

            store.FreeExcessSections(10, 10, [0, 5]);

            CollectionAssert.AreEqual(new long[] { 0, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11 }, lastQuery.Keys.OrderBy(k => k).ToArray());
        }

        /// <summary>
        /// Regression: the cutoff index was computed from a second read of the dictionary's count, so
        /// sections added between the snapshot and that read threw <see cref="ArgumentOutOfRangeException"/>
        /// (or evicted one section too many). Before the fix this run hit the exception dozens of times.
        /// </summary>
        [TestMethod]
        public void FreeExcessSections_ConcurrentSectionLoads_NeverIndexPastTheSnapshot()
        {
            var (store, lastQuery) = CreateBareStore();
            int failures = 0;
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(2));
            Task adder = Task.Run(() =>
            {
                long section = 0;
                while (!cts.IsCancellationRequested)
                    lastQuery.TryAdd(section++, DateTime.UtcNow);
            });

            while (!cts.IsCancellationRequested)
            {
                try
                {
                    store.FreeExcessSections(1, 1);
                }
                catch (ArgumentOutOfRangeException)
                {
                    failures++;
                }
            }
            adder.Wait();

            Assert.AreEqual(0, failures);
        }
    }
}
