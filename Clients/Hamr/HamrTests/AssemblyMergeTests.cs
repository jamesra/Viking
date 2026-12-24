using AnnotationVizLib;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace HamrTests
{
    /// <summary>
    /// Merging the slices of a structure as they finish, in any order and on any thread.
    /// </summary>
    [TestClass]
    public class AssemblyMergeTests
    {
        /// <summary>
        /// Two slices that finish at the same instant must still be merged by one of them; when both missed the other,
        /// the run waited forever.  Each round starts both threads together on a new two-slice plan.
        /// </summary>
        [TestMethod]
        [Timeout(120000)]
        public void SlicesFinishingTogetherAlwaysMerge()
        {
            //Without the fence about 1 plan in 100 was lost (119,814 of 13.8 million, 2026-12-23), so this many
            //plans would lose hundreds.
            const int PlanCount = 50_000;

            MeshAssemblyPlanner[] plans = [.. Enumerable.Range(0, PlanCount).Select(_ => TwoSlicePlan())];
            int[] arrived = new int[PlanCount];

            void Finish(ulong sliceKey)
            {
                for (int i = 0; i < PlanCount; i++)
                {
                    AssemblyPlannerLeaf leaf = plans[i].Slices[sliceKey];
                    CompositeMeshModel model = new();

                    Interlocked.Increment(ref arrived[i]);
                    while (Volatile.Read(ref arrived[i]) < 2)
                        Thread.SpinWait(1);

                    leaf.MeshModel = model;
                    plans[i].CheckForMerge(leaf.Parent);
                }
            }

            Thread other = new(() => Finish(1)) { IsBackground = true };
            other.Start();
            Finish(0);
            other.Join();

            Assert.AreEqual(0, plans.Count(p => p.AssembledTask.IsCompleted == false), "Plans whose two slices finished without a merge.");
        }

        /// <summary>
        /// Structures are planned in parallel, and a plan looks its branches up by key.
        /// </summary>
        [TestMethod]
        public void BranchKeysAreUniqueAcrossThreads()
        {
            //Enough for the threads to overlap: with an unprotected counter only about 51,000 of these keys were distinct.
            const int BranchCount = 200_000;
            ulong[] keys = new ulong[BranchCount];

            Parallel.For(0, BranchCount, i => keys[i] = new AssemblyPlannerBranch(null, null).Key);

            Assert.AreEqual(BranchCount, keys.Distinct().Count());
        }

        /// <summary>
        /// Structures with equally many annotations are listed by ID, whatever order they were loaded in.
        /// </summary>
        [TestMethod]
        public void StructuresOfEqualSizeAreListedById()
        {
            //These IDs share a bucket of the dictionary that holds the structures (31 buckets to start with), so it
            //lists them in an order that depends on the order they were added.
            ulong[] ids = [1, 32, 63];
            foreach (ulong[] loadOrder in new[] { ids, [.. ids.Reverse()] })
            {
                MorphologyGraph root = new(0, null);
                foreach (ulong id in loadOrder)
                    root.AddSubgraph(StopTests.Process(1, id));

                CollectionAssert.AreEqual(ids, MeshBatch.CollectStructures(root).Select(w => w.Graph.StructureID).ToArray());
            }
        }

        static MeshAssemblyPlanner TwoSlicePlan()
        {
            AssemblyPlannerLeaf left = new(0), right = new(1);
            AssemblyPlannerBranch root = new(left, right);
            left.Parent = root;
            right.Parent = root;

            return new MeshAssemblyPlanner(
                root,
                new Dictionary<ulong, IAssemblyPlannerNode> { [0] = left, [1] = right, [root.Key] = root },
                new SortedList<ulong, AssemblyPlannerLeaf> { [0] = left, [1] = right });
        }
    }
}
