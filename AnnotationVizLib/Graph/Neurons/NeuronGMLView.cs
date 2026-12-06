using Viking.AnnotationServiceTypes.Interfaces;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnnotationVizLib
{
    public class NeuronGMLView(string VolumeURL) : GMLView<long>(VolumeURL)
    {
        public GMLViewNode CreateGMLNode(NeuronNode node)
        {
            GMLViewNode GMLnode = createNode(node.Key);
            IDictionary<string, string> NodeAttribs = new Dictionary<string, string>
            {
                { "Label", NeuronGMLView.LabelForNode(node) },

                { "StructureURL", ODataLinkBuilder.Structure(this.VolumeURL, node.Key) }
            };
            CopySpatialAttributes(node.Attributes, NodeSpatialAttributes, NodeAttribs);

            GMLnode.AddStandardizedAttributes(NodeAttribs);

            return GMLnode;
        }

        public static string LabelForNode(NeuronNode node)
        {
            if (node.Structure.Label != null && node.Structure.Label.Length > 0)
                return node.Structure.Label + "\n" + node.Key.ToString();

            return node.Key.ToString();
        }

        public static string LinkedStructures(NeuronEdge edge)
        {
            StringBuilder sb = new();
            //sb.Append(edge.SynapseType);
            foreach (IStructureLink link in edge.Links)
            {
                sb.Append("\t" + LinkString(link));
            }

            return sb.ToString();
        }

        public static string LinkString(IStructureLink link) => link.SourceID + " -> " + link.TargetID;

        /// <summary>
        /// Create an edge between two nodes.  Returns null if the nodes do not exist
        /// </summary>
        /// <param name="edge"></param>
        /// <returns></returns>
        public void CreateGMLEdge(NeuronEdge edge)
        {
            GMLViewEdge GMLedge = null;
            GMLViewEdge GMLReverseEdge = null;
            try
            {
                GMLedge = this.addEdge(edge.SourceNodeKey, edge.TargetNodeKey);
                if (!edge.Directional && !edge.IsLoop)
                {
                    GMLReverseEdge = this.addEdge(edge.TargetNodeKey, edge.SourceNodeKey);
                }
            }
            catch (KeyNotFoundException)
            {
                Trace.WriteLine(string.Format("Nodes missing for edge {0}", edge.ToString()));
                return;
            }

            IDictionary<string, string> EdgeAttribs = AttributesForEdge(edge);
            GMLedge.AddStandardizedAttributes(EdgeAttribs);

            GMLReverseEdge?.AddStandardizedAttributes(EdgeAttribs);

            return;
        }

        protected static IDictionary<string, string> AttributesForEdge(NeuronEdge edge)
        {
            Dictionary<string, string> EdgeAttribs = new()
            {
                { "edgeType", edge.SynapseType },
                { "Directional", (edge.Directional).ToString() }
            };
            CopySpatialAttributes(edge.Attributes, EdgeSpatialAttributes, EdgeAttribs);
            return EdgeAttribs;
        }

        /// <summary>Spatial measurements a node carries when its structure has a spatial cache row.</summary>
        private static readonly string[] NodeSpatialAttributes = ["Area", "Volume", "MaxDimension", "MinZ", "MaxZ"];

        /// <summary>Spatial measurements an edge carries when every linked child structure has a spatial cache row.</summary>
        private static readonly string[] EdgeSpatialAttributes = ["TotalSourceArea", "TotalTargetArea", "MinZ", "MaxZ"];

        /// <summary>
        /// Copies the <paramref name="names"/> present in <paramref name="source"/> as invariant-culture text. An absent
        /// value gets no data element, which GraphML reads as unknown (the keys declare no default).
        /// </summary>
        private static void CopySpatialAttributes(IDictionary<string, object> source, string[] names, IDictionary<string, string> target)
        {
            foreach (string name in names)
            {
                if (source.TryGetValue(name, out object value))
                    target[name] = System.Convert.ToString(value, CultureInfo.InvariantCulture);
            }
        }

        public static NeuronGMLView ToGML(NeuronGraph graph, string VolumeURL, bool IncludeUnlabeled = false)
        {
            NeuronGMLView view = new(VolumeURL);

            foreach (NeuronNode node in graph.Nodes.Values)
            {
                view.CreateGMLNode(node);
            }

            foreach (NeuronEdge edge in graph.Edges.Values.Where(e => view.HaveNodesForEdge(e.SourceNodeKey, e.TargetNodeKey)))
            {
                view.CreateGMLEdge(edge);
            }

            return view;
        }
    }
}
