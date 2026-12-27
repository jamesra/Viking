using Geometry;
using Geometry.Meshing;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;

namespace MorphologyMesh
{
    /// <summary>
    /// Tiles a slice that is exactly one CIRCLE annotation per section by lofting matching samples, instead of
    /// running Bajaj on polygons.
    ///
    /// Two linked circles are a frustum between ordered rings. This path leaves contours in annotation XY and joins the
    /// rings with <see cref="RingLoft"/>, which matches them as if they lay over each other, so circles far apart sideways
    /// do not twist the tube through itself.
    ///
    /// Called from <see cref="BajajMeshGenerator.GenerateFaces"/> before the polygon path.  Forks, mixed
    /// polygon/circle slices, and unlinked pairs fall through to Bajaj.
    /// </summary>
    public static class CirclePairMeshGenerator
    {
        /// <summary>
        /// Build the ruled faces between the two CIRCLE rings when this slice is an exclusive linked pair.
        /// </summary>
        /// <returns>True when faces were added and Bajaj must not run. False leaves the mesh untouched.</returns>
        public static bool TryGenerateFaces(BajajGeneratorMesh mesh)
        {
            if (SliceTopology.IsExclusiveCirclePair(mesh.Topology) == false)
                return false;

            int iUpper = mesh.IsUpperShape[0] ? 0 : 1;
            int iLower = 1 - iUpper;

            int[] upper = RingVertexIndices(mesh, iUpper);
            int[] lower = RingVertexIndices(mesh, iLower);
            if (upper is null || lower is null)
                return false;

            LoftRings(mesh, upper, lower);

            Circle[] circles = mesh.Topology.ShapeCircles;
            Vector2 lowerCenter = circles is not null && circles.Length > iLower && circles[iLower].Radius > 0
                ? circles[iLower].Center
                : ((Polygon)mesh.Shapes[iLower]).Centroid;
            Vector2 upperCenter = circles is not null && circles.Length > iUpper && circles[iUpper].Radius > 0
                ? circles[iUpper].Center
                : ((Polygon)mesh.Shapes[iUpper]).Centroid;
            //Halfway between the lower ring and mid-slice.  At mid-slice the axis itself is no good: circles two radii or more
            //apart are lofted as two cones that touch there, and a ray that starts on their shared edge counts wrongly.
            Vector3 lowerEnd = lowerCenter.ToVector3(mesh.ShapeZ[iLower]);
            Vector3 middle = ((lowerCenter + upperCenter) / 2.0).ToVector3(mesh.SliceCenterZ);
            mesh.AddWindingInteriorSeed((lowerEnd + middle) / 2.0, iLower);

            foreach (MorphMeshEdge edge in mesh.MorphEdges.Where(e => e.Type == EdgeType.UNKNOWN))
                edge.Type = mesh[edge.A].Position.XY() == mesh[edge.B].Position.XY() ? EdgeType.CORRESPONDING : EdgeType.SURFACE;

            Trace.WriteLine($"Mesh {mesh}: lofted circle pair as a ruled frustum of {mesh.Faces.Count} faces.");
            return true;
        }

        internal static int[] RingVertexIndices(BajajGeneratorMesh mesh, int shape)
        {
            if (mesh.Shapes[shape] is not Polygon poly)
                return null;

            SortedDictionary<int, int> byVertex = [];
            foreach (MorphMeshVertex vertex in mesh.MorphVerticies)
            {
                if (vertex.ShapeIndex is PolygonIndex index
                    && index.ShapeIndex == shape
                    && index.InnerShapeIndex is null)
                {
                    byVertex[index.VertexIndex] = vertex.Index;
                }
            }

            int n = poly.ExteriorRing.Length - 1;
            if (n < 3 || byVertex.Count != n)
                return null;

            int[] indices = new int[n];
            for (int i = 0; i < n; i++)
            {
                if (byVertex.TryGetValue(i, out int meshIndex) == false)
                    return null;
                indices[i] = meshIndex;
            }

            return indices;
        }

        private static void LoftRings(BajajGeneratorMesh mesh, int[] upper, int[] lower)
        {
            foreach ((bool OnUpper, int Index)[] corners in RingLoft.Band([.. upper.Select(v => mesh[v].Position)], [.. lower.Select(v => mesh[v].Position)]))
            {
                int[] v = [.. corners.Select(c => c.OnUpper ? upper[c.Index] : lower[c.Index])];
                mesh.AddFace(new MorphMeshFace(v[0], v[1], v[2]));
            }
        }
    }
}
