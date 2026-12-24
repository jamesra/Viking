using AnnotationVizLib;
using Geometry;
using Geometry.JSON;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;

namespace MorphologyMeshTest
{
    /// <summary>
    /// Slice topology used to be produced by a blocking wait: the caller parked a thread pool thread on a
    /// ManualResetEventSlim while the per-slice tasks it was waiting for were queued behind it on the same pool.
    /// These tests pin the observable contract of the completion-based replacement - identical topology, no hang
    /// on the graph where no task can start, and forward progress when the pool cannot grow.
    /// </summary>
    [TestClass]
    public class TopologySchedulingTests
    {
        const double SectionThickness = 90.0;

        static IScale TestScale => new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionThickness, "nm"));

        static (Polygon Lower, Polygon Upper) LoadRc1Pair()
        {
            string path = System.IO.Path.Combine(AppContext.BaseDirectory, "Testdata", "rc1-structure-1724-adjacent-pair.json");
            Assert.IsTrue(System.IO.File.Exists(path), $"Cached slice pair is missing: {path}");

            using JsonDocument doc = JsonDocument.Parse(System.IO.File.ReadAllText(path));
            JsonElement root = doc.RootElement;

            return (
                GeometryJSONExtensions.PolygonFromJSON(root.GetProperty("lower").GetRawText()),
                GeometryJSONExtensions.PolygonFromJSON(root.GetProperty("upper").GetRawText()));
        }

        /// <summary>
        /// A two section chain of the cached RC1 contours, which is one slice with two shapes.
        /// </summary>
        static MorphologyGraph BuildRc1PairGraph(ulong structureId = 1724)
        {
            var (lower, upper) = LoadRc1Pair();

            MorphologyGraph graph = new(structureId, TestScale);
            graph.AddNode(new MorphologyNode(1, PolygonLocation(1, lower, 1), graph));
            graph.AddNode(new MorphologyNode(2, PolygonLocation(2, upper, 2), graph));
            graph.AddEdge(new MorphologyEdge(graph, 1, 2));

            return graph;
        }

        static TestLocation PolygonLocation(ulong id, Polygon shape, int section) =>
            new()
            {
                ID = id,
                ParentID = 1,
                UnscaledZ = section,
                Z = section * SectionThickness,
                TypeCode = LocationType.POLYGON,
                VolumeGeometryWKT = ToWkt(shape)
            };

        static string ToWkt(Polygon shape)
        {
            StringBuilder sb = new("POLYGON(");
            sb.Append(RingWkt(shape.ExteriorRing));
            foreach (var interior in shape.InteriorRings)
            {
                sb.Append(", ");
                sb.Append(RingWkt(interior));
            }

            sb.Append(')');
            return sb.ToString();
        }

        static string RingWkt(IReadOnlyList<Vector2> ring) =>
            "(" + string.Join(", ", ring.Select(p => string.Format(CultureInfo.InvariantCulture, "{0} {1}", p.X, p.Y))) + ")";

        /// <summary>Slice key mapped to the number of shapes in that slice's topology.</summary>
        static SortedDictionary<ulong, int> TopologyShapeCounts(SliceGraph slices)
        {
            SortedDictionary<ulong, int> counts = [];
            foreach (ulong key in slices.Nodes.Keys)
                counts.Add(key, slices.GetTopology(key).Shapes?.Length ?? 0);

            return counts;
        }

        [TestMethod]
        [Timeout(120000)]
        public async Task SliceTopology_Rc1Pair_IsUnchangedAcrossRuns()
        {
            SliceGraph first = await SliceGraph.Create(BuildRc1PairGraph(), 2.0);
            SliceGraph second = await SliceGraph.Create(BuildRc1PairGraph(), 2.0);

            var firstCounts = TopologyShapeCounts(first);
            var secondCounts = TopologyShapeCounts(second);

            Assert.AreEqual(1, firstCounts.Count, "The cached RC1 pair is a single slice.");
            Assert.AreEqual(2, firstCounts.Values.Single(), "The slice holds the lower and upper contour.");

            CollectionAssert.AreEqual(firstCounts.Keys.ToArray(), secondCounts.Keys.ToArray(), "Slice keys differ between runs.");
            CollectionAssert.AreEqual(firstCounts.Values.ToArray(), secondCounts.Values.ToArray(), "Shape counts per slice differ between runs.");
        }

        /// <summary>
        /// The single annotation structure is the case the old implementation had to special case: it only waited
        /// when at least one task had started.  The completion source has to preserve that, or a graph where no
        /// task can start never completes.
        /// </summary>
        [TestMethod]
        [Timeout(30000)]
        public async Task SliceTopology_SingleAnnotation_Completes()
        {
            MorphologyGraph graph = new(2, TestScale);
            graph.AddNode(new MorphologyNode(1, PolygonLocation(1, Square(0, 0, 100), 1), graph));

            SliceGraph slices = await SliceGraph.Create(graph, 2.0);

            foreach (ulong key in slices.Nodes.Keys)
                Assert.IsNotNull(slices.GetTopology(key).Shapes, $"Slice {key} has no topology.");
        }

        /// <summary>
        /// Forward progress with a thread pool that cannot grow.
        ///
        /// The pool is capped at its current thread count and more structures than that are meshed at once.  A
        /// caller that blocks a pool thread waiting on work queued behind it on the same pool cannot finish here
        /// at all, so completion within the timeout is the assertion.
        /// </summary>
        [TestMethod]
        [Timeout(120000)]
        public async Task SliceTopology_DoesNotConsumePoolThreadWhileWaiting()
        {
            System.Threading.ThreadPool.GetMaxThreads(out int maxWorker, out int maxIO);
            System.Threading.ThreadPool.GetMinThreads(out int minWorker, out int minIO);

            int cap = Math.Max(Environment.ProcessorCount, minWorker);
            int structures = (cap * 4) + 8;

            Assert.IsTrue(System.Threading.ThreadPool.SetMaxThreads(cap, maxIO), "Could not cap the worker thread pool.");
            try
            {
                var graphs = Enumerable.Range(0, structures)
                                       .Select(i => BuildRc1PairGraph((ulong)(3000 + i)))
                                       .ToArray();

                SliceGraph[] results = await Task.WhenAll(graphs.Select(g => SliceGraph.Create(g, 2.0)));

                foreach (SliceGraph slices in results)
                    Assert.AreEqual(1, TopologyShapeCounts(slices).Count);
            }
            finally
            {
                System.Threading.ThreadPool.SetMaxThreads(maxWorker, maxIO);
                System.Threading.ThreadPool.SetMinThreads(minWorker, minIO);
            }
        }

        /// <summary>
        /// Five open lines on consecutive sections, linked as RC1 21356 is, which gives four slices in a row by shared
        /// line: 3 (4-5), 1 (1-4), 0 (1-2), 2 (2-3).  Slices 2 and 3 can start at once; 0 and 1 share line 1 and used to
        /// build in the order their neighbours finished.  Lines 1 and 2 cross, so slice 0 inserts verticies into line 1;
        /// lines 1 and 4 are apart, so slice 1 tiles a moved copy of line 1.
        /// </summary>
        static MorphologyGraph BuildLineChainGraph()
        {
            MorphologyGraph graph = new(21356, TestScale);
            void add(ulong id, int section, params Vector2[] points) =>
                graph.AddNode(new MorphologyNode(id, new TestLocation
                {
                    ID = id,
                    ParentID = 1,
                    UnscaledZ = section,
                    Z = section * SectionThickness,
                    TypeCode = LocationType.OPENCURVE,
                    VolumeGeometryWKT = "LINESTRING" + RingWkt(points)
                }, graph));

            add(1, 3, new(0, 0), new(100, 10), new(200, 0));
            add(2, 2, new(0, 40), new(90, -30), new(200, 45));
            add(3, 1, new(0, 400), new(100, 410), new(200, 400));
            add(4, 4, new(0, 800), new(100, 810), new(200, 800));
            add(5, 5, new(0, 1200), new(100, 1210), new(200, 1200));

            graph.AddEdge(new MorphologyEdge(graph, 1, 2));
            graph.AddEdge(new MorphologyEdge(graph, 1, 4));
            graph.AddEdge(new MorphologyEdge(graph, 2, 3));
            graph.AddEdge(new MorphologyEdge(graph, 4, 5));

            return graph;
        }

        static int LineVertexCount(SliceGraph slices, ulong sliceKey, ulong locationId)
        {
            SliceTopology topology = slices.GetTopology(sliceKey);
            return ((Polyline)topology.Shapes[Array.IndexOf(topology.ShapeIndexToMorphNodeIndex, locationId)]).PointCount;
        }

        static string DescribeContours(SliceGraph slices) =>
            string.Join("\n", slices.Nodes.Keys.Order().Select(key =>
            {
                SliceTopology topology = slices.GetTopology(key);
                return $"{key}: " + string.Join(" | ", topology.Shapes.Select((shape, i) =>
                    $"{topology.ShapeIndexToMorphNodeIndex[i]} {RingWkt([.. ((Polyline)shape).Points.Select(p => new Vector2(p))])}"));
            }));

        /// <summary>
        /// A slice's contours do not depend on which neighbour finishes first.  Each run holds back the slices
        /// waiting on one slice long enough for every other task to finish, which forces the orders that thread timing
        /// used to pick between.
        /// </summary>
        [TestMethod]
        [Timeout(60000)]
        public async Task SliceTopology_DoesNotDependOnWhichSliceFinishesFirst()
        {
            //RC1 21356, the same four slices, meshes whole in about 10 ms; the margin is for a loaded machine.
            TimeSpan holdBack = TimeSpan.FromMilliseconds(250);

            SliceGraph expected = await SliceGraph.Create(BuildLineChainGraph(), ContourSimplifyOptions.Default);
            CollectionAssert.AreEqual(new ulong[] { 0, 1, 2, 3 }, expected.Nodes.Keys.Order().ToArray());
            CollectionAssert.AreEqual(new ulong[] { 0, 3 }, expected[1].Edges.Keys.Order().ToArray(), "Slices 0 and 1 must share a line.");
            Assert.IsTrue(expected.GetTopology(1).HasVirtualOverlapTranslation, "Slice 1 must tile a moved copy.");

            foreach (ulong heldBack in expected.Nodes.Keys)
            {
                SliceGraph actual = await SliceGraph.CreateWithoutTopology(BuildLineChainGraph(), ContourSimplifyOptions.Default);
                await actual.InitializeTopologyAsync((slice, _) =>
                {
                    if (slice.Key == heldBack)
                        System.Threading.Thread.Sleep(holdBack);
                });

                Assert.AreEqual(DescribeContours(expected), DescribeContours(actual), $"Holding back the neighbours of slice {heldBack} changed the contours.");
            }

            //The composite welds slices on (location, vertex index), so the seam closes only when the moved copy of
            //line 1 already holds the verticies slice 0 inserted.
            Assert.IsTrue(LineVertexCount(expected, 0, 1) > 3, "Slice 0 must insert verticies into line 1.");
            Assert.AreEqual(LineVertexCount(expected, 0, 1), LineVertexCount(expected, 1, 1), "Slice 1 copied line 1 before slice 0 added its verticies.");
        }

        static Polygon Square(double cx, double cy, double half) =>
            new(
            [
                new Vector2(cx - half, cy - half),
                new Vector2(cx + half, cy - half),
                new Vector2(cx + half, cy + half),
                new Vector2(cx - half, cy + half),
                new Vector2(cx - half, cy - half),
            ]);
    }
}
