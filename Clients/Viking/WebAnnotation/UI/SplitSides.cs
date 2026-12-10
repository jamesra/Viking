using System.Collections.Generic;

namespace WebAnnotation.UI
{
    /// <summary>
    /// Which end of a location link the Split window keeps: the side with more locations once the link is cut, so the common
    /// case (a small wrong branch split off a big cell) needs no Flip (q000967, 2026-12-07).
    /// </summary>
    public static class SplitSides
    {
        /// <summary>
        /// Returns (keep, split) for the link <paramref name="a"/>-<paramref name="b"/>, given every location of the structure
        /// and the locations each links to. Keeps <paramref name="b"/> (the old default) on a tie, when the two ends stay
        /// connected another way, or when an end is not in <paramref name="links"/>.
        /// </summary>
        public static (long Keep, long Split) Choose(long a, long b, IReadOnlyDictionary<long, IEnumerable<long>> links)
        {
            if (!links.ContainsKey(a) || !links.ContainsKey(b))
                return (b, a);

            HashSet<long> sideA = Reach(a, a, b, links);
            if (sideA.Contains(b))
                return (b, a);

            int countB = Reach(b, a, b, links).Count;
            return sideA.Count > countB ? (a, b) : (b, a);
        }

        /// <summary>
        /// The shortest chain of locations from <paramref name="split"/> to <paramref name="keep"/> that does not use their own
        /// link, or null when cutting that link separates them. The server's split moves every location it can reach from
        /// the split end once the link is gone, so a second path would move the kept end too and the whole cell would get the
        /// new ID (#ai-requests 1796673431.594789). Null also when an end is not in <paramref name="links"/>.
        /// </summary>
        public static IReadOnlyList<long>? OtherPath(long keep, long split, IReadOnlyDictionary<long, IEnumerable<long>> links)
        {
            if (!links.ContainsKey(keep) || !links.ContainsKey(split))
                return null;

            Dictionary<long, long> cameFrom = new() { [split] = split };
            Queue<long> todo = new([split]);
            while (todo.Count > 0)
            {
                long id = todo.Dequeue();
                if (id == keep)
                {
                    List<long> path = [keep];
                    while (path[path.Count - 1] != split)
                        path.Add(cameFrom[path[path.Count - 1]]);
                    path.Reverse();
                    return path;
                }

                if (!links.TryGetValue(id, out IEnumerable<long>? next))
                    continue;

                foreach (long n in next)
                {
                    if ((id == keep && n == split) || (id == split && n == keep))
                        continue;
                    if (!cameFrom.ContainsKey(n))
                    {
                        cameFrom[n] = id;
                        todo.Enqueue(n);
                    }
                }
            }

            return null;
        }

        /// <summary>Chains longer than this show their first and last <see cref="ChainEndsShown"/> locations only.</summary>
        internal const int ChainShownWhole = 10;

        /// <summary>Locations shown at each end of a chain longer than <see cref="ChainShownWhole"/>.</summary>
        internal const int ChainEndsShown = 4;

        /// <summary>
        /// What the Split window says after it removed only the link <paramref name="keep"/>-<paramref name="split"/> because
        /// <paramref name="path"/> (from <see cref="OtherPath"/>, split end first) still joins the two ends (James, 2026-12-07:
        /// the client deletes the link instead of calling the server's split). The chain is listed from the kept end, one
        /// location per line with its section from <paramref name="sections"/> where known.
        /// </summary>
        public static string LinkRemovedMessage(long keep, long split, IReadOnlyList<long> path, IReadOnlyDictionary<long, int> sections)
        {
            string nl = System.Environment.NewLine;
            return $"The link between locations #{keep} and #{split} was removed, but the structure was not split.{nl}{nl}" +
                   $"The two locations are still joined by another chain of {path.Count} locations, so they are still one structure:{nl}" +
                   ChainText(path, sections) + nl + nl +
                   "To split the structure, find the link on this chain that should not be there, right-click it and choose " +
                   "Split structure. Splitting at that link removes it and splits the structure if no other chain is left.";
        }

