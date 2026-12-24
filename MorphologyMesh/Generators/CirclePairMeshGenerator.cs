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
    /// Two linked circles are a frustum between ordered rings. This path leaves contours in annotation XY and
    /// zippers the rings together using the shorter available cross-ring edge at each step.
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

        private static int[] RingVertexIndices(BajajGeneratorMesh mesh, int shape)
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

        /// <summary>
        /// True when the edge exists and carries the two faces a surface allows.  Edges that join points at the same XY exist
        /// before the walk without faces, and are the best ones to use.
        /// </summary>
        private static bool HasBothFaces(BajajGeneratorMesh mesh, int a, int b) =>
            mesh.Edges.TryGetValue(new EdgeKey(a, b), out IEdge edge) && edge.Faces.Count >= 2;

        private static void LoftRings(BajajGeneratorMesh mesh, int[] upper, int[] lower)
        {
            int lowerStart = Enumerable.Range(0, lower.Length)
                .MinBy(i => Vector3.DistanceSquared(mesh[upper[0]].Position, mesh[lower[i]].Position));
            int upperStep = 0;
            int lowerStep = 0;

            while (upperStep < upper.Length || lowerStep < lower.Length)
            {
                int upperCurrent = upper[upperStep % upper.Length];
                int lowerCurrent = lower[(lowerStart + lowerStep) % lower.Length];
                bool advanceUpper;

                if (upperStep == upper.Length - 1 && lowerStep < lower.Length - 1)
                {
                    advanceUpper = false;
                }
                else if (lowerStep == lower.Length - 1 && upperStep < upper.Length - 1)
                {
                    advanceUpper = true;
                }
                else if (lowerStep == lower.Length)
                {
                    advanceUpper = true;
                }
                else if (upperStep == upper.Length)
                {
                    advanceUpper = false;
                }
                else
                {
                    int upperNext = upper[(upperStep + 1) % upper.Length];
                    int lowerNext = lower[(lowerStart + lowerStep + 1) % lower.Length];
                    //The last step returns to the start.  When one ring was walked to its end before the other left its
                    //start (circles far apart sideways), one of the two diagonals is already in use between two faces;
                    //taking it again would leave the tube open.
                    bool upperDiagonalUsed = HasBothFaces(mesh, upperNext, lowerCurrent);
                    bool lowerDiagonalUsed = HasBothFaces(mesh, upperCurrent, lowerNext);
                    if (upperDiagonalUsed != lowerDiagonalUsed)
                        advanceUpper = lowerDiagonalUsed;
                    else
                        advanceUpper = Vector3.DistanceSquared(mesh[upperNext].Position, mesh[lowerCurrent].Position)
                            <= Vector3.DistanceSquared(mesh[upperCurrent].Position, mesh[lowerNext].Position);
                }

                //CCW rings viewed from +Z: (U, L, U_next) / (U, L, L_next) have +radial normals. The previous
                //(U, U_next, L) winding was inward and relied on OrientComponentsOutward to undo it.
                if (advanceUpper)
                {
                    int upperNext = upper[(upperStep + 1) % upper.Length];
                    mesh.AddFace(new MorphMeshFace(upperCurrent, lowerCurrent, upperNext));
                    upperStep++;
                }
                else
                {
                    int lowerNext = lower[(lowerStart + lowerStep + 1) % lower.Length];
                    mesh.AddFace(new MorphMeshFace(upperCurrent, lowerCurrent, lowerNext));
                    lowerStep++;
                }
            }
        }
    }
}
