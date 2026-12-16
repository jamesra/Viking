using System;
using System.Collections.Generic;
using System.Linq;

namespace WebAnnotation.ViewModel
{
    /// <summary>
    /// What happens when an annotation save fails, and what closing Viking does with changes the server has not confirmed
    /// (Docs RC, 2026-12-07). The stores report a failed save by returning false with <c>LastSaveFault</c> set (locations,
    /// structures) or by throwing (links); either way the failure is shown, never dropped. A failed save puts its objects back
    /// in the store's changed set, so they count as pending until a later save succeeds. No UI here, so it can be tested.
    /// </summary>
    internal static class UnsavedChanges
    {
        /// <summary>
        /// Runs <paramref name="save"/>. On failure (false or an exception) passes the cause to <paramref name="show"/> and
        /// returns false; the cause is <see cref="StructureDeletePrompt.SaveFailure"/>'s.
        /// </summary>
        public static bool SaveOrShow(Func<bool> save, Func<Exception?> lastSaveFault, Action<Exception> show)
        {
            Exception? failure = StructureDeletePrompt.SaveFailure(save, lastSaveFault);
            if (failure is null)
                return true;

            show(failure);
            return false;
        }

        /// <summary>The question asked on close when <paramref name="count"/> changes are still not saved.</summary>
        public static string CloseQuestion(int count) =>
            (count == 1 ? "1 change could not be saved." : $"{count} changes could not be saved.") +
            " Close anyway and lose " + (count == 1 ? "it" : "them") + "?";

        /// <summary>
        /// Decides whether Viking may close. No pending changes: yes. Otherwise tries <paramref name="trySave"/> once (each
        /// store's save); if changes are still pending afterwards, asks <paramref name="closeAnyway"/> with
        /// <see cref="CloseQuestion"/> and returns its answer (No keeps Viking open).
        /// </summary>
        /// <param name="pendingCounts">Each store's pending change count, read when called.</param>
        public static bool MayClose(Func<IEnumerable<int>> pendingCounts, Action trySave, Func<string, bool> closeAnyway)
        {
            if (pendingCounts().Sum() == 0)
                return true;

            try
            {
                trySave();
            }
            catch (Exception)
            {
                // A failed save leaves its objects pending; the count below decides.
            }

            int left = pendingCounts().Sum();
            return left == 0 || closeAnyway(CloseQuestion(left));
        }
    }

    /// <summary>
    /// When the "Change not saved" banner may be shown: at the first failed save, then at most once every
    /// <see cref="Interval"/> while saves keep failing (decision record 0015, D-SaveFailureNotice: "at most once every 2.5
    /// minutes while saves keep failing"). Once every change is saved the next failure shows it at once. Not thread-safe:
    /// use it from the UI thread.
    /// </summary>
    internal sealed class SaveFailureReminder
    {
        /// <summary>The shortest time between two showings while saves keep failing (James Anderson, 2026-10-29).</summary>
        public static readonly TimeSpan Interval = TimeSpan.FromMinutes(2.5);

        private DateTime? _lastShownUtc;

        /// <summary>
        /// A save failed at <paramref name="nowUtc"/>: true when the banner should be shown, which also starts a new
        /// <see cref="Interval"/>.
        /// </summary>
        public bool ShouldShow(DateTime nowUtc)
        {
            // A clock set back must not silence the banner for longer than one interval.
            if (_lastShownUtc is DateTime last && nowUtc >= last && nowUtc - last < Interval)
                return false;

            _lastShownUtc = nowUtc;
            return true;
        }

        /// <summary>Nothing is left unsaved (or the user asked to retry): the next failure shows the banner at once.</summary>
        public void Reset() => _lastShownUtc = null;
    }
}
