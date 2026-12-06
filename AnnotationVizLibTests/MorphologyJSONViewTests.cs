using AnnotationVizLib;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.Json;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;

namespace AnnotationVizLibTests
{
    /// <summary>
    /// Pins the shape of the Morphology JSON export (<see cref="MorphologyJSONView"/>), which the
    /// DataExport <c>Morphology/json</c> endpoint returns. Synthetic graphs; no OData.
    /// </summary>
    [TestClass]
    public class MorphologyJSONViewTests
    {
        static IScale TestScale => new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(90, "nm"));

        /// <summary>
        /// Every structure carries its ID, its nodes (location ID and volume WKT), its edges (location ID
        /// pairs) and its child structures. Regression: the members were fields, which System.Text.Json
        /// skips, so every structure serialized as <c>{}</c>.
        /// </summary>
        [TestMethod]
        public void ToString_WritesStructureNodesEdgesAndChildren()
        {
            MorphologyGraph root = new(0, TestScale);

            MorphologyGraph cell = new(10, TestScale);
            cell.AddNode(new MorphologyNode(1, Square(1, 10, 0, 0, 1), cell));
            cell.AddNode(new MorphologyNode(2, Square(2, 10, 0, 0, 2), cell));
            cell.AddEdge(new MorphologyEdge(cell, 1, 2));

            MorphologyGraph synapse = new(99, TestScale);
            synapse.AddNode(new MorphologyNode(3, Square(3, 99, 5, 5, 2), synapse));
            cell.AddSubgraph(synapse);

            MorphologyGraph secondCell = new(20, TestScale);
            secondCell.AddNode(new MorphologyNode(4, Square(4, 20, 500, 500, 1), secondCell));

            root.AddSubgraph(cell);
            root.AddSubgraph(secondCell);

            using JsonDocument doc = JsonDocument.Parse(MorphologyJSONView.ToJSON(root).ToString());
            JsonElement[] structures = [.. doc.RootElement.GetProperty("Morphology").EnumerateArray()];

            Assert.AreEqual(2, structures.Length);
            JsonElement first = structures.Single(s => s.GetProperty("StructureID").GetUInt64() == 10);
            JsonElement second = structures.Single(s => s.GetProperty("StructureID").GetUInt64() == 20);

            CollectionAssert.AreEquivalent(new ulong[] { 1, 2 },
                first.GetProperty("Nodes").EnumerateArray().Select(n => n.GetProperty("ID").GetUInt64()).ToArray());
            foreach (JsonElement node in first.GetProperty("Nodes").EnumerateArray())
            {
                StringAssert.StartsWith(node.GetProperty("Shape").GetString(), "POLYGON");
            }

            JsonElement edge = first.GetProperty("Edges").EnumerateArray().Single();
            Assert.AreEqual("1", edge.GetProperty("A").GetString());
            Assert.AreEqual("2", edge.GetProperty("B").GetString());

            JsonElement child = first.GetProperty("Children").EnumerateArray().Single();
            Assert.AreEqual(99UL, child.GetProperty("StructureID").GetUInt64());
            Assert.AreEqual(3UL, child.GetProperty("Nodes").EnumerateArray().Single().GetProperty("ID").GetUInt64());
            Assert.AreEqual(0, child.GetProperty("Edges").GetArrayLength());
            Assert.AreEqual(0, child.GetProperty("Children").GetArrayLength());

            Assert.AreEqual(4UL, second.GetProperty("Nodes").EnumerateArray().Single().GetProperty("ID").GetUInt64());
            Assert.AreEqual(0, second.GetProperty("Edges").GetArrayLength());
            Assert.AreEqual(0, second.GetProperty("Children").GetArrayLength());
        }

        /// <summary>An empty graph exports an empty structure list, not an error.</summary>
        [TestMethod]
        public void ToString_EmptyGraph_WritesEmptyList()
        {
            using JsonDocument doc = JsonDocument.Parse(MorphologyJSONView.ToJSON(new MorphologyGraph(0, TestScale)).ToString());
            Assert.AreEqual(0, doc.RootElement.GetProperty("Morphology").GetArrayLength());
        }

        static TestLocation Square(ulong id, ulong parentId, double cx, double cy, int section) => new()
        {
            ID = id,
            ParentID = parentId,
            UnscaledZ = section,
            Z = section * 90.0,
            TypeCode = LocationType.POLYGON,
            VolumeGeometryWKT = string.Format(CultureInfo.InvariantCulture,
                "POLYGON(({0} {1}, {2} {1}, {2} {3}, {0} {3}, {0} {1}))", cx - 50, cy - 50, cx + 50, cy + 50)
        };

        sealed class TestLocation : ILocationReadOnly
        {
            public ulong ID { get; init; }
            public ulong ParentID { get; init; }
            public bool Terminal { get; init; }
            public bool OffEdge { get; init; }
            public bool IsVericosityCap { get; init; }
            public bool IsUntraceable { get; init; }
            public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
            public long UnscaledZ { get; init; }
            public LocationType TypeCode { get; init; }
            public double Z { get; init; }
            public double? Width { get; init; }
            public string MosaicGeometryWKT { get; init; }
            public string VolumeGeometryWKT { get; init; }

            public bool Equals(ILocationReadOnly other) => other != null && ID == other.ID;
        }
    }
}
