using Geometry;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Xml.Linq;
using Utils;

namespace Viking.VolumeModel
{
    public static class RectangleMappingExtensions
    {
        public static Rectangle? ApproximateVisibleMosaicBounds(this Rectangle VisibleWorldBounds, IVolumeToSectionTransform mapper)
        {
            Vector2[] VolumeRectCorners = [VisibleWorldBounds.LowerLeft, VisibleWorldBounds.LowerRight, VisibleWorldBounds.UpperLeft, VisibleWorldBounds.UpperRight];
            bool[] mapped = mapper.TryVolumeToSection(VolumeRectCorners, out Vector2[] MosaicRectCorners);

            Vector2[] MappedMosaicCorners = [.. MosaicRectCorners.Where((p, i) => mapped[i])];

            if (MappedMosaicCorners.Length == 4)
            {
                //If we map at least three corners we know we can construct a reasonable approximation of the correct rectangle in mosaic space
                double MinX = MappedMosaicCorners.Min(p => p.X);
                double MaxX = MappedMosaicCorners.Max(p => p.X);
                double MaxY = MappedMosaicCorners.Max(p => p.Y);
                double MinY = MappedMosaicCorners.Min(p => p.Y);

                return new Rectangle(MinX, MaxX, MinY, MaxY);
            }
            else if (MappedMosaicCorners.Length > 0)
            {
                //We mapped one or two points but not opposite corners.  Guesstimate the region by using the width/height in volume space since we know the mappings have minimal distortion.
                return EstimateMosaicRectangle(mapped, MosaicRectCorners, VisibleWorldBounds);
            }
            else
            {
                if (VisibleWorldBounds.Contains(mapper.VolumeBounds.Value))
                {
                    return mapper.SectionBounds;
                }
                //All four points are outside the control points.  Return the bounding box of the mapped space.
                //This check is a hack.  When we are zoomed out and can only see a sliver of the volume we need a way to load the visible tiles.
                else if (VisibleWorldBounds.Intersects(mapper.VolumeBounds.Value) && ((VisibleWorldBounds.Width > mapper.VolumeBounds.Value.Width / 2.0) || (VisibleWorldBounds.Height > mapper.VolumeBounds.Value.Height / 2.0)))
                {
                    return mapper.SectionBounds;
                }
                else
                {
                    //We must be past the convex hull with no overlap
                    return new Rectangle?();
                    //return mapper.SectionBounds;
                }
            }
        }

        /// <summary>
        /// Assuming an array of length 4, with order (LowerLeft, LowerRight, UpperLeft, UpperRight) with true values where points are mapped.
        /// Find or approximate the lower-left point
        /// </summary>
        /// <param name="mappedCorners"></param>
        /// <returns></returns>
        private static Rectangle? EstimateMosaicRectangle(bool[] IsMapped, Vector2[] points, Rectangle VisibleWorldBounds)
        {
            //If we map at least three corners we know we can construct a reasonable approximation of the correct rectangle in mosaic space
            Vector2[] ValidPoints = [.. points.Where((p, i) => IsMapped[i])];

            //We don't know the rotation of the rectangle.  We assume the worst case of a 45 degree angle so we multiply width or height by 1.44
            //So we create a grid circle at the point with the radius of Max(Width,Height).  Then we return the bounding box of the Circle

            if (IsMapped.Count(b => b) == 3)
            {
                return Circle.CircleFromThreePoints(ValidPoints).BoundingBox;
            }

            if (OppositeCornersMapped(IsMapped))
            {
                //Find the center of the opposite corners and the distance.  Create a circle and return the bounding box.
                if (IsMapped[0] && IsMapped[3])
                {
                    return CircleFromTwoPoints(points[0], points[3]).BoundingBox;
                }
                else
                {
                    return CircleFromTwoPoints(points[1], points[2]).BoundingBox;
                }
            }

            //Reaching here means only one point is mapped or two points on the same edge
            double CircleRadius = Math.Max(VisibleWorldBounds.Width, VisibleWorldBounds.Height) * 1.44; //Sqrt(2)
            for (int iPoint = 0; iPoint < points.Length; iPoint++)
            {
                if (IsMapped[iPoint])
                {
                    return new Circle(points[iPoint], CircleRadius).BoundingBox;
                }
            }

            return new Rectangle?();
        }

