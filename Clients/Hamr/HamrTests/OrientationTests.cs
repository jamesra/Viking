using AnnotationVizLib;
using Geometry;
using Geometry.Meshing;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using MorphologyMeshTest;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.Interfaces;

namespace HamrTests
{
    /// <summary>A finished mesh faces outward, or it is dark in the 3D view and inside out in the saved file.</summary>
    [TestClass]
    public class OrientationTests
    {
        /// <summary>RC1 133063, 166976 and 167163: two or three small circles, far apart sideways, came out inside out.</summary>
        [TestMethod]
        public async Task ASlantedTubeOfTwoCirclesFacesOutward()
        {
            const double radius = 50; //nm, like those structures
            List<string> insideOut = [];
            foreach (double shift in new[] { 0.5 * radius, 2 * radius, 5 * radius })
            {
                for (int degrees = 0; degrees < 360; degrees += 15)
                {
                    double angle = degrees * Math.PI / 180;
                    MorphologyGraph graph = Circles(radius, new Vector2(shift * Math.Cos(angle), shift * Math.Sin(angle)));
                    MeshAssemblyPlanner plan = await StructureMesher.MeshAsync(graph, Vector2.Zero, ContourSimplifyOptions.Default);
                    Mesh3D<MorphMeshVertex> mesh = plan.Root.MeshModel.composite;
                    Assert.IsTrue(mesh.Edges.Values.All(e => e.Faces.Count == 2), $"shift {shift} at {degrees} degrees is not closed");
                    if (Volume(mesh) <= 0)
                        insideOut.Add($"{shift} nm at {degrees} degrees");
                }
            }

            Assert.AreEqual(0, insideOut.Count, $"Inside out: {string.Join("; ", insideOut)}");
        }

        static double Volume(Mesh3D<MorphMeshVertex> mesh) => mesh.Faces.Sum(f =>
            Vector3.Dot(mesh[f.iVerts[0]].Position, Vector3.Cross(mesh[f.iVerts[1]].Position, mesh[f.iVerts[2]].Position))) / 6;

        static MorphologyGraph Circles(double radius, Vector2 shift)
        {
            MorphologyGraph graph = new(180, StopTests.Process(1).scale);
            Vector2[] centers = [Vector2.Zero, shift];
            for (int i = 0; i < centers.Length; i++)
            {
                (double x, double y) = (centers[i].X, centers[i].Y);
                graph.AddNode(new MorphologyNode((ulong)i + 1, new TestLocation
                {
                    ID = (ulong)i + 1,
                    ParentID = 180,
                    UnscaledZ = i + 1,
                    Z = (i + 1) * StopTests.SectionNm,
                    TypeCode = LocationType.CIRCLE,
                    VolumeGeometryWKT = string.Create(CultureInfo.InvariantCulture,
                        $"CURVEPOLYGON(CIRCULARSTRING({x + radius} {y}, {x} {y + radius}, {x - radius} {y}, {x} {y - radius}, {x + radius} {y}))")
                }, graph));
            }
            graph.AddEdge(new MorphologyEdge(graph, 1, 2));
            return graph;
        }
    }
}
