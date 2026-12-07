using Viking.AnnotationServiceTypes.Interfaces;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnnotationVizLib
{
    public class NeuronTLPView(string VolumeURL) : TLPView<long>(VolumeURL)
    {
        protected override SortedDictionary<string, string> DefaultAttributes => TLPAttributes.DefaultForAttribute;

        public TLPViewNode CreateTLPNode(NeuronNode node)
        {
            TLPViewNode tlpnode = createNode(node.Key);
            IDictionary<string, string> NodeAttribs = AttributeMapper.AttribsForLabel(node.Structure.Label, TLPAttributes.StandardLabelToNodeTLPAppearance);

            if (NodeAttribs.Count == 0)
            {
                //Add default node properties 
                AttributeMapper.CopyAttributes(TLPAttributes.UnknownTLPNodeAttributes, NodeAttribs);
            }

            if (!NodeAttribs.ContainsKey("viewLabel"))
                NodeAttribs.Add("viewLabel", NeuronTLPView.LabelForNode(node));

            NodeAttribs.Add("StructureURL", ODataLinkBuilder.Structure(this.VolumeURL, node.Key));
            NodeAttribs.Add("ID", string.Format("{0}", node.Key));
            NodeAttribs.Add("Tags", ObjAttribute.AttributesToString(node.Structure.TagsXML, "structure", (long)node.Key));

            foreach (string attrib in node.Attributes.Keys)
            {
                if (!NodeAttribs.ContainsKey(attrib) && !TLPAttributes.AttributesExcludedFromTLP.Contains(attrib))
                {
                    NodeAttribs.Add(attrib, Convert.ToString(node.Attributes[attrib], CultureInfo.InvariantCulture));
                }
            }

            tlpnode.AddStandardizedAttributes(NodeAttribs);

            return tlpnode;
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
                sb.AppendLine("\t" + LinkString(link));
            }

            return sb.ToString();
        }

        public static string LinkString(IStructureLink link) => link.SourceID + " -> " + link.TargetID;

        /// <summary>
        /// Create an edge between two nodes.  Returns null if the nodes do not exist
        /// </summary>
        /// <param name="edge"></param>
        /// <returns></returns>
        public void CreateTLPEdge(NeuronEdge edge)
        {
            TLPViewEdge tlpedge = null;
            TLPViewEdge tlp_reverse_edge = null;
            try
            {
                tlpedge = this.addEdge(edge.SourceNodeKey, edge.TargetNodeKey);
                if (!edge.Directional && !edge.IsLoop)
                {
                    tlp_reverse_edge = this.addEdge(edge.TargetNodeKey, edge.SourceNodeKey);
                }
            }
            catch (KeyNotFoundException)
            {
                Trace.WriteLine(string.Format("Nodes missing for edge {0}", edge.ToString()));
                return;
            }


            /*
            foreach(long sourceID in edge.SourceStructIDs)
            {
                string key = string.Format("Source_{0}", sourceID);
                EdgeAttribs.Add(key, string.Format("http://connectomes.utah.edu/Services/RC1/ConnectomeData.svc/Structures({0}L)", sourceID));
            }

            foreach(long targetID in edge.TargetStructIDs)
            {
                string key = string.Format("Target_{0}", targetID);
                EdgeAttribs.Add(key, string.Format("http://connectomes.utah.edu/Services/RC1/ConnectomeData.svc/Structures({0}L)", targetID));
            }
            */

            IDictionary<string, string> EdgeAttribs = AttributesForEdge(edge);

            tlpedge.AddStandardizedAttributes(EdgeAttribs);
            if (tlp_reverse_edge != null)
            {
                EdgeAttribs["Source"] = edge.TargetNodeKey.ToString();
                EdgeAttribs["Target"] = edge.SourceNodeKey.ToString();
                tlp_reverse_edge.AddStandardizedAttributes(EdgeAttribs);
            }
        }

        private static IDictionary<string, string> AttributesForEdge(NeuronEdge edge)
        {
            IDictionary<string, string> EdgeAttribs = AttributeMapper.AttribsForLabel(edge.SynapseType, TLPAttributes.StandardEdgeSourceLabelToTLPAppearance);

            if (EdgeAttribs.Count == 0)
            {
                //Add default node properties 
                AttributeMapper.CopyAttributes(TLPAttributes.UnknownTLPEdgeAttributes, EdgeAttribs);
            }

            EdgeAttribs.Add("Source", edge.SourceNodeKey.ToString());
            EdgeAttribs.Add("Target", edge.TargetNodeKey.ToString());
            EdgeAttribs.Add("viewLabel", edge.SynapseType);
            EdgeAttribs.Add("edgeType", edge.SynapseType);
            EdgeAttribs.Add("LinkedStructures", LinkedStructures(edge));
            EdgeAttribs.Add("IsLoop", edge.IsLoop.ToString());
            EdgeAttribs.Add("Directional", edge.Directional.ToString());

            foreach (string attrib in edge.Attributes.Keys)
            {
                if (!EdgeAttribs.ContainsKey(attrib) && !TLPAttributes.AttributesExcludedFromTLP.Contains(attrib))
                {
                    EdgeAttribs.Add(attrib, Convert.ToString(edge.Attributes[attrib], CultureInfo.InvariantCulture));
                }
            }

            return EdgeAttribs;
        }

        public static NeuronTLPView ToTLP(NeuronGraph graph, string VolumeURL, bool IncludeUnlabeled = false)
        {
            NeuronTLPView view = new(VolumeURL);

            foreach (NeuronNode node in graph.Nodes.Values)
            {
                view.CreateTLPNode(node);
            }

            foreach (NeuronEdge edge in graph.Edges.Values.Where(e => view.HaveNodesForEdge(e.SourceNodeKey, e.TargetNodeKey)))
            {
                view.CreateTLPEdge(edge);
            }

            return view;
        }
    }
}
