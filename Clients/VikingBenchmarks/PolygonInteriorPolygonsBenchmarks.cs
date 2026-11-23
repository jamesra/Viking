using BenchmarkDotNet.Attributes;
using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VikingBenchmarks
{
    /// <summary>
    /// Benchmarks a <see cref="PolygonIndex.Point(in Polygon)"/> walk over every vertex of a holed polygon, the access
    /// pattern of <see cref="PolygonIndex"/> callers that read hole vertices through <see cref="Polygon.InteriorPolygons"/>,
    /// against the walk as it was when that property built a new <c>ReadOnlyCollection</c> wrapper on every read. The
    /// polygon is a volume-scale contour with <see cref="HoleCount"/> holes of 200 vertices each.
    /// </summary>
    [MemoryDiagnoser]
    public class PolygonInteriorPolygonsBenchmarks
    {
        private Polygon _polygon = null!;
        private List<Polygon> _holes = null!;
        private PolygonIndex[] _indices = null!;

        [Params(1, 8)]
        public int HoleCount { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            Vector2 center = new(250_000, 375_000);
            _polygon = new Polygon(Circle(center, 20_000, 1000));
            for (int i = 0; i < HoleCount; i++)
            {
                double angle = 2 * Math.PI * i / HoleCount;
                Vector2 holeCenter = new(center.X + 10_000 * Math.Cos(angle), center.Y + 10_000 * Math.Sin(angle));
                _polygon.AddInteriorRing(Circle(holeCenter, 1_000, 200));
            }

            _holes = [.. _polygon.InteriorPolygons];
            _indices = ((IEnumerable<PolygonIndex>)new PolygonVertexEnum(_polygon)).ToArray();
        }

        /// <summary>A closed counter-clockwise ring of <paramref name="vertexCount"/> unique vertices.</summary>
        private static Vector2[] Circle(Vector2 center, double radius, int vertexCount)
        {
            Vector2[] ring = new Vector2[vertexCount + 1];
            for (int i = 0; i < vertexCount; i++)
            {
                double angle = 2 * Math.PI * i / vertexCount;
                ring[i] = new Vector2(center.X + radius * Math.Cos(angle), center.Y + radius * Math.Sin(angle));
            }

            ring[vertexCount] = ring[0];
            return ring;
        }

        [Benchmark(Baseline = true)]
        public double PointWalk_WrapperPerRead() => _indices.Sum(i => WrapperPerReadPoint(i).X);

        [Benchmark]
        public double PointWalk() => _indices.Sum(i => i.Point(_polygon).X);

        /// <summary>
        /// <see cref="PolygonIndex.Point(in Polygon)"/> as it ran before <see cref="Polygon.InteriorPolygons"/> cached
        /// its wrapper: one <c>AsReadOnly()</c> per hole-vertex read. Baseline only; do not change it to track the
        /// production method.
        /// </summary>
        private Vector2 WrapperPerReadPoint(PolygonIndex index) =>
            index.IsInner
                ? _holes.AsReadOnly()[index.InnerShapeIndex!.Value].RingStorage[index.VertexIndex]
                : _polygon.RingStorage[index.VertexIndex];
    }
}
