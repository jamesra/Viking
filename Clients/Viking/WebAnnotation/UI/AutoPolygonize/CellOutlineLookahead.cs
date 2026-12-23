using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// While auto-polygonize is limited to one cell, asks the segmentation server for the outlines of all that cell's
    /// circles, outward in Z from the viewed section, so the server has them stored when the user gets there (James
    /// Anderson, 2026-12-17; Becca Pfeiffer, 2026-12-23).
    /// </summary>
    /// <remarks>
    /// One request at a time, nearest section first. The answers are discarded here: the server keeps them, and the batch on
    /// the section asks again and gets the stored one. A batch cancels the look-ahead when it starts and restarts it when it
    /// ends, so it never runs beside a request the user is waiting for.
    /// </remarks>
    internal sealed class CellOutlineLookahead
    {
        /// <summary>One of the cell's circles; <paramref name="LastModified"/> tells an edited circle from the one prepared.</summary>
        internal readonly record struct CellCircle(long Id, int Section, DateTime LastModified);

        /// <summary>Circles the server answered, or failed on: neither is asked for again until it is edited.</summary>
        private readonly HashSet<CellCircle> handled = [];
        private readonly object gate = new();
        private CancellationTokenSource? running;

        /// <summary>
        /// The circles to prepare from <paramref name="section"/>, nearest section first. The section itself is left out;
        /// the batch covers it.
        /// </summary>
        internal static List<CellCircle> Order(IEnumerable<CellCircle> circles, int section) =>
            [.. circles
                .Where(circle => circle.Section != section)
                .OrderBy(circle => Math.Abs(circle.Section - section))
                .ThenBy(circle => circle.Section)
                .ThenBy(circle => circle.Id)];

        /// <summary>
        /// Prepares the circles that are not handled yet, outward from <paramref name="section"/>, replacing a run in
        /// progress. Stops at the first request that fails, since the server may be down; the next batch starts it again
        /// past that circle, so one the server cannot outline does not hold back the rest of the cell.
        /// </summary>
        /// <param name="circles">Reads the cell's circles; called on a worker, since it may query the annotation server.</param>
        /// <param name="request">Asks the server for one location's outline; false when it could not be made.</param>
        public async Task RunAsync(int section, Func<IEnumerable<CellCircle>> circles, Func<long, CancellationToken, Task<bool>> request)
        {
            using CancellationTokenSource own = new();
            lock (gate)
            {
                running?.Cancel();
                running = own;
            }

            try
            {
                List<CellCircle> queue = await Task.Run(() => Order(circles(), section), own.Token).ConfigureAwait(false);
                foreach (CellCircle circle in queue)
                {
                    own.Token.ThrowIfCancellationRequested();
                    lock (gate)
                    {
                        if (handled.Contains(circle))
                            continue;
                    }

                    bool answered = await request(circle.Id, own.Token).ConfigureAwait(false);
                    if (!answered)
                        own.Token.ThrowIfCancellationRequested();

                    lock (gate)
                        handled.Add(circle);

                    if (!answered)
                        return;
                }
            }
            catch (OperationCanceledException) when (own.IsCancellationRequested)
            {
            }
            finally
            {
                lock (gate)
                {
                    if (ReferenceEquals(running, own))
                        running = null;
                }
            }
        }

        /// <summary>Stops the run in progress, if any. What the server already stored stays stored.</summary>
        public void Cancel()
        {
            lock (gate)
                running?.Cancel();
        }
    }
}
