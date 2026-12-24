using AnnotationVizLib;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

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
    /// Writes meshed structures to glTF or COLLADA files.  Colours come from the caller so the export matches what its view draws.
    /// </summary>
    public static class MeshExporter
    {
        /// <summary>Scene file title used by the -o export.</summary>
        public const string SceneTitle = "BajajMultitest";

        /// <summary>FOLDERID_Downloads of the Windows SDK's KnownFolders.h.  Environment.SpecialFolder has no Downloads.</summary>
        static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

        /// <summary>
        /// Where Save Mesh starts, the PrintScreen key writes and the window puts its failed-slice report: the person's
        /// Downloads folder, also when they moved it.  Windows' Controlled folder access protects Documents by default.
        /// </summary>
        public static string DefaultOutputPath =>
            SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out string path) >= 0
                ? path
                : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
        static extern int SHGetKnownFolderPath(in Guid folderId, uint flags, IntPtr token, out string path);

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
        /// Write every finished structure (children nested under their parent) and every boundary surface to one file.
        /// A structure that is still meshing is left out.
        /// </summary>
        /// <param name="label">Volume and structures, for the name of the object above the mesh (<see cref="MeshFileNames.Label(string, IReadOnlyList{ulong})"/>).</param>
        /// <param name="structures">Structures in the order they are added to the scene.</param>
        public static void SaveScene(
            string path,
            MeshFileType fileType,
            string label,
            IReadOnlyList<MeshedStructure> structures,
            IEnumerable<BoundarySurfaceViewModel> boundaries,
            Func<MorphologyGraph, RgbaColor> colorForGraph)
        {
            BasicColladaView scene = CreateScene(Path.GetFileNameWithoutExtension(path), fileType, label);

            ulong max_id = structures.Count == 0 ? 0UL : structures.Max(s => s.Graph.StructureID);
            ulong structure_type_id_adjustment = StructureTypeIdOffset(max_id);

            foreach (var boundary in boundaries ?? [])
            {
                RgbaColor color = RgbaColor.FromArgb(0x7F, 0x7F, 0x7F, 0x7F);
                ulong structure_id = boundary.Type.ID + structure_type_id_adjustment;
                StructureModel rootModel = new(structure_id, boundary.Mesh,
                    new MaterialLighting(MaterialLighting.CreateKey(COLORSOURCE.STRUCTURETYPE, structure_id), color))
                {
                    Translation = boundary.Center * StructureModel.MicrometersPerNanometer
                };

                scene.Add(rootModel);
            }

            //The composite of an unfinished structure still changes on worker threads.
            MeshedStructure[] finished = [.. structures.Where(s => s.IsAssembled && s.Plan.Root.MeshModel != null)];
            if (finished.Length == 0 && scene.RootModels.Count == 0)
                throw new InvalidOperationException("There is no finished mesh to save.");

            Dictionary<ulong, StructureModel> modelsById = [];
            foreach (var structure in finished)
                modelsById[structure.Graph.StructureID] = CreateModel(structure, colorForGraph);

            foreach (var structure in finished)
            {
                StructureModel model = modelsById[structure.Graph.StructureID];
                MorphologyGraph parentGraph = structure.Graph.Parent;
                if (parentGraph != null && parentGraph.StructureID != 0 && modelsById.TryGetValue(parentGraph.StructureID, out StructureModel parentModel))
                    parentModel.AddChild(model);
                else
                    scene.Add(model);
            }

            WriteThenReplace(path, temporary => fileType.Write(scene, temporary));
        }

        /// <summary>
        /// Write each finished structure to its own <c>{outputDir}/Morphology-{StructureID}.dae</c>.  A failure is
        /// passed to <paramref name="failed"/> with the file's path and does not stop the other files.
        /// </summary>
        /// <param name="volume">The volume's name, for the name of the object above each mesh.</param>
        public static void SaveEachStructure(
            string outputDir,
            string volume,
            IEnumerable<MeshedStructure> structures,
            Func<MorphologyGraph, RgbaColor> colorForGraph,
            Action<string, Exception> failed)
        {
            foreach (MeshedStructure structure in structures.Where(s => s.IsAssembled))
            {
                ulong id = structure.Graph.StructureID;
                string path = Path.Combine(outputDir, $"Morphology-{id}.dae");
                try
                {
                    BasicColladaView scene = CreateScene($"Structure #{id}", MeshFileType.ColladaEnlarged, MeshFileNames.Label(volume, [id]));
                    scene.Add(CreateModel(structure, colorForGraph));
                    WriteThenReplace(path, temporary => MeshFileType.ColladaEnlarged.Write(scene, temporary));
                }
                catch (Exception e)
                {
                    failed(path, e);
                }
            }
        }

        /// <summary>
        /// The -o export: the whole scene, then one file per finished structure.  A failure does not stop the other files.
        /// </summary>
        /// <returns>What went wrong, one message per file that was not written.</returns>
        /// <param name="volumeName">The volume's name when it is known; otherwise it is read from the endpoint.</param>
        public static List<string> SaveAll(
            string outputDir,
            MeshingOptions options,
            string volumeName,
            MorphologyGraph rootGraph,
            IReadOnlyList<MeshedStructure> structures,
            IEnumerable<BoundarySurfaceViewModel> boundaries,
            Func<MorphologyGraph, RgbaColor> colorForGraph)
        {
            List<string> failures = [];
            void Report(string path, Exception e)
            {
                System.Diagnostics.Trace.WriteLine($"Could not save {path}: {e}");
                failures.Add(MeshFileNames.FailureMessage(path, e));
            }

            string scenePath = Path.Combine(outputDir, SceneTitle + MeshFileType.ColladaEnlarged.Extension);
            try
            {
                SaveScene(scenePath, MeshFileType.ColladaEnlarged, MeshFileNames.Label(options, volumeName, rootGraph), structures, boundaries, colorForGraph);
            }
            catch (Exception e)
            {
                Report(scenePath, e);
            }

            SaveEachStructure(outputDir, MeshFileNames.Volume(options, volumeName), structures, colorForGraph, Report);
            return failures;
        }

        static BasicColladaView CreateScene(string title, MeshFileType fileType, string label) => new(fileType.Unit, null)
        {
            SceneTitle = title,
            ScaleParentName = $"{label} ({fileType.ScaleNote})"
        };

        static StructureModel CreateModel(MeshedStructure structure, Func<MorphologyGraph, RgbaColor> colorForGraph) =>
            new(structure.Graph.StructureID, structure.Plan.Root.MeshModel.composite,
                new MaterialLighting(MaterialKey(structure.Graph), colorForGraph(structure.Graph)),
                StructureDisplayName(structure.Graph))
            {
                Translation = structure.VolumePlacementCenter * StructureModel.MicrometersPerNanometer
            };

        /// <summary>
        /// Have <paramref name="write"/> fill a temporary file beside <paramref name="path"/>, then put it in place, so a
        /// save that fails leaves an older file as it was.
        /// </summary>
        internal static void WriteThenReplace(string path, Action<string> write)
        {
            string folder = Path.GetDirectoryName(Path.GetFullPath(path));
            Directory.CreateDirectory(folder);

            //Find out before the long part, and with the error that says why, that the older file cannot be replaced.
            if (File.Exists(path))
                File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None).Dispose();

            string temporary = Path.Combine(folder, $"{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
            try
            {
                write(temporary);
                File.Move(temporary, path, overwrite: true);
            }
            finally
            {
                File.Delete(temporary); //Gone already after a successful move.
            }
        }
    }
}
