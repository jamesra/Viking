using AnnotationVizLib;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace AnnotationVizLibTests
{
    [TestClass]
    public class NeuronGraphTest
    {
        public static string ODataEndpoint = "https://websvc.codepharm.net/RC1/OData/";
        public static string ExportEndpoint = "https://websvc.codepharm.net/RC1/Export/";

        [TestMethod]
        public void GenerateODataNeuronGraph()
        {
            AnnotationVizLib.NeuronGraph graph = AnnotationVizLib.OData.ODataNeuronFactory.FromOData(new long[] { 180, 476 }, 2, new Uri(ODataEndpoint));

            Assert.IsNotNull(graph);

            string dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "NeuronGraphTest-" + Guid.NewGuid().ToString("N"));
            System.IO.Directory.CreateDirectory(dir);
            try
            {
                NeuronJSONView JSONView = NeuronJSONView.ToJSON(graph);
                JSONView.SaveJSON(System.IO.Path.Combine(dir, "NeuronOData476.json"));

                NeuronGMLView gmlGraph = AnnotationVizLib.NeuronGMLView.ToGML(graph, "", true);
                gmlGraph.SaveGML(System.IO.Path.Combine(dir, "NeuronOData476.gml"));

                NeuronDOTView dotGraph = AnnotationVizLib.NeuronDOTView.ToDOT(graph, true);
                string dotPath = System.IO.Path.Combine(dir, "NeuronOData476.dot");
                dotGraph.SaveDOT(dotPath);

                // Rendering the DOT file needs Graphviz's dot on PATH; without it only that step is skipped.
                if (IsOnPath("dot.exe") || IsOnPath("dot"))
                    NeuronDOTView.Convert("dot", dotPath, ["svg"]);

                NeuronTLPView tlpGraph = AnnotationVizLib.NeuronTLPView.ToTLP(graph, ODataEndpoint, true);
                string tlpPath = System.IO.Path.Combine(dir, "NeuronOData476.tlp");
                tlpGraph.SaveTLP(tlpPath);
                Assert.IsTrue(new System.IO.FileInfo(tlpPath).Length > 0);
            }
            finally
            {
                System.IO.Directory.Delete(dir, true);
            }
        }

        static bool IsOnPath(string file) =>
            (Environment.GetEnvironmentVariable("PATH") ?? "")
                .Split(System.IO.Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
                .Any(d => System.IO.File.Exists(System.IO.Path.Combine(d.Trim(), file)));

    }
}
