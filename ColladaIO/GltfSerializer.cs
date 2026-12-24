using Geometry.Meshing;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Nodes;
using Float3 = System.Numerics.Vector3;

namespace ColladaIO
{
    /// <summary>
    /// Writes a scene as binary glTF 2.0 (.glb): the objects, names, nesting, positions and colours that
    /// <see cref="DynamicRenderMeshColladaSerializer"/> writes as COLLADA.
    ///
    /// glTF is Y-up and in metres; the scene is Z-up and in micrometres.  The points and the node translations are
    /// turned (<see cref="ToYUp"/>), so the one parent node above everything holds the scale and nothing else.
    /// Format: https://registry.khronos.org/glTF/specs/2.0/glTF-2.0.html; the constants below are its.
    /// </summary>
    public static class GltfSerializer
    {
        const uint Magic = 0x46546C67; //"glTF"
        const uint ContainerVersion = 2;
        const uint JsonChunk = 0x4E4F534A; //"JSON"
        const uint BinaryChunk = 0x004E4942; //"BIN\0"
        const int HeaderBytes = 12;
        const int ChunkHeaderBytes = 8;
        const int Alignment = 4;

        const int FloatComponent = 5126;
        const int UShortComponent = 5123;
        const int UIntComponent = 5125;
        const int VertexBuffer = 34962;
        const int IndexBuffer = 34963;
        const int VectorBytes = 3 * sizeof(float);

        public static void SerializeToFile(IColladaScene scene, string filename)
        {
            using FileStream file = File.Create(filename);
            Serialize(scene, file);
        }

        public static void Serialize(IColladaScene scene, Stream stream)
        {
            List<StructureModel> models = [.. scene.RootModels.Values.SelectMany(root => root.ModelsInTree())];
            string[] materials = [.. scene.Materials.Keys];
            JsonArray nodes = [], meshes = [], accessors = [], views = [];
            long binaryBytes = 0;

            int AddView(long bytes, int target)
            {
                views.Add(new JsonObject { ["buffer"] = 0, ["byteOffset"] = binaryBytes, ["byteLength"] = bytes, ["target"] = target });
                binaryBytes += Pad(bytes);
                return views.Count - 1;
            }

            int AddAccessor(int view, int component, int count, string type)
            {
                accessors.Add(new JsonObject { ["bufferView"] = view, ["componentType"] = component, ["count"] = count, ["type"] = type });
                return accessors.Count - 1;
            }

            int AddMesh(StructureModel model)
            {
                IReadOnlyMesh3D<IVertex3D> mesh = model.Mesh;
                int material = Array.IndexOf(materials, model.Material.Key);
                if (material < 0)
                    throw new InvalidOperationException($"{model.Name} was added below its parent after the scene had read the parent's materials.");

                int count = mesh.Vertices.Count;
                int position = AddAccessor(AddView((long)count * VectorBytes, VertexBuffer), FloatComponent, count, "VEC3");
                (Float3 min, Float3 max) = Bounds(Positions(mesh));
                accessors[position]["min"] = ToJson(min);
                accessors[position]["max"] = ToJson(max);
                int normal = AddAccessor(AddView((long)count * VectorBytes, VertexBuffer), FloatComponent, count, "VEC3");

                int indexCount = mesh.Faces.Sum(f => f.iVerts.Length);
                bool wide = NeedsWideIndices(count);
                int indices = AddAccessor(AddView((long)indexCount * (wide ? sizeof(uint) : sizeof(ushort)), IndexBuffer),
                    wide ? UIntComponent : UShortComponent, indexCount, "SCALAR");

                meshes.Add(new JsonObject
                {
                    ["name"] = model.Name,
                    ["primitives"] = new JsonArray(new JsonObject
                    {
                        ["attributes"] = new JsonObject { ["POSITION"] = position, ["NORMAL"] = normal },
                        ["indices"] = indices,
                        ["material"] = material
                    })
                });
                return meshes.Count - 1;
            }

            //Meshes are added in ModelsInTree order (parent, then its children), the order the binary part is written in.
            int AddNode(StructureModel model)
            {
                JsonObject node = new() { ["name"] = model.Name, ["translation"] = ToJson(ToYUp(model.Translation)) };
                nodes.Add(node);
                int index = nodes.Count - 1;
                if (HasFaces(model))
                    node["mesh"] = AddMesh(model);
                AddChildren(node, model.ChildStructures.Values);
                return index;
            }

            void AddChildren(JsonObject node, IEnumerable<StructureModel> children)
            {
                JsonArray indices = [.. children.Select(child => JsonValue.Create(AddNode(child)))];
                if (indices.Count > 0) //glTF does not allow empty arrays.
                    node["children"] = indices;
            }

            double scale = scene.Scale.Value;
            JsonObject scaleParent = new() { ["name"] = scene.ScaleParentName ?? scene.Title ?? "scene", ["scale"] = new JsonArray(scale, scale, scale) };
            nodes.Add(scaleParent);
            AddChildren(scaleParent, scene.RootModels.Values);

            JsonObject root = new()
            {
                ["asset"] = new JsonObject { ["version"] = "2.0", ["generator"] = "Viking" },
                ["scene"] = 0,
                ["scenes"] = new JsonArray(new JsonObject { ["name"] = scene.Title ?? "untitled", ["nodes"] = new JsonArray(0) }),
                ["nodes"] = nodes
            };
            if (materials.Length > 0)
                root["materials"] = new JsonArray([.. scene.Materials.Values.Select(ToJson)]);
            if (meshes.Count > 0)
            {
                root["meshes"] = meshes;
                root["accessors"] = accessors;
                root["bufferViews"] = views;
                root["buffers"] = new JsonArray(new JsonObject { ["byteLength"] = binaryBytes });
            }

            byte[] json = JsonSerializer.SerializeToUtf8Bytes(root);
            long total = HeaderBytes + ChunkHeaderBytes + Pad(json.Length) + (binaryBytes > 0 ? ChunkHeaderBytes + binaryBytes : 0);
            if (total > uint.MaxValue)
                throw new IOException("The mesh is too large for one glTF file (4 GB). Save fewer structures at a time, or save COLLADA.");

            using BinaryWriter writer = new(stream, System.Text.Encoding.UTF8, leaveOpen: true);
            writer.Write(Magic);
            writer.Write(ContainerVersion);
            writer.Write((uint)total);
            writer.Write((uint)Pad(json.Length));
            writer.Write(JsonChunk);
            writer.Write(json);
            WritePadding(writer, json.Length, (byte)' ');
            if (binaryBytes == 0)
                return;

            writer.Write((uint)binaryBytes);
            writer.Write(BinaryChunk);
            foreach (StructureModel model in models.Where(HasFaces))
                WriteMesh(writer, model.Mesh);
        }

