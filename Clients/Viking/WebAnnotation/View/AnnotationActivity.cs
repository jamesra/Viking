using System;
using System.Diagnostics;
using System.Threading;

namespace WebAnnotation.View
{
    /// <summary>
    /// When annotations last arrived in a view or changed in the store. A region reply is handed to its views on a worker
    /// thread after the store marks the region answered, and its location links are joined as their ends arrive, so the clip
    /// recorder also waits for a quiet spell (<see cref="QuietFor"/>) before it draws a frame.
    /// </summary>
    internal static class AnnotationActivity
    {
        private static readonly Stopwatch Clock = Stopwatch.StartNew();
        private static long _lastTicks;

        /// <summary>Records activity now. Safe from any thread.</summary>
        public static void Touch() => Interlocked.Exchange(ref _lastTicks, Clock.ElapsedTicks);

        /// <summary>True when nothing has been recorded for at least <paramref name="span"/>.</summary>
        public static bool QuietFor(TimeSpan span) =>
            Clock.ElapsedTicks - Interlocked.Read(ref _lastTicks) >= span.TotalSeconds * Stopwatch.Frequency;
    }
}
