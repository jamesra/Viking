using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;

namespace WebAnnotation.ViewModel
{
    /// <summary>
    /// What happens when an annotation save fails, and what closing Viking does with changes the server has not confirmed
    /// (Docs RC, 2026-12-07). The stores report a failed update by returning false with <c>LastSaveFault</c> set and throw
    /// when no client can be made; either way the failure is shown, never dropped. A failed save puts its objects back in
    /// the store's changed set, so they count as pending until a later save succeeds. No UI here, so it can be tested.
    /// Mirrors the Net4.8 class of the same name (synchronous there).
    /// </summary>
    internal static class UnsavedChanges
    {
        /// <summary>
        /// Runs <paramref name="save"/>. On failure (false or an exception) passes the cause to <paramref name="show"/> and
        /// returns false; the cause is <see cref="StructureDeletePrompt.SaveFailure"/>'s.
        /// </summary>
        public static async Task<bool> SaveOrShow(Func<Task<bool>> save, Func<Exception?> lastSaveFault, Action<Exception> show)
        {
            Exception? failure = await StructureDeletePrompt.SaveFailure(save, lastSaveFault);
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
}
