using BenchmarkDotNet.Attributes;
using GraphLib;
using System.Collections.Generic;

namespace VikingBenchmarks
{
    /// <summary>
    /// Benchmarks <see cref="Node{KEY, EDGETYPE}"/>'s per-partner edge index, filing every edge of one node and then
    /// removing them all, as a graph build and teardown does, against the bodies that probed the
    /// <see cref="SortedDictionary{TKey, TValue}"/> with <c>ContainsKey</c> before reading it. Shapes:
    /// <see cref="Partners"/> 2 with one edge each is a morphology or medial-axis vertex; 200 partners with three edges
    /// each (undirected, and directed both ways) is a neuron hub with several links to the same partner.
    /// </summary>
    [MemoryDiagnoser]
    public class NodeEdgeIndexBenchmarks
    {
        private const long NodeKey = 0;

        private Edge<long>[] _edges = null!;
        private Node<long, Edge<long>> _node = null!;
        private SortedDictionary<long, SortedSet<Edge<long>>> _oldIndex = null!;

        [Params(2, 200)]
        public int Partners { get; set; }

        [Params(1, 3)]
        public int EdgesPerPartner { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            List<Edge<long>> edges = [];
            for (long p = 1; p <= Partners; p++)
            {
                edges.Add(new Edge<long>(NodeKey, p, false));
                if (EdgesPerPartner > 1)
                    edges.Add(new Edge<long>(NodeKey, p, true));
                if (EdgesPerPartner > 2)
                    edges.Add(new Edge<long>(p, NodeKey, true));
            }

            _edges = [.. edges];
            _node = new Node<long, Edge<long>>(NodeKey);
            _oldIndex = [];
        }

        [Benchmark(Baseline = true)]
        public int IndexThenRemove_ContainsKey()
        {
            foreach (Edge<long> e in _edges)
                ContainsKeyAddEdge(_oldIndex, e);
            int filed = _oldIndex.Count;
            foreach (Edge<long> e in _edges)
                ContainsKeyRemoveEdge(_oldIndex, e);
            return filed;
        }

        [Benchmark]
        public int IndexThenRemove()
        {
            foreach (Edge<long> e in _edges)
                _node.AddEdge(e);
            int filed = _node.Edges.Count;
            foreach (Edge<long> e in _edges)
                _node.RemoveEdge(e);
            return filed;
        }

        private static long PartnerKey(Edge<long> link) =>
            link.IsLoop || link.SourceNodeKey.CompareTo(NodeKey) != 0 ? link.SourceNodeKey : link.TargetNodeKey;

        /// <summary>
        /// The body of <c>Node.AddEdge</c> before this benchmark was added. Baseline only; do not change it to track
        /// the production method.
        /// </summary>
        private static void ContainsKeyAddEdge(SortedDictionary<long, SortedSet<Edge<long>>> index, Edge<long> link)
        {
            long partnerKey = PartnerKey(link);

            SortedSet<Edge<long>> edgeList = null;
            if (index.ContainsKey(partnerKey))
            {
                edgeList = index[partnerKey];
            }
            else
            {
                edgeList = [];
                index[partnerKey] = edgeList;
            }

            edgeList.Add(link);
        }

        /// <summary>
        /// The body of <c>Node.RemoveEdge(EDGETYPE)</c> before this benchmark was added. Baseline only; do not change
        /// it to track the production method.
        /// </summary>
        private static void ContainsKeyRemoveEdge(SortedDictionary<long, SortedSet<Edge<long>>> index, Edge<long> link)
        {
            long partnerKey = PartnerKey(link);

            SortedSet<Edge<long>> edgeList = null;
            if (index.ContainsKey(partnerKey))
            {
                edgeList = index[partnerKey];
                edgeList.Remove(link);

                if (edgeList.Count == 0)
                    index.Remove(partnerKey);
            }
        }
    }
}
