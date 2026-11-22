using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// Tests for <see cref="Volume.ChannelNames"/>, <c>AddChannel</c> (via reflection) and
    /// <see cref="Volume.RemoveChannel"/>: thread-safety, idempotency, and sorted-snapshot contract.
    /// </summary>
    [TestClass]
    public class VolumeChannelNamesTests
    {
        /// <summary>
        /// The private static <c>Volume.AddChannel</c>, bound once. A delegate, not <c>MethodInfo.Invoke</c> per call,
        /// so the concurrency tests spend their time inside the list code and their threads really overlap there.
        /// A renamed or re-typed <c>AddChannel</c> fails every test in this class at type initialization.
        /// </summary>
        private static readonly Action<string> AddChannel = (Action<string>)Delegate.CreateDelegate(
            typeof(Action<string>),
            typeof(Volume).GetMethod("AddChannel",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!);

        /// <summary>
        /// Clears the static <c>_ChannelNames</c> list between tests so they are independent.
        /// </summary>
        [TestInitialize]
        public void ClearChannelNames()
        {
            foreach (string name in Volume.ChannelNames)
                Volume.RemoveChannel(name);
        }

        /// <summary>
        /// The list is static and shared by every test class in this assembly, so the last test leaves it empty.
        /// </summary>
        [TestCleanup]
        public void LeaveChannelNamesEmpty() => ClearChannelNames();

        /// <summary>
        /// Calls the private static <c>Volume.AddChannel</c>. Production reaches it only from
        /// <c>OnSectionLoadComplete</c>, which needs a loaded volume.
        /// </summary>
        private static void AddChannelViaReflection(string name) => AddChannel(name);

        /// <summary>
        /// Returns what is wrong with a <see cref="Volume.ChannelNames"/> snapshot, or null when it is consistent:
        /// no null, strictly ascending in the order <c>List&lt;string&gt;.Sort()</c> uses (so no duplicate either),
        /// and every name in <paramref name="alwaysPresent"/> still there.
        /// </summary>
        private static string DescribeSnapshotDefect(string[] snapshot, string[] alwaysPresent)
        {
            // List<T>.Sort() orders by Comparer<T>.Default, which for strings is culture-sensitive, so the check
            // uses the same comparer rather than an ordinal one.
            Comparer<string> order = Comparer<string>.Default;
            int alwaysPresentSeen = 0;
            for (int i = 0; i < snapshot.Length; i++)
            {
                if (snapshot[i] is null)
                    return $"null at index {i} of {snapshot.Length}";
                if (i > 0 && order.Compare(snapshot[i - 1], snapshot[i]) >= 0)
                    return $"'{snapshot[i - 1]}' at index {i - 1} does not sort before '{snapshot[i]}'";
                if (Array.IndexOf(alwaysPresent, snapshot[i]) >= 0)
                    alwaysPresentSeen++;
            }

            return alwaysPresentSeen == alwaysPresent.Length
                ? null
                : $"{alwaysPresent.Length - alwaysPresentSeen} of the names no thread removes are missing";
        }

        [TestMethod]
        public void AddChannel_Idempotent_NoDuplicates()
        {
            AddChannelViaReflection("Red");
            AddChannelViaReflection("Red");
            AddChannelViaReflection("Red");

            string[] names = Volume.ChannelNames;
            Assert.AreEqual(1, names.Length, "Duplicate channel names should not be added");
            Assert.AreEqual("Red", names[0]);
        }

        [TestMethod]
        public void AddChannel_ResultIsSorted()
        {
            AddChannelViaReflection("Zebra");
            AddChannelViaReflection("Apple");
            AddChannelViaReflection("Mango");

            string[] names = Volume.ChannelNames;
            CollectionAssert.AreEqual(new[] { "Apple", "Mango", "Zebra" }, names);
        }

        [TestMethod]
        public void RemoveChannel_RemovesExistingChannel()
        {
            AddChannelViaReflection("Red");
            AddChannelViaReflection("Green");
            Volume.RemoveChannel("Red");

            string[] names = Volume.ChannelNames;
            CollectionAssert.AreEqual(new[] { "Green" }, names);
        }

        [TestMethod]
        public void RemoveChannel_NonExistent_DoesNotThrow()
        {
            Volume.RemoveChannel("DoesNotExist");
            Assert.AreEqual(0, Volume.ChannelNames.Length);
        }

        [TestMethod]
        public void ChannelNames_ReturnsSnapshot_NotLiveReference()
        {
            AddChannelViaReflection("A");
            string[] snapshot = Volume.ChannelNames;
            AddChannelViaReflection("B");

            Assert.AreEqual(1, snapshot.Length, "Snapshot must not reflect later mutations");
            Assert.AreEqual(2, Volume.ChannelNames.Length);
        }

        [TestMethod]
        public void ConcurrentAddChannel_NoCorruption()
        {
            const int threadCount = 8;
            const int namesPerThread = 50;

            var barrier = new Barrier(threadCount);
            var tasks = new Task[threadCount];

            for (int t = 0; t < threadCount; t++)
            {
                int thread = t;
                tasks[t] = Task.Run(() =>
                {
                    barrier.SignalAndWait();
                    for (int i = 0; i < namesPerThread; i++)
                    {
                        AddChannelViaReflection($"Ch_{thread}_{i}");
                    }
                });
            }

            Task.WaitAll(tasks);

            string[] result = Volume.ChannelNames;
            int expectedUnique = threadCount * namesPerThread;
            Assert.AreEqual(expectedUnique, result.Length, "Every unique channel must be present exactly once");

            for (int i = 1; i < result.Length; i++)
                Assert.IsTrue(string.Compare(result[i - 1], result[i], StringComparison.Ordinal) < 0,
                    $"ChannelNames must be sorted: '{result[i - 1]}' should precede '{result[i]}'");
        }

        /// <summary>
        /// The "thread-safe" promise on <see cref="Volume.ChannelNames"/>, <c>AddChannel</c> and
        /// <see cref="Volume.RemoveChannel"/> together. Each thread owns its names, so what it must see is known
        /// whatever the other threads do: its name is in the next snapshot after it adds it and gone after it removes
        /// it, every snapshot is consistent, and the names no thread removes survive. Taking the lock out of any one
        /// of the three members fails this test.
        /// </summary>
        [TestMethod]
        public void ConcurrentAddRemoveAndRead_EveryThreadSeesItsOwnChanges()
        {
            const int threadCount = 4;
            const int namesPerThread = 16;
            const int rounds = 300;

            string[] kept = Enumerable.Range(0, namesPerThread).Select(i => $"{i:D2}_Keep").ToArray();
            foreach (string name in kept)
                AddChannel(name);

            var failures = new System.Collections.Concurrent.ConcurrentQueue<string>();
            using var barrier = new Barrier(threadCount);
            var tasks = new Task[threadCount];

            for (int t = 0; t < threadCount; t++)
            {
                int thread = t;
                tasks[t] = Task.Run(() =>
                {
                    // Names interleave with the other threads' and are added largest first, so each add lands
                    // behind larger names and the list stays unsorted until AddChannel's Sort has finished.
                    string[] own = Enumerable.Range(0, namesPerThread)
                        .Select(i => $"{namesPerThread - 1 - i:D2}_T{thread}").ToArray();

                    void Check(string name, bool expectPresent)
                    {
                        string[] snapshot = Volume.ChannelNames;
                        string defect = DescribeSnapshotDefect(snapshot, kept);
                        if (defect is null && snapshot.Contains(name) != expectPresent)
                            defect = $"'{name}' is {(expectPresent ? "missing after its add" : "still there after its remove")}";
                        if (defect != null)
                            failures.Enqueue(defect);
                    }

                    barrier.SignalAndWait();
                    try
                    {
                        for (int round = 0; round < rounds && failures.IsEmpty; round++)
                        {
                            foreach (string name in own)
                            {
                                AddChannel(name);
                                Check(name, expectPresent: true);
                            }

                            foreach (string name in own)
                            {
                                Volume.RemoveChannel(name);
                                Check(name, expectPresent: false);
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        failures.Enqueue(ex.ToString());
                    }
                });
            }

            Task.WaitAll(tasks);

            Assert.IsTrue(failures.IsEmpty, failures.TryPeek(out string first) ? first : "");
            CollectionAssert.AreEqual(kept, Volume.ChannelNames, "Only the names no thread removes may remain");
        }

        [TestMethod]
        public void FsCheck_AddChannel_Idempotent()
        {
            Prop.ForAll(Arb.Default.NonEmptyString(), (NonEmptyString nes) =>
            {
                string name = nes.Get;
                ClearChannelNames();

                AddChannelViaReflection(name);
                AddChannelViaReflection(name);
                AddChannelViaReflection(name);

                string[] result = Volume.ChannelNames;
                return (result.Count(n => n == name) == 1)
                    .Label("idempotent: exactly one copy");
            }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void FsCheck_AddRemoveRoundTrip()
        {
            Prop.ForAll(Arb.Default.NonEmptyString(), (NonEmptyString nes) =>
            {
                string name = nes.Get;
                ClearChannelNames();

                AddChannelViaReflection(name);
                Assert.IsTrue(Volume.ChannelNames.Contains(name));

                Volume.RemoveChannel(name);
                return (!Volume.ChannelNames.Contains(name))
                    .Label("remove undoes add");
            }).QuickCheckThrowOnFailure();
        }
    }
}
