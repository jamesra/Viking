using BenchmarkDotNet.Attributes;
using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VikingBenchmarks
{
    /// <summary>
    /// Benchmarks for <see cref="Vector2Extensions.NearestPoint"/> and
    /// <see cref="PrimitiveExtensions.NearestSegment"/> measuring allocation and throughput
    /// of the single-pass rewrite vs the original double[] intermediate.
    /// </summary>
    [MemoryDiagnoser]
    public class NearestPointBenchmarks
    {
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

        [Benchmark]
        public int NearestPoint()
        {
            return _ring.NearestPoint(_probe, out _);
        }

        [Benchmark]
        public int NearestSegment()
        {
            return _segments.NearestSegment(_segProbe, out _);
        }
    }
}
