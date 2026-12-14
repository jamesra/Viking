using System;
using System.Diagnostics;

namespace WebAnnotation.WPF.Forms
{
    /// <summary>
    /// The question the F7 Structure Type Manager asks when it is closed with the title-bar X (or Alt+F4) while
    /// structure type or link rule edits were never applied. Yes saves them as Apply does; No closes and discards
    /// them (review q001272, so a later Apply cannot send them by surprise). Also the question Apply asks. Also turns a failed save into the message the window shows before staying open. Kept
    /// apart from the window so the wording, the "ask or not" rule and the failure rule are testable without a server.
    /// </summary>
    public static class StructureTypeManagerClosePrompt
    {
        /// <summary>
        /// Returns the Yes/No question naming the pending counts, or null when nothing is pending and the window
        /// closes without asking.
        /// </summary>
        /// <param name="pendingTypes">Structure types the next structure type save would send.</param>
        /// <param name="pendingLinkRules">Permitted link (link rule) changes the next link save would send.</param>
        public static string Question(int pendingTypes, int pendingLinkRules)
        {
            string pending = Pending(pendingTypes, pendingLinkRules);
            if (pending is null)
                return null;

            return $"You have unsaved changes to {pending}.\n\n" +
                   "Yes saves them now, as Apply does.\n" +
                   "No closes this window and discards them.";
        }

        /// <summary>
        /// The question Apply asks before it saves (review q001272): the structure type list is shared by everyone
        /// annotating the volume. Null when nothing is pending, so Apply has nothing to save.
        /// </summary>
        /// <param name="pendingTypes">Structure types the save would send.</param>
        /// <param name="pendingLinkRules">Link rule changes the save would send.</param>
        /// <param name="volumeName">The open volume's name, or null.</param>
        public static string ApplyQuestion(int pendingTypes, int pendingLinkRules, string volumeName)
        {
            string pending = Pending(pendingTypes, pendingLinkRules);
            if (pending is null)
                return null;

            string everyone = string.IsNullOrWhiteSpace(volumeName) ? "everyone annotating this volume" : $"everyone annotating {volumeName}";
            return $"Save changes to {pending}?\n\n" +
                   $"The structure type list is shared: this changes it for {everyone}.";
        }

        /// <summary>The message shown when No could not discard everything (a type could not be reloaded).</summary>
        public static string DiscardFailureMessage(int stillPending) =>
            stillPending <= 0
                ? null
                : $"{Count(stillPending, "change")} could not be discarded because the server could not be reached. " +
                  "They are still pending; close this window again to save or discard them.";

        /// <summary>The line under the type tree saying what is read-only and why; empty when everything is editable.</summary>
        public static string ReadOnlyNote(bool canEditTypes, bool canEditLinkRules) =>
            (canEditTypes, canEditLinkRules) switch
            {
                (false, false) => "Read-only: your account may not change structure types or link rules on this volume.",
                (true, false) => "Link rules are read-only: changing them needs review access.",
                (false, true) => "Structure types are read-only: changing them needs annotate access.",
                _ => "",
            };

        /// <summary>
        /// <see cref="ReadOnlyNote(bool, bool)"/>, followed by why the selected type is read-only when
        /// <paramref name="selectedTypeCreator"/> is given: only reviewers and its creator may change it (review q001984).
        /// </summary>
        public static string ReadOnlyNote(bool canEditTypes, bool canEditLinkRules, string selectedTypeCreator)
        {
            string note = ReadOnlyNote(canEditTypes, canEditLinkRules);
            if (string.IsNullOrWhiteSpace(selectedTypeCreator))
                return note;

            string typeNote = $"This type can be changed only by a reviewer or by {selectedTypeCreator.Trim()}, who created it.";
            return note.Length == 0 ? typeNote : note + "\n" + typeNote;
        }

        /// <summary>
        /// Whether the selected type's fields are editable: the user may change types at all and may change this one
        /// (reviewers and its creator, review q001984).
        /// </summary>
        public static bool MayEditType(bool canEditTypes, bool mayEditThisType) => canEditTypes && mayEditThisType;

        private static string Pending(int pendingTypes, int pendingLinkRules)
        {
            string types = pendingTypes > 0 ? Count(pendingTypes, "structure type") : null;
            string links = pendingLinkRules > 0 ? Count(pendingLinkRules, "link rule") : null;
            return types is not null && links is not null ? $"{types} and {links}" : types ?? links;
        }

        private static string Count(int n, string noun) => n == 1 ? $"1 {noun}" : $"{n} {noun}s";

        /// <summary>
        /// Runs the save Yes chose and returns null when everything reached the server, otherwise the error text the
        /// window shows before it stays open. The two stores report failure differently: the structure type store
        /// returns false and records the cause in its <c>LastSaveFault</c>, while the link store throws; both end up
        /// as one message here so neither failure closes the window silently.
        /// </summary>
        /// <param name="saveAllPending">The Apply save; false means the structure type save failed.</param>
        /// <param name="structureTypeSaveFault">Reads the structure type store's last save fault, which may be null.</param>
        public static string SaveFailureMessage(Func<bool> saveAllPending, Func<Exception> structureTypeSaveFault)
        {
            Exception failure;
            try
            {
                if (saveAllPending())
                    return null;

                failure = structureTypeSaveFault() ?? new InvalidOperationException("The structure type save did not complete.");
            }
            catch (Exception exp)
            {
                failure = exp;
            }

            Trace.WriteLine($"Structure Type Manager save on close failed: {failure}");
            return $"The changes could not be saved and are still pending:\n{failure.Message}";
        }
    }
}
