using AnnotationVizLib;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;

namespace AnnotationVizLibTests
{
    /// <summary>
    /// Synthetic tests for sampling a <see cref="NeighborResidualField"/> and for curvefit's process tips. Does not hit OData.
    /// </summary>
    [TestClass]
    public class NeighborResidualFieldTests
    {
        const double HalfWidth = 50.0;
        const double SectionZ = 90.0;

        static IScale TestScale => new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionZ, "nm"));

        /// <summary>
        /// A tip's prediction extends its process's trend.  Clamping to the nearest control put it on its neighbour's
        /// centroid, so every tip of a slanted process read as misregistered by one section of slope.
        /// </summary>
        /// <summary>CurveFit must leave the tip of a straight slanted process where it is, not pull it onto its neighbour.</summary>
        [TestMethod]
        public void CurveFitProcesses_TipOfSlantedLine_IsNotMoved()
        {
            MorphologyGraph graph = BuildCell(1,
            [
                (1, 0, 0, 1),
                (2, 40, 25, 2),
                (3, 80, 50, 3),
                (4, 120, 75, 4),
                (5, 160, 100, 5),
            ], LinkSequential(1, 5));
            Vector2 tipBefore = graph.Nodes[1].Center.XY();

            MorphologyGraph.CurveFitProcesses(graph);

            Assert.AreEqual(0, Vector2.Distance(tipBefore, graph.Nodes[1].Center.XY()), 1e-6,
                $"tip moved from {tipBefore} to {graph.Nodes[1].Center.XY()}");
        }

        [TestMethod]
        public void SampleAlways_OutsideSupport_IsIdentityUntrusted()
        {
            NeighborResidualField empty = NeighborResidualField.FromLattice([], 4000, 8000);
            (Vector2 offset, bool trusted) = empty.SampleAlways(new Vector2(0, 0), 1);
            Assert.IsFalse(trusted);
            Assert.AreEqual(0, offset.X, 1e-9);
            Assert.AreEqual(0, offset.Y, 1e-9);
        }

        [TestMethod]
        public void SampleAlways_OccupiedCell_IsBilinearTrusted()
        {
            NeighborResidualField field = NeighborResidualField.FromLattice(
            [
                (1, 0, 0, new Vector2(10, -4), 3),
                (1, 1, 0, new Vector2(10, -4), 3),
                (1, 0, 1, new Vector2(10, -4), 3),
                (1, 1, 1, new Vector2(10, -4), 3)
            ], 2000, 4000);
            (Vector2 offset, bool trusted) = field.SampleAlways(new Vector2(1000, 1000), 1);
            Assert.IsTrue(trusted);
            Assert.AreEqual(10, offset.X, 1e-6);
            Assert.AreEqual(-4, offset.Y, 1e-6);
            Assert.IsNotNull(field.Sample(new Vector2(1000, 1000), 1));
        }

        [TestMethod]
        public void CurveFitProcesses_StillUsesSymmetricHalfWindow()
        {
            MorphologyGraph graph = BuildJitteredCell(1, baseX: 0, jitterY: 15);
            Dictionary<ulong, Vector2> before = graph.Nodes.Values.ToDictionary(n => n.Key, n => n.Center.XY());

            MorphologyGraph.CurveFitProcesses(graph);

            double rmsBefore = Math.Sqrt(before.Where(kv => kv.Key is >= 2 and <= 4)
                .Average(kv => kv.Value.Y * kv.Value.Y));
            double rmsAfter = Math.Sqrt(graph.Nodes.Values.Where(n => n.Key is >= 2 and <= 4)
                .Average(n => n.Center.Y * n.Center.Y));
            Assert.IsTrue(rmsAfter < rmsBefore, $"CurveFitProcesses should still smooth ({rmsBefore} -> {rmsAfter})");
        }

        static MorphologyGraph BuildJitteredCell(ulong structureId, double baseX, double jitterY)
        {
            return BuildCell(structureId,
            [
                (1, baseX, 0, 1),
                (2, baseX + 10, 0, 2),
                (3, baseX + 20, jitterY, 3),
                (4, baseX + 30, 0, 4),
                (5, baseX + 40, 0, 5),
            ], LinkSequential(1, 5));
        }

        static MorphologyGraph BuildCell(ulong structureId, (ulong id, double x, double y, int section)[] nodes, (ulong a, ulong b)[] links)
        {
            MorphologyGraph graph = new(structureId, TestScale);
            foreach ((ulong id, double x, double y, int section) in nodes)
                graph.AddNode(new MorphologyNode(id, SquareLocation(id, structureId, x, y, section), graph));
            foreach ((ulong a, ulong b) in links)
                graph.AddEdge(new MorphologyEdge(graph, a, b));
            return graph;
        }

        static (ulong a, ulong b)[] LinkSequential(ulong first, ulong last)
        {
            (ulong a, ulong b)[] links = new (ulong, ulong)[last - first];
            for (ulong i = first; i < last; i++)
                links[i - first] = (i, i + 1);
            return links;
        }

        static TestLocation SquareLocation(ulong id, ulong parentId, double cx, double cy, int section)
        {
            double z = section * SectionZ;
            return new TestLocation
            {
                ID = id,
                ParentID = parentId,
                UnscaledZ = section,
                Z = z,
                TypeCode = LocationType.POLYGON,
                VolumeGeometryWKT = string.Format(CultureInfo.InvariantCulture,
                    "POLYGON(({0} {1}, {2} {1}, {2} {3}, {0} {3}, {0} {1}))",
                    cx - HalfWidth, cy - HalfWidth, cx + HalfWidth, cy + HalfWidth)
            };
        }

        sealed class TestLocation : ILocationReadOnly
        {
            public ulong ID { get; init; }
            public ulong ParentID { get; init; }
            public bool Terminal { get; init; }
            public bool OffEdge { get; init; }
            public bool IsVericosityCap { get; init; }
            public bool IsUntraceable { get; init; }
            public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
            public long UnscaledZ { get; init; }
            public LocationType TypeCode { get; init; }
            public double Z { get; init; }
            public double? Width { get; init; }
            public string MosaicGeometryWKT { get; init; }
            public string VolumeGeometryWKT { get; init; }

            public bool Equals(ILocationReadOnly other) => other != null && ID == other.ID;
        }
    }
}
