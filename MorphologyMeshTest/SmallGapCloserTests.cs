using Geometry;
using Geometry.Meshing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System;
using System.Linq;

namespace MorphologyMeshTest
{
    [TestClass]
    public class SmallGapCloserTests
    {
        private const int Corners = 12;

        private static Polygon Circle(double radius) => new([.. Enumerable.Range(0, Corners + 1)
            .Select(i => 2 * Math.PI * (i % Corners) / Corners).Select(a => new Vector2(Math.Cos(a), Math.Sin(a)) * radius)]);

        /// <summary>A whole wall between two circles, without the faces at the first <paramref name="missing"/> corners.</summary>
        private static BajajGeneratorMesh Wall(int missing)
        {
            BajajGeneratorMesh mesh = new([Circle(100), Circle(90)], [70, 0], [true, false]);
            int[][] ring = [.. Enumerable.Range(0, 2).Select(s => CirclePairMeshGenerator.RingVertexIndices(mesh, s))];
            for (int i = missing; i < Corners; i++)
            {
                int j = (i + 1) % Corners;
                mesh.AddFace(new MorphMeshFace(ring[1][i], ring[1][j], ring[0][i]));
                mesh.AddFace(new MorphMeshFace(ring[1][j], ring[0][j], ring[0][i]));
            }

            return mesh;
        }

        [TestMethod]
        public void AGapInAWallIsFilled()
        {
            BajajGeneratorMesh mesh = Wall(1);
            Assert.AreEqual(1, SmallGapCloser.Close(mesh));
            Assert.AreEqual(2 * Corners, mesh.Faces.Count);
            Assert.IsTrue(MeshManifoldValidator.Validate(mesh) is { IsFreeOfUnexpectedHoles: true, IsEdgeManifold: true, IsolatedEdges: 0 });
        }

        [TestMethod]
        public void ALargeHoleStaysAReportedFailure()
        {
            BajajGeneratorMesh mesh = Wall(3);
            Assert.AreEqual(0, SmallGapCloser.Close(mesh));
            Assert.IsFalse(MeshManifoldValidator.Validate(mesh).IsFreeOfUnexpectedHoles);
        }

        [TestMethod]
        public void OutlinesWithoutAnyFaceAreAMissingTubeAndStayOpen()
        {
            BajajGeneratorMesh mesh = Wall(Corners);
            Assert.AreEqual(0, SmallGapCloser.Close(mesh));
            Assert.AreEqual(0, mesh.Faces.Count);
        }
    }
}
