using Geometry;
using Geometry.Meshing;
using MorphologyMesh;
using System.Collections.Generic;
using System.Linq;


namespace ColladaIO
{
    class MeshSerializer
    {
        /// <summary>
        /// Generates geometry for mesh.  All meshes are translated so the center of the bounding box is at 0,0,0 before generating geometry.
        /// Callers should translate geometry models as needed in the Collada Scene
        /// </summary>
        /// <param name="mesh"></param>
        /// <param name="name"></param>
        /// <param name="MaterialName"></param>
        /// <returns></returns>
        public static geometry_type CreateGeometry(IReadOnlyMesh3D<IVertex3D> mesh, string name, string MaterialName)
        {
            string idName = StructureModel.ToColladaXmlId(name) ?? "geometry";
            geometry_type geometry = new()
            {
                id = idName + "-geometry",
                name = idName
            };

            //Do not create geometry if we have no faces
            if (mesh.Faces.Count == 0)
                return null;

            geometry.Item = CreateMesh(mesh, geometry.id, MaterialName);

            return geometry;
        }

        private static mesh_type CreateMesh(IReadOnlyMesh3D<IVertex3D> mesh, string id, string MaterialName)
        {
            mesh_type dae_mesh = new();

            List<source_type> listSources =
            [
                CreateSource([.. CenteredPositions(mesh)], id, "positions"),
                CreateSource([.. mesh.Vertices.Select(v => v.Normal)], id, "normals")
            ];

            dae_mesh.source = [.. listSources];

            dae_mesh.vertices = new vertices_type
            {
                id = id + "-verticies"
            };

            input_local_type input_type = new()
            {
                source = string.Format("#{0}-{1}", id, "positions"),
                semantic = "POSITION"
            };

            dae_mesh.vertices.input = [input_type];

            dae_mesh.Items = [CreateTriangles(mesh.Faces, id, MaterialName)];

            return dae_mesh;
        }

        /// <summary>The points in micrometers, around the center of the mesh's bounding box.</summary>
        internal static IEnumerable<Vector3> CenteredPositions(IReadOnlyMesh3D<IVertex3D> mesh)
        {
            Vector3 center = -mesh.BoundingBox.CenterPoint;
            return mesh.Vertices.Select(v => (v.Position + center) * StructureModel.MicrometersPerNanometer);
        }

        private static source_type CreateSource(Vector3[] verticies, string id, string array_type)
        {
            source_type source = new()
            {
                id = string.Format("{0}-{1}", id, array_type),
                name = array_type
            };

            float_array_type float_array = new()
            {
                id = string.Format("{0}-{1}-{2}", id, array_type, "array"),
                count = (ulong)verticies.LongLength * 3,

                Text = [.. verticies.SelectMany(v => v.Coords)]
            };

            source.Item = float_array;
            source.technique_common = CreateStandardTechniqueForXYZ(verticies.LongLength, float_array.id);

            return source;
        }

        private static source_typeTechnique_common CreateStandardTechniqueForXYZ(long ItemCount, string source_id)
        {
            source_typeTechnique_common technique = new()
            {
                accessor = new accessor_type
                {
                    param = CreateXYZFloatParams(),
                    count = (ulong)ItemCount,
                    source = string.Format("#{0}", source_id),
                    stride = 3
                }
            };

            return technique;
        }

        private static param_type[] CreateXYZFloatParams()
        {
            param_type X = new()
            {
                name = "X",
                type = "float"
            };

            param_type Y = new()
            {
                name = "Y",
                type = "float"
            };

            param_type Z = new()
            {
                name = "Z",
                type = "float"
            };

            return [X, Y, Z];
        }

        private static triangles_type CreateTriangles(ICollection<IFace> faces, string id, string MaterialName)
        {
            triangles_type triangles = new()
            {
                count = (ulong)faces.Count,
                material = MaterialName
            };
            input_local_offset_type vertexInput = new();
            input_local_offset_type normalInput = new();

            vertexInput.offset = 0;
            vertexInput.semantic = "VERTEX";
            vertexInput.source = '#' + id + "-verticies";

            normalInput.offset = 0;
            normalInput.semantic = "NORMAL";
            normalInput.source = '#' + id + "-normals";

            triangles.input = [vertexInput, normalInput];
            triangles.p = new ColladaIO.p_type();

            List<int> listFaceIndicies = [.. faces.SelectMany(f => f.iVerts)];
            triangles.p.Text = [.. listFaceIndicies.Select(i => System.Convert.ToUInt64(i))];

            return triangles;
        }
    }
}
