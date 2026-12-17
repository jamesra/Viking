#nullable enable

using Geometry;
using SqlGeometryUtils;
using System;
using System.Collections.Generic;
using System.Linq;
using Viking.VolumeModel;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// Maps a segmentation prompt the user made in volume space (what the viewer draws) into the section's mosaic, so a
    /// request that stays on one section is sent in mosaic space: the server reads plain mosaic cells from the volume's
    /// tileset itself, where volume-space cells must all be rendered and uploaded by the client. The answer comes back on
    /// the mosaic grid and is drawn on the volume grid with <see cref="SegmentationFieldResampler"/>.
    /// </summary>
    /// <remarks>
    /// Mosaic is the truth (<c>.cursor/rules/annotation-volume-geometry.mdc</c>); the volume prompt is mapped with the
    /// checked inverse of <see cref="LocationVolumeGeometry"/>. Points, seeds and boxes map all or none: a prompt that does not
    /// map whole is sent in volume space as before. Circles carry their radius by the inverse five-point rule
    /// (<c>.cursor/rules/circle-mapping-scale.mdc</c>).
    /// </remarks>
    internal static class SegmentationMosaicPrompt
    {
        /// <summary>The prompt in mosaic space; every part the caller gave is present, mapped.</summary>
        internal sealed class Mapped
        {
            public IReadOnlyList<Vector2> ForegroundPoints { get; init; } = [];

            public IReadOnlyList<Vector2> BackgroundPoints { get; init; } = [];

            public IReadOnlyList<SegmentationSeed>? Seeds { get; init; }

            public SegmentationBackgroundShapes? BackgroundShapes { get; init; }
        }

        /// <summary>
        /// Whether a request can be sent in mosaic space at all: the view draws only the viewed section's own channel (one
        /// channel-set entry from the selected section: an entry from the section above, below or a fixed section draws another
        /// section's image), that channel is plain (no blend, colour or debug suffix: the server reads only plain tileset
        /// channels), and there is no painted bitmap (a foreground mask seed or a background bitmap; those are volume rasters
        /// and stay in volume space).
        /// </summary>
        public static bool CanMap(SegmentationViewportSession.TileSignature view, IReadOnlyList<SegmentationSeed>? seeds, SegmentationMaskUnion? backgroundBitmap) =>
            view.DrawsViewedSectionOnly &&
            !string.IsNullOrEmpty(view.Channel) &&
            view.Channel.IndexOf('[') < 0 &&
            backgroundBitmap is null &&
            (seeds is null || seeds.All(seed => seed.Mask is null));

        /// <summary>
        /// The prompt mapped into the mosaic, or null when any click, seed, box or background shape does not map (the caller
        /// then sends it in volume space).
        /// </summary>
        public static Mapped? TryMap(
            IReadOnlyList<Vector2>? foregroundPoints,
            IReadOnlyList<Vector2>? backgroundPoints,
            IReadOnlyList<SegmentationSeed>? seeds,
            SegmentationBackgroundShapes? backgroundShapes,
            IVolumeToSectionTransform transform)
        {
            if (transform is null)
                throw new ArgumentNullException(nameof(transform));

            if (TryMapPoints(foregroundPoints ?? [], transform) is not Vector2[] foreground ||
                TryMapPoints(backgroundPoints ?? [], transform) is not Vector2[] background)
                return null;

            List<SegmentationSeed>? mappedSeeds = null;
            if (seeds is not null)
            {
                mappedSeeds = new List<SegmentationSeed>(seeds.Count);
                foreach (SegmentationSeed seed in seeds)
                {
                    if (TryMapSeed(seed, transform) is not SegmentationSeed mapped)
                        return null;

                    mappedSeeds.Add(mapped);
                }
            }

            // A neighbour that does not map would be lost as a "not this object" cue (overlap settling sends the cell it must
            // not take as one), so the whole request stays in volume space instead.
            int dropped = 0;
            SegmentationBackgroundShapes? mappedShapes = backgroundShapes?.MapToMosaic(transform, out dropped);
            if (dropped > 0)
                return null;

            return new Mapped
            {
                ForegroundPoints = foreground,
                BackgroundPoints = background,
                Seeds = mappedSeeds,
                BackgroundShapes = mappedShapes,
            };
        }

        /// <summary>
        /// A geometry seed mapped into the mosaic: a circle by the inverse five-point rule, a polygon ring by ring with its
        /// interior point, a rectangle as the polygon its four corners map to. Null for a bitmap seed or when any point does not
        /// map.
        /// </summary>
        public static SegmentationSeed? TryMapSeed(SegmentationSeed seed, IVolumeToSectionTransform transform)
        {
            if (seed.Mask is not null)
                return null;

            if (seed.Circle is Circle circle)
                return TryMapCircle(circle, transform) is Circle mosaicCircle ? SegmentationSeed.FromCircle(mosaicCircle) : null;

            IReadOnlyList<Vector2[]> rings = seed.Rings ??
            [[
                new Vector2(seed.Bounds.Left, seed.Bounds.Bottom),
                new Vector2(seed.Bounds.Right, seed.Bounds.Bottom),
                new Vector2(seed.Bounds.Right, seed.Bounds.Top),
                new Vector2(seed.Bounds.Left, seed.Bounds.Top),
                new Vector2(seed.Bounds.Left, seed.Bounds.Bottom),
            ]];
            if (TryMapRings(rings, transform) is not IReadOnlyList<Vector2[]> mosaicRings ||
                TryMapPoints([seed.Center], transform) is not Vector2[] interior)
                return null;

            Polygon polygon = new(mosaicRings[0], mosaicRings.Skip(1).ToList());
            return SegmentationSeed.FromPolygon(polygon, interior[0]);
        }

        /// <summary>A volume circle as the mosaic circle whose forward five-point mean gives it; null when it does not map.</summary>
        public static Circle? TryMapCircle(Circle volumeCircle, IVolumeToSectionTransform transform)
        {
            MosaicGeometry mapped = LocationVolumeGeometry.ToMosaic(volumeCircle, transform);
            return mapped.Succeeded ? mapped.Shape!.ToCircle() : null;
        }

        /// <summary>Every ring mapped vertex by vertex, all or none; null when any vertex does not map.</summary>
        public static IReadOnlyList<Vector2[]>? TryMapRings(IReadOnlyList<Vector2[]> rings, IVolumeToSectionTransform transform)
        {
            if (rings is null || rings.Count == 0)
                return null;

            List<Vector2[]> mapped = new(rings.Count);
            foreach (Vector2[] ring in rings)
            {
                if (TryMapPoints(ring, transform) is not Vector2[] mosaicRing)
                    return null;

                mapped.Add(mosaicRing);
            }

            return mapped;
        }

        /// <summary>The points mapped into the mosaic, all or none; null when any does not map. An empty list maps to empty.</summary>
        public static Vector2[]? TryMapPoints(IReadOnlyList<Vector2> volumePoints, IVolumeToSectionTransform transform)
        {
            if (volumePoints is null || volumePoints.Count == 0)
                return [];

            return LocationVolumeGeometry.TryMapPointsToMosaic(volumePoints, transform, out Vector2[] mosaic, out _) ? mosaic : null;
        }

        /// <summary>
        /// A line's volume width as the mosaic width at the line, by the circle rule: the mosaic radius of a circle of half the
        /// width centred on the line's middle point. Null when that circle does not map.
        /// </summary>
        /// <param name="mosaicPoints">The line's points already mapped into the mosaic.</param>
        public static double? TryMapWidth(double volumeWidth, IReadOnlyList<Vector2> mosaicPoints, IVolumeToSectionTransform transform)
        {
            if (!(volumeWidth > 0) || mosaicPoints is null || mosaicPoints.Count == 0)
                return volumeWidth > 0 ? null : 0;

            Vector2 middle = mosaicPoints[mosaicPoints.Count / 2];
            if (!LocationVolumeGeometry.TryMapPoints([middle], transform, out Vector2[] volumeMiddle)[0])
                return null;

            return TryMapCircle(new Circle(volumeMiddle[0], volumeWidth / 2), transform) is Circle mosaic ? mosaic.Radius * 2 : null;
        }

        /// <summary>
        /// The mosaic grid cells under the volume cells <paramref name="volumeCells"/>: the cells covering the box of their
        /// mapped outlines. For a caller that chose its window in volume space (overlap settling). Null when an outline point
        /// does not map.
        /// </summary>
        public static List<TileCell>? TryMapCells(IReadOnlyList<TileCell> volumeCells, int downsample, IVolumeToSectionTransform transform)
        {
            if (volumeCells is null || volumeCells.Count == 0)
                return [];

            double cellWorld = SegmentationTileGrid.TileSize * (double)downsample;
            Rectangle? union = null;
            foreach (TileCell cell in volumeCells)
            {
                Rectangle volumeCell = new(
                    new Vector2(cell.Col * cellWorld, cell.Row * cellWorld),
                    new Vector2((cell.Col + 1) * cellWorld, (cell.Row + 1) * cellWorld));
                if (TryMapBox(volumeCell, transform) is not Rectangle box)
                    return null;

                union = union is Rectangle sofar ? Rectangle.Union(sofar, box) : box;
            }

            Rectangle all = union!.Value;
            return SegmentationTileGrid.CellsCovering(all.Left, all.Bottom, all.Right, all.Top, downsample);
        }

        /// <summary>Points per side of a box mapped to find its mosaic bounds; the transform can bend the sides.</summary>
        private const int BoxEdgeSteps = 8;

        /// <summary>
        /// The mosaic bounding box of the volume rectangle <paramref name="volumeBox"/>: the box of its outline, sampled along
        /// each side, mapped into the mosaic. Null when an outline point does not map.
        /// </summary>
        public static Rectangle? TryMapBox(Rectangle volumeBox, IVolumeToSectionTransform transform)
        {
            List<Vector2> outline = new(4 * BoxEdgeSteps);
            for (int step = 0; step < BoxEdgeSteps; step++)
            {
                double t = step / (double)BoxEdgeSteps;
                outline.Add(new Vector2(volumeBox.Left + (t * volumeBox.Width), volumeBox.Bottom));
                outline.Add(new Vector2(volumeBox.Right, volumeBox.Bottom + (t * volumeBox.Height)));
                outline.Add(new Vector2(volumeBox.Right - (t * volumeBox.Width), volumeBox.Top));
                outline.Add(new Vector2(volumeBox.Left, volumeBox.Top - (t * volumeBox.Height)));
            }

            return TryMapPoints(outline, transform) is Vector2[] mosaic && mosaic.Length > 0 ? Rectangle.GetBoundingBox(mosaic) : null;
        }
    }
}
