using Viking.AnnotationServiceTypes.Interfaces;
using AnnotationVizLib;
using Geometry;
using Geometry.Meshing;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using UnitsAndScale;
using MathNet.Numerics;
using System;

namespace MorphologyMesh
{
    public class MaterialLighting
    {
        /// <summary>
        /// Helper function to create consistent key names for structure materials.
        /// </summary>
        /// <param name="source"></param>
        /// <param name="structure"></param>
        /// <returns></returns>
        public static string CreateKey(COLORSOURCE source, IStructureReadOnly structure)
        {
            return source switch
            {
                COLORSOURCE.STRUCTURE => string.Format("Structure{0}", structure.ID),
                COLORSOURCE.STRUCTURETYPE => string.Format("Type{0}", structure.TypeID),
                COLORSOURCE.LOCATION => string.Format("Structure{0}", structure.ID),
                _ => string.Format("Default"),
            };
        }

        /// <summary>
        /// Helper function to create consistent key names for structure materials.
        /// </summary>
        /// <param name="source"></param>
        /// <param name="structure"></param>
        /// <returns></returns>
        public static string CreateKey(COLORSOURCE source, ulong ID)
        {
            return source switch
            {
                COLORSOURCE.STRUCTURE => string.Format("Structure{0}", ID),
                COLORSOURCE.STRUCTURETYPE => string.Format("Type{0}", ID),
                COLORSOURCE.LOCATION => string.Format("Structure{0}", ID),
                _ => string.Format("Default"),
            };
        }

        /// <summary>
        /// Unique name for this material
        /// </summary>
        public readonly string Key = null;

        public RgbaColor Diffuse = RgbaColor.Empty;
        public RgbaColor Reflective = RgbaColor.Empty;
        public double Reflectivity = 0;
        public double RefractionIndex = 0;

        public MaterialLighting(string key, RgbaColor color)
        {
            Key = key;
            Diffuse = color;
            Reflective = color;
        }

        public MaterialLighting(COLORSOURCE source, IStructureReadOnly structure, RgbaColor color)
        {
            Key = CreateKey(source, structure);
            Diffuse = color;
            Reflective = color;
        }

        public string FXName => Key + "-fx";
    }

    public class StructureModel
    {
        public StructureModel(ulong id, IReadOnlyMesh3D<IVertex3D> mesh, MaterialLighting mat, string displayName = null)
        {
            ID = id;
            Mesh = mesh;
            Material = mat;
            Name = string.IsNullOrWhiteSpace(displayName) ? CreateDisplayName(id, null) : displayName;
        }

        /// <summary>Meshes are built in nanometers; <see cref="Translation"/> and saved points are in micrometers.</summary>
        public const double MicrometersPerNanometer = 0.001;

        public readonly ulong ID;

        private string _name;

        /// <summary>
        /// Blender/Collada outliner name: <c>StructureID-TypeLabel</c> (e.g. 9025-Cell).
        /// Leading digits are allowed here; <see cref="GeometryId"/> is the NCName used in XML ids.
        /// nchar padding in the type label is collapsed so it does not appear in the outliner.
        /// Uniqueness stays on <see cref="NodeName"/>.
        /// </summary>
        public string Name
        {
            get => _name;
            set => _name = CollapseOutlinerWhitespace(value) ?? CreateDisplayName(ID, null);
        }

        /// <summary>
        /// Collada outliner name: StructureID, then '-' and the trimmed structure-type label.
        /// </summary>
        public static string CreateDisplayName(ulong structureId, string typeLabel)
        {
            string label = typeLabel?.Trim();
            if (string.IsNullOrWhiteSpace(label))
                return structureId.ToString();
            return $"{structureId}-{label}";
        }

        /// <summary>
        /// NCName prefix for geometry/source ids. Differs from <see cref="Name"/> when the
        /// outliner name starts with a digit — XML ids cannot.
        /// </summary>
        public string GeometryId => ToColladaXmlId(Name) ?? $"id-{ID}";

        /// <summary>
        /// Collapse padding and other whitespace so the result is a legal XML NCName for Collada ids.
        /// </summary>
        public static string ToColladaXmlId(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return null;

            System.Text.StringBuilder id = new(displayName.Length);
            bool pendingSeparator = false;
            foreach (char c in displayName.Trim())
            {
                if (char.IsWhiteSpace(c) || c == '-')
                {
                    pendingSeparator = id.Length > 0;
                    continue;
                }

                if (char.IsLetterOrDigit(c) || c == '_' || c == '.')
                {
                    if (pendingSeparator)
                    {
                        id.Append('-');
                        pendingSeparator = false;
                    }

                    id.Append(c);
                }
            }

            if (id.Length == 0)
                return null;

            return char.IsLetter(id[0]) || id[0] == '_' ? id.ToString() : "id-" + id;
        }

