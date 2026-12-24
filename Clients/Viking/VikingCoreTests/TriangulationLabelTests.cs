using Geometry;
using Geometry.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using Viking.ViewModels;

namespace VikingCoreTests
{
    /// <summary>
    /// The triangulation view's point numbers name their set ("C" control, "M" mapped), so the two read apart without
    /// their position or the green and yellow mesh colours (Docs RC accessibility, 2026-12-08).
    /// </summary>
    [TestClass]
    public class TriangulationLabelTests
    {
        [TestMethod]
        public void ControlAndMappedLabelsNameTheirSet()
        {
            Assert.AreEqual("C0", TriangulationViewModel.ControlLabel(0));
            Assert.AreEqual("M12", TriangulationViewModel.MappedLabel(12));
        }

        /// <summary>
        /// A mesh that is not a grid keeps every edge, and the edge two triangles share is listed once: drawn twice it would be
        /// more opaque.
        /// </summary>
        [TestMethod]
        public void IrregularMeshKeepsEachEdgeOnce()
        {
            Vector2[] points = [new(0, 0), new(10, 1), new(2, 9), new(13, 12)];
            CollectionAssert.AreEqual(new[] { 0, 1, 1, 2, 0, 2, 1, 3, 2, 3 }, TriangulationViewModel.EdgeLines(points, [0, 1, 2, 2, 1, 3]));
        }

        [TestMethod]
        [DataRow(new[] { 0, 1, 2, 1, 3, 2 }, DisplayName = "diagonal 1-2")]
        [DataRow(new[] { 0, 1, 3, 0, 3, 2 }, DisplayName = "diagonal 0-3")]
        public void AGridCellIsDrawnWithoutItsDiagonal(int[] triangles)
        {
            Vector2[] points = [new(0, 0), new(20, 0), new(0, 10), new(20, 10)];
            int[] lines = TriangulationViewModel.EdgeLines(points, triangles);
            Assert.AreEqual(4, lines.Length / 2);
            for (int i = 0; i < lines.Length; i += 2)
                Assert.IsTrue(points[lines[i]].X == points[lines[i + 1]].X || points[lines[i]].Y == points[lines[i + 1]].Y);
        }

        /// <summary>A real grid .stos draws exactly its rows and columns.</summary>
        [TestMethod]
        [DataRow("34-35_grid.stos")]
        [DataRow("35-37_grid.stos")]
        public void AGridStosFileIsDrawnAsSquares(string file)
        {
            using FileStream stream = File.OpenRead(System.IO.Path.Combine(ChangelogTests.FindRepositoryRoot(), "GeometryTests", file));
            GridTransform grid = (GridTransform)TransformFactory.ParseStos(stream, new StosTransformInfo(1, 2, DateTime.UtcNow), 1).Result;

            int[] lines = TriangulationViewModel.EdgeLines([.. grid.MapPoints.Select(p => p.MappedPoint)], grid.TriangleIndicies);

            int expected = (grid.GridSizeX * (grid.GridSizeY - 1)) + (grid.GridSizeY * (grid.GridSizeX - 1));
            Assert.AreEqual(expected, lines.Length / 2);
        }

        [TestMethod]
        public void PointSquaresAreCentredOnTheirPointAndOpaque()
        {
            var verts = TriangulationViewModel.PointSquares([new Vector2(100, 50)], 6, Microsoft.Xna.Framework.Color.Lime);

            Assert.AreEqual(6, verts.Length);
            Assert.AreEqual(97f, verts.Min(v => v.Position.X));
            Assert.AreEqual(103f, verts.Max(v => v.Position.X));
            Assert.AreEqual(47f, verts.Min(v => v.Position.Y));
            Assert.AreEqual(53f, verts.Max(v => v.Position.Y));
            Assert.AreEqual(4, verts.Select(v => v.Position).Distinct().Count());
            Assert.IsTrue(verts.All(v => v.Color.A == byte.MaxValue));
        }
    }
}
