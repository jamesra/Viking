using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.Json;

namespace AnnotationVizLib
{
    /// <summary>
    /// A bag for the locations and links that describe a structure's morphology.
    /// </summary>
    /// <remarks>
    /// Members are properties because System.Text.Json skips public fields; as fields every structure
    /// serialized as <c>{}</c>. The property names are the JSON names the export documents.
    /// </remarks>
    class JSONStructureMorphology
    {
        public ulong StructureID { get; set; }
        public List<object> Nodes { get; } = [];
        public List<object> Edges { get; } = [];
        public List<JSONStructureMorphology> Children { get; } = [];
    }

    public class MorphologyJSONView
    {
        readonly List<JSONStructureMorphology> StructureMorphologies = [];

        static readonly JsonSerializerOptions jsonOptions = new()
        {
            WriteIndented = true,
            MaxDepth = 64
        };


        static MorphologyJSONView()
        {

        }

        public static MorphologyJSONView ToJSON(MorphologyGraph graph)
        {
            MorphologyJSONView JSONView = new();

            foreach (MorphologyGraph g in graph.Subgraphs.Values)
            {
                JSONView.StructureMorphologies.Add(MorphologyGraphToJSONStructureMorphology(g));
            }

            return JSONView;
        }
        private static JSONStructureMorphology MorphologyGraphToJSONStructureMorphology(MorphologyGraph graph)
        {
            JSONStructureMorphology JSONView = new()
            {
                StructureID = graph.StructureID
            };
            foreach (MorphologyNode node in graph.Nodes.Values)
            {
                JSONView.Nodes.Add(new
                {
                    ID = node.Key,
                    // node.Geometry carries the section correction and curve fit; Location.Geometry() is the stored shape.
                    Shape = node.Geometry.STAsText().ToSqlString().Value
                });
            }

            foreach (MorphologyEdge edge in graph.Edges.Values)
            {
                MorphologyNode SourceNode = graph.Nodes[edge.SourceNodeKey];
                MorphologyNode TargetNode = graph.Nodes[edge.TargetNodeKey];

                JSONView.Edges.Add(new
                {
                    A = SourceNode.Key.ToString(),
                    B = TargetNode.Key.ToString()
                });
            }

            foreach (MorphologyGraph g in graph.Subgraphs.Values)
            {
                JSONView.Children.Add(MorphologyGraphToJSONStructureMorphology(g));
            }

            return JSONView;
        }

        public override string ToString() =>
            // Serialize the object to JSON
            JsonSerializer.Serialize(new { Morphology = this.StructureMorphologies }, jsonOptions);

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