        /// <summary>
        /// What the Split window says when it found another chain (see <see cref="LinkRemovedMessage"/>) but the server did not
        /// delete the link <paramref name="keep"/>-<paramref name="split"/>.
        /// </summary>
        public static string LinkNotRemovedMessage(long keep, long split, IReadOnlyList<long> path, IReadOnlyDictionary<long, int> sections)
        {
            string nl = System.Environment.NewLine;
            return $"Nothing was changed. The structure was not split, and the link between locations #{keep} and #{split} " +
                   $"could not be removed.{nl}{nl}" +
                   $"The two locations are joined by another chain of {path.Count} locations, so splitting at this link alone " +
                   $"would not divide the structure:{nl}" +
                   ChainText(path, sections) + nl + nl +
                   "Check that you are connected, then try again.";
        }

        /// <summary>
        /// The words SplitStructure.sql throws (THROW 50000) when the split end still reaches the kept end by another chain;
        /// the WCF server passes them through as the fault's message.
        /// </summary>
        internal const string ServerStillConnectedText = "connected to the entire keep cell";

        /// <summary>
        /// What the Split window says when the server refused the split because another chain still joins the two ends
        /// (review q001402: reworded in the client, not the server), or null for any other failure. Reached only when the
        /// window could not find that chain itself (<see cref="OtherPath"/>), for example when the links changed after it
        /// read them.
        /// </summary>
        public static string? ServerRefusalMessage(long keep, long split, System.Exception error)
        {
            for (System.Exception? e = error; e is not null; e = e.InnerException)
            {
                if (e.Message is string text &&
                    System.Text.RegularExpressions.Regex.Replace(text, @"\s+", " ").IndexOf(ServerStillConnectedText, System.StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    string nl = System.Environment.NewLine;
                    return $"Nothing was changed. The structure was not split.{nl}{nl}" +
                           $"Locations #{keep} and #{split} are still joined by another chain of links, so removing their link " +
                           $"alone would not divide the structure.{nl}{nl}" +
                           "Find the link on that other chain that should not be there, right-click it and choose Split " +
                           "structure. If you just changed links, open Split again: it then lists the chain.";
                }
            }

            return null;
        }

        /// <summary>
        /// One line per location of <paramref name="path"/>, kept end (the last element) first; a long chain keeps its first
        /// and last <see cref="ChainEndsShown"/> lines and says how many are left out.
        /// </summary>
        internal static string ChainText(IReadOnlyList<long> path, IReadOnlyDictionary<long, int> sections)
        {
            List<long> fromKeep = [.. path];
            fromKeep.Reverse();

            string Line(long id) => sections.TryGetValue(id, out int section) ? $"  #{id} (section {section})" : $"  #{id}";

            List<string> lines = [];
            if (fromKeep.Count <= ChainShownWhole)
            {
                foreach (long id in fromKeep)
                    lines.Add(Line(id));
            }
            else
            {
                for (int i = 0; i < ChainEndsShown; i++)
                    lines.Add(Line(fromKeep[i]));
                lines.Add($"  ... {fromKeep.Count - 2 * ChainEndsShown} more locations ...");
                for (int i = fromKeep.Count - ChainEndsShown; i < fromKeep.Count; i++)
                    lines.Add(Line(fromKeep[i]));
            }

            return string.Join(System.Environment.NewLine, lines);
        }

        /// <summary>The locations reachable from <paramref name="start"/> without crossing the link a-b.</summary>
        private static HashSet<long> Reach(long start, long a, long b, IReadOnlyDictionary<long, IEnumerable<long>> links)
        {
            HashSet<long> seen = [start];
            Stack<long> todo = new([start]);
            while (todo.Count > 0)
            {
                long id = todo.Pop();
                if (!links.TryGetValue(id, out IEnumerable<long>? next))
                    continue;

                foreach (long n in next)
                {
                    if ((id == a && n == b) || (id == b && n == a))
                        continue;
                    if (seen.Add(n))
                        todo.Push(n);
                }
            }

            return seen;
        }
    }
}
