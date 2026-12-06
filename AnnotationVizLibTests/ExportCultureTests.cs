using AnnotationVizLib;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using UnitsAndScale;
using Viking.AnnotationServiceTypes;
using Viking.AnnotationServiceTypes.Interfaces;

namespace AnnotationVizLibTests
{
    /// <summary>
    /// The export writers (TLP, DOT) print numbers with a '.' decimal separator whatever the server's culture.
    /// Regression: they used the current culture, so a comma-decimal culture (de-DE) wrote "100,5" and a TLP
    /// layout "(0,25,0,5,90)", which Tulip and Graphviz cannot read. Each test renders under en-US and de-DE:
    /// the en-US text pins the existing output, and the de-DE text must equal it byte for byte.
    /// </summary>
    [TestClass]
    public class ExportCultureTests
    {
        const string VolumeURL = "https://example.org/RC1/OData";

        [TestMethod]
        public void NeuronTLP_WritesNodeAndEdgeMeasurementsWithInvariantDecimals() =>
            AssertCultureInvariant(() => NeuronTLPView.ToTLP(NeuronGraphWithMeasurements(), VolumeURL).ToString(),
                "\"100.5\"", "\"2.25\"", "\"30.75\"");

        [TestMethod]
        public void NeuronDOT_WritesPenWidthWithInvariantDecimals() =>
            AssertCultureInvariant(() => NeuronDOTView.ToDOT(NeuronGraphWithMeasurements(), true).ToString(),
                "\"1.118034\"", "\"2.236068\"");

        [TestMethod]
        public void MotifTLP_WritesAttributesAndEdgeStatisticsWithInvariantDecimals() =>
            AssertCultureInvariant(() =>
            {
                MotifGraph graph = MotifGraphWithMeasurements();
                graph.AddEdgeStatistics();
                return MotifTLPView.ToTLP(graph, VolumeURL).ToString();
            }, "\"1.5\"", "\"2.5\"", "\"66.66666666666666\"", "\"0.5\"");

        [TestMethod]
        public void MotifDOT_WritesPenWidthAndWeightWithInvariantDecimals() =>
            AssertCultureInvariant(() => MotifDOTView.ToDOT(MotifGraphWithMeasurements()).ToString(),
                "\"1.118034\"", "\"6.666666666666666\"", "\"44.444444444444436\"");

        [TestMethod]
        public void MorphologyTLP_WritesLayoutSizeAndVikingLocationWithInvariantDecimals() =>
            AssertCultureInvariant(() =>
            {
                IScale scale = new Scale(new AxisUnits(2, "nm"), new AxisUnits(2, "nm"), new AxisUnits(45.5, "nm"));
                MorphologyGraph cell = new(10, scale);
                MorphologyNode node = new(1, new MorphologyJSONViewTests.TestLocation
                {
                    ID = 1,
                    ParentID = 10,
                    UnscaledZ = 3,
                    Z = 136.5,
                    TypeCode = LocationType.POLYGON,
                    VolumeGeometryWKT = "POLYGON((0 0, 0.5 0, 0.5 0.75, 0 0.75, 0 0))"
                }, cell);
                cell.AddNode(node);
                return MorphologyTLPView.NodeLayout(node) + "|" + MorphologyTLPView.NodeSize(node, scale) + "|" +
                       MorphologyTLPView.NodeVikingLocation(node);
            }, "(0.25,0.38,136.5)", "(0.5,0.75,45.5)", "X:0.125 Y:0.19 Z:3");

        /// <summary>Renders under en-US and de-DE; en-US must hold <paramref name="expected"/>, de-DE must equal en-US.</summary>
        static void AssertCultureInvariant(Func<string> render, params string[] expected)
        {
            string enUS = RenderUnder("en-US", render);
            foreach (string text in expected)
                StringAssert.Contains(enUS, text);

            Assert.AreEqual(enUS, RenderUnder("de-DE", render));
        }

        static string RenderUnder(string culture, Func<string> render)
        {
            CultureInfo saved = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo(culture);
                return render();
            }
            finally
            {
                CultureInfo.CurrentCulture = saved;
            }
        }