        /// <summary>
        /// Return a circle bisected by points A, B with line AB passing through the center of the circle
        /// </summary>
        /// <param name="A"></param>
        /// <param name="B"></param>
        /// <returns></returns>
        private static Circle CircleFromTwoPoints(Vector2 A, Vector2 B)
        {
            double Distance = Vector2.Distance(A, B);
            double X = (A.X + B.X) / 2.0;
            double Y = (A.Y + B.Y) / 2.0;

            return new Circle(new Vector2(X, Y), Distance / 2.0);
        }

        /// <summary>
        /// Assuming an array of length 4, with order (LowerLeft, LowerRight, UpperLeft, UpperRight) returns true if opposite (diagonal) corners are true
        /// </summary>
        /// <param name="mappedCorners"></param>
        /// <returns></returns>
        private static bool OppositeCornersMapped(bool[] mappedCorners) => (mappedCorners[0] && mappedCorners[3]) || (mappedCorners[1] && mappedCorners[2]);
    }

    public static class VolumeToSectionMappingExtensions
    {
        /// <summary>
        /// Wraps a grid/mesh mapper so points outside its hull are extrapolated by an RBF instead of failing.
        /// Mappers that are not <see cref="VolumeToSectionTransform"/> (tile mappings) are returned unchanged.
        /// Use for edits such as pen cuts where a hole in the mapping would otherwise drop the whole shape.
        /// Do not use for hit-testing or visibility, where "cannot map" is the intended answer.
        /// </summary>
        public static Viking.VolumeModel.IVolumeToSectionTransform WithContinuousFallback(this Viking.VolumeModel.IVolumeToSectionTransform mapper) =>
            mapper is VolumeToSectionTransform v ? v.WithContinuousFallback() : mapper;

        public static bool[] TrySectionToVolume(this Viking.VolumeModel.IVolumeToSectionTransform mapper, IEnumerable<IPoint2D> points, out Vector2[] output) => mapper.TrySectionToVolume([.. points.Select(p => new Vector2(p.X, p.Y))], out output);

        public static Vector2[] SectionToVolume(this Viking.VolumeModel.IVolumeToSectionTransform mapper, IEnumerable<IPoint2D> points) => mapper.SectionToVolume([.. points.Select(p => new Vector2(p.X, p.Y))]);

        public static bool[] TryVolumeToSection(this Viking.VolumeModel.IVolumeToSectionTransform mapper, IEnumerable<IPoint2D> points, out Vector2[] output) => mapper.TryVolumeToSection([.. points.Select(p => new Vector2(p.X, p.Y))], out output);

        public static Vector2[] VolumeToSection(this Viking.VolumeModel.IVolumeToSectionTransform mapper, IEnumerable<IPoint2D> points) => mapper.VolumeToSection([.. points.Select(p => new Vector2(p.X, p.Y))]);

        /// <summary>
        /// Maps a section-space polygon, including its holes, into volume space.
        /// </summary>
        /// <returns>The volume-space polygon, or null when any vertex of the exterior ring or of any interior ring cannot be mapped, or a mapped ring is not a valid polygon.</returns>
        public static Polygon TryMapShapeSectionToVolume(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Polygon shape)
        {
            bool[] mappedPosition = mapper.TrySectionToVolume(shape.ExteriorRing, out var VolumePositions);
            if (mappedPosition.Any(success => success == false)) //Remove locations we can't map
            {
                Trace.WriteLine("TryMapShapeSectionToVolume: Shape #" + shape.ToString() + " was unmappable.", "WebAnnotation");
                return null;
            }

            Polygon[] innerPolygons = [.. shape.InteriorPolygons.Select(ip => mapper.TryMapShapeSectionToVolume(ip))];
            return innerPolygons.Any(ip => ip is null) ? null : TryBuildMappedPolygon(VolumePositions, innerPolygons);
        }

        /// <summary>
        /// Maps a volume-space polygon, including its holes, into section space.
        /// </summary>
        /// <returns>The section-space polygon, or null when any vertex of the exterior ring or of any interior ring cannot be mapped, or a mapped ring is not a valid polygon.</returns>
        public static Polygon TryMapShapeVolumeToSection(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Polygon shape)
        {
            bool[] mappedPosition = mapper.TryVolumeToSection(shape.ExteriorRing, out var SectionPositions);
            if (mappedPosition.Any(success => success == false)) //Remove locations we can't map
            {
                Trace.WriteLine("TryMapShapeVolumeToSection: Shape #" + shape.ToString() + " was unmappable.", "WebAnnotation");
                return null;
            }

            Polygon[] innerPolygons = [.. shape.InteriorPolygons.Select(ip => mapper.TryMapShapeVolumeToSection(ip))];
            return innerPolygons.Any(ip => ip is null) ? null : TryBuildMappedPolygon(SectionPositions, innerPolygons);
        }

