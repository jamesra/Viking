using ColladaIO;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnitsAndScale;

namespace Hamr.Core
{
    /// <summary>
    /// One kind of file a mesh can be saved as: the format and how large the mesh opens in other programs.  The points
    /// are micrometers in all of them; <paramref name="Unit"/> is what one of them is worth in the file.
    /// </summary>
    /// <param name="Label">Shown in the save dialog.</param>
    /// <param name="Extension">With its dot.</param>
    /// <param name="Write">Writes a scene to a path.</param>
    /// <param name="Unit">Meters per micrometer of tissue in the file.</param>
    /// <param name="ScaleNote">The scale, as the name of the object above the mesh states it.</param>
    public sealed record MeshFileType(string Label, string Extension, Action<IColladaScene, string> Write, IAxisUnits Unit, string ScaleNote)
    {
        /// <summary>
        /// 1 µm of tissue is 1 m in the file.  Many programs clip or cannot reach an object a few hundredths of a
        /// millimeter across, so a true-size cell often looks like an empty file.
        /// </summary>
        static readonly IAxisUnits EnlargedUnit = new AxisUnits(1, "meter");
        static readonly IAxisUnits TrueSizeUnit = new AxisUnits(1e-6, "micrometer");
        const string EnlargedNote = "enlarged: 1 m = 1 um";
        const string TrueSizeNote = "true size: 1 um = 0.000001 m";
        //Blender hides an object this small at any zoom, so the label does not tell people to zoom in.
        const string TrueSizeLabel = "true size: too small for Blender to show";

        /// <summary>What the -o export and the PrintScreen key write.</summary>
        public static MeshFileType ColladaEnlarged { get; } = new("COLLADA, enlarged so it is easy to see: 1 m = 1 µm", ".dae",
            DynamicRenderMeshColladaSerializer.SerializeToFile, EnlargedUnit, EnlargedNote);

        /// <summary>The choices of the save dialog, in its order; the first is the default (James, review site q002329 and q002331).</summary>
        public static IReadOnlyList<MeshFileType> All { get; } =
        [
            new("glTF, enlarged so it is easy to see: 1 m = 1 µm", ".glb", GltfSerializer.SerializeToFile, EnlargedUnit, EnlargedNote),
            new($"glTF, {TrueSizeLabel}", ".glb", GltfSerializer.SerializeToFile, TrueSizeUnit, TrueSizeNote),
            ColladaEnlarged,
            new($"COLLADA, {TrueSizeLabel}", ".dae", DynamicRenderMeshColladaSerializer.SerializeToFile, TrueSizeUnit, TrueSizeNote)
        ];

        /// <summary>The choices in the form a Windows file dialog takes them.</summary>
        public static string DialogFilter => string.Join('|', All.Select(t => $"{t.Label} (*{t.Extension})|*{t.Extension}"));

        /// <summary>
        /// The type to write for what the dialog returned.  A typed .glb or .dae wins over the format picked in the list,
        /// so a file never holds something other than its name says; the size always comes from the list.
        /// </summary>
        /// <param name="index">Position in <see cref="All"/>.</param>
        public static MeshFileType For(int index, string path)
        {
            MeshFileType picked = All[index];
            string extension = Path.GetExtension(path);
            return All.FirstOrDefault(t => t.Unit == picked.Unit && t.Extension.Equals(extension, StringComparison.OrdinalIgnoreCase)) ?? picked;
        }
    }
}
