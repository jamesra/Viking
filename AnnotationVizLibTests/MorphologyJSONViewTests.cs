using AnnotationVizLib;
using Microsoft.SqlServer.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using SqlGeometryUtils;
using System.Collections.Generic;
using System.Data.SqlTypes;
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

        /// <summary>
        /// The node Shape is the whole volume WKT: every vertex, at full double precision. Covers a
        /// large outline (10,000 vertices, far past SqlChars' default buffer) with coordinates of the
        /// magnitude real volumes reach and fractions that need all 17 significant digits.
        /// </summary>
        [TestMethod]
        public void ToString_ShapeKeepsEveryVertexAtFullPrecision()
        {
            const int VertexCount = 10000;
            double[] xs = new double[VertexCount + 1];
            double[] ys = new double[VertexCount + 1];
            for (int i = 0; i < VertexCount; i++)
            {
                double angle = 2 * System.Math.PI * i / VertexCount;
                xs[i] = 123456.789012345678 + 5000.1 * System.Math.Cos(angle);
                ys[i] = 98765.4321098765432 + 5000.1 * System.Math.Sin(angle);
            }
            xs[VertexCount] = xs[0];
            ys[VertexCount] = ys[0];

            string wkt = "POLYGON((" + string.Join(", ", xs.Select((x, i) =>
                x.ToString("R", CultureInfo.InvariantCulture) + " " + ys[i].ToString("R", CultureInfo.InvariantCulture))) + "))";

            MorphologyGraph root = new(0, TestScale);
            MorphologyGraph cell = new(10, TestScale);
            cell.AddNode(new MorphologyNode(1, new TestLocation { ID = 1, ParentID = 10, TypeCode = LocationType.POLYGON, VolumeGeometryWKT = wkt }, cell));
            root.AddSubgraph(cell);

            SqlGeometry exported = ExportedShape(root, structureId: 10, locationId: 1);

            Assert.AreEqual(VertexCount + 1, exported.STNumPoints().Value);
            for (int i = 0; i <= VertexCount; i++)
            {
                SqlGeometry p = exported.STPointN(i + 1);
                Assert.AreEqual(xs[i], p.STX.Value, $"X of vertex {i}");
                Assert.AreEqual(ys[i], p.STY.Value, $"Y of vertex {i}");
            }
        }

        /// <summary>
        /// The JSON Shape and the TLP layout follow the node's geometry, which the section correction and curve fit
        /// move; the TLP's Viking location stays on the stored shape. Regression: both writers read the stored shape,
        /// so a configured correction never reached the export.
        /// </summary>
        [TestMethod]
        public void ExportedPosition_FollowsCorrectedNodeGeometry()
        {
            MorphologyGraph root = new(0, TestScale);
            MorphologyGraph cell = new(10, TestScale);
            MorphologyNode node = new(1, Square(1, 10, 100, 200, 1), cell);
            cell.AddNode(node);
            root.AddSubgraph(cell);

            string storedVikingLocation = MorphologyTLPView.NodeVikingLocation(node);
            node.Geometry = node.Geometry.Translate(new Geometry.Vector2(30, -40));

            Geometry.Vector2 centre = ExportedShape(root, structureId: 10, locationId: 1).Centroid();
            Assert.AreEqual(130, centre.X, 1e-9);
            Assert.AreEqual(160, centre.Y, 1e-9);
            StringAssert.StartsWith(MorphologyTLPView.NodeLayout(node), "(130,160,");
            Assert.AreEqual(storedVikingLocation, MorphologyTLPView.NodeVikingLocation(node));
        }

        /// <summary>
        /// Through the OData adapter, which the DataExport service uses, the Shape is the volume shape
        /// multiplied by the volume's scale (nm per pixel), not the mosaic shape and not volume pixels.
        /// </summary>
        [TestMethod]
        public void ToString_ODataLocation_ShapeIsVolumeShapeInScaleUnits()
        {
            const double NmPerPixel = 2.18;
            IScale scale = new Scale(new AxisUnits(NmPerPixel, "nm"), new AxisUnits(NmPerPixel, "nm"), new AxisUnits(90, "nm"));

            ODataClient.ConnectomeDataModel.Location location = new()
            {
                ID = 7,
                ParentID = 10,
                Z = 3,
                TypeCode = (short)LocationType.POLYGON,
                VolumeShape = ODataShape("POLYGON ((100000.5 200000.25, 100100.5 200000.25, 100100.5 200100.25, 100000.5 200100.25, 100000.5 200000.25))"),
                MosaicShape = ODataShape("POLYGON ((1 1, 2 1, 2 2, 1 2, 1 1))")
            };

            MorphologyGraph root = new(0, scale);
            MorphologyGraph cell = new(10, scale);
            cell.AddNode(new MorphologyNode(7, new AnnotationVizLib.OData.ODataLocationAdapter(location, scale), cell));
            root.AddSubgraph(cell);

            SqlGeometry envelope = ExportedShape(root, structureId: 10, locationId: 7).STEnvelope();

            Assert.AreEqual(100000.5 * NmPerPixel, envelope.STPointN(1).STX.Value);
            Assert.AreEqual(200000.25 * NmPerPixel, envelope.STPointN(1).STY.Value);
            Assert.AreEqual(100100.5 * NmPerPixel, envelope.STPointN(3).STX.Value);
            Assert.AreEqual(200100.25 * NmPerPixel, envelope.STPointN(3).STY.Value);
        }

        /// <summary>Parses the Shape the export wrote for one location of a top-level structure.</summary>
        static SqlGeometry ExportedShape(MorphologyGraph root, ulong structureId, ulong locationId)
        {
            using JsonDocument doc = JsonDocument.Parse(MorphologyJSONView.ToJSON(root).ToString());
            string shape = doc.RootElement.GetProperty("Morphology").EnumerateArray()
                .Single(s => s.GetProperty("StructureID").GetUInt64() == structureId)
                .GetProperty("Nodes").EnumerateArray()
                .Single(n => n.GetProperty("ID").GetUInt64() == locationId)
                .GetProperty("Shape").GetString();
            return SqlGeometry.STGeomFromText(new SqlChars(shape), 0);
        }

        static ODataClient.ConnectomeDataModel.DbGeometry ODataShape(string wkt) => new()
        {
            Geometry = new ODataClient.ConnectomeDataModel.DbGeometryWellKnownValue { CoordinateSystemId = 0, WellKnownText = wkt }
        };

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

        internal sealed class TestLocation : ILocationReadOnly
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