        /// <summary>
        /// Maps a section-space circle into volume space. The result is a circle whose centre is the mapped centre and whose radius
        /// follows the transform's scale, estimated by mapping four rim points too (VikingAU's rule, see <see cref="CircleMapping"/>).
        /// </summary>
        /// <returns>The volume-space circle, or null when the centre, or every rim point, cannot be mapped.</returns>
        public static Circle? TryMapShapeSectionToVolume(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Circle shape) =>
            TryMapCircle(mapper, shape, sectionToVolume: true);

        /// <summary>
        /// Maps a volume-space circle into section space; see <see cref="TryMapShapeSectionToVolume(IVolumeToSectionTransform, Circle)"/>.
        /// </summary>
        /// <returns>The section-space circle, or null when the centre, or every rim point, cannot be mapped.</returns>
        public static Circle? TryMapShapeVolumeToSection(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Circle shape) =>
            TryMapCircle(mapper, shape, sectionToVolume: false);

        private static Circle? TryMapCircle(Viking.VolumeModel.IVolumeToSectionTransform mapper, Circle shape, bool sectionToVolume)
        {
            Vector2[] points = CircleMapping.SamplePoints(shape.Center, shape.Radius);
            bool[] mapped = sectionToVolume ? mapper.TrySectionToVolume(points, out Vector2[] mappedPoints) : mapper.TryVolumeToSection(points, out mappedPoints);
            if (CircleMapping.TryCircleFromMappedPoints(shape.Radius, mappedPoints, mapped, out Circle result))
                return result;

            Trace.WriteLine("TryMapCircle: circle " + shape + " was unmappable.", "WebAnnotation");
            return null;
        }

        /// <summary>
        /// A mapped closed ring without points that coincide with the one before them (within <see cref="Tolerance.Epsilon"/>),
        /// closed on its exact first point.
        /// </summary>
        public static Vector2[] CleanRing(this Vector2[] closedRing)
        {
            if (closedRing.Length < 2)
                return closedRing;

            List<Vector2> open = [];
            for (int i = 0; i < closedRing.Length - 1; i++)
            {
                if (open.Count == 0 || open[open.Count - 1] != closedRing[i])
                    open.Add(closedRing[i]);
            }

            while (open.Count > 1 && open[open.Count - 1] == open[0])
                open.RemoveAt(open.Count - 1);

            return [.. open, open[0]];
        }

        /// <summary>
        /// The polygon of a mapped exterior ring and its mapped holes, or null when they do not make a valid polygon. Mapping can
        /// move two neighbouring vertices to within Vector2's equality tolerance, which the Polygon constructor refuses.
        /// </summary>
        private static Polygon TryBuildMappedPolygon(Vector2[] mappedExterior, Polygon[] innerPolygons)
        {
            try
            {
                Polygon mapped = new(mappedExterior.CleanRing());
                foreach (Polygon inner_poly in innerPolygons)
                {
                    mapped.AddInteriorRing(inner_poly);
                }

                return mapped;
            }
            catch (ArgumentException e)
            {
                Trace.WriteLine("Mapped polygon is not valid: " + e.Message, "WebAnnotation");
                return null;
            }
        }

        public static Polyline TryMapShapeSectionToVolume(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Polyline shape)
        {
            bool[] mappedPosition = mapper.TrySectionToVolume(shape.Points, out var VolumePositions);
            if (mappedPosition.Any(success => success == false)) //Remove locations we can't map
            {
                Trace.WriteLine("TryMapShapeSectionToVolume: Shape #" + shape.ToString() + " was unmappable.", "WebAnnotation");
                return null;
            }

            Polyline transformed_shape = new(VolumePositions, shape.AllowsSelfIntersection);

            return transformed_shape;
        }

        public static Polyline TryMapShapeVolumeToSection(this Viking.VolumeModel.IVolumeToSectionTransform mapper, Polyline shape)
        {
            bool[] mappedPosition = mapper.TryVolumeToSection(shape.Points, out var SectionPositions);
            if (mappedPosition.Any(success => success == false)) //Remove locations we can't map
            {
                Trace.WriteLine("TryMapShapeVolumeToSection: Shape #" + shape.ToString() + " was unmappable.", "WebAnnotation");
                return null;
            }

            Polyline transformed_shape = new(SectionPositions, shape.AllowsSelfIntersection);

            return transformed_shape;
        }
    }
}
