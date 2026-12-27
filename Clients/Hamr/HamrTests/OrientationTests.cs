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

        /// <summary>
        /// A cell whose fork has one branch that ends there and one that goes on, and two branches that join again: every end is
        /// capped, and an annotation shared by two slices is not capped between them.
        /// </summary>
        [TestMethod]
        public async Task ACellWithForksIsOneClosedSurfaceFacingOutward()
        {
            //ID, section, centre X and Y, radius
            (ulong, int, double, double, double)[] stopsBeside = [(1, 1, 0, 0, 300), (2, 2, 0, 0, 300), (3, 3, 100, 0, 280), (4, 3, -700, 0, 120), (5, 4, 100, 0, 280)];
            (ulong, int, double, double, double)[] rejoins = [(1, 1, 0, 0, 300), (2, 2, 500, 0, 150), (3, 2, -500, 0, 150), (4, 3, 0, 0, 300)];
            foreach ((string name, MorphologyGraph graph) in new[]
            {
                ("one branch stops", Circles(stopsBeside, (1, 2), (2, 3), (2, 4), (3, 5))),
                ("the branches join again", Circles(rejoins, (1, 2), (1, 3), (2, 4), (3, 4)))
            })
            {
                MeshAssemblyPlanner plan = await StructureMesher.MeshAsync(graph, Vector2.Zero, ContourSimplifyOptions.Default);
                Mesh3D<MorphMeshVertex> mesh = plan.Root.MeshModel.composite;
                Assert.AreEqual(0, mesh.Edges.Values.Count(e => e.Faces.Count != 2), $"{name}: edges without exactly two faces");
                Assert.AreEqual(mesh.Faces.Count * 3, mesh.Faces.SelectMany(f => Enumerable.Range(0, 3).Select(i => (f.iVerts[i], f.iVerts[(i + 1) % 3]))).Distinct().Count(),
                    $"{name}: neighbouring faces that disagree on the outside");
                Assert.IsTrue(Volume(mesh) > 0, $"{name}: inside out");
            }
        }

        static double Volume(Mesh3D<MorphMeshVertex> mesh) => mesh.Faces.Sum(f =>
            Vector3.Dot(mesh[f.iVerts[0]].Position, Vector3.Cross(mesh[f.iVerts[1]].Position, mesh[f.iVerts[2]].Position))) / 6;

        static MorphologyGraph Circles(double radius, Vector2 shift) =>
            Circles([(1, 1, 0, 0, radius), (2, 2, shift.X, shift.Y, radius)], (1, 2));

        static MorphologyGraph Circles((ulong ID, int Section, double X, double Y, double Radius)[] circles, params (ulong A, ulong B)[] links)
        {
            MorphologyGraph graph = new(180, StopTests.Process(1).scale);
            foreach ((ulong id, int section, double x, double y, double radius) in circles)
            {
                graph.AddNode(new MorphologyNode(id, new TestLocation
                {
                    ID = id,
                    ParentID = 180,
                    UnscaledZ = section,
                    Z = section * StopTests.SectionNm,
                    TypeCode = LocationType.CIRCLE,
                    VolumeGeometryWKT = string.Create(CultureInfo.InvariantCulture,
                        $"CURVEPOLYGON(CIRCULARSTRING({x + radius} {y}, {x} {y + radius}, {x - radius} {y}, {x} {y - radius}, {x + radius} {y}))")
                }, graph));
            }
            foreach ((ulong a, ulong b) in links)
                graph.AddEdge(new MorphologyEdge(graph, a, b));
            return graph;
        }
    }
}
