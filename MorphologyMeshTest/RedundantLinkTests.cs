using AnnotationVizLib;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System.Linq;
using System.Threading.Tasks;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;

namespace MorphologyMeshTest
{
    /// <summary>A link that passes over an annotation linked to both of its ends would build the same stretch twice.</summary>
    [TestClass]
    public class RedundantLinkTests
    {
        private const double SectionNm = 70;

        /// <summary>One circle of radius 100 per section, at the given X.</summary>
        private static MorphologyGraph Chain(double[] x, params (ulong A, ulong B)[] links)
        {
            MorphologyGraph graph = new(1, new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionNm, "nm")));
            for (int i = 0; i < x.Length; i++)
            {
                string ring = string.Join(", ", Enumerable.Range(0, 17).Select(k => System.FormattableString.Invariant(
                    $"{x[i] + 100 * System.Math.Cos(k % 16 * System.Math.PI / 8):F3} {100 * System.Math.Sin(k % 16 * System.Math.PI / 8):F3}")));
                ulong id = (ulong)i + 1;
                graph.AddNode(new MorphologyNode(id, new TestLocation { ID = id, ParentID = 1, UnscaledZ = i + 1, Z = (i + 1) * SectionNm, TypeCode = LocationType.POLYGON, VolumeGeometryWKT = $"POLYGON (({ring}))" }, graph));
            }

            foreach ((ulong a, ulong b) in links)
                graph.AddEdge(new MorphologyEdge(graph, a, b));
            return graph;
        }

        private static async Task<bool> IsMeshed(MorphologyGraph graph, ulong a, ulong b)
        {
            SliceGraph slices = await SliceGraph.Create(graph, 0);
            return slices.Nodes.Values.Any(s => s.InternalEdges.Contains(new MorphologyEdge(graph, a, b)));
        }

        [TestMethod]
        public async Task ALinkPastAnAnnotationThatIsLinkedToBothEndsIsNotMeshed()
        {
            Assert.IsFalse(await IsMeshed(Chain([0, 30, 60], (1, 2), (2, 3), (1, 3)), 1, 3));
            Assert.IsFalse(await IsMeshed(Chain([0, 30, 60, 90], (1, 2), (2, 3), (3, 4), (1, 4)), 1, 4), "two annotations between");
        }

        [TestMethod]
        public async Task ALinkThatIsTheOnlyWayOnIsMeshed()
        {
            Assert.IsTrue(await IsMeshed(Chain([0, 30, 60], (1, 2), (1, 3)), 1, 3), "RC1 5731: the annotation between is a dead end");
        }

        /// <summary>A process that splits and joins again: its second arm runs beside the annotation between.</summary>
        [TestMethod]
        public async Task ALinkThatRunsBesideTheAnnotationBetweenIsMeshed()
        {
            Assert.IsTrue(await IsMeshed(Chain([0, 400, 0], (1, 2), (2, 3), (1, 3)), 1, 3));
        }
    }
}
