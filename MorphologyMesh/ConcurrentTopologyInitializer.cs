using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace MorphologyMesh
{
    /// <summary>
    /// Creates the topology for all nodes in a SliceGraph in parallel while ensuring that at no time is a single shape being modified for two slice nodes at the same time.
    /// </summary>
    /// <remarks>
    /// Building a slice inserts corresponding verticies into the contours it shares with its neighbours, and a slice that
    /// moves a polyline for virtual overlap copies it as it is at that moment.  Which of two neighbours builds first
    /// therefore changes the mesh, so the order of every neighbouring pair is fixed by <see cref="BuildOrder"/> and never
    /// by which task happens to finish first.  Slices that share no contour still run in parallel.
    /// </remarks>
    internal class ConcurrentTopologyInitializer
    {
        readonly SliceGraph Graph;

        readonly SortedSet<ulong> UnprocessedSlices = null;
        readonly SortedSet<ulong> CompletedSlices = [];

        /// <summary>Position of each slice in the build order; of two neighbours, the lower one builds first.</summary>
        readonly Dictionary<ulong, int> BuildOrder;

        readonly System.Threading.ReaderWriterLockSlim rwLock = new();

        /// <summary>
        /// Completed by <see cref="OnTopologyComplete"/> while the write lock is held.  RunContinuationsAsynchronously
        /// keeps the awaiting continuation - which is the remainder of SliceGraph.Create and everything it schedules -
        /// from running inline on the last topology task's thread while that thread still owns the lock.
        /// </summary>
        readonly TaskCompletionSource<Dictionary<ulong, SliceTopology>> AllDone =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        readonly Dictionary<ulong, SliceTopology> SliceToTopology;

        /// <summary>
        /// Optional per-slice notification so a caller can show a slice's contours as soon as they exist instead of
        /// waiting for every topology in the graph.
        /// </summary>
        readonly SliceTopologyReadyHandler OnSliceTopologyReady;

        readonly CancellationToken CancellationToken;

        public ConcurrentTopologyInitializer(SliceGraph graph, SliceTopologyReadyHandler onSliceTopologyReady = null, CancellationToken cancellationToken = default)
        {
            Graph = graph;
            CancellationToken = cancellationToken;
            OnSliceTopologyReady = onSliceTopologyReady;
            UnprocessedSlices = [.. Graph.Nodes.Keys];
            SliceToTopology = new Dictionary<ulong, SliceTopology>(Graph.Nodes.Count);
            BuildOrder = CreateBuildOrder(graph);
        }

        /// <summary>
        /// The order in which slices start when, of the slices running, the lowest key always finishes first: from the
        /// highest key down every slice with no running neighbour starts, then each finished slice lets its neighbours
        /// start.  Task timing used to pick one of the orders this rule can produce, so a structure whose mesh did not
        /// vary with timing keeps it.  Finishing the lowest key first gives the better mesh where it did vary: RC1 21356
        /// has 35 hole edges instead of 44, 33328 has 23 instead of 36.
        /// </summary>
        private static Dictionary<ulong, int> CreateBuildOrder(SliceGraph graph)
        {
            Dictionary<ulong, int> order = new(graph.Nodes.Count);
            SortedSet<ulong> running = [];

            void StartIfFree(ulong key)
            {
                if (order.ContainsKey(key) || graph[key].Edges.Keys.Any(running.Contains))
                    return;

                order.Add(key, order.Count);
                running.Add(key);
            }

            foreach (ulong key in graph.Nodes.Keys.OrderDescending())
                StartIfFree(key);

            while (running.Count > 0)
            {
                ulong finished = running.Min;
                running.Remove(finished);
                foreach (ulong adjacent in graph[finished].Edges.Keys)
                    StartIfFree(adjacent);
            }

            return order;
        }

        private void OnTopologyComplete(Slice s, SliceTopology st)
        {
            List<ulong> slicesToStart = [];
            bool signalDone = false;

            try
            {
                rwLock.EnterWriteLock();

                SliceToTopology.Add(s.Key, st);

                CompletedSlices.Add(s.Key);

                foreach (ulong adjacent in s.Edges.Keys)
                {
                    if (TryClaimSliceUnlocked(adjacent))
                        slicesToStart.Add(adjacent);
                }

                if (CompletedSlices.Count == Graph.Nodes.Count)
                    signalDone = true;
            }
            finally
            {
                rwLock.ExitWriteLock();
            }

            //Notify before the adjacent slices start.  Those slices share cached shapes with this one and insert
            //corresponding verticies into them while they build, so reading the contours after they start would
            //race with that mutation.  Nothing else can touch these shapes until the adjacent tasks are launched.
            if (OnSliceTopologyReady is not null)
            {
                try
                {
                    OnSliceTopologyReady(s, st);
                }
                catch (Exception e)
                {
                    System.Diagnostics.Trace.WriteLine($"Slice {s.Key} topology-ready handler threw; topology initialization continues.\n{e}");
                }
            }

            foreach (ulong id in slicesToStart)
                StartSliceTask(id);

            if (signalDone)
                AllDone.TrySetResult(SliceToTopology);
        }

        /// <summary>
        /// Return true if a task can be safely launched for this slice: every neighbour that builds before it is done.
        /// Neighbours that build after it wait for it, so two neighbours never run together. Caller must hold the write lock.
        /// </summary>
        private bool CanStartSlice(Slice node)
        {
            if (UnprocessedSlices.Contains(node.Key) == false)
                return false;

            int position = BuildOrder[node.Key];
            return node.Edges.Keys.All(key => BuildOrder[key] >= position || CompletedSlices.Contains(key));
        }

        /// <summary>
        /// Claim eligibility under the write lock without starting the task. Returns false if not eligible.
        /// </summary>
        private bool TryClaimSliceUnlocked(ulong slice_id)
        {
            Slice slice = Graph[slice_id];
            if (CanStartSlice(slice) is false)
                return false;

            UnprocessedSlices.Remove(slice_id);
            return true;
        }

        private void StartSliceTask(ulong slice_id)
        {
            Slice slice = Graph[slice_id];
            Task.Run(() =>
            {
                SliceTopology st;
                try
                {
                    st = Graph.GetSliceTopology(slice);
                    OnTopologyComplete(slice, st);
                }
                catch (Exception e)
                {
                    string sectionText = Graph.FormatSectionNumbers(slice);
                    System.Diagnostics.Trace.WriteLine($"Slice {slice.Key} topology initialization failed for {sectionText}. Emitting empty topology.\n{e}");
                    Graph.RecordTopologyFailure(slice.Key, sectionText);
                    OnTopologyComplete(slice, new SliceTopology());
                }
            }, CancellationToken); //The adjacent slices start when this one completes, so after a cancel none of them starts either.
        }

        /// <summary>
        /// Populates the lookup table mapping morph nodes to shapes.  Allows user option to simplify shapes.  Ensures all shapes have matching corresponding verticies if they participate in two or more slices
        /// </summary>
        /// <param name="tolerance"></param>
        public Task<Dictionary<ulong, SliceTopology>> InitializeSliceTopologyAsync(double tolerance = 0)
        {
            List<ulong> slicesToStart = [];
            try
            {
                rwLock.EnterWriteLock();

                foreach (ulong id in UnprocessedSlices.Reverse().ToArray())
                {
                    if (TryClaimSliceUnlocked(id))
                        slicesToStart.Add(id);
                }
            }
            finally
            {
                rwLock.ExitWriteLock();
            }

            foreach (ulong id in slicesToStart)
                StartSliceTask(id);

            if (slicesToStart.Count == 0)
                AllDone.TrySetResult(SliceToTopology);

            return AllDone.Task.WaitAsync(CancellationToken);
        }
    }
}
