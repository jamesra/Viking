using Newtonsoft.Json.Linq;
using System.Collections.Generic;
using System.IO;

namespace AnnotationVizLib
{
    public class NeuronJSONView
    {
        JArray edgesJSON = null;
        JArray nodesJSON = null;

        /// <summary>Spatial fields every node carries; null when the structure has no spatial cache row.</summary>
        private static readonly string[] NodeSpatialAttributes = ["Area", "Volume", "MaxDimension", "MinZ", "MaxZ"];

        /// <summary>Spatial fields every edge carries; null when a linked child structure has no spatial cache row.</summary>
        private static readonly string[] EdgeSpatialAttributes = ["TotalSourceArea", "TotalTargetArea", "MinZ", "MaxZ"];

        private static void AddNulls(JObject obj, IEnumerable<string> keys)
        {
            foreach (string key in keys)
                obj[key] = JValue.CreateNull();
        }

        public static NeuronJSONView ToJSON(NeuronGraph graph)
        {
            int edgeCount = 0;
            NeuronJSONView JSONView = new()
            {
                nodesJSON = [],
                edgesJSON = []
            };

            foreach (NeuronNode node in graph.Nodes.Values)
            {
                dynamic obj = new JObject();
                obj.StructureID = node.Key;
                obj.TypeID = node.Structure.TypeID;
                obj.Label = node.Structure.Label;
                obj.Tags = node.Structure.TagsXML;
                AddNulls(obj, NodeSpatialAttributes);

                NewtonsoftJSONExtensions.AddAttributes(obj, node.Attributes);

                JSONView.nodesJSON.Add(obj);
            }

            foreach (NeuronEdge edge in graph.Edges.Values)
            {
                if (!graph.Nodes.ContainsKey(edge.SourceNodeKey) || !graph.Nodes.ContainsKey(edge.TargetNodeKey))
                    continue;

                NeuronNode SourceNode = graph.Nodes[edge.SourceNodeKey];
                NeuronNode TargetNode = graph.Nodes[edge.TargetNodeKey];
                string KeyString = SourceNode.Structure.ID.ToString() + "-" + TargetNode.Structure.ID.ToString() + " via " + edge.SynapseType + " from " + edge.PrintChildLinks();

                dynamic obj = new JObject();
                obj.ID = edgeCount;
                obj.SourceStructureID = SourceNode.Key;
                obj.TargetStructureID = TargetNode.Key;
                obj.Label = KeyString;
                obj.Type = edge.SynapseType;
                obj.Directional = edge.Directional;
                // Null until the spatial data supplies a value (AddAttributes below); never a 0 or ±MaxValue placeholder.
                AddNulls(obj, EdgeSpatialAttributes);
                obj.IsLoop = edge.IsLoop;
                obj.Links = AddEdgeLinks(edge);

                NewtonsoftJSONExtensions.AddAttributes(obj, edge.Attributes);

                JSONView.edgesJSON.Add(obj);
                edgeCount++;
            }

            return JSONView;
        }

        private static JArray AddEdgeLinks(NeuronEdge edge)
        {

            dynamic listLinks = new JArray();
            foreach (var link in edge.Links)
            {
                dynamic obj = new JObject();

                obj.SourceID = link.SourceID;
                obj.TargetID = link.TargetID;
                obj.Directional = link.Directional;

                listLinks.Add(obj);
            }

            return listLinks;
        }

        private static void AddAttributes(JObject obj, IDictionary<string, object> attribs)
        {
            foreach (string key in attribs.Keys)
            {
                object value = attribs[key];
                JToken token = value as JToken != null ? (JToken)value : JToken.FromObject(value);
                obj[key] = token;
            }
        }

        public override string ToString()
        {
            dynamic graph = new JObject();
            graph.nodes = this.nodesJSON;
            graph.edges = this.edgesJSON;

            return graph.ToString();
        }

        public void SaveJSON(string JSONFileFullPath)
        {
            using FileStream fl = new(JSONFileFullPath, FileMode.Create, FileAccess.Write);
            using (StreamWriter write = new(fl))
            {
                write.Write(this.ToString());
                write.Close();
            }
            fl.Close();
        }
    }
}
