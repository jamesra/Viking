using ColladaIO;
using Geometry;
using Geometry.Meshing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace ColladaIOTest
{
    /// <summary>
    /// Reads .glb files back with a small reader of its own, written from the glTF 2.0 specification, and compares them
    /// with the scene they were written from.
    /// </summary>
    [TestClass]
    public class GltfSerializerTests
    {
        /// <summary>Rounding of the file's 32-bit floats at the size of the test scenes (hundreds of units).</summary>
        const double Tolerance = 1000 * 1.2e-7;

        sealed class Glb
        {
            public readonly JsonElement Json;
            readonly byte[] _binary = [];

            public Glb(byte[] file)
            {
                Assert.AreEqual("glTF", System.Text.Encoding.ASCII.GetString(file, 0, 4));
                Assert.AreEqual(2u, BitConverter.ToUInt32(file, 4), "container version");
                Assert.AreEqual((uint)file.Length, BitConverter.ToUInt32(file, 8), "total length");

                List<string> chunks = [];
                int at = 12;
                while (at < file.Length)
                {
                    int length = (int)BitConverter.ToUInt32(file, at);
                    string type = System.Text.Encoding.ASCII.GetString(file, at + 4, 4);
                    chunks.Add(type);
                    Assert.AreEqual(0, length % 4, $"{type} chunk is padded to 4 bytes");
                    byte[] data = file[(at + 8)..(at + 8 + length)];
                    if (type == "JSON")
                        Json = JsonDocument.Parse(data).RootElement;
                    else
                        _binary = data;
                    at += 8 + length;
                }
                Assert.AreEqual(file.Length, at, "chunks fill the file");
                CollectionAssert.AreEqual(_binary.Length == 0 ? new[] { "JSON" } : ["JSON", "BIN\0"], chunks);
                Assert.AreEqual("2.0", Json.GetProperty("asset").GetProperty("version").GetString());
                if (_binary.Length > 0)
                    Assert.AreEqual(_binary.Length, Json.GetProperty("buffers")[0].GetProperty("byteLength").GetInt32());
            }

            public JsonElement[] Nodes => [.. Json.GetProperty("nodes").EnumerateArray()];

            public JsonElement Node(string name) => Nodes.Single(n => n.GetProperty("name").GetString() == name);

            public string[] ChildNames(JsonElement node) => node.TryGetProperty("children", out JsonElement children)
                ? [.. children.EnumerateArray().Select(i => Nodes[i.GetInt32()].GetProperty("name").GetString())]
                : [];

            public JsonElement Primitive(string nodeName) =>
                Json.GetProperty("meshes")[Node(nodeName).GetProperty("mesh").GetInt32()].GetProperty("primitives")[0];

            /// <summary>An accessor's bytes, after checking it lies inside its view and the view inside the buffer, aligned.</summary>
            (JsonElement Accessor, int Offset, int Count, int Component) Locate(int accessorIndex, int components)
            {
                JsonElement accessor = Json.GetProperty("accessors")[accessorIndex];
                JsonElement view = Json.GetProperty("bufferViews")[accessor.GetProperty("bufferView").GetInt32()];
                int component = accessor.GetProperty("componentType").GetInt32();
                int size = component switch { 5123 => 2, 5125 or 5126 => 4, _ => throw new AssertFailedException($"component type {component}") };
                int offset = view.GetProperty("byteOffset").GetInt32();
                int count = accessor.GetProperty("count").GetInt32();
                Assert.AreEqual(0, offset % 4, "view alignment");
                Assert.AreEqual(count * components * size, view.GetProperty("byteLength").GetInt32());
                Assert.IsTrue(offset + view.GetProperty("byteLength").GetInt32() <= _binary.Length);
                return (accessor, offset, count, component);
            }

            public Vector3[] Vectors(int accessorIndex)
            {
                (JsonElement accessor, int offset, int count, int component) = Locate(accessorIndex, 3);
                Assert.AreEqual(5126, component);
                Vector3[] values = [.. Enumerable.Range(0, count).Select(i => new Vector3(
                    BitConverter.ToSingle(_binary, offset + (i * 12)), BitConverter.ToSingle(_binary, offset + (i * 12) + 4), BitConverter.ToSingle(_binary, offset + (i * 12) + 8)))];
                if (accessor.TryGetProperty("min", out JsonElement min))
                {
                    //Exactly the stored floats: readers and the Khronos validator compare them as such.
                    AreClose(new Vector3(values.Min(v => v.X), values.Min(v => v.Y), values.Min(v => v.Z)), Floats(min), "min", 0);
                    AreClose(new Vector3(values.Max(v => v.X), values.Max(v => v.Y), values.Max(v => v.Z)), Floats(accessor.GetProperty("max")), "max", 0);
                }
                return values;
            }

            public (int[] Values, int Component) Indices(int accessorIndex)
            {
                (_, int offset, int count, int component) = Locate(accessorIndex, 1);
                return ([.. Enumerable.Range(0, count).Select(i => component == 5123
                    ? BitConverter.ToUInt16(_binary, offset + (i * 2))
                    : (int)BitConverter.ToUInt32(_binary, offset + (i * 4)))], component);
            }
        }

        static Vector3 Vector(JsonElement array) => new(array[0].GetDouble(), array[1].GetDouble(), array[2].GetDouble());

        static Vector3 Floats(JsonElement array) => new(array[0].GetSingle(), array[1].GetSingle(), array[2].GetSingle());

        /// <summary>What every glTF reader with a Z-up world, Blender's among them, does on import.</summary>
        static Vector3 ToZUp(Vector3 v) => new(v.X, -v.Z, v.Y);

        static void AreClose(Vector3 expected, Vector3 actual, string what, double tolerance = Tolerance)
        {
            for (int i = 0; i < 3; i++)
                Assert.AreEqual(expected.Coords[i], actual.Coords[i], tolerance, $"{what}: expected {expected}, was {actual}");
        }

        static Glb Write(IColladaScene scene)
        {
            using MemoryStream stream = new();
            GltfSerializer.Serialize(scene, stream);
            return new Glb(stream.ToArray());
        }

        static Glb WriteOne(Mesh3D mesh, RgbaColor color = default)
        {
            BasicColladaView scene = new(SceneBuilder.Enlarged, null);
            scene.Add(SceneBuilder.Model(1, "Cell", mesh, color, Vector3.Zero));
            return Write(scene);
        }

        [TestMethod]
        [DataRow(1.0)]
        [DataRow(1e-6)]
        public void OneNodeAboveEverythingHoldsTheScaleAndNothingElse(double metersPerUnit)
        {
            Glb glb = Write(SceneBuilder.Scene(new UnitsAndScale.AxisUnits(metersPerUnit, "unit"), "RC1 10 (note)"));

            JsonElement scene = glb.Json.GetProperty("scenes")[glb.Json.GetProperty("scene").GetInt32()];
            JsonElement top = glb.Nodes[scene.GetProperty("nodes").EnumerateArray().Single().GetInt32()];
            Assert.AreEqual("RC1 10 (note)", top.GetProperty("name").GetString());
            AreClose(new Vector3(metersPerUnit, metersPerUnit, metersPerUnit), Vector(top.GetProperty("scale")), "scale", 0);
            Assert.IsFalse(top.TryGetProperty("translation", out _) || top.TryGetProperty("rotation", out _) || top.TryGetProperty("matrix", out _));
            Assert.AreEqual(1, glb.Nodes.Count(n => n.TryGetProperty("scale", out _)), "only the parent is scaled");
            CollectionAssert.AreEquivalent(new[] { "999", "10-Cell" }, glb.ChildNames(top));
        }

        [TestMethod]
        public void ChildrenHangUnderTheirParent()
        {
            Glb glb = Write(SceneBuilder.Scene(SceneBuilder.Enlarged, "p"));

            CollectionAssert.AreEquivalent(new[] { "20-PSD", "21-PSD" }, glb.ChildNames(glb.Node("10-Cell")));
            CollectionAssert.AreEquivalent(new[] { "30-Raft" }, glb.ChildNames(glb.Node("21-PSD")));
            Assert.AreEqual(6, glb.Nodes.Length, "five objects and the scale parent");
        }

        [TestMethod]
        public void PointsNormalsFacesAndPositionsComeBackInZUp()
        {
            BasicColladaView scene = SceneBuilder.Scene(SceneBuilder.TrueSize, "p");
            Glb glb = Write(scene);

            foreach (StructureModel model in scene.StructureModels.Values)
            {
                AreClose(model.Translation, ToZUp(Vector(glb.Node(model.Name).GetProperty("translation"))), $"{model.Name} position");

                JsonElement primitive = glb.Primitive(model.Name);
                JsonElement attributes = primitive.GetProperty("attributes");
                Assert.IsTrue(glb.Json.GetProperty("accessors")[attributes.GetProperty("POSITION").GetInt32()].TryGetProperty("min", out _), "glTF requires min and max on positions");
                Vector3[] points = [.. glb.Vectors(attributes.GetProperty("POSITION").GetInt32()).Select(ToZUp)];
                Vector3[] normals = [.. glb.Vectors(attributes.GetProperty("NORMAL").GetInt32()).Select(ToZUp)];
                Assert.AreEqual(model.Mesh.Vertices.Count, points.Length);
                Vector3 center = model.Mesh.BoundingBox.CenterPoint;
                for (int i = 0; i < points.Length; i++)
                {
                    IVertex3D vertex = model.Mesh.Vertices[i];
                    AreClose((vertex.Position - center) * 0.001, points[i], $"{model.Name} point {i}"); //nm to um
                    AreClose(vertex.Normal * (1 / Math.Sqrt(vertex.Normal.Coords.Sum(c => c * c))), normals[i], $"{model.Name} normal {i}");
                }

                CollectionAssert.AreEqual(model.Mesh.Faces.SelectMany(f => f.iVerts).ToArray(),
                    glb.Indices(primitive.GetProperty("indices").GetInt32()).Values, "faces keep their order and winding");
            }
        }

        [TestMethod]
        [DataRow(65535, 5123)] //The last index is 65534, the largest a 16-bit glTF index may be.
        [DataRow(65536, 5125)]
        public void IndicesAre32BitOnlyWhenTheyHaveToBe(int vertices, int componentType)
        {
            Glb glb = WriteOne(SceneBuilder.Strip(vertices));

            (int[] indices, int component) = glb.Indices(glb.Primitive("1-Cell").GetProperty("indices").GetInt32());
            Assert.AreEqual(componentType, component);
            Assert.AreEqual(vertices - 1, indices.Max());
        }

        /// <summary>Expected values: the sRGB transfer function (IEC 61966-2-1) worked out independently in Python, 2026-12-23.</summary>
        [TestMethod]
        [DataRow(0, 0.0)]
        [DataRow(10, 0.0030352698)] //On the straight part near black.
        [DataRow(128, 0.2158605001)]
        [DataRow(255, 1.0)]
        public void ColoursAreLinear(int channel, double linear)
        {
            Glb glb = WriteOne(SceneBuilder.Strip(3), RgbaColor.FromRgb((byte)channel, 0, 255));

            JsonElement factor = glb.Json.GetProperty("materials")[0].GetProperty("pbrMetallicRoughness").GetProperty("baseColorFactor");
            Assert.AreEqual(linear, factor[0].GetDouble(), 1e-9);
            Assert.AreEqual(0, factor[1].GetDouble());
            Assert.AreEqual(1, factor[2].GetDouble());
            Assert.AreEqual(1, factor[3].GetDouble());
        }

        [TestMethod]
        public void MaterialsAreSharedByTypeAndKeepTheirTransparency()
        {
            Glb glb = Write(SceneBuilder.Scene(SceneBuilder.Enlarged, "p"));

            JsonElement Material(string node) => glb.Json.GetProperty("materials")[glb.Primitive(node).GetProperty("material").GetInt32()];
            Assert.AreEqual(4, glb.Json.GetProperty("materials").GetArrayLength());
            Assert.AreEqual(Material("20-PSD").GetProperty("name").GetString(), Material("21-PSD").GetProperty("name").GetString());
            Assert.IsFalse(Material("20-PSD").TryGetProperty("alphaMode", out _), "an opaque material");
            foreach (string translucent in new[] { "10-Cell", "999" })
            {
                Assert.AreEqual("BLEND", Material(translucent).GetProperty("alphaMode").GetString());
                Assert.AreEqual(127 / 255.0, Material(translucent).GetProperty("pbrMetallicRoughness").GetProperty("baseColorFactor")[3].GetDouble(), 1e-9);
            }
        }

        [TestMethod]
        public void AVertexWithoutANormalStillGetsAUnitNormal()
        {
            Mesh3D mesh = new();
            mesh.AddVertex(new Vertex3D(new Vector3(0, 0, 0), Vector3.Zero));
            mesh.AddVertex(new Vertex3D(new Vector3(1, 0, 0), Vector3.NaN));
            mesh.AddVertex(new Vertex3D(new Vector3(0, 1, 0), Vector3.UnitX));
            mesh.AddFace(0, 1, 2);
            Glb glb = WriteOne(mesh);

            foreach (Vector3 n in glb.Vectors(glb.Primitive("1-Cell").GetProperty("attributes").GetProperty("NORMAL").GetInt32()))
                Assert.AreEqual(1, Math.Sqrt(n.Coords.Sum(c => c * c)), Tolerance);
        }

        [TestMethod]
        public void AStructureWithoutFacesIsAnEmptyObject()
        {
            Glb glb = WriteOne(new Mesh3D());

            Assert.IsFalse(glb.Node("1-Cell").TryGetProperty("mesh", out _));
            Assert.IsFalse(glb.Json.TryGetProperty("meshes", out _), "glTF does not allow empty arrays");
        }
    }
}
