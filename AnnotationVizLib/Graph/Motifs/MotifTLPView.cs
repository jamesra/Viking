using Viking.AnnotationServiceTypes.Interfaces;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace AnnotationVizLib
{
    public class MotifTLPView : TLPView<string>
    {


        protected override SortedDictionary<string, string> DefaultAttributes => TLPAttributes.DefaultForAttribute;

        protected MotifTLPView(MotifGraph graph, string VolumeURL) : base(VolumeURL)
        {
        }

        public TLPViewNode CreateTLPNode(MotifNode node)
        {
            TLPViewNode tlpnode = createNode(node.Key);
            IDictionary<string, string> NodeAttribs = AttributeMapper.AttribsForLabel(node.Key, TLPAttributes.StandardLabelToNodeTLPAppearance);
            if (!NodeAttribs.ContainsKey("viewLabel"))
                NodeAttribs.Add("viewLabel", node.Key);

            NodeAttribs.Add("StructureIDs", MotifTLPView.SourceStructures(node));
            NodeAttribs.Add("NumberOfCells", node.Structures.Count.ToString());
            NodeAttribs.Add("InputTypeCount", node.InputEdgesCount.ToString());
            NodeAttribs.Add("OutputTypeCount", node.OutputEdgesCount.ToString());
            NodeAttribs.Add("BidirectionalTypeCount", node.BidirectionalEdgesCount.ToString());

            if (VolumeURL != null)
                NodeAttribs.Add("StructureURL", StructureLabelUrl(node));

            if (VolumeURL != null)
                NodeAttribs.Add("MorphologyURL", MorphologyUrl(node));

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

        public TLPViewEdge CreateTLPEdge(MotifGraph graph, MotifEdge edge)
        {
            TLPViewEdge tlpedge = this.addEdge(edge.SourceNodeKey, edge.TargetNodeKey);
            IDictionary<string, string> EdgeAttribs = AttributeMapper.AttribsForLabel(edge.SynapseType, TLPAttributes.StandardEdgeSourceLabelToTLPAppearance);

            EdgeAttribs.Add("SourceParentStructures", MotifTLPView.EdgeStructuresString(edge.SourceStructIDs.Keys));
            EdgeAttribs.Add("ConnectionSourceStructures", MotifTLPView.EdgeStructuresString(edge.SourceStructIDs.SelectMany(s => s.Value)));
            EdgeAttribs.Add("TargetParentStructures", MotifTLPView.EdgeStructuresString(edge.TargetStructIDs.Keys));
            EdgeAttribs.Add("ConnectionTargetStructures", MotifTLPView.EdgeStructuresString(edge.TargetStructIDs.SelectMany(s => s.Value)));

            EdgeAttribs.Add("viewLabel", MotifTLPView.EdgeLabel(edge));
            EdgeAttribs.Add("edgeType", edge.SynapseType);

            EdgeAttribs.Add("SourceLabel", edge.SourceNodeKey);
            EdgeAttribs.Add("TargetLabel", edge.TargetNodeKey);

            foreach (string attrib in edge.Attributes.Keys)
            {
                if (!EdgeAttribs.ContainsKey(attrib) && !TLPAttributes.AttributesExcludedFromTLP.Contains(attrib))
                {
                    EdgeAttribs.Add(attrib, Convert.ToString(edge.Attributes[attrib], CultureInfo.InvariantCulture));
                }
            }

            tlpedge.AddStandardizedAttributes(EdgeAttribs);

            return tlpedge;
        }

        public string StructureLabelUrl(MotifNode node)
        {
            if (this.VolumeURL != null)
                return ODataLinkBuilder.StructuresByLabelPrefix(VolumeURL, node.Key);

            return null;
        }

        public string MorphologyUrl(MotifNode node)
        {
            if (VolumeURL != null)
            {
                return string.Format(
                    "{0}/Morphology/Tlp?id={1}",
                    ODataLinkBuilder.ExportServiceRoot(VolumeURL),
                    MotifTLPView.SourceStructures(node));
            }

            return null;
        }

        private static string SourceStructures(MotifNode node)
        {
            StringBuilder sb = new();

            bool first = false;
            foreach (IStructureReadOnly s in node.Structures)
            {
                if (!first)
                    first = true;
                else
                    sb.Append(", ");

                sb.Append(s.ID.ToString());
            }

            return sb.ToString();
        }

        private static string EdgeStructuresString(IEnumerable<long> structIDs)
        {
            StringBuilder sb = new();
            bool first = false;

            foreach (long sourceID in structIDs)
            {
                if (!first)
                    first = true;
                else
                    sb.Append(", ");

                sb.Append(sourceID.ToString());
            }

            return sb.ToString();
        }

        private static string EdgeLabel(MotifEdge edge) => edge.SynapseType;

        public static void PopulateTLPNode(MotifNode node, TLPViewNode tlpnode)
        {

        }

        public static MotifTLPView ToTLP(MotifGraph graph, string ExportURLBase, bool IncludeUnlabeled = false)
        {
            MotifTLPView view = new(graph, ExportURLBase);

            foreach (MotifNode node in graph.Nodes.Values)
            {
                if (node.Key == "Unlabeled" && !IncludeUnlabeled)
                    continue;

                view.CreateTLPNode(node);
            }

            foreach (MotifEdge edge in graph.Edges.Values)
            {
                if (edge.SourceNodeKey == "Unlabeled" || edge.TargetNodeKey == "Unlabeled")
                    continue;

                view.CreateTLPEdge(graph, edge);
            }

            return view;
        }
    }
}
