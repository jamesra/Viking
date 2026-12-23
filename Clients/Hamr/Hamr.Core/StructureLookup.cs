using AnnotationVizLib;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Hamr.Core
{
    /// <summary>
    /// Compares the structure IDs a person asked for with the structures the volume returned, and words the difference.
    /// An ID the volume does not know and an ID of a structure without annotations both come back as nothing to mesh,
    /// so the message names both.
    /// </summary>
    public static class StructureLookup
    {
        /// <summary>Every structure in a loaded graph: the top-level ones and, below them, their children.</summary>
        public static IEnumerable<ulong> AllIDs(MorphologyGraph graph) =>
            graph.Subgraphs.SelectMany(s => AllIDs(s.Value).Prepend(s.Key));

        /// <summary>The requested IDs that are not among the found ones, each once, in the order asked.</summary>
        public static IEnumerable<ulong> Missing(IEnumerable<ulong> requested, IEnumerable<ulong> found)
        {
            HashSet<ulong> have = [.. found];
            return requested.Distinct().Where(id => !have.Contains(id));
        }

        /// <summary>
        /// The sentence for IDs that were not found.
        /// </summary>
        /// <param name="missing">The IDs, at least one.</param>
        /// <param name="volume">The volume's name as the person knows it.</param>
        /// <param name="anyFound">True when other requested structures were found and will be meshed.</param>
        public static string NotFoundMessage(IReadOnlyList<ulong> missing, string volume, bool anyFound)
        {
            ArgumentNullException.ThrowIfNull(missing);
            bool one = missing.Count == 1;
            string ids = string.Join(", ", missing);
            string where = $"in {(string.IsNullOrWhiteSpace(volume) ? "the volume" : volume)}";
            if (anyFound)
                return one ? $"Structure {ids} was not found {where}, or has no annotations. It is left out."
                           : $"Structures {ids} were not found {where}, or have no annotations. They are left out.";

            return one ? $"Structure {ids} was not found {where}, or has no annotations. Check the number and the volume."
                       : $"Structures {ids} were not found {where}, or have no annotations. Check the numbers and the volume.";
        }
    }

    /// <summary>No requested structure was found, so there is nothing to mesh. The message is written for the person at the window.</summary>
    public sealed class StructuresNotFoundException(string message) : Exception(message);
}
