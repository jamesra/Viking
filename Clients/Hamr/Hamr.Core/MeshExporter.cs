using AnnotationVizLib;
using ColladaIO;
using Geometry.Meshing;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Hamr.Core
{
    /// <summary>
    /// One meshed structure to export: its graph, its finished plan (may be null when it had no slices) and the
    /// origin its slice graph subtracted.
    /// </summary>
    public sealed class MeshedStructure(MorphologyGraph graph, MeshAssemblyPlanner plan, Geometry.Vector2 sliceOrigin)
    {
        public MorphologyGraph Graph { get; } = graph;
        public MeshAssemblyPlanner Plan { get; } = plan;
        public Geometry.Vector2 SliceOrigin { get; } = sliceOrigin;

        /// <summary>True once the root composite is final and safe to export.</summary>
        public bool IsAssembled => Plan != null && Plan.MeshAssembledEvent.IsSet;

        /// <summary>
        /// Where this structure belongs in volume coordinates: the center of its own annotations.
        ///
        /// The Collada serializer strips each mesh to its own AABB center, so the node translation is what
        /// decides where the structure lands, and anchoring it to the annotations makes the export independent
        /// of both the frame the mesh was built in and any drift between the mesh and the contours it came from.
        /// It is deliberately not the render-time placement offset: that offset is the inverse of the slice-graph
        /// frame, and for a child meshed in its parent's frame it is the parent's center.
        /// </summary>
        public Geometry.Vector3 VolumePlacementCenter
        {
            get
            {
                if (Graph.Nodes.Count > 0)
                    return Graph.NodesBoundingBox.CenterPoint;

                var composite = Plan?.Root?.MeshModel?.composite;
                if (composite is not null && composite.Vertices.Count > 0)
                {
                    Geometry.Vector3 center = composite.BoundingBox.CenterPoint;
                    return new Geometry.Vector3(center.X + SliceOrigin.X, center.Y + SliceOrigin.Y, center.Z);
                }

                return new Geometry.Vector3(SliceOrigin.X, SliceOrigin.Y, 0);
            }
        }
    }

    /// <summary>
    /// COLLADA export of meshed structures.  Colours come from the caller so the export matches what its view draws.
    /// </summary>
    public static class MeshExporter
    {
        /// <summary>Scene file title used by the -o export and File → Save Mesh.</summary>
        public const string SceneTitle = "BajajMultitest";

        /// <summary>Where Save Mesh writes when no output folder was given.</summary>
        public static string DefaultOutputPath => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Morphology");

        /// <summary>
        /// Offset applied to boundary type IDs so they cannot collide with cell structure IDs on Collada export.
        /// Two extra decimal digits past the largest structure ID.
        /// </summary>
        public static ulong StructureTypeIdOffset(ulong maxId)
        {
            if (maxId == 0)
                return 100UL;

            int digits = (int)Math.Floor(Math.Log10(maxId)) + 1;
            return (ulong)Math.Pow(10, digits + 2);
        }

        /// <summary>
        /// Collada material key: one shared material per structure type so Blender can select-linked-by-material.
        /// </summary>
        public static string MaterialKey(MorphologyGraph structureGraph)
        {
            var type = structureGraph?.structure?.Type;
            if (type != null)
                return MaterialLighting.CreateKey(COLORSOURCE.STRUCTURETYPE, type.ID);
            return MaterialLighting.CreateKey(COLORSOURCE.STRUCTURE, structureGraph.StructureID);
        }

        /// <summary>Outliner name: StructureID-TypeLabel so sibling synapses stay distinguishable.</summary>
        public static string StructureDisplayName(MorphologyGraph structureGraph) =>
            StructureModel.CreateDisplayName(structureGraph.StructureID, structureGraph?.structure?.Type?.Name);

        /// <summary>
        /// Write every structure (children nested under their parent) and every boundary surface to
        /// <c>{outputDir}/{title}.dae</c>.
        /// </summary>
        /// <param name="rootGraph">The loaded root graph; its XY scale sets the scene unit.</param>
        /// <param name="structures">Structures in the order they are added to the scene.</param>
        public static void SaveScene(
            string title,
            string outputDir,
            MorphologyGraph rootGraph,
            IReadOnlyList<MeshedStructure> structures,
            IEnumerable<BoundarySurfaceViewModel> boundaries,
            Func<MorphologyGraph, RgbaColor> colorForGraph)
        {
            outputDir ??= DefaultOutputPath;

            BasicColladaView ColladaView = new(rootGraph.scale.X, null)
            {
                SceneTitle = title
            };

            ulong max_id = structures.Count == 0 ? 0UL : structures.Max(s => s.Graph.StructureID);
            ulong structure_type_id_adjustment = StructureTypeIdOffset(max_id);

            foreach (var boundary in boundaries ?? [])
            {
                RgbaColor color = RgbaColor.FromArgb(0x7F, 0x7F, 0x7F, 0x7F);
                ulong structure_id = boundary.Type.ID + structure_type_id_adjustment;
                StructureModel rootModel = new(structure_id, boundary.Mesh,
                    new MaterialLighting(MaterialLighting.CreateKey(COLORSOURCE.STRUCTURETYPE, structure_id), color))
                {
                    Translation = boundary.Center * 0.001
                };

                ColladaView.Add(rootModel);
            }

            Dictionary<ulong, StructureModel> modelsById = [];

            foreach (var structure in structures)
            {
                if (structure.Plan is null || structure.Graph is null)
                    continue;

                ulong structure_id = structure.Graph.StructureID;
                if (structure.Plan.Root.MeshModel != null)
                {
                    var mesh = structure.Plan.Root.MeshModel.composite;
                    StructureModel rootModel = new(structure_id, mesh,
                        new MaterialLighting(MaterialKey(structure.Graph), colorForGraph(structure.Graph)),
                        StructureDisplayName(structure.Graph))
                    {
                        Translation = structure.VolumePlacementCenter * 0.001
                    };

                    modelsById[structure_id] = rootModel;
                }
            }

            foreach (var structure in structures)
            {
                if (!modelsById.TryGetValue(structure.Graph.StructureID, out StructureModel model))
                    continue;

                MorphologyGraph parentGraph = structure.Graph.Parent;
                if (parentGraph != null && parentGraph.StructureID != 0 && modelsById.TryGetValue(parentGraph.StructureID, out StructureModel parentModel))
                    parentModel.AddChild(model);
                else
                    ColladaView.Add(model);
            }

            DirectoryInfo fInfo = new(outputDir);
            if (fInfo.Exists == false)
                fInfo.Create();

            var outputFile = System.IO.Path.Combine(outputDir, title + ".dae");
            DynamicRenderMeshColladaSerializer.SerializeToFile(ColladaView, outputFile);
        }

        /// <summary>
        /// Write one structure to <c>{outputDir}/Morphology-{StructureID}.dae</c>.
        /// </summary>
        /// <param name="rootGraph">The loaded root graph; its XY scale sets the scene unit.</param>
        /// <param name="Position">Volume-space node translation, before the micron scaling applied here.</param>
        public static void SaveStructure(
            IReadOnlyMesh3D<IVertex3D> mesh,
            Geometry.Vector3 Position,
            MorphologyGraph structureGraph,
            MorphologyGraph rootGraph,
            Func<MorphologyGraph, RgbaColor> colorForGraph,
            string outputDir = null)
        {
            outputDir = outputDir ?? DefaultOutputPath;
            ulong structure_id = structureGraph.StructureID;

            BasicColladaView ColladaView = new(rootGraph.scale.X, null)
            {
                SceneTitle = $"Structure #{structure_id}"
            };

            StructureModel rootModel = new(structure_id, mesh,
                new MaterialLighting(MaterialKey(structureGraph), colorForGraph(structureGraph)),
                StructureDisplayName(structureGraph))
            {
                Translation = Position * 0.001
            };

            ColladaView.Add(rootModel);

            DirectoryInfo fInfo = new(outputDir);
            if (fInfo.Exists == false)
                fInfo.Create();

            var outputFile = System.IO.Path.Combine(outputDir ?? DefaultOutputPath, $"Morphology-{structure_id}.dae");

            DynamicRenderMeshColladaSerializer.SerializeToFile(ColladaView, outputFile);
        }

        /// <summary>
        /// The -o export: the whole scene, then one file per assembled structure.  Failures are reported on the
        /// console and do not stop the other files.
        /// </summary>
        public static void SaveAll(
            string outputDir,
            MorphologyGraph rootGraph,
            IReadOnlyList<MeshedStructure> structures,
            IEnumerable<BoundarySurfaceViewModel> boundaries,
            Func<MorphologyGraph, RgbaColor> colorForGraph)
        {
            try
            {
                SaveScene(SceneTitle, outputDir, rootGraph, structures, boundaries, colorForGraph);
            }
            catch (Exception e)
            {
                Console.WriteLine($"Could not save scene output mesh to {outputDir}.\nException:{e}");
            }

            foreach (var structure in structures)
            {
                try
                {
                    if (structure.IsAssembled)
                        SaveStructure(structure.Plan.Root.MeshModel.composite, structure.VolumePlacementCenter, structure.Graph, rootGraph, colorForGraph, outputDir);
                }
                catch (Exception e)
                {
                    Console.WriteLine($"Could not save Structure #{structure?.Graph?.StructureID} output mesh to {outputDir}.\nException:{e}");
                }
            }
        }
    }
}