        static string CollapseOutlinerWhitespace(string displayName)
        {
            if (string.IsNullOrWhiteSpace(displayName))
                return null;

            string[] tokens = displayName.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return tokens.Length == 0 ? null : string.Join(" ", tokens);
        }

        public string NodeName => $"NodeID-{ID}";

        public string GeometryURL
        {
            get; set;
        }

        /// <summary>
        /// url to use in the <node> elements within the <library visual scenes> element
        /// </summary>
        public string InstanceURL => GeometryURL is null ? "#" + NodeName : string.Format("{0}#{1}", GeometryURL, NodeName);


        public readonly IReadOnlyMesh3D<IVertex3D> Mesh;

        public readonly MaterialLighting Material;

        private readonly SortedList<ulong, StructureModel> _ChildStructures = [];

        public IReadOnlyDictionary<ulong, StructureModel> ChildStructures => _ChildStructures as IReadOnlyDictionary<ulong, StructureModel>;

        private Vector3 _Translation;

        /// <summary>
        /// The translation vector required to place the model's bounding box center at 0,0,0
        /// </summary>
        public Vector3 Translation
        {
            get => _Translation;
            set => _Translation = value;
        }

        /// <summary>
        /// Add a child structure and translate it to the correct position relative to our model
        /// </summary>
        /// <param name="model"></param>
        public void AddChild(StructureModel child)
        {
            child.Translation -= this.Translation;
            _ChildStructures.Add(child.ID, child);
        }

        /// <summary>
        /// Return the model and all child models recursively
        /// </summary>
        /// <returns></returns>
        public List<StructureModel> ModelsInTree()
        {
            List<StructureModel> listModel =
            [
                this, .. this.ChildStructures.Values.SelectMany(cs => cs.ModelsInTree())
            ];
            return listModel;
        }
    }

    /// <summary>
    /// An interface to an object that describes a scene the ColladaIO package can serialize
    /// </summary>
    public interface IColladaScene
    {

        string Title { get; }

        /// <summary>
        /// Meters per scene unit, and the unit's name: { 1E-6, "micrometer" } for a true-size scene in micrometers.
        /// The same in all three axes.
        /// </summary>
        UnitsAndScale.IAxisUnits Scale { get; }

        /// <summary>
        /// Name of one parent object above everything in the scene, which tells a person what scale the file has.
        /// Null leaves it out of COLLADA files.
        /// </summary>
        string ScaleParentName { get; }

        IReadOnlyDictionary<ulong, StructureModel> RootModels { get; }
        IReadOnlyDictionary<ulong, StructureModel> StructureModels { get; }
        IReadOnlyDictionary<string, MaterialLighting> Materials { get; }
    }

    /// <summary>
    /// A simple implementation of a Collada scene that assumes all meshes are generated and contained in StructureModels that will be added to the scene by the caller
    /// </summary>
    public class BasicColladaView : IColladaScene
    {
        public string SceneTitle = null;

        public string ScaleParentName { get; init; }

        readonly StructureColorMap Colormap = null;

        public SortedDictionary<ulong, StructureModel> RootModels = [];

        public SortedDictionary<ulong, StructureModel> StructureModels = [];

        public SortedDictionary<string, MaterialLighting> Materials = [];

        #region IColladaScene
        string IColladaScene.Title => SceneTitle;

        public IAxisUnits Scale { get; private set; }

        IReadOnlyDictionary<ulong, StructureModel> IColladaScene.RootModels => RootModels;

        IReadOnlyDictionary<ulong, StructureModel> IColladaScene.StructureModels => StructureModels;

        IReadOnlyDictionary<string, MaterialLighting> IColladaScene.Materials => Materials;
        #endregion


        public BasicColladaView(IAxisUnits scale, StructureMorphologyColorMap colormap)
        {
            Colormap = colormap;
            Colormap ??= new StructureColorMap(null, null);

            this.Scale = scale;
        }

        /// <summary>
        /// Add a root level structure to the view
        /// </summary>
        /// <param name="structure"></param>
        public void Add(StructureModel structure)
        {
            RootModels[structure.ID] = structure;
            AddModel(structure);
        }

        /// <summary>
        /// Add a structure, and all of its children, to the scene
        /// </summary>
        /// <param name="model"></param>
        /// <returns></returns>
        private StructureModel AddModel(IStructureReadOnly structure, IReadOnlyMesh3D<IVertex3D> structureMesh)
        {
            COLORSOURCE source = COLORSOURCE.STRUCTURE;
            var sd = Colormap.GetColor(structure, out source);
            RgbaColor color = new(sd.R, sd.G, sd.B, sd.A);

            MaterialLighting material = GetOrAddMaterial(source, structure, color);
            StructureModel model = new(structure.ID, structureMesh, material);

            AddModel(model);

            return model;
        }

        /// <summary>
        /// Add a structure, and all of its children, to the scene
        /// </summary>
        private void AddModel(StructureModel model)
        {
            StructureModels[model.ID] = model;
            GetOrAddMaterial(model.Material);

            foreach (var child in model.ChildStructures.Values)
            {
                AddModel(child);
            }
        }

