using System;
using System.Threading.Tasks;

namespace WebAnnotation.ViewModel
{
    /// <summary>
    /// Who may delete a structure from its context menu, and what <see cref="Structure.Delete"/> asks (decision
    /// D-StructureDeleteSave). The server deletes every location of a deleted structure, and every structure under it with
    /// their locations, with no undo, so the question names the structure, its location count and its child structure count. The structure's own user is the one in its Username column (shown as Last
    /// Editor; structures carry no separate creator); anyone else also needs Review access. The server remains the authority
    /// on rights: this only stops a request the server would be asked to carry out on someone else's work.
    /// </summary>
    internal static class StructureDeletePrompt
    {
        /// <summary>
        /// True when <paramref name="currentUsername"/> is the structure's user (case-insensitive, ignoring surrounding
        /// spaces) or <paramref name="hasReviewAccess"/> is set. A blank name on either side never counts as the same user.
        /// </summary>
        public static bool MayDelete(string? structureUsername, string? currentUsername, bool hasReviewAccess) =>
            hasReviewAccess || IsSameUser(structureUsername, currentUsername);

        /// <summary>How the structure is named in both messages, for example <c>Cell #180 "AII"</c>.</summary>
        public static string Name(string? typeName, long id, string? label)
        {
            string type = string.IsNullOrWhiteSpace(typeName) ? "Structure" : typeName!.Trim();
            string name = $"{type} #{id}";
            return string.IsNullOrWhiteSpace(label) ? name : $"{name} \"{label!.Trim()}\"";
        }

        /// <summary>
        /// The Yes/No question asked before the delete is sent; No is the safe answer. The server deletes the structure's
        /// child structures at every level with their locations too (decision D-DeepDeleteScope), so a structure with
        /// <paramref name="childStructureCount"/> above zero is asked about with that count.
        /// </summary>
        /// <param name="structureName">From <see cref="Name"/>.</param>
        /// <param name="locationCount">Locations of the structure itself.</param>
        /// <param name="childStructureCount">Child structures at all levels (children, their children, ...).</param>
        public static string Question(string structureName, long locationCount, long childStructureCount)
        {
            string locations = Count(locationCount, "location", "locations");
            if (childStructureCount <= 0)
            {
                return $"Delete {structureName} and its {locations}?\n\n" +
                       "This permanently erases the structure and every one of its locations from the annotation database. It cannot be undone.";
            }

            string children = Count(childStructureCount, "child structure", "child structures");
            return $"Delete {structureName}, its {locations} and its {children} (all levels)?\n\n" +
                   "This permanently erases the structure, every structure under it (its children, their children, and so on) " +
                   "and every one of their locations from the annotation database. It cannot be undone.";
        }

        private static string Count(long n, string one, string many) => n == 1 ? $"1 {one}" : $"{n} {many}";

        /// <summary>
        /// Shown instead of deleting a structure's last location when <see cref="MayDelete"/> is false: removing it would
        /// remove the structure too (<c>StructureStore.CheckForOrphan</c>), which needs the same rights as deleting it.
        /// </summary>
        public static string LastLocationRefusalMessage(string structureName, string? structureUsername) =>
            $"This is the last location of {structureName}; deleting it would delete the structure. " +
            RefusalMessage(structureName, structureUsername);

        /// <summary>Shown instead of the question when <see cref="MayDelete"/> is false.</summary>
        public static string RefusalMessage(string structureName, string? structureUsername)
        {
            string whose = string.IsNullOrWhiteSpace(structureUsername)
                ? $"{structureName} has no recorded user."
                : $"{structureName} was last edited by {structureUsername!.Trim()}.";
            return whose + " Deleting a structure that is not yours needs Review access to this volume; ask a reviewer of this volume to delete it.";
        }

        /// <summary>
        /// Runs <paramref name="save"/> and returns null when it succeeded, otherwise the exception to show: the one it threw,
        /// or, when it returned false, <paramref name="lastSaveFault"/> (or a generic one when the store recorded none). The
        /// structure store reports a rejected save by returning false and setting LastSaveFault, not by throwing.
        /// </summary>
        public static async Task<Exception?> SaveFailure(Func<Task<bool>> save, Func<Exception?> lastSaveFault)
        {
            try
            {
                return await save() ? null : lastSaveFault() ?? new InvalidOperationException("The server did not confirm the change.");
            }
            catch (Exception e)
            {
                return e;
            }
        }

        private static bool IsSameUser(string? a, string? b) =>
            !string.IsNullOrWhiteSpace(a) && !string.IsNullOrWhiteSpace(b) &&
            string.Equals(a!.Trim(), b!.Trim(), StringComparison.OrdinalIgnoreCase);
    }
}