        static bool HasFaces(StructureModel model) => model.Mesh.Faces.Count > 0;

        /// <summary>A 16-bit index reaches 65534; 65535 is reserved by glTF.</summary>
        static bool NeedsWideIndices(int vertexCount) => vertexCount > ushort.MaxValue;

        static void WriteMesh(BinaryWriter writer, IReadOnlyMesh3D<IVertex3D> mesh)
        {
            foreach (Float3 p in Positions(mesh))
                Write(writer, p);
            foreach (IVertex3D v in mesh.Vertices)
                Write(writer, UnitNormal(v.Normal));

            bool wide = NeedsWideIndices(mesh.Vertices.Count);
            long bytes = 0;
            foreach (int i in mesh.Faces.SelectMany(f => f.iVerts))
            {
                if (wide)
                    writer.Write((uint)i);
                else
                    writer.Write((ushort)i);
                bytes += wide ? sizeof(uint) : sizeof(ushort);
            }
            WritePadding(writer, bytes, 0);
        }

        static IEnumerable<Float3> Positions(IReadOnlyMesh3D<IVertex3D> mesh) =>
            MeshSerializer.CenteredPositions(mesh).Select(ToYUp);

        /// <summary>Z-up (x, y, z) to Y-up (x, z, -y): a quarter turn about X, so nothing is mirrored and faces keep their winding.</summary>
        static Float3 ToYUp(Geometry.Vector3 v) => new((float)v.X, (float)v.Z, (float)-v.Y);

        /// <summary>glTF asks for unit normals; a vertex without a usable one (no faces, or only degenerate ones) points up.</summary>
        static Float3 UnitNormal(Geometry.Vector3 normal)
        {
            Float3 unit = Float3.Normalize(ToYUp(normal));
            return float.IsFinite(unit.LengthSquared()) ? unit : Float3.UnitY;
        }

        static (Float3 Min, Float3 Max) Bounds(IEnumerable<Float3> points) =>
            points.Aggregate((Min: new Float3(float.PositiveInfinity), Max: new Float3(float.NegativeInfinity)),
                (box, p) => (Float3.Min(box.Min, p), Float3.Max(box.Max, p)));

        /// <summary>A matte material, as Hamr draws it.  Open sheets such as synapses are visible from both sides.</summary>
        static JsonNode ToJson(MaterialLighting material)
        {
            RgbaColor c = material.Diffuse;
            JsonObject json = new()
            {
                ["name"] = material.Key,
                ["doubleSided"] = true,
                ["pbrMetallicRoughness"] = new JsonObject
                {
                    ["baseColorFactor"] = new JsonArray(ToLinear(c.R), ToLinear(c.G), ToLinear(c.B), c.A / (double)byte.MaxValue),
                    ["metallicFactor"] = 0,
                    ["roughnessFactor"] = 1
                }
            };
            if (c.A < byte.MaxValue)
                json["alphaMode"] = "BLEND";
            return json;
        }

        /// <summary>Screen (sRGB) colour to the linear light glTF stores; IEC 61966-2-1.</summary>
        static double ToLinear(byte channel)
        {
            double c = channel / (double)byte.MaxValue;
            return c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        static JsonArray ToJson(Float3 v) => new(v.X, v.Y, v.Z);

        static void Write(BinaryWriter writer, Float3 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
        }

        static long Pad(long bytes) => (bytes + Alignment - 1) / Alignment * Alignment;

        static void WritePadding(BinaryWriter writer, long bytes, byte value)
        {
            for (long i = bytes; i < Pad(bytes); i++)
                writer.Write(value);
        }
    }
}
