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
