using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI.AutoPolygonize;
using CellCircle = WebAnnotation.UI.AutoPolygonize.CellOutlineLookahead.CellCircle;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// <see cref="CellOutlineLookahead"/> prepares the target cell's circles around the viewed section: nearest first, one at
    /// a time, each once until it is edited, and it stops when a batch starts or a request fails.
    /// </summary>
    [TestClass]
    public class CellOutlineLookaheadTests
    {
        private const int Viewed = 100;
        private static readonly DateTime Saved = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        /// <summary>One circle per section, whose id is its section number.</summary>
        private static List<CellCircle> OnePerSection(int first, int last) =>
            [.. Enumerable.Range(first, last - first + 1).Select(z => new CellCircle(z, z, Saved))];

        private static Func<long, CancellationToken, Task<bool>> Recorder(List<long> asked) =>
            (id, _) => { asked.Add(id); return Task.FromResult(true); };

        [TestMethod]
        public void OrderIsNearestFirstWithinRangeWithoutTheViewedSection()
        {
            int reach = CellOutlineLookahead.SectionsEachWay;
            List<CellCircle> order = CellOutlineLookahead.Order(OnePerSection(Viewed - reach - 1, Viewed + reach + 1), Viewed);

            Assert.AreEqual(2 * reach, order.Count);
            Assert.IsFalse(order.Any(circle => circle.Section == Viewed));
            int[] distances = [.. order.Select(circle => Math.Abs(circle.Section - Viewed))];
            CollectionAssert.AreEqual(distances.OrderBy(d => d).ToArray(), distances);
            Assert.AreEqual(reach, distances.Max());
        }

        [TestMethod]
        public async Task ANewSectionAsksOnlyForWhatIsNotPrepared()
        {
            int reach = CellOutlineLookahead.SectionsEachWay;
            List<CellCircle> circles = OnePerSection(Viewed - 2 * reach, Viewed + 2 * reach);
            CellOutlineLookahead lookahead = new();
            await lookahead.RunAsync(Viewed, () => circles, Recorder([]));

            List<long> asked = [];
            await lookahead.RunAsync(Viewed + 1, () => circles, Recorder(asked));

            // The section just left was covered by its own batch, not by the look-ahead, so it is asked for once here.
            CollectionAssert.AreEquivalent(new long[] { Viewed, Viewed + 1 + reach }, asked);
        }

        [TestMethod]
        public async Task AnEditedCircleIsPreparedAgain()
        {
            CellOutlineLookahead lookahead = new();
            CellCircle circle = new(1, Viewed + 1, Saved);
            List<long> asked = [];
            await lookahead.RunAsync(Viewed, () => [circle], Recorder(asked));
            await lookahead.RunAsync(Viewed, () => [circle], Recorder(asked));
            Assert.AreEqual(1, asked.Count);

            await lookahead.RunAsync(Viewed, () => [circle with { LastModified = Saved.AddMinutes(1) }], Recorder(asked));
            Assert.AreEqual(2, asked.Count);
        }

        [TestMethod]
        public async Task CancelStopsTheRunAndTheUnfinishedCircleIsAskedForAgain()
        {
            CellOutlineLookahead lookahead = new();
            List<CellCircle> circles = OnePerSection(Viewed + 1, Viewed + 3);
            TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            List<long> first = [];
            Task run = lookahead.RunAsync(Viewed, () => circles, async (id, token) =>
            {
                first.Add(id);
                started.TrySetResult(true);
                await Task.Delay(Timeout.Infinite, token);
                return true;
            });
            await started.Task;
            lookahead.Cancel();
            await run;
            CollectionAssert.AreEqual(new long[] { Viewed + 1 }, first);

            List<long> again = [];
            await lookahead.RunAsync(Viewed, () => circles, Recorder(again));
            CollectionAssert.AreEqual(circles.Select(circle => circle.Id).ToArray(), again);
        }

        [TestMethod]
        public async Task AFailedRequestStopsTheRun()
        {
            CellOutlineLookahead lookahead = new();
            int calls = 0;
            await lookahead.RunAsync(Viewed, () => OnePerSection(Viewed + 1, Viewed + 3), (_, _) => { calls++; return Task.FromResult(false); });
            Assert.AreEqual(1, calls);
        }
    }
}
