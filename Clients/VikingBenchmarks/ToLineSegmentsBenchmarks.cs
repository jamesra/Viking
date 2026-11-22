using BenchmarkDotNet.Attributes;
using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace VikingBenchmarks
{
    /// <summary>
    /// Benchmarks for <see cref="Vector2Extensions.ToLineSegments(ICollection{Vector2})"/> against the body it
    /// replaced, which built each segment inside a try/catch and skipped a repeated point by catching the
    /// <see cref="ArgumentException"/> the <see cref="LineSegment"/> constructor throws. The input is a closed contour at
    /// volume-scale radius in a <see cref="List{T}"/>, as <c>Path</c> passes its loop; <see cref="RepeatEvery"/> repeats
    /// every n-th vertex as pen input does (0 repeats none).
    /// </summary>
    [MemoryDiagnoser]
    public class ToLineSegmentsBenchmarks
    {
        private List<Vector2> _points = null!;

        [Params(100, 1000)]
        public int VertexCount { get; set; }

        [Params(0, 10)]
        public int RepeatEvery { get; set; }

        [GlobalSetup]
        public void Setup()
        {
            const double radius = 250_000;
            _points = [];
            for (int i = 0; i < VertexCount; i++)
            {
                double angle = 2 * Math.PI * i / VertexCount;
                Vector2 p = new(radius * Math.Cos(angle), radius * Math.Sin(angle));
                _points.Add(p);
                if (RepeatEvery > 0 && i % RepeatEvery == 0)
                    _points.Add(p);
            }
            _points.Add(_points[0]);
        }

        [Benchmark(Baseline = true)]
        public LineSegment[] ToLineSegments_CatchDuplicates()
        {
            return CatchDuplicatesToLineSegments(_points);
        }

        [Benchmark]
        public LineSegment[] ToLineSegments()
        {
            return _points.ToLineSegments();
        }

        /// <summary>
        /// The body of <see cref="Vector2Extensions.ToLineSegments(ICollection{Vector2})"/> before this benchmark was
        /// added. Baseline only; do not change it to track the production method.
        /// </summary>
        private static LineSegment[] CatchDuplicatesToLineSegments(ICollection<Vector2> points)
        {
            if (points is null)
                return null;

            if (points.Count <= 1)
                throw new ArgumentException("Must have two points to create line segments");

            LineSegment[] segments = new LineSegment[points.Count - 1];
            int iLine = 0;
            for (int iPoint = 0; iPoint < points.Count - 1; iPoint++)
            {
                try
                {
                    segments[iLine] = new LineSegment(points.ElementAt(iPoint), points.ElementAt(iPoint + 1));
                    iLine++;
                }
                catch (ArgumentException)
                {
                    if (points.ElementAt(iPoint) == points.ElementAt(iPoint + 1))
                        continue;
                    else
                        throw;
                }
            }

            if (iLine < segments.Length)
            {
                LineSegment[] shortened_array = new LineSegment[iLine];
                Array.Copy(segments, shortened_array, iLine);
                return shortened_array;
            }

            return segments;
        }
    }
}
