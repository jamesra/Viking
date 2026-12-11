using Geometry;
using System;
using System.Linq;

namespace WebAnnotationTests.Commands.OverlapResolution
{
    /// <summary>Shapes the overlap settling tests build cells from; volume space, closed rings.</summary>
    internal static class OverlapShapes
    {
        public static Polygon Box(double left, double bottom, double right, double top) =>
            new([new Vector2(left, bottom), new Vector2(right, bottom), new Vector2(right, top), new Vector2(left, top), new Vector2(left, bottom)]);

        /// <summary>A regular polygon of <paramref name="points"/> vertices on a circle.</summary>
        public static Polygon Disc(double x, double y, double radius, int points = 96)
        {
            Vector2[] ring = [.. Enumerable.Range(0, points).Select(i =>
            {
                double angle = 2 * Math.PI * i / points;
                return new Vector2(x + (radius * Math.Cos(angle)), y + (radius * Math.Sin(angle)));
            })];
            return new Polygon([.. ring, ring[0]]);
        }
    }
}
