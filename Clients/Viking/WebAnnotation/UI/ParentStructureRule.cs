using System;
using System.Collections.Generic;
using System.Linq;
using WebAnnotationModel;

namespace WebAnnotation.UI
{
    /// <summary>
    /// Which structures may be the parent of a structure (Select Parent Structure and Change Parent; review q000901, James,
    /// 2026-12-06: check the type and allow reparenting). The parent's type must be the child type's parent type or one
    /// of that type's own parent types: a Ribbon cluster (parent type Ribbon Synapse) may go under a Ribbon Synapse or a
    /// Cell. Measured 2026-12-06, this accepts 99.99% of existing children on RC1 and RPC1; what it refuses there are
    /// slips such as a Glial Adjacency under a Conventional synapse. A type with no parent type accepts any parent. A
    /// structure is never its own parent or under one of its own descendants.
    /// </summary>
    internal static class ParentStructureRule
    {
        /// <summary>The type IDs a structure of <paramref name="childTypeID"/> may have as parent; empty means any.</summary>
        public static IReadOnlyList<long> AllowedParentTypes(long childTypeID, Func<long, (long? ParentID, string Name)?> typeOf)
        {
            List<long> chain = [];
            long? next = typeOf(childTypeID)?.ParentID;
            while (next is long id && !chain.Contains(id))
            {
                chain.Add(id);
                next = typeOf(id)?.ParentID;
            }

            return chain;
        }

        /// <summary>
        /// Why <paramref name="candidate"/> cannot be the parent of <paramref name="child"/>, in words for the user, or null
        /// when it can. <paramref name="typeOf"/> gives a type's parent type and name; <paramref name="parentOf"/> a
        /// structure's parent ID (to find descendants).
        /// </summary>
        public static string? Refusal(long childID, long childTypeID, long candidateID, long candidateTypeID,
            Func<long, (long? ParentID, string Name)?> typeOf, Func<long, long?> parentOf)
        {
            if (candidateID == childID)
                return "a structure cannot be its own parent";

            long? up = candidateID;
            HashSet<long> seen = [];
            while (up is long ancestor && seen.Add(ancestor))
            {
                if (ancestor == childID)
                    return $"#{candidateID} is inside this structure, and a structure cannot go under its own child";
                up = parentOf(ancestor);
            }

            IReadOnlyList<long> allowed = AllowedParentTypes(childTypeID, typeOf);
            if (allowed.Count == 0 || allowed.Contains(candidateTypeID))
                return null;

            string Name(long id) => typeOf(id)?.Name.Trim() ?? $"type {id}";
            return $"a {Name(childTypeID)} goes under a {string.Join(" or ", allowed.Select(Name))}, not a {Name(candidateTypeID)}";
        }

        /// <summary><see cref="Refusal(long, long, long, long, Func{long, ValueTuple{long?, string}?}, Func{long, long?})"/> from the stores.</summary>
        public static string? Refusal(StructureObj child, StructureObj candidate) =>
            Refusal(child.ID, child.TypeID, candidate.ID, candidate.TypeID, StoreType, StoreParent);

        private static (long? ParentID, string Name)? StoreType(long typeID) =>
            Store.StructureTypes.GetObjectByID(typeID) is StructureTypeObj type ? (type.ParentID, type.Name ?? "") : null;

        private static long? StoreParent(long structureID) =>
            Store.Structures.GetObjectByID(structureID, false) is StructureObj s ? s.ParentID : null;
    }
}
