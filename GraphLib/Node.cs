using System;
using System.Collections.Generic;
using System.Runtime.Serialization;

namespace GraphLib
{
    [Serializable]
    public class Node<KEY, EDGETYPE>(KEY k) : IComparer<Node<KEY, EDGETYPE>>, IComparable<Node<KEY, EDGETYPE>>, IEquatable<Node<KEY, EDGETYPE>>, ISerializable
        where KEY : IComparable<KEY>, IEquatable<KEY>
        where EDGETYPE : Edge<KEY>
    {
        public readonly KEY Key = k;

        /// <summary>
        /// Keys are the ID of the other node in the edge, or our iD if it is a circular reference
        /// </summary>
        private readonly SortedDictionary<KEY, SortedSet<EDGETYPE>> _Edges = [];

        public IReadOnlyDictionary<KEY, SortedSet<EDGETYPE>> Edges => _Edges;

        /// <summary>
        /// A collection of additional attributes that have been added to the node
        /// </summary>
        public readonly Dictionary<string, object> Attributes = [];

        public void GetObjectData(SerializationInfo info, StreamingContext context) => info.AddValue("Key", Key, typeof(KEY));

        /// <summary>
        /// Returns the <see cref="_Edges"/> key that <paramref name="Link"/> is filed under on this node:
        /// the other endpoint, or the shared endpoint key when the edge is a loop.
        /// </summary>
        private KEY ResolvePartnerKey(EDGETYPE Link) =>
            Link.IsLoop || Link.SourceNodeKey.CompareTo(this.Key) != 0 ? Link.SourceNodeKey : Link.TargetNodeKey;

        /// <summary>
        /// Files <paramref name="Link"/> under its partner key, creating the partner's set on first use.
        /// Called by <see cref="Graph{KEY, NODETYPE, EDGETYPE}"/> for both endpoints, so a loop edge arrives twice
        /// and the set ignores the second add.
        /// </summary>
        internal void AddEdge(EDGETYPE Link)
        {
            KEY PartnerKey = ResolvePartnerKey(Link);

            if (!_Edges.TryGetValue(PartnerKey, out SortedSet<EDGETYPE> edgeList))
            {
                edgeList = [];
                _Edges[PartnerKey] = edgeList;
            }

            edgeList.Add(Link);
        }

        /// <summary>
        /// Removes <paramref name="Link"/> from its partner's set and drops the partner key with its last edge,
        /// so <see cref="Edges"/> never holds an empty set. An edge that is not filed here is ignored.
        /// </summary>
        internal void RemoveEdge(EDGETYPE Link)
        {
            KEY PartnerKey = ResolvePartnerKey(Link);

            if (_Edges.TryGetValue(PartnerKey, out SortedSet<EDGETYPE> edgeList))
            {
                edgeList.Remove(Link);

                if (edgeList.Count == 0)
                    _Edges.Remove(PartnerKey);
            }
        }

        public int Compare(Node<KEY, EDGETYPE> x, Node<KEY, EDGETYPE> y) => this.CompareTo(y);

        public int CompareTo(Node<KEY, EDGETYPE> other) => this.Key.CompareTo(other.Key);

        public override bool Equals(object other)
        {
            if (other as Node<KEY, EDGETYPE> != null)
            {
                return this.Key.Equals(((Node<KEY, EDGETYPE>)other).Key);
            }
            return base.Equals(other);
        }

        public bool Equals(Node<KEY, EDGETYPE> other)
        {
            if (object.ReferenceEquals(this, other))
                return true;

            if (other is null)
                return false;

            return this.Key.Equals(other.Key);
        }

        public override int GetHashCode() => this.Key.GetHashCode();


        public static bool operator ==(Node<KEY, EDGETYPE> A, Node<KEY, EDGETYPE> B)
        {
            if (System.Object.ReferenceEquals(A, B))
            {
                return true;
            }

            if (A is not null)
                return A.Equals(B);

            return false;
        }

        public static bool operator !=(Node<KEY, EDGETYPE> A, Node<KEY, EDGETYPE> B)
        {
            if (System.Object.ReferenceEquals(A, B))
            {
                return false;
            }

            if (A is not null)
                return !A.Equals(B);

            return true;
        }

    }
}
