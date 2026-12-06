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

            //AppendEdgeStatistics(graph, edge, ref EdgeAttribs);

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

        /// <summary>
        /// Append statistics about the edge to edge attributes
        /// </summary>
        /// <param name="edge"></param>
        private static void AppendEdgeStatistics(MotifGraph graph, MotifEdge edge, ref IDictionary<string, string> EdgeAttribs)
        {
            MotifNode sourceNode = graph.Nodes[edge.SourceNodeKey];
            MotifNode targetNode = graph.Nodes[edge.TargetNodeKey];

            double PercentOccurenceInSourceCells = ((double)edge.SourceCellCount / (double)sourceNode.StructureCount) * 100.0;
            EdgeAttribs.Add("%OccurenceInSourceCells", PercentOccurenceInSourceCells.ToString());

            double PercentOccurenceInTargetCells = ((double)edge.TargetCellCount / (double)targetNode.StructureCount) * 100.0;
            EdgeAttribs.Add("%OccurenceInTargetCells", PercentOccurenceInTargetCells.ToString());

            if (edge.Directional)
            {
                double PercentOfSourceOutput = ((double)edge.SourceConnectionCount / (double)sourceNode.OutputEdgesCount) * 100.0;
                double PercentOfTargetInput = ((double)edge.TargetConnectionCount / (double)targetNode.InputEdgesCount) * 100.0;

                EdgeAttribs.Add("%ofSourceTypeOutput", PercentOfSourceOutput.ToString());
                EdgeAttribs.Add("%ofTargetTypeInput", PercentOfTargetInput.ToString());
            }
            else
            {
                double PercentOfSourceBidirectionalOutput = ((double)edge.SourceConnectionCount / (double)sourceNode.BidirectionalEdgesCount) * 100.0;
                double PercentOfTargetBidirectionalOutput = ((double)edge.TargetConnectionCount / (double)targetNode.BidirectionalEdgesCount) * 100.0;

                EdgeAttribs.Add("%ofSourceTypeBidirectional", PercentOfSourceBidirectionalOutput.ToString());
                EdgeAttribs.Add("%ofTargetTypeBidirectional", PercentOfTargetBidirectionalOutput.ToString());
            }

            double AvgSourceLinks = edge.SourceStructIDs.Average(source => source.Value.Count);
            double AvgTargetLinks = edge.TargetStructIDs.Average(target => target.Value.Count);

            EdgeAttribs.Add("Avg#OfOutputsPerSource", AvgSourceLinks.ToString());
            EdgeAttribs.Add("Avg#OfInputsPerTarget", AvgTargetLinks.ToString());

            if (edge.SourceCellCount > 1)
            {

                double StdDevSourceLinks = edge.SourceStructIDs.Select(source => (double)source.Value.Count).StdDev();
                EdgeAttribs.Add("StdDevOfOutputsPerSource", StdDevSourceLinks.ToString());
            }

            if (edge.TargetCellCount > 1)
            {
                double StdDevTargetLinks = edge.TargetStructIDs.Select(target => (double)target.Value.Count).StdDev();
                EdgeAttribs.Add("StdDevOfInputsPerTarget", StdDevTargetLinks.ToString());
            }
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
