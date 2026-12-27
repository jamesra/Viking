using Geometry;
using Geometry.Meshing;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System.Linq;

namespace HamrTests
{
    [TestClass]
    public class CompositeSeamTests
    {
        private static readonly Vector2[] Outline = [new(0, 0), new(100, 0), new(130, 60), new(100, 100), new(0, 100), new(0, 0)];

        /// <summary>A slice between two sections with the same outline, holding only a triangle flat on the shared one, location 2.</summary>
        private static BajajGeneratorMesh SliceWithACutCorner(ulong other, bool sharedIsUpper)
        {
            SliceTopology topology = new(key: other, [new Polygon(Outline), new Polygon(Outline)], [sharedIsUpper, !sharedIsUpper],
                [70, sharedIsUpper ? 0 : 140], [2, other]);
            BajajGeneratorMesh mesh = new(topology);
            int[] corner = [.. mesh.MorphVerticies.Where(v => v.ShapeIndex.ShapeIndex == 0).Take(3).Select(v => v.Index)];
            mesh.AddFace(new MorphMeshFace(corner[0], corner[1], corner[2]));
            return mesh;
        }

        /// <summary>
        /// RC1 201590: the slices below and above an outline each closed the same corner with a triangle in its plane.  As one
        /// face it gave the edge across the corner three faces and left the corner's own edges open.
        /// </summary>
        [TestMethod]
        public void ACornerCutOffOnBothSidesOfAnOutlineLeavesNoFace()
        {
            CompositeMeshModel whole = new();
            whole.AddSlice(SliceWithACutCorner(other: 1, sharedIsUpper: true));
            Assert.AreEqual(1, whole.composite.Faces.Count, "one side only is part of the surface");

            CompositeMeshModel above = new();
            above.AddSlice(SliceWithACutCorner(other: 3, sharedIsUpper: false));
            whole.Merge(above);
            Assert.AreEqual(0, whole.composite.Faces.Count);
        }
    }
}