        /// <summary>Two cells joined by a five-link ribbon synapse, carrying the spatial-cache measurements.</summary>
        static NeuronGraph NeuronGraphWithMeasurements()
        {
            NeuronGraph graph = new();
            NeuronNode source = new(1, new TestStructure(1, "CBb"));
            source.Attributes["Area"] = 100.5;
            source.Attributes["MaxZ"] = 2.25;
            graph.AddNode(source);
            graph.AddNode(new NeuronNode(2, new TestStructure(2, "GC")));

            NeuronEdge edge = new(1, 2, new TestLink(11, 21), "RIBBON SYNAPSE");
            edge.AddLink(new TestLink(12, 22));
            edge.AddLink(new TestLink(13, 23));
            edge.AddLink(new TestLink(14, 24));
            edge.AddLink(new TestLink(15, 25));
            edge.TotalSourceArea = 30.75;
            edge.MaxZ = 2.25;
            graph.AddEdge(edge);
            return graph;
        }

        /// <summary>
        /// BC (3 cells), GC (3 cells) and AC (2 cells): three ribbon synapses BC to GC, four each BC to AC and AC to GC,
        /// and non-directional gap junctions AC-GC, AC-BC and GC-BC, so every edge statistic has a fraction.
        /// </summary>
        static MotifGraph MotifGraphWithMeasurements()
        {
            MotifGraph graph = new();
            MotifNode bc = new("BC", [new TestStructure(1, "BC"), new TestStructure(2, "BC"), new TestStructure(3, "BC")]);
            bc.Attributes["MeanArea"] = 2.5;
            graph.AddNode(bc);
            graph.AddNode(new MotifNode("GC", [new TestStructure(4, "GC"), new TestStructure(5, "GC"), new TestStructure(6, "GC")]));
            graph.AddNode(new MotifNode("AC", [new TestStructure(7, "AC"), new TestStructure(8, "AC")]));

            MotifEdge edge = new("BC", "GC", "RIBBON SYNAPSE");
            edge.AddEdgeInstance(1, 11, 4, 41);
            edge.AddEdgeInstance(2, 12, 4, 42);
            edge.AddEdgeInstance(2, 13, 5, 51);
            edge.Attributes["MeanSynapseArea"] = 1.5;
            edge.Weight = 5;
            graph.AddEdge(edge);

            graph.AddEdge(MotifEdgeWithInstances("BC", "AC", "RIBBON SYNAPSE", true, 4, 3, 7));
            graph.AddEdge(MotifEdgeWithInstances("AC", "GC", "CONVENTIONAL", true, 4, 7, 6));
            graph.AddEdge(MotifEdgeWithInstances("AC", "GC", "GAP JUNCTION", false, 1, 8, 6));
            graph.AddEdge(MotifEdgeWithInstances("AC", "BC", "GAP JUNCTION", false, 2, 8, 3));
            graph.AddEdge(MotifEdgeWithInstances("GC", "BC", "GAP JUNCTION", false, 2, 6, 3));
            return graph;
        }

        /// <summary>An edge with <paramref name="count"/> links from cell <paramref name="sourceCell"/> to cell <paramref name="targetCell"/>.</summary>
        static MotifEdge MotifEdgeWithInstances(string source, string target, string type, bool directional, int count, long sourceCell, long targetCell)
        {
            MotifEdge edge = new(source, target, type) { Directional = directional };
            for (int i = 0; i < count; i++)
                edge.AddEdgeInstance(sourceCell, sourceCell * 100 + i, targetCell, targetCell * 100 + i);
            return edge;
        }

        sealed class TestStructure(ulong id, string label) : IStructureReadOnly
        {
            public ulong ID => id;
            public ulong? ParentID => null;
            public ulong TypeID => 1;
            public string Label => label;
            public ICollection<IStructureLinkKey> Links => [];
            public IStructureTypeReadOnly Type => null;
            public string TagsXML => "";
            public IReadOnlyDictionary<string, string> Attributes => new Dictionary<string, string>();
            public double Confidence => 0.5;
            public string Notes => "";
            public bool Equals(IStructureReadOnly other) => other is not null && other.ID == ID;
        }

        sealed class TestLink(ulong source, ulong target) : IStructureLink
        {
            public ulong SourceID { get; set; } = source;
            public ulong TargetID { get; set; } = target;
            public bool Directional { get; set; } = true;

            IStructureLinkKey IDataObjectWithKey<IStructureLinkKey>.ID
            {
                get => new StructureLinkKey(this);
                set => throw new NotSupportedException();
            }

            StructureLinkKey IDataObjectWithKey<StructureLinkKey>.ID
            {
                get => new StructureLinkKey(this);
                set => throw new NotSupportedException();
            }

            public bool Equals(IStructureLinkKey other) => other is not null && other.SourceID == SourceID && other.TargetID == TargetID;
            public bool Equals(IStructureLink other) => other is not null && other.SourceID == SourceID && other.TargetID == TargetID;
        }
    }
}
