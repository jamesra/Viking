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
    /// <see cref="CellOutlineLookahead"/> prepares all the target cell's circles outward from the viewed section: one at a
    /// time, each once until it is edited. A section change or a batch never cancels the request under way.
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

        private static Task Run(CellOutlineLookahead lookahead, int section, List<CellCircle> circles, Func<long, CancellationToken, Task<bool>> request) =>
            lookahead.RunAsync(section, () => circles, () => true, request);

        [TestMethod]
        public async Task TheWholeCellIsPreparedNearestFirstWithoutTheViewedSection()
        {
            List<CellCircle> cell = OnePerSection(1, 3 * Viewed);
            List<long> asked = [];
            await Run(new CellOutlineLookahead(), Viewed, cell, Recorder(asked));

            CollectionAssert.AreEquivalent(cell.Select(circle => circle.Id).Where(id => id != Viewed).ToArray(), asked);
            long[] distances = [.. asked.Select(id => Math.Abs(id - Viewed))];
            CollectionAssert.AreEqual(distances.OrderBy(d => d).ToArray(), distances);
        }

        [TestMethod]
        public async Task ASectionChangeLetsTheRequestFinishAndChangesTheNextOne()
        {
            CellOutlineLookahead lookahead = new();
            List<long> asked = [];
            await Run(lookahead, Viewed, OnePerSection(Viewed, Viewed + 20), (id, token) =>
            {
                asked.Add(id);
                if (asked.Count == 1)
                    lookahead.ViewSection(Viewed + 10);

                Assert.IsFalse(token.IsCancellationRequested);
                return Task.FromResult(true);
            });

            CollectionAssert.AreEqual(new long[] { Viewed + 1, Viewed + 9, Viewed + 11, Viewed + 8 }, asked.Take(4).ToArray());
        }

        [TestMethod]
        public async Task ANewRunWaitsForTheRequestUnderWayAndDoesNotRepeatIt()
        {
            CellOutlineLookahead lookahead = new();
            List<CellCircle> circles = OnePerSection(Viewed + 1, Viewed + 3);
            TaskCompletionSource<bool> started = new(TaskCreationOptions.RunContinuationsAsynchronously);
            TaskCompletionSource<bool> answer = new(TaskCreationOptions.RunContinuationsAsynchronously);
            List<long> first = [];
            CancellationToken firstToken = default;
            Task run = Run(lookahead, Viewed, circles, (id, token) =>
            {
                first.Add(id);
                firstToken = token;
                started.TrySetResult(true);
                return answer.Task;
            });
            await started.Task;

            lookahead.Pause();
            List<long> second = [];
            Task next = Run(lookahead, Viewed, circles, Recorder(second));
            Assert.IsFalse(next.IsCompleted);
            Assert.AreEqual(0, second.Count);
            Assert.IsFalse(firstToken.IsCancellationRequested);

            answer.SetResult(true);
            await Task.WhenAll(run, next);
            CollectionAssert.AreEqual(new long[] { Viewed + 1 }, first);
            CollectionAssert.AreEqual(new long[] { Viewed + 2, Viewed + 3 }, second);
        }

        [TestMethod]
        public async Task PauseSendsNothingMore()
        {
            CellOutlineLookahead lookahead = new();
            int calls = 0;
            await Run(lookahead, Viewed, OnePerSection(Viewed + 1, Viewed + 3), (_, _) => { calls++; lookahead.Pause(); return Task.FromResult(true); });
            Assert.AreEqual(1, calls);
        }

        [TestMethod]
        public async Task ACellNoLongerWantedSendsNothingMore()
        {
            int calls = 0;
            await new CellOutlineLookahead().RunAsync(
                Viewed, () => OnePerSection(Viewed + 1, Viewed + 3), () => calls == 0, (_, _) => { calls++; return Task.FromResult(true); });
            Assert.AreEqual(1, calls);
        }

        [TestMethod]
        public async Task AnEditedCircleIsPreparedAgain()
        {
            CellOutlineLookahead lookahead = new();
            CellCircle circle = new(1, Viewed + 1, Saved);
            List<long> asked = [];
            await Run(lookahead, Viewed, [circle], Recorder(asked));
            await Run(lookahead, Viewed, [circle], Recorder(asked));
            Assert.AreEqual(1, asked.Count);

            await Run(lookahead, Viewed, [circle with { LastModified = Saved.AddMinutes(1) }], Recorder(asked));
            Assert.AreEqual(2, asked.Count);
        }

        [TestMethod]
        [DataRow(true, DisplayName = "the request throws")]
        [DataRow(false, DisplayName = "the request reports failure")]
        public async Task CancelDropsTheRequestAndItIsAskedForAgain(bool throws)
        {
            CellOutlineLookahead lookahead = new();
            List<CellCircle> circles = OnePerSection(Viewed + 1, Viewed + 3);
            await Run(lookahead, Viewed, circles, (_, token) =>
            {
                lookahead.Cancel();
                if (throws)
                    token.ThrowIfCancellationRequested();

                return Task.FromResult(false);
            });

            List<long> again = [];
            await Run(lookahead, Viewed, circles, Recorder(again));
            CollectionAssert.AreEqual(circles.Select(circle => circle.Id).ToArray(), again);
        }

        [TestMethod]
        public async Task AFailedRequestStopsTheRunAndTheNextRunGoesPastIt()
        {
            CellOutlineLookahead lookahead = new();
            List<CellCircle> circles = OnePerSection(Viewed + 1, Viewed + 3);
            int calls = 0;
            await Run(lookahead, Viewed, circles, (_, _) => { calls++; return Task.FromResult(false); });
            Assert.AreEqual(1, calls);

            List<long> next = [];
            await Run(lookahead, Viewed, circles, Recorder(next));
            CollectionAssert.AreEqual(new long[] { Viewed + 2, Viewed + 3 }, next);
        }
    }
}
