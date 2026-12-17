using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using FsCheck;
using NUnit.Framework;

namespace WebAnnotationModel.gRPC.Tests
{
    /// <summary>
    /// Pins <see cref="StructureStore.CountDescendantsAsync"/>, the count the structure Delete confirmation names
    /// (D-DeepDeleteScope): every structure under the root at every level, each counted once, the root never counted,
    /// a repeated child or a cycle in bad data neither loops nor double-counts, and no more than
    /// <see cref="StructureStore.MaxConcurrentChildQueries"/> child queries run at once. Runs without a server.
    /// </summary>
    [TestFixture]
    public class StructureDescendantCountTests
    {
        private static Func<long, Task<IEnumerable<long>>> Tree(Dictionary<long, long[]> children) =>
            id => Task.FromResult<IEnumerable<long>>(children.TryGetValue(id, out long[]? c) ? c : Array.Empty<long>());

        [Test]
        public async Task NoChildren_IsZero() =>
            Assert.That(await StructureStore.CountDescendantsAsync(1, Tree(new())), Is.EqualTo(0));

        [Test]
        public async Task CountsEveryLevel()
        {
            // Cell 1 -> synapses 2, 3; synapse 2 -> 4 -> 5.
            var tree = new Dictionary<long, long[]> { [1] = new long[] { 2, 3 }, [2] = new long[] { 4 }, [4] = new long[] { 5 } };

            Assert.That(await StructureStore.CountDescendantsAsync(1, Tree(tree)), Is.EqualTo(4));
            Assert.That(await StructureStore.CountDescendantsAsync(2, Tree(tree)), Is.EqualTo(2));
        }

        [Test]
        public async Task RepeatedChildAndCycles_CountedOnce()
        {
            var tree = new Dictionary<long, long[]>
            {
                [1] = new long[] { 2, 2, 3 },
                [2] = new long[] { 1, 3 },   // back to the root, and a child also listed under 1
                [3] = new long[] { 3, 2 },   // self-reference
            };
            var asked = new List<long>();

            long count = await StructureStore.CountDescendantsAsync(1, id =>
            {
                lock (asked)
                    asked.Add(id);
                return Tree(tree)(id);
            });

            Assert.That(count, Is.EqualTo(2));
            Assert.That(asked.OrderBy(i => i), Is.EqualTo(new long[] { 1, 2, 3 }), "each structure is asked about once");
        }

        [Test]
        public async Task WideLevel_KeepsAtMostTheLimitInFlight()
        {
            var tree = new Dictionary<long, long[]> { [0] = Enumerable.Range(1, 100).Select(i => (long)i).ToArray() };
            int inFlight = 0, peak = 0;

            long count = await StructureStore.CountDescendantsAsync(0, async id =>
            {
                int now = Interlocked.Increment(ref inFlight);
                InterlockedMax(ref peak, now);
                await Task.Delay(5);
                Interlocked.Decrement(ref inFlight);
                return await Tree(tree)(id);
            });

            Assert.That(count, Is.EqualTo(100));
            Assert.That(peak, Is.LessThanOrEqualTo(StructureStore.MaxConcurrentChildQueries));
            Assert.That(peak, Is.GreaterThan(1), "the level is queried concurrently");
        }

        [Test]
        public void ServerError_Propagates()
        {
            Assert.ThrowsAsync<InvalidOperationException>(() => StructureStore.CountDescendantsAsync(1,
                id => id == 1
                    ? Task.FromResult<IEnumerable<long>>(new long[] { 2 })
                    : throw new InvalidOperationException("server down")));
        }

        /// <summary>
        /// On random parent maps (which may hold cycles and repeats), the count equals the number of nodes reachable
        /// from the root other than the root, as a plain depth-first search finds them.
        /// </summary>
        [Test]
        public void MatchesReachableSetOnRandomGraphs()
        {
            Prop.ForAll(Arb.From<Tuple<byte, byte>[]>(), edges =>
            {
                var tree = edges.GroupBy(e => (long)(e.Item1 % 16)).ToDictionary(g => g.Key, g => g.Select(e => (long)(e.Item2 % 16)).ToArray());

                var reachable = new HashSet<long> { 0 };
                var stack = new Stack<long>(new long[] { 0 });
                while (stack.Count > 0)
                    foreach (long c in tree.TryGetValue(stack.Pop(), out long[]? cs) ? cs : Array.Empty<long>())
                        if (reachable.Add(c))
                            stack.Push(c);

                return StructureStore.CountDescendantsAsync(0, Tree(tree)).GetAwaiter().GetResult() == reachable.Count - 1;
            }).QuickCheckThrowOnFailure();
        }

        private static void InterlockedMax(ref int target, int value)
        {
            int current;
            while (value > (current = Volatile.Read(ref target)) &&
                   Interlocked.CompareExchange(ref target, value, current) != current)
            {
            }
        }
    }
}
