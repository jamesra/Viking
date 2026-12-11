#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using WebAnnotationModel;

namespace WebAnnotation
{
    /// <summary>
    /// Whether a structure is locked against edits: it or one of its ancestors carries a <c>Lock</c> tag (structure lock plan,
    /// <c>.cursor/plans/structure-lock.plan.md</c>; the lock is recursive). Only the check overlap settling needs lives here
    /// so far; the Lock feature is meant to grow this class (who may edit, the refusal message) rather than add a second one.
    /// </summary>
    internal static class StructureLockPolicy
    {
        /// <summary>The tag name of a structure lock.</summary>
        public const string LockTag = "Lock";

        /// <summary>A structure by id, null when it is not known; the local annotation store unless a test replaces it.</summary>
        internal static Func<long, StructureObj?> FindStructure = id => Store.Structures.GetObjectByID(id, false);

        /// <summary>
        /// True when the structure <paramref name="structureId"/> or any ancestor has a <see cref="LockTag"/> tag, whatever its
        /// value (owner or reviewers lock). Walks <c>ParentID</c> upward with a cycle guard; an unknown structure ends the walk.
        /// </summary>
        public static bool IsLocked(long structureId)
        {
            HashSet<long> seen = [];
            long? current = structureId;
            while (current is long id && seen.Add(id))
            {
                StructureObj? structure = FindStructure(id);
                if (structure is null)
                    return false;
                if (structure.Attributes.Any(tag => string.Equals(tag.Name, LockTag, StringComparison.OrdinalIgnoreCase)))
                    return true;
                current = structure.ParentID;
            }

            return false;
        }
    }
}
