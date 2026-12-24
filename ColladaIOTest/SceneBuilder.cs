using Geometry;
using Geometry.Meshing;
using MorphologyMesh;
using UnitsAndScale;

namespace ColladaIOTest
{
    /// <summary>Small scenes for the writer tests.</summary>
    internal static class SceneBuilder
    {
        public static readonly IAxisUnits Enlarged = new AxisUnits(1, "meter");
        public static readonly IAxisUnits TrueSize = new AxisUnits(1e-6, "micrometer");

        /// <summary>
        /// A tetrahedron whose three legs from <paramref name="corner"/> run along X, Y and Z with different lengths, so
        /// any swap or mirroring of axes changes it.  Faces wind outward.
        /// </summary>
        public static Mesh3D Corner(Vector3 corner, double x, double y, double z)
        {
            Vector3 normal = new Vector3(1, 2, 3); //Not unit length, and different on every axis.
            Mesh3D mesh = new();
            mesh.AddVertex(new Vertex3D(corner, normal));
            mesh.AddVertex(new Vertex3D(corner + new Vector3(x, 0, 0), normal));
            mesh.AddVertex(new Vertex3D(corner + new Vector3(0, y, 0), normal));
            mesh.AddVertex(new Vertex3D(corner + new Vector3(0, 0, z), normal));
            mesh.AddFace(0, 2, 1);
            mesh.AddFace(0, 1, 3);
            mesh.AddFace(0, 3, 2);
            mesh.AddFace(1, 2, 3);
            return mesh;
        }

        /// <summary>A flat strip with the given number of vertices (at least 3).</summary>
        public static Mesh3D Strip(int vertices)
        {
            Mesh3D mesh = new();
            for (int i = 0; i < vertices; i++)
                mesh.AddVertex(new Vertex3D(new Vector3(i, i % 2, 0), Vector3.UnitZ));
            for (int i = 0; i + 2 < vertices; i++)
                mesh.AddFace(i, i + 1, i + 2);
            return mesh;
        }

        public static StructureModel Model(ulong id, string type, IReadOnlyMesh3D<IVertex3D> mesh, RgbaColor color, Vector3 position) =>
            new(id, mesh, new MaterialLighting($"Type{type}", color), StructureModel.CreateDisplayName(id, type)) { Translation = position };

        /// <summary>A translucent cell with two synapses of one type, one of which holds a grandchild, beside a gray boundary.</summary>
        public static BasicColladaView Scene(IAxisUnits unit, string scaleParentName)
        {
            StructureModel cell = Model(10, "Cell", Corner(new Vector3(1000, 2000, 3000), 5000, 7000, 11000), new RgbaColor(0, 128, 255, 127), new Vector3(100, 200, 30));
            StructureModel first = Model(20, "PSD", Corner(Vector3.Zero, 100, 200, 300), RgbaColor.FromRgb(200, 50, 10), new Vector3(101, 203, 35));
            StructureModel second = Model(21, "PSD", Corner(Vector3.Zero, 300, 100, 200), RgbaColor.FromRgb(200, 50, 10), new Vector3(99, 198, 28));
            StructureModel grandchild = Model(30, "Raft", Corner(Vector3.Zero, 10, 30, 20), RgbaColor.FromRgb(1, 2, 3), new Vector3(99.5, 198.25, 28.125));
            second.AddChild(grandchild);
            //AddChild makes a position relative to the parent as it is then, so the inner family is built first.
            cell.AddChild(first);
            cell.AddChild(second);

            BasicColladaView scene = new(unit, null) { SceneTitle = "test", ScaleParentName = scaleParentName };
            scene.Add(Model(999, null, Strip(5), new RgbaColor(0x7F, 0x7F, 0x7F, 0x7F), new Vector3(1, 2, 3)));
            scene.Add(cell);
            return scene;
        }
    }
}