        /// <summary>
        /// Ensure the material is added to our dictionary and return the key
        /// </summary>
        /// <param name="source"></param>
        /// <param name="structure"></param>
        /// <returns></returns>
        private MaterialLighting GetOrAddMaterial(MaterialLighting material)
        {
            MaterialLighting matLighting = material;
            if (Materials.TryGetValue(matLighting.Key, out var existingMaterial))
            {
                matLighting = existingMaterial;
            }
            else
            {
                Materials.Add(matLighting.Key, matLighting);
            }

            return matLighting;
        }

        /// <summary>
        /// Ensure the material is added to our dictionary and return the key
        /// </summary>
        /// <param name="source"></param>
        /// <param name="structure"></param>
        /// <returns></returns>
        private MaterialLighting GetOrAddMaterial(COLORSOURCE source, IStructureReadOnly structure, RgbaColor color)
        {
            MaterialLighting matLighting = new(source, structure, color);
            if (Materials.TryGetValue(matLighting.Key, out var material))
            {
                matLighting = material;
            }
            else
            {
                Materials.Add(matLighting.Key, matLighting);
            }

            return matLighting;
        }
    }

    /// <summary>
    /// Converts a MorphologyGraph into a ColladaScene
    /// </summary>
    public class MorphologyColladaView : IColladaScene
    {
        public readonly IScale Scale;

        public string SceneTitle = null;

        readonly StructureMorphologyColorMap Colormap = null;

        public SortedDictionary<ulong, StructureModel> RootModels = [];

        public SortedDictionary<ulong, StructureModel> StructureModels = [];

        public SortedDictionary<string, MaterialLighting> Materials = [];

        #region IColladaScene
        string IColladaScene.Title => SceneTitle;

        IAxisUnits IColladaScene.Scale => Scale.X;

        string IColladaScene.ScaleParentName => null;

        IReadOnlyDictionary<ulong, StructureModel> IColladaScene.RootModels => RootModels;

        IReadOnlyDictionary<ulong, StructureModel> IColladaScene.StructureModels => StructureModels;

        IReadOnlyDictionary<string, MaterialLighting> IColladaScene.Materials => Materials;
        #endregion


        public MorphologyColladaView(UnitsAndScale.IScale scale, StructureMorphologyColorMap colormap)
        {
            Colormap = colormap;
            Colormap ??= new StructureMorphologyColorMap(null, null, null);

            Scale = scale;
        }

        /// <summary>
        /// Add a root level structure to the view
        /// </summary>
        /// <param name="structure"></param>
        public void Add(MorphologyGraph structure)
        {
            if (structure.Nodes.Count > 0)
            {
                StructureModel rootModel = AddModel(structure);
                RootModels[rootModel.ID] = rootModel;
            }
            else
            {
                foreach (var child in structure.Subgraphs.Values)
                {
                    Add(child);
                }
            }
        }

        private StructureModel AddModel(MorphologyGraph structure) => throw new NotImplementedException("Look at BajajMultiTest.SaveMeshes before putting this in production.");/*
            //MeshGraph meshGraph = structure.ConvertToMeshGraph();
            //SmoothMeshGenerator.Generate(meshGraph);
            //DynamicRenderMesh<ulong> structureMesh = TopologyMeshGenerator.Generate(meshGraph);
            SliceGraph graph = await SliceGraph.Create(structure);
            var bajaj_mesh = await BajajMeshGenerator.ConvertToMesh(graph, null);
            Debug.Assert(bajaj_mesh.Count == 1);
            var structureMesh = bajaj_mesh[0];
            StructureModel model = null;

            if (structureMesh != null)
            {
                structureMesh.Scale(0.001);
                var sd = Colormap.GetColor(structure, out COLORSOURCE source);
                RgbaColor color = new(sd.R, sd.G, sd.B, sd.A);

                MaterialLighting material = GetOrAddMaterial(source, structure.structure, color);
                model = new MorphologyMesh.StructureModel(structure.StructureID, structureMesh, material);

                StructureModels[structure.StructureID] = model;
            }

            foreach(var child in structure.Subgraphs.Values)
            {
                StructureModel childModel = await AddModel(child);
                model?.AddChild(childModel);
            } 

            return model;
            */

        /// <summary>
        /// Ensure the material is added to our dictionary and return the key
        /// </summary>
        /// <param name="source"></param>
        /// <param name="structure"></param>
        /// <returns></returns>
        private MaterialLighting GetOrAddMaterial(COLORSOURCE source, IStructureReadOnly structure, RgbaColor color)
        {
            MaterialLighting matLighting = new(source, structure, color);
            if (Materials.TryGetValue(matLighting.Key, out var material))
            {
                matLighting = material;
            }
            else
            {
                Materials.Add(matLighting.Key, matLighting);
            }

            return matLighting;
        }
    }
}
