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
    /// One request at a time. The next circle is chosen when the last request ends, nearest to the section viewed at that
    /// moment, so moving to another section never cancels a request; it only changes what comes next (James Anderson,
    /// 2026-12-23). The answers are discarded here: the server keeps them, and the batch on the section asks again and gets
    /// the stored one. A batch pauses the look-ahead when it starts and runs it again when it ends, so at most the one
    /// request already under way runs beside a request the user is waiting for.
    /// </remarks>
    internal sealed class CellOutlineLookahead
    {
        /// <summary>One of the cell's circles; <paramref name="LastModified"/> tells an edited circle from the one prepared.</summary>
        internal readonly record struct CellCircle(long Id, int Section, DateTime LastModified);

        /// <summary>Circles the server answered, or failed on: neither is asked for again until it is edited.</summary>
        /// <remarks>Read and written only while holding <see cref="sending"/>.</remarks>
        private readonly HashSet<CellCircle> handled = [];
        private readonly object gate = new();

        /// <summary>Held by the run that is sending, so a new run waits for the old one's last request.</summary>
        private readonly SemaphoreSlim sending = new(1);

        /// <summary>The run that may choose circles; null while paused.</summary>
        private object? current;
        private CancellationTokenSource stop = new();
        private volatile int viewedSection;

        /// <summary>The next circle is the one nearest this section.</summary>
        public void ViewSection(int section) => viewedSection = section;

        /// <summary>
        /// The next circle to prepare: the nearest section to <paramref name="section"/>, in either direction. The section
        /// itself is left out; the batch covers it. Null when there is none.
        /// </summary>
        internal static CellCircle? Next(IEnumerable<CellCircle> circles, int section) =>
            circles
                .Where(circle => circle.Section != section)
                .OrderBy(circle => Math.Abs(circle.Section - section))
                .ThenBy(circle => circle.Section)
                .ThenBy(circle => circle.Id)
                .Select(circle => (CellCircle?)circle)
                .FirstOrDefault();

        /// <summary>
        /// Prepares the circles that are not handled yet, taking over from a run in progress once its request ends. Stops at
        /// the first request that fails, since the server may be down; the next batch starts it again past that circle, so
        /// one the server cannot outline does not hold back the rest of the cell.
        /// </summary>
        /// <param name="section">The viewed section; <see cref="ViewSection"/> changes it while the run goes on.</param>
        /// <param name="circles">Reads the cell's circles; called on a worker, since it may query the annotation server.</param>
        /// <param name="wanted">False once the cell is no longer the target; asked before each request.</param>
        /// <param name="request">Asks the server for one location's outline; false when it could not be made.</param>
        public async Task RunAsync(int section, Func<IEnumerable<CellCircle>> circles, Func<bool> wanted, Func<long, CancellationToken, Task<bool>> request)
        {
            object own = new();
            CancellationToken token;
            lock (gate)
            {
                current = own;
                token = stop.Token;
            }

            ViewSection(section);
            try
            {
                await sending.WaitAsync(token).ConfigureAwait(false);
                try
                {
                    if (!IsCurrent(own))
                        return;

                    List<CellCircle> remaining = await Task.Run(() => circles().Where(circle => !handled.Contains(circle)).ToList(), token).ConfigureAwait(false);
                    while (IsCurrent(own) && wanted() && Next(remaining, viewedSection) is CellCircle circle)
                    {
                        bool answered = await request(circle.Id, token).ConfigureAwait(false);
                        if (!answered)
                            token.ThrowIfCancellationRequested();

                        handled.Add(circle);
                        remaining.Remove(circle);
                        if (!answered)
                            return;
                    }
                }
                finally
                {
                    sending.Release();
                }
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
            }
        }

        /// <summary>Sends no further requests until the next run. The one under way finishes.</summary>
        public void Pause()
        {
            lock (gate)
                current = null;
        }

        /// <summary>Stops at once, dropping the request under way. What the server already stored stays stored.</summary>
        public void Cancel()
        {
            lock (gate)
            {
                current = null;
                stop.Cancel();
                stop = new CancellationTokenSource();
            }
        }

        private bool IsCurrent(object run)
        {
            lock (gate)
                return ReferenceEquals(current, run);
        }
    }
}
