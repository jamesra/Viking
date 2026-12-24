using AnnotationVizLib;
using MorphologyMesh;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Hamr.Core
{
    /// <summary>
    /// Why a slice ended up in <see cref="MeshAssemblyPlanner.FailedSlicesForRepro"/>.  The cases need
    /// different fixes, so they must not be lumped together as "dropped" on the HUD.
    /// </summary>
    public enum SliceFailureKind
    {
        /// <summary>SliceGraph could not build the topology; the slice never reached face generation.</summary>
        Topology,

        /// <summary>GenerateFaces threw; the slice produced no geometry.</summary>
        FaceGenerationException,

        /// <summary>A mesh exists but the manifold report rejects it (holes, non-manifold, winding).</summary>
        InvalidSurface,

        /// <summary>
        /// LocationLinked cross-band annotations have no spanning face.  May coexist with a valid manifold
        /// report when virtual overlap declined or tiling left a silent gap.
        /// </summary>
        UntiledLinkedPair,
    }

    /// <summary>
    /// One slice that failed to mesh, named by its LocationIDs for BajajTest repro.
    /// </summary>
    public readonly struct FailedSliceReproRecord(ulong structureId, ulong[] locationIds, SliceFailureKind kind, string reason)
    {
        public ulong StructureId { get; } = structureId;
        public ulong[] LocationIds { get; } = locationIds ?? [];
        public SliceFailureKind Kind { get; } = kind;
        public string Reason { get; } = reason ?? "";

        /// <summary>Space-separated LocationIDs suitable for <c>--repro-locations</c>.</summary>
        public string LocationIdsLine => string.Join(' ', LocationIds);
    }

    /// <summary>
    /// This is a binary treeWithUniqueValues where leaves represent meshes.  Branches represent meshes that should be merged when both leaves have finished mesh generation.  Nodes are merged until only a single root leaf node exists with the final mesh
    /// </summary>
    public class MeshAssemblyPlanner
    {
        public readonly IAssemblyPlannerNode Root;

        /// <summary>
        /// Allows mapping a slice key to the original leaf node
        /// </summary>
        public readonly SortedList<ulong, AssemblyPlannerLeaf> Slices;

        /// <summary>
        /// Allows mapping a node key (including slice id or branch id) to the original leaf node
        /// </summary>
        private readonly Dictionary<ulong, IAssemblyPlannerNode> Nodes;

        /// <summary>
        /// Set when the entire assembly plan has completed
        /// </summary>
        public System.Threading.ManualResetEventSlim MeshAssembledEvent = new();

        /// <summary>
        /// Creates the model each completed leaf slice is added to.  The default is a plain
        /// <see cref="CompositeMeshModel"/>; a UI supplies a subclass that also keeps a GPU model (with the
        /// structure colour baked in) up to date as slices merge.
        /// </summary>
        public Func<CompositeMeshModel> ModelFactory { get; set; } = static () => new CompositeMeshModel();

        /// <summary>
        /// Slices that produced no usable mesh (topology or face-generation failure), keyed by slice id.
        /// BajajMultiTest logs these as a BajajTest <c>--repro-locations-file</c>.
        /// </summary>
        public ConcurrentDictionary<ulong, FailedSliceReproRecord> FailedSlicesForRepro { get; } = new();

        /// <summary>
        /// Raised on the completing worker thread as soon as a slice is added to <see cref="FailedSlicesForRepro"/>,
        /// so the failure can be logged while the run is still going rather than only after it ends.
        /// </summary>
        public event Action<FailedSliceReproRecord> FailedSliceRecorded;

        /// <summary>
        /// Raised when a completed mesh has LocationLinked pairs with no spanning faces, so the incomplete
        /// overlay can tint only those contours magenta.
        /// </summary>
        public event Action<ulong, BajajGeneratorMesh> UntiledLinkedOverlay;

        /// <summary>Source morphology grouping; used when recording failed-slice location IDs.</summary>
        public SliceGraph SliceGraph { get; private set; }

        /// <summary>
        /// Merges run on the completing slice's worker (or any thread that calls <see cref="OnMeshCompleted"/>).
        /// Each branch is claimed with <see cref="Interlocked.CompareExchange(ref int, int, int)"/> so sibling
        /// subtrees can merge concurrently; a single channel consumer used to serialize every merge on a large cell.
        /// </summary>
        readonly TaskCompletionSource _assembledTcs =
            new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Completes when the root composite has been finalized (or the plan had nothing to assemble).</summary>
        public Task AssembledTask => _assembledTcs.Task;

        long _lastLeafCompletedTimestamp;

        public delegate void OnNodeMeshCompletedDelegate(IAssemblyPlannerNode node, bool success, MeshManifoldReport? report);

        /// <summary>
        /// Called when a node in the assembly plan either completes mesh generation or knows an error occurred and it will not be generating a mesh
        /// </summary>
        public event OnNodeMeshCompletedDelegate OnNodeCompleted;

        public delegate void OnPlanCompletedDelegate(MeshAssemblyPlanner plan);

        /// <summary>
        /// Called when a node in the assembly plan either completes mesh generation or knows an error occurred and it will not be generating a mesh
        /// </summary>
        public event OnPlanCompletedDelegate OnPlanCompleted;

        /// <summary>
        /// Build the merge tree.  Leaves are ordered by the mean Z of the slice's morphology nodes so neighbouring
        /// slices merge first.  This reads the morphology graph rather than the slice topology so the plan can be
        /// created before <see cref="SliceGraph.InitializeTopologyAsync"/> finishes; asking for a topology at that
        /// point would compute one outside the initializer that keeps shape mutation serialized.
        /// </summary>
        public static MeshAssemblyPlanner Create(SliceGraph sliceGraph)
        {
            using var _phase = MeshPhaseTimings.Measure(MeshPhase.AssemblyPlanCreate, sliceGraph.Nodes.Count);

            MorphologyGraph morphology = sliceGraph.Morphology;
            AssemblyPlannerLeaf[] firstLayer = [.. sliceGraph.Nodes.Values.OrderBy(slice =>
            {
                if (slice.AllNodes.Count == 0)
                    return -1;
                return Math.Round(slice.AllNodes.Average(id => morphology[id].Z));
            }).ThenBy(slice => slice.Key).Select(slice => new AssemblyPlannerLeaf(slice.Key))];

            Dictionary<ulong, IAssemblyPlannerNode> Nodes = new(sliceGraph.Nodes.Count * 2);
            SortedList<ulong, AssemblyPlannerLeaf> Slices = new(firstLayer.Length);
            foreach (var leaf in firstLayer)
            {
                Slices.Add(leaf.Key, leaf);
                Nodes.Add(leaf.Key, leaf);
            }

            IAssemblyPlannerNode[] currentLayer = firstLayer;
            //This isn't a true binary treeWithUniqueValues because branches do not have values.  We build our treeWithUniqueValues from the bottom up. This 
            //always generates a balances treeWithUniqueValues.
            while (currentLayer.Length > 1)
            {
                currentLayer = BuildLayer(currentLayer);

                foreach (var item in currentLayer)
                {
                    //The last node can be a carryover, so use index instead of add to prevent errors
                    Nodes[item.Key] = item;
                }
            }

            return new MeshAssemblyPlanner(currentLayer[0], Nodes, Slices)
            {
                SliceGraph = sliceGraph
            };
        }

        internal MeshAssemblyPlanner(IAssemblyPlannerNode root, Dictionary<ulong, IAssemblyPlannerNode> nodes, SortedList<ulong, AssemblyPlannerLeaf> slices)
        {
            Root = root;
            Nodes = nodes;
            Slices = slices;
        }


        /// <summary>
        /// Given a list of nodes, build branch nodes that connect each odd and even node.  Then append a remainder node to the list.
        /// This returns a list of size N / 2 (rounded up).  This call is repeated until a single root node is returned.
        /// </summary>
        /// <param name="nodes"></param>
        /// <returns></returns>
        private static IAssemblyPlannerNode[] BuildLayer(IAssemblyPlannerNode[] nodes)
        {
            if (nodes.Length < 2)
                return nodes;

            IAssemblyPlannerNode[] layer = new IAssemblyPlannerNode[(nodes.Length / 2) + (nodes.Length % 2)];

            for (int iLayer = 0; iLayer < layer.Length; iLayer++)
            {
                int iChild = iLayer * 2;
                IAssemblyPlannerNode newNode;
                if (iChild + 1 >= nodes.Length)
                {
                    //Add a leaf node to the end of the layer
                    newNode = nodes[iChild];
                }
                else
                {
                    AssemblyPlannerBranch branch = new(nodes[iChild], nodes[iChild + 1]);
                    nodes[iChild].Parent = branch;
                    nodes[iChild + 1].Parent = branch;
                    newNode = branch;
                }

                layer[iLayer] = newNode;
            }

            return layer;
        }

        public IAssemblyPlannerNode this[ulong id] => Nodes[id];

        /// <summary>
        /// Called when a mesh is completed.  Generates a model and attempts to merge that model up the treeWithUniqueValues.
        /// Thread safe
        /// </summary>
        /// <param name="mesh"></param>
        public void OnMeshCompleted(Slice slice, BajajGeneratorMesh mesh, bool Success)
        {
            AssemblyPlannerLeaf leaf = this.Slices[slice.Key];

            //A null mesh means the slice produced no geometry.  The leaf still has to complete, otherwise its
            //branch never merges and the assembly never reaches the root.
            if (mesh is null || Success == false)
            {
                SliceFailureKind kind;
                string reason;
                if (mesh is null)
                {
                    //BajajMeshGenerator reports both an invalid topology and a face-generation exception as a null
                    //mesh; the slice graph knows which slices never had a topology.
                    bool topologyFailed = SliceGraph?.FailedTopologySlices.ContainsKey(slice.Key) == true;
                    kind = topologyFailed ? SliceFailureKind.Topology : SliceFailureKind.FaceGenerationException;
                    string error = null;
                    if (!topologyFailed)
                        SliceGraph?.FaceGenerationErrors.TryGetValue(slice.Key, out error);
                    reason = topologyFailed
                        ? "topology initialisation failed"
                        : error ?? "face generation threw (see trace)";
                }
                else if (mesh.HasUntiledLinkedPairs)
                {
                    kind = SliceFailureKind.UntiledLinkedPair;
                    reason = mesh.GenerationErrors.Count == 0
                        ? mesh.ManifoldReport.ToString()
                        : string.Join("\n", mesh.GenerationErrors);
                    if (mesh.ManifoldReport.IsValidSliceSurface == false)
                        reason = $"{reason}\n{mesh.ManifoldReport}";
                }
                else
                {
                    kind = SliceFailureKind.InvalidSurface;
                    reason = mesh.GenerationErrors.Count == 0
                        ? mesh.ManifoldReport.ToString()
                        : $"{mesh.ManifoldReport}\n{string.Join("\n", mesh.GenerationErrors)}";
                }

                if (BajajMeshGenerator.VerboseLogging)
                    Trace.WriteLine($"Slice {slice.Key} merged without a complete mesh ({kind}): {reason}.");

                FailedSliceReproRecord record = new(
                    SliceGraph?.Morphology?.StructureID ?? 0,
                    [.. slice.AllNodes],
                    kind,
                    reason);
                FailedSlicesForRepro[slice.Key] = record;
                FailedSliceRecorded?.Invoke(record);
            }

            leaf.OnMeshCompletion(mesh, ModelFactory);

            //Tint before OnNodeCompleted so that path does not blanket-recolor the rebuilt magenta contours.
            if (mesh is not null && mesh.HasUntiledLinkedPairs)
                UntiledLinkedOverlay?.Invoke(slice.Key, mesh);

            OnNodeCompleted?.Invoke(leaf, Success, mesh?.ManifoldReport);

            if (MeshPhaseTimings.Enabled)
                Interlocked.Exchange(ref _lastLeafCompletedTimestamp, Stopwatch.GetTimestamp());

            if (leaf.Parent != null)
                CheckForMerge(leaf.Parent);
            else if (leaf == Root)
                FinalizeRootComposite();
        }

        /// <summary>
        /// Stop waiting for assembly when this plan is superseded by a newer GenerateMesh run.
        /// </summary>
        public void Abandon()
        {
            _assembledTcs.TrySetResult();
        }

        private int _rootFinalized;

        /// <summary>
        /// Run composite-level winding fix once the full structure mesh is assembled at the root, and only once.
        ///
        /// Root.MeshComplete latches, so every thread whose CheckForMerge walk subsequently reaches the root sees
        /// it set.  Without this guard the slices that finish last all re-run the winding pass over the same
        /// composite; the second pass tries to reverse faces the first has already removed and re-added, tripping
        /// the face/edge consistency assert in Edge.RemoveFace.
        ///
        /// MeshAssembledEvent is signalled here rather than at the call sites so it cannot be set by a thread that
        /// skipped the guard while the winding pass is still running - consumers treat the event as "the composite
        /// is final" and export from it directly.
        /// </summary>
        private void FinalizeRootComposite()
        {
            if (Interlocked.Exchange(ref _rootFinalized, 1) != 0)
                return;

            try
            {
                Root?.MeshModel?.EnsureCompositeWinding();
            }
            catch (Exception ex)
            {
                //A degenerate face can make the winding pass throw.  The composite is still the assembled mesh;
                //leaving AssembledTask incomplete here would hang GenerateMesh (and a -q run) forever.
                Trace.WriteLine($"Composite winding pass failed for structure {SliceGraph?.Morphology?.StructureID}; publishing the composite as assembled: {ex}");
            }
            finally
            {
                long lastLeaf = Interlocked.Read(ref _lastLeafCompletedTimestamp);
                if (lastLeaf != 0)
                    MeshPhaseTimings.AddRawTicks(MeshPhase.MergeTail, Stopwatch.GetTimestamp() - lastLeaf);

                MeshAssembledEvent.Set();
                _assembledTcs.TrySetResult();
            }
        }

        /// <summary>
        /// Walk from <paramref name="node"/> toward the root. Claim each ready branch with
        /// <see cref="Interlocked.CompareExchange(ref int, int, int)"/> and merge under a plain lock.
        /// Non-ready ancestors stop the walk (nothing above can merge until this node has a mesh).
        /// </summary>
        public void CheckForMerge(AssemblyPlannerBranch node)
        {
            AssemblyPlannerBranch current = node;
            while (current != null)
            {
                AssemblyPlannerBranch next = current.Parent;

                //This thread has just published one child's mesh and is about to read the other's.  Without a full
                //fence the processor may do the read first, so two children finishing together each miss the other,
                //nobody merges the branch and the assembly never completes.
                Interlocked.MemoryBarrier();

                if (current.CanMergeChildren &&
                    Interlocked.CompareExchange(ref current._mergeClaimed, 1, 0) == 0)
                {
                    lock (current._mergeGate)
                    {
                        if (current.Left?.MeshModel != null && current.Right?.MeshModel != null)
                        {
                            current.Left.MeshModel.Merge(current.Right.MeshModel);
                            current.MeshModel = current.Left.MeshModel;
                            current.Left.MeshModel = null;
                            current.Right.MeshModel = null;
                            OnNodeCompleted?.Invoke(current, true, null);
                        }
                    }
                }

                if (!current.MeshComplete)
                    break;

                if (current == Root)
                {
                    FinalizeRootComposite();
                    break;
                }

                current = next;
            }
        }
    }

    public interface IAssemblyPlannerNode
    {
        /// <summary>
        /// A leaf's key matches the slice graph's node key
        /// A branch's key is a generated value starting at max value and decrementing for each branch created
        /// </summary>
        ulong Key { get; }
        int Depth { get; }

        bool IsLeaf { get; }


        /// <summary>
        /// True when this node has a mesh ready to merge with its sibling.  Only leaves with meshes return true.
        /// </summary>
        bool CanMerge { get; }

        /// <summary>
        /// True when this node has or has had a mesh and implies it and all children have or have had a mesh.  The merge is complete below this node.
        /// </summary>
        bool MeshComplete { get; }

        /// <summary>
        /// Parent node in the treeWithUniqueValues, null if the root node
        /// </summary>
        AssemblyPlannerBranch Parent { get; set; }

        /// <summary>
        /// When this mesh is not null we are ready to merge.
        /// </summary>
        CompositeMeshModel MeshModel { get; set; }
    }

    public interface IAssemblyPlannerBranch : IAssemblyPlannerNode
    {
        IAssemblyPlannerNode Left { get; set; }
        IAssemblyPlannerNode Right { get; set; }
    }

    public abstract class AssemblyPlannerNode : IAssemblyPlannerNode
    {
        private CompositeMeshModel _MeshModel = null;

        /// <summary>
        /// This mesh is only set once.  Setting it flips MeshComplete to true, even if it is set to null. 
        /// This tracks whether the node has finished its role in assembling the full mesh even if we later
        /// free memory by setting MeshModel to null.
        /// </summary>
        public CompositeMeshModel MeshModel
        {
            get => _MeshModel;
            set
            {
                _MeshModel = value;
                MeshComplete = true;
            }
        }

        public bool CanMerge => this.MeshModel != null;

        /// <summary>
        /// True when this node has or has had a mesh and implies it and all children have or have had a mesh.  The merge is complete below this node.
        /// </summary>
        public bool MeshComplete { get; private set; } = false;

        public abstract bool IsLeaf { get; }

        public abstract int Depth { get; }

        public abstract ulong Key { get; }


        /// <summary>
        /// Parent node in the treeWithUniqueValues, null if the root node
        /// </summary>
        public AssemblyPlannerBranch Parent { get; set; }

        public override bool Equals(object obj)
        {
            if (obj as IAssemblyPlannerNode is null)
                return false;

            IAssemblyPlannerNode other = (IAssemblyPlannerNode)obj;
            return other.Key == this.Key;
        }

        public override int GetHashCode() => this.Key.GetHashCode();
    }

    public class AssemblyPlannerBranch : AssemblyPlannerNode, IAssemblyPlannerBranch
    {
        /// <summary>0 = unclaimed; 1 = a merge consumer has claimed this branch.</summary>
        internal int _mergeClaimed;

        /// <summary>Serializes the merge body after a successful claim.</summary>
        internal readonly object _mergeGate = new();

        /// <summary>
        /// A branch key is a generated value that begins at maxint and decrements for each branch created
        /// </summary>
        public override ulong Key { get; }

        public override int Depth => Math.Max(Left.Depth + 1, Right.Depth + 1);

        public override bool IsLeaf => false;

        /// <summary>
        /// True if both children are ready to merge
        /// </summary>
        public bool CanMergeChildren
        {
            get
            {
                if (Left != null && Right != null)
                    return Left.CanMerge && Right.CanMerge;
                else if (Left is null && Right != null)
                    return Right.CanMerge;
                else if (Left != null && Right is null)
                    return Left.CanMerge;
                else
                {
                    throw new ArgumentException("Branch node has no children");
                }
            }
        }

        readonly IAssemblyPlannerNode[] Children = new IAssemblyPlannerNode[2];


        public IAssemblyPlannerNode Left
        {
            get => Children[0]; set => Children[0] = value;
        }
        public IAssemblyPlannerNode Right
        {
            get => Children[1]; set => Children[1] = value;
        }

        static ulong NextKey = ulong.MaxValue;

        public AssemblyPlannerBranch(AssemblyPlannerBranch parent = null)
        {
            this.Parent = parent;
            this.Key = Interlocked.Decrement(ref NextKey); //Structures plan in parallel and share this counter.
        }

        public AssemblyPlannerBranch(IAssemblyPlannerNode left = null, IAssemblyPlannerNode right = null, AssemblyPlannerBranch parent = null) : this(parent)
        {
            this.Left = left;
            this.Right = right;
        }

        public override string ToString() => string.Format("Branch: {2}{0}{3} Parent: {1}", Key, Parent is null ? "NULL" : Parent.Key.ToString(), this.MeshModel != null ? "*" : "", this.MeshComplete ? "F" : "");
    }


    public class AssemblyPlannerLeaf : AssemblyPlannerNode
    {
        /// <summary>
        /// A leaf's key matches the Slice Graph nodes (Slice object) key
        /// </summary>
        public override ulong Key { get; }

        public override int Depth => 0;

        public override bool IsLeaf { get; } = true;

        public AssemblyPlannerLeaf(ulong sliceKey, AssemblyPlannerBranch parent = null)
        {
            this.Key = sliceKey;
            this.Parent = parent;
        }

        /// <summary>
        /// Call to add a final mesh to the leaf and allow it to merge.  Passing null indicates the mesh could not be generated
        /// but the leaf should still merge.
        /// </summary>
        /// <param name="completedMesh"></param>
        /// <param name="modelFactory">Creates the leaf's model; a UI's factory bakes the structure colour in.</param>
        public void OnMeshCompletion(BajajGeneratorMesh completedMesh, Func<CompositeMeshModel> modelFactory)
        {
            // Vertices are stored in volume coordinates; model transform stays at origin.
            CompositeMeshModel model = modelFactory();
            if (completedMesh is null)
            {
                this.MeshModel = model;
                return;
            }

            model.AddSlice(completedMesh);
            this.MeshModel = model;
            return;
        }

        public override string ToString() => string.Format("Leaf: {2}{0}{3} Parent: {1}", Key, Parent is null ? "NULL" : Parent.Key.ToString(), this.MeshModel != null ? "*" : "", this.MeshComplete ? "F" : "");
    }
}
