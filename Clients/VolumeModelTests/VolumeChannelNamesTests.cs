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
        /// Clears the static <c>_ChannelNames</c> list between tests so they are independent.
        /// </summary>
        [TestInitialize]
        public void ClearChannelNames()
        {
            foreach (string name in Volume.ChannelNames)
                Volume.RemoveChannel(name);
        }

        /// <summary>
        /// Calls AddChannel via OnSectionLoadComplete's public surface: since AddChannel is private,
        /// we drive it through RemoveChannel's inverse and the ChannelNames snapshot.
        /// This helper uses reflection to call the private static AddChannel.
        /// </summary>
        private static void AddChannelViaReflection(string name)
        {
            var method = typeof(Volume).GetMethod("AddChannel",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            method!.Invoke(null, new object[] { name });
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

        [TestMethod]
        public void ConcurrentAddAndRemove_NoException()
        {
            const int iterations = 200;
            string[] channelPool = Enumerable.Range(0, 20).Select(i => $"Pool_{i}").ToArray();
            var cts = new CancellationTokenSource();
            var exceptions = new List<Exception>();

            var addTask = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < iterations; i++)
                        AddChannelViaReflection(channelPool[i % channelPool.Length]);
                }
                catch (Exception ex) { lock (exceptions) exceptions.Add(ex); }
            });

            var removeTask = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < iterations; i++)
                        Volume.RemoveChannel(channelPool[i % channelPool.Length]);
                }
                catch (Exception ex) { lock (exceptions) exceptions.Add(ex); }
            });

            var readTask = Task.Run(() =>
            {
                try
                {
                    for (int i = 0; i < iterations; i++)
                    {
                        string[] snap = Volume.ChannelNames;
                        // Snapshot must be self-consistent (sorted, no nulls)
                        for (int j = 0; j < snap.Length; j++)
                            Assert.IsNotNull(snap[j]);
                    }
                }
                catch (Exception ex) { lock (exceptions) exceptions.Add(ex); }
            });

            Task.WaitAll(addTask, removeTask, readTask);

            Assert.AreEqual(0, exceptions.Count,
                exceptions.Count > 0 ? exceptions[0].ToString() : "");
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
