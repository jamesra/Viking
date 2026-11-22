using BenchmarkDotNet.Attributes;
using BenchmarkDotNet.Configs;
using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VikingBenchmarks
{
    /// <summary>
    /// Benchmarks for <see cref="Vector2Extensions.NearestPoint"/> and
    /// <see cref="LineSegmentExtensions.NearestSegment"/>: the single-pass scans against the bodies they replaced,
    /// which built a <c>double[]</c> of every distance and then searched it twice. The replaced bodies are kept here
    /// as the baseline of each category, so one run reports the ratio and the statistical test for both.
    /// The input is the contour <c>NearestPointTests.NearestPoint_LargeClosedContour</c> uses: a closed ring at
    /// volume-scale radius, passed as an array as Viking's callers do.
    /// </summary>
    [MemoryDiagnoser]
    [GroupBenchmarksBy(BenchmarkLogicalGroupRule.ByCategory)]
    [CategoriesColumn]
    public class NearestPointBenchmarks
    {
        private const string PointCategory = "NearestPoint";
        private const string SegmentCategory = "NearestSegment";

        private Vector2[] _ring = null!;
        private Vector2 _probe;
        private LineSegment[] _segments = null!;
        private Vector2 _segProbe;

        [Params(100, 1000, 5000)]
        public int VertexCount { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            const double radius = 250_000;
            _ring = new Vector2[VertexCount + 1];
            for (int i = 0; i < VertexCount; i++)
            {
                double angle = 2 * Math.PI * i / VertexCount;
                _ring[i] = new Vector2(radius * Math.Cos(angle), radius * Math.Sin(angle));
            }
            _ring[VertexCount] = _ring[0];

            double outward = (radius + 25) / radius;
            int probeIdx = VertexCount / 3;
            _probe = new Vector2(_ring[probeIdx].X * outward, _ring[probeIdx].Y * outward);

            _segments = LineSegment.SegmentsFromPoints(_ring);
            Vector2 mid = _segments[probeIdx].PointAlongLine(0.5);
            double midR = Vector2.Distance(mid, new Vector2(0, 0));
            double segOutward = (midR + 25) / midR;
            _segProbe = new Vector2(mid.X * segOutward, mid.Y * segOutward);
        }

        [Benchmark(Baseline = true), BenchmarkCategory(PointCategory)]
        public int NearestPoint_DistanceArray()
        {
            return DistanceArrayNearestPoint(_ring, _probe, out _);
        }

        [Benchmark, BenchmarkCategory(PointCategory)]
        public int NearestPoint()
        {
            return _ring.NearestPoint(_probe, out _);
        }

        [Benchmark(Baseline = true), BenchmarkCategory(SegmentCategory)]
        public int NearestSegment_DistanceArray()
        {
            return DistanceArrayNearestSegment(_segments, _segProbe, out _);
        }

        [Benchmark, BenchmarkCategory(SegmentCategory)]
        public int NearestSegment()
        {
            return _segments.NearestSegment(_segProbe, out _);
        }

        /// <summary>
        /// The body of <see cref="Vector2Extensions.NearestPoint"/> before commit 2d335d5c. Baseline only; do not
        /// change it to track the production method.
        /// </summary>
        private static int DistanceArrayNearestPoint(ICollection<Vector2> points, Vector2 testPoint, out double MinDistance)
        {
            double[] distances = [.. points.Select(p => Vector2.Distance(p, testPoint))];
            double minDistance = distances.Min();
            int iNearestPoint = Array.IndexOf(distances, minDistance);
            MinDistance = minDistance;
            return iNearestPoint;
        }

        /// <summary>
        /// The body of <see cref="LineSegmentExtensions.NearestSegment"/> before commit 2d335d5c, including the
        /// shared-vertex pass both versions run first. Baseline only; do not change it to track the production method.
        /// </summary>
        private static int DistanceArrayNearestSegment(ICollection<LineSegment> segments, Vector2 p, out double MinDistance)
        {
            int iNearestSegment = segments.TakeWhile(s => s.A != p).Count();
            if (iNearestSegment < segments.Count || segments.Count == 0)
            {
                MinDistance = 0;
                return iNearestSegment;
            }

            double[] distancesToNewPoint = [.. segments.Select(l => l.DistanceToPoint(in p))];
            double minDistance = distancesToNewPoint.Min();

            iNearestSegment = Array.IndexOf(distancesToNewPoint, minDistance);
            MinDistance = minDistance;
            return iNearestSegment;
        }
    }
}
