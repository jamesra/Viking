using System.Diagnostics;
using Geometry;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Viking.Common;
using VikingXNAGraphics;
using WebAnnotation.UI.Commands.Segmentation;
using WebAnnotation.WPF.Forms;
using WebAnnotationModel;
using SegmentationServiceTypes = Viking.gRPC.SegmentationServiceTypes.V1;

using Vector2 = Microsoft.Xna.Framework.Vector2;
using Vector3 = Microsoft.Xna.Framework.Vector3;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// Decoded SAM2 mask plus world bounds for the optional debug overlay.
    /// GPU texture creation stays on <see cref="AutoPolygonizeProposal.AttachMaskOverlay"/>.
    /// </summary>
    internal sealed class AutoPolygonizeMaskOverlay
    {
        /// <summary>
        /// Smallest world extent (mosaic or volume pixels) a mask's bounds are given before dividing by them, so a point or
        /// a degenerate box yields a finite scale. Far below one pixel, it never changes a real mask's bounds.
        /// </summary>
        internal const double MinWorldExtent = 1e-6;

        public byte[] MaskData { get; }

        /// <summary>
        /// The mask overlay's samples: the logits as the server sent them when known, else <see cref="MaskData"/>.
        /// <see cref="MaskData"/> is what gets traced (smoothed, then cleaned and snapped), so this is how the picture
        /// and the outline can be told apart.
        /// </summary>
        public byte[] DisplayData => ServerMaskData ?? MaskData;

        /// <summary>
        /// The server's logits as soft bytes on the grid of <see cref="MaskData"/> with no smoothing, or null when the
        /// mask came from a PNG or from merging overlays.
        /// </summary>
        public byte[]? ServerMaskData { get; }

        public int Width { get; }
        public int Height { get; }
        public Geometry.Rectangle WorldBounds { get; }

        /// <summary>
        /// Image pixels per sample: 4 for SAM2's native logit grid, 1 for a pixel-resolution mask.
        /// The texture is drawn over <see cref="WorldBounds"/> whatever this is, so it is only upscaled by the GPU.
        /// </summary>
        public int PixelScale { get; }

        /// <summary>
        /// Moves a polygon traced from this field onto image edges (<see cref="SegmentationEdgeSnap"/>), or null when no
        /// captured tile covered it. Kept with the field so a retrace after a cleanup change snaps the same way. Whether to
        /// use it is the <c>SegmentationEdgeSnapEnabled</c> preference, read where the polygon is traced.
        /// </summary>
        public Func<Polygon, Polygon>? EdgeRefiner { get; }

        /// <summary>
        /// The rectangle to trace <see cref="MaskData"/> against: <see cref="WorldBounds"/>, moved half a sample when
        /// samples are wider than a pixel (see <see cref="SegmentationMaskPolygonizer.CenterSampleBounds"/>).
        /// </summary>
        public Geometry.Rectangle TraceBounds =>
            SegmentationMaskPolygonizer.CenterSampleBounds(WorldBounds, Width, Height, PixelScale);

        /// <summary>
        /// The mask threshold, in logits, the soft bytes are centred on (127.5 is this logit). NaN for a mask PNG, whose bytes
        /// are not logits.
        /// </summary>
        public double Threshold { get; }

        /// <summary>
        /// The lowest threshold the field may be drawn at: the server's <c>growth_threshold</c> (for a merged field, the highest
        /// of its parts'). Null when the server did not say (an older server), so a threshold change asks again.
        /// </summary>
        public double? GrowthThreshold { get; }

        public AutoPolygonizeMaskOverlay(
            byte[] maskData,
            int width,
            int height,
            Geometry.Rectangle worldBounds,
            int pixelScale = 1,
            Func<Polygon, Polygon>? edgeRefiner = null,
            byte[]? serverMaskData = null,
            double threshold = double.NaN,
            double? growthThreshold = null)
        {
            MaskData = maskData;
            ServerMaskData = serverMaskData is not null && serverMaskData.Length == maskData.Length ? serverMaskData : null;
            Width = width;
            Height = height;
            WorldBounds = worldBounds;
            PixelScale = Math.Max(1, pixelScale);
            EdgeRefiner = edgeRefiner;
            Threshold = threshold;
            GrowthThreshold = growthThreshold;
        }

        /// <summary>True when the field can be drawn at <paramref name="threshold"/> without asking the server again.</summary>
        public bool AnswersThreshold(double threshold) =>
            !double.IsNaN(Threshold) && GrowthThreshold is double grown &&
            SegmentationLogitField.AnswersGrowthThreshold(grown, threshold);

        /// <summary>
        /// This field with its bytes centred on <paramref name="threshold"/> (<see cref="SegmentationLogitField.Recentre"/>),
        /// or this field itself when it already is, or when its bytes are not logits.
        /// </summary>
        public AutoPolygonizeMaskOverlay AtThreshold(double threshold)
        {
            if (double.IsNaN(Threshold) || double.IsNaN(threshold) || Math.Abs(threshold - Threshold) < SegmentationLogitField.ThresholdMatchTolerance)
                return this;

            return new AutoPolygonizeMaskOverlay(
                SegmentationLogitField.Recentre(MaskData, Threshold, threshold),
                Width,
                Height,
                WorldBounds,
                PixelScale,
                EdgeRefiner,
                ServerMaskData is null ? null : SegmentationLogitField.Recentre(ServerMaskData, Threshold, threshold),
                threshold,
                GrowthThreshold);
        }

        /// <summary>
        /// Builds overlay data from island 1 of the response, the island the proposal's polygon is traced from: the soft
        /// field of its SAM2 logits at their native resolution (128 is the decision boundary).
        /// Returns null when decode fails. Called off the UI thread; does not create a <see cref="Texture2D"/>.
        /// </summary>
        public static AutoPolygonizeMaskOverlay? TryCreate(
            SegmentationViewportSession session,
            SegmentationServiceTypes.SegmentationResponse response)
        {
            if (session is null || response is null || response.Segments.Count == 0)
                return null;

            var bestSegment = response.GetPrimaryIsland()!;
            SegmentField field = session.DecodeSegmentField(bestSegment);
            byte[]? decodedMaskData = field.Data;
            int decodedWidth = field.Width;
            int decodedHeight = field.Height;
            if (decodedMaskData is null || decodedWidth <= 0 || decodedHeight <= 0)
                return null;

            int inside = 0;
            for (int i = 0; i < decodedMaskData.Length; i++)
            {
                if (decodedMaskData[i] >= SegmentationMaskPolygonizer.SoftMaskForeground)
                    inside++;
            }

            System.Diagnostics.Debug.WriteLine(
                $"[SegmentationProfile] Mask overlay {decodedWidth}x{decodedHeight}@{field.Scale} " +
                $"island={bestSegment.Island} of {response.Segments.Count} logitBytes={bestSegment.Logits.Length} inside={inside}");

            Geometry.Rectangle worldBounds = session.GetSegmentWorldBounds(response, field);
            return new AutoPolygonizeMaskOverlay(
                decodedMaskData,
                decodedWidth,
                decodedHeight,
                worldBounds,
                field.Scale,
                session.CreateEdgeRefiner(response),
                field.ServerData,
                field.Threshold,
                response.HasGrowthThreshold ? response.GrowthThreshold : null);
        }

        /// <summary>
        /// Pixel-wise max of several overlays onto a shared world canvas: the logit union of overlapping
        /// same-structure proposals. Because a soft byte is linear in the logit, the max of bytes is the max of
        /// logits, so tracing the result at the iso level traces the union. Both layers are merged separately: the
        /// smoothed <see cref="MaskData"/> that gets traced and the unsmoothed <see cref="DisplayData"/> that is
        /// drawn. Null/empty sources are skipped; a single usable source is returned as-is. Output size is capped
        /// so a wide group cannot allocate an unbounded texture.
        /// </summary>
        public static AutoPolygonizeMaskOverlay? TryOr(IEnumerable<AutoPolygonizeMaskOverlay?>? sources)
        {
            if (sources is null)
                return null;

            List<AutoPolygonizeMaskOverlay> masks = [];
            foreach (AutoPolygonizeMaskOverlay? source in sources)
            {
                if (source is null || source.MaskData is null || source.Width <= 0 || source.Height <= 0)
                    continue;
                if (source.MaskData.Length != source.Width * source.Height)
                    continue;
                masks.Add(source);
            }

            if (masks.Count == 0)
                return null;
            if (masks.Count == 1)
                return masks[0];

            // The max of bytes is the max of logits only when every part's bytes are centred on the same threshold.
            double threshold = masks[0].Threshold;
            masks = [.. masks.Select(mask => mask.AtThreshold(threshold))];
            double? growthThreshold = masks.All(mask => mask.GrowthThreshold.HasValue)
                ? masks.Max(mask => mask.GrowthThreshold!.Value)
                : null;

            Geometry.Rectangle bounds = masks[0].WorldBounds;
            for (int i = 1; i < masks.Count; i++)
                bounds = Geometry.Rectangle.Union(bounds, masks[i].WorldBounds);

            double worldWidth = Math.Max(bounds.Width, MinWorldExtent);
            double worldHeight = Math.Max(bounds.Height, MinWorldExtent);
            static double Density(AutoPolygonizeMaskOverlay mask) =>
                Math.Max(mask.Width / Math.Max(mask.WorldBounds.Width, MinWorldExtent),
                    mask.Height / Math.Max(mask.WorldBounds.Height, MinWorldExtent));
            AutoPolygonizeMaskOverlay finest = masks.OrderByDescending(Density).First();
            double pixelsPerWorld = Density(finest);

            int width = Math.Max(1, (int)Math.Ceiling(worldWidth * pixelsPerWorld));
            int height = Math.Max(1, (int)Math.Ceiling(worldHeight * pixelsPerWorld));
            const int maxSide = 2048;
            if (width > maxSide || height > maxSide)
            {
                double scale = maxSide / (double)Math.Max(width, height);
                width = Math.Max(1, (int)Math.Floor(width * scale));
                height = Math.Max(1, (int)Math.Floor(height * scale));
            }

            byte[] merged = new byte[width * height];
            byte[] mergedServer = new byte[width * height];
            for (int y = 0; y < height; y++)
            {
                // Rows run down, like every mask, so row 0 is the top of the canvas.
                double worldY = bounds.Top - ((y + 0.5) / height) * worldHeight;
                for (int x = 0; x < width; x++)
                {
                    double worldX = bounds.Left + ((x + 0.5) / width) * worldWidth;
                    byte value = 0;
                    byte serverValue = 0;
                    foreach (AutoPolygonizeMaskOverlay mask in masks)
                    {
                        byte sample = Sample(mask, mask.MaskData, worldX, worldY);
                        if (sample > value)
                            value = sample;

                        byte serverSample = Sample(mask, mask.DisplayData, worldX, worldY);
                        if (serverSample > serverValue)
                            serverValue = serverSample;
                    }

                    merged[y * width + x] = value;
                    mergedServer[y * width + x] = serverValue;
                }
            }

            return new AutoPolygonizeMaskOverlay(
                merged,
                width,
                height,
                bounds,
                finest.PixelScale,
                masks.Select(mask => mask.EdgeRefiner).FirstOrDefault(refiner => refiner is not null),
                mergedServer,
                threshold,
                growthThreshold);
        }

        private static byte Sample(AutoPolygonizeMaskOverlay mask, byte[] data, double worldX, double worldY)
        {
            Geometry.Rectangle bounds = mask.WorldBounds;
            double w = Math.Max(bounds.Width, MinWorldExtent);
            double h = Math.Max(bounds.Height, MinWorldExtent);
            double nx = (worldX - bounds.Left) / w;
            double ny = (bounds.Top - worldY) / h;
            if (nx < 0 || ny < 0 || nx >= 1 || ny >= 1)
                return 0;

            // World Y is up and mask rows run down, so the fraction is measured from the top.
            int px = Math.Min(mask.Width - 1, (int)(nx * mask.Width));
            int py = Math.Min(mask.Height - 1, (int)(ny * mask.Height));
            return data[py * mask.Width + px];
        }
    }

    /// <summary>
    /// One raw SAM2 field kept so a later edge-cleanup or hole-drop change can retrace
    /// the ring without another SegmentImage call. <see cref="Mask"/> bytes stay the server
    /// values; cleanup is applied only while tracing.
    /// </summary>
    internal sealed class AutoPolygonizeMaskSource
    {
        public AutoPolygonizeMaskSource(
            AutoPolygonizeMaskOverlay mask,
            IReadOnlyList<Geometry.Vector2>? keepPoints)
        {
            Mask = mask ?? throw new ArgumentNullException(nameof(mask));
            KeepPoints = keepPoints is { Count: > 0 } ? [.. keepPoints] : [];
        }

        /// <summary>Decoded soft field (SAM2 logits, or a mask PNG from a server that sent none). Not replaced when the cleanup radius changes.</summary>
        public AutoPolygonizeMaskOverlay Mask { get; }

        /// <summary>World points that choose which connected piece of <see cref="Mask"/> to trace.</summary>
        public IReadOnlyList<Geometry.Vector2> KeepPoints { get; }

        /// <summary>
        /// Traces this field at <paramref name="edgeCleanupRadius"/> and the current mask threshold. The mask rectangle is the
        /// viewport, which matches <see cref="SegmentationViewportSession.GetSegmentWorldBounds"/>
        /// for a segment crop (pixel Y is top-origin, world Y is up).
        /// </summary>
        public Polygon? CreatePolygon(double holeDropFraction, int edgeCleanupRadius)
        {
            AutoPolygonizeMaskOverlay mask = Mask.AtThreshold(Global.AnnotationSettings.SegmentationMaskThreshold);
            IReadOnlyList<Polygon> polygons = SegmentationMaskPolygonizer.CreatePolygons(
                mask.MaskData,
                Mask.Width,
                Mask.Height,
                0,
                0,
                Mask.Width,
                Mask.Height,
                Mask.TraceBounds,
                holeDropFraction,
                [],
                SegmentationMaskPolygonizer.ScaleCleanupRadius(edgeCleanupRadius, Mask.PixelScale),
                out _,
                KeepPoints,
                Global.AnnotationSettings.SegmentationEdgeSnapEnabled ? Mask.EdgeRefiner : null,
                Global.AnnotationSettings.SegmentationMinFeatureWorld);
            return polygons.FirstOrDefault();
        }
    }

    /// <summary>
    /// Rebuilds a proposal ring and its on-screen mask from stored server fields.
    /// Called when edge cleanup or hole dropping changes, off the UI thread.
    /// </summary>
    internal static class AutoPolygonizeMaskRetrace
    {
        /// <summary>
        /// Polygonizes each source at the new radius, unions those rings with
        /// <paramref name="fixedPolygons"/> (saved shapes that have no mask), and builds
        /// the mask texture from the cleaned fields. Source bytes are not modified.
        /// Returns false when nothing can be traced.
        /// </summary>
        public static bool TryCreate(
            IReadOnlyList<AutoPolygonizeMaskSource>? sources,
            IReadOnlyList<Polygon>? fixedPolygons,
            Geometry.Vector2 keepPoint,
            double holeDropFraction,
            int edgeCleanupRadius,
            double simplifyTolerance,
            out Polygon? polygon,
            out AutoPolygonizeMaskOverlay? displayMask,
            IReadOnlyList<Geometry.Vector2>? mustContain = null)
        {
            polygon = null;
            displayMask = null;
            if (sources is null || sources.Count == 0)
                return false;

            List<Polygon> parts = [];
            List<AutoPolygonizeMaskOverlay> cleaned = new(sources.Count);
            foreach (AutoPolygonizeMaskSource source in sources)
            {
                if (source?.Mask?.MaskData is null)
                    continue;

                Polygon? traced = source.CreatePolygon(holeDropFraction, edgeCleanupRadius);
                if (traced is not null)
                    parts.Add(AutoPolygonizeSelection.FitMinErrorCurvePolygon(traced, simplifyTolerance, mustContain));

                // The picture is the server's mask at the current threshold; cleanup and snapping change only the outline.
                AutoPolygonizeMaskOverlay current = source.Mask.AtThreshold(Global.AnnotationSettings.SegmentationMaskThreshold);
                cleaned.Add(new AutoPolygonizeMaskOverlay(
                    current.DisplayData,
                    current.Width,
                    current.Height,
                    current.WorldBounds,
                    current.PixelScale,
                    current.EdgeRefiner,
                    threshold: current.Threshold,
                    growthThreshold: current.GrowthThreshold));
            }

            if (fixedPolygons is not null)
            {
                foreach (Polygon fixedPolygon in fixedPolygons)
                {
                    if (fixedPolygon is not null)
                        parts.Add(fixedPolygon);
                }
            }

            if (parts.Count == 0)
                return false;

            Polygon? merged = parts.Count == 1
                ? parts[0]
                : AutoPolygonizeSelection.UnionPolygons(parts, keepPoint);
            if (merged is null)
                return false;

            if (parts.Count > 1)
                merged = AutoPolygonizeSelection.FitMinErrorCurvePolygon(merged, simplifyTolerance, mustContain);

            polygon = merged;
            displayMask = AutoPolygonizeMaskOverlay.TryOr(cleaned);
            return true;
        }
    }

    /// <summary>
    /// Hollow-line preview of a SAM2 polygon over a circle. Left double-click accepts.
    /// Right/middle double-click opens the ring context menu (Accept / Reject); that menu
    /// is the intended extension point for multi-blob pick and prompt-density prefs later.
    /// When <see cref="Global.AnnotationSettings.AutoPolygonizeOverlayMasks"/> is on, Draw shows
    /// the last SegmentImage mask. Rings stay visible unless that mask is showing and
    /// <see cref="Global.AnnotationSettings.AutoPolygonizeHideSegmentationRings"/> is set.
    /// Prompt dots follow <see cref="Global.AnnotationSettings.AutoPolygonizeOverlayPrompts"/>.
    /// </summary>
    internal sealed class AutoPolygonizeProposal : IHandleMouseDoubleClick, IHelp, IContextMenu
    {
        private const float RingSaturation = 0.80f;
        private const float DefaultLightness = 0.70f;
        private const float HighlightLightness = 0.90f;
        private const float DefaultAlpha = 0.92f;
        private const float HighlightAlpha = 1.0f;
        private const float MaskOverlayAlpha = 0.35f;

        /// <summary>Alpha of the white hatching drawn over a proposal that is still being refined.</summary>
        private const float RefiningHatchAlpha = 0.55f;

        /// <summary>Texels per stripe of the refining hatch. Texels are 1 to 4 image pixels, so stripes scale with zoom.</summary>
        private const int RefiningHatchStripeTexels = 2;

        /// <summary>Width of the shimmer band as a fraction of the polygon's extent along the sweep direction (in texels).</summary>
        private const float ShimmerBandFraction = 0.3f;

        /// <summary>
        /// How many times longer the sweep takes than the Duration preference says. Four thirds makes the white band travel
        /// at three quarters of the speed it had when the preference was introduced.
        /// </summary>
        private const double ShimmerSweepDurationScale = 4.0 / 3.0;

        /// <summary>How many times longer the ripple takes than the Duration preference says.</summary>
        private const double ShimmerRippleDurationScale = 4.0;

        /// <summary>Alpha of the shimmer glow at its brightest, as a fraction of the shimmer brightness preference.</summary>
        private const float ShimmerGlowPeakFraction = 1.0f;

        /// <summary>Smallest ripple ring half width, in mask texels, so small polygons still show a visible ring.</summary>
        private const float ShimmerRippleMinHalfWidth = 3f;

        /// <summary>Half width of the leading ripple ring as a fraction of the ripple's outer radius; each following ring is half as wide.</summary>
        private const float ShimmerRippleHalfWidthFraction = 0.12f;

        /// <summary>Distance between successive ripple rings as a fraction of the ripple's outer radius.</summary>
        private const float ShimmerRippleSpacingFraction = 0.28f;

        /// <summary>Most clip texels per mask texel along each axis when the shimmer clip is rasterized from the polygon.</summary>
        private const int ShimmerClipMaxSupersample = 8;

        /// <summary>Largest shimmer clip texture side, in texels.</summary>
        private const int ShimmerClipMaxTexels = 4096;

        /// <summary>
        /// Depth test always passes and stencil is off. <see cref="DepthStencilState.None"/> drops
        /// the draw: the texture shader writes SV_Depth, and a disabled depth buffer discards those pixels.
        /// Annotation fills also leave a stencil value that would reject the mask over the circle.
        /// </summary>
        private static readonly DepthStencilState MaskOverlayDepthState = new()
        {
            DepthBufferEnable = true,
            DepthBufferWriteEnable = false,
            DepthBufferFunction = CompareFunction.Always,
            StencilEnable = false
        };

        private readonly AutoCirclePolygonizeController controller;
        private readonly AutoPolygonizeMaskOverlay? maskOverlayData;

        /// <summary>
        /// Cleaned copy shown in the mask overlay. Null until a radius change builds one;
        /// the texture then falls back to <see cref="maskOverlayData"/> (the raw server field).
        /// </summary>
        private AutoPolygonizeMaskOverlay? displayMask;

        private Texture2D? maskTexture;
        private TextureOverlayView? maskOverlayView;
        private PointSetView? foregroundPointsView;
        private bool isHighlighted;

        private int refiningCount;
        private bool ringsDrawnAsRefining;
        private Texture2D? hatchTexture;
        private TextureOverlayView? hatchView;

        private long shimmerStartTimestamp;
        private bool shimmerDone;
        private int shimmerDurationMs;
        private float shimmerPeakAlpha;
        private Texture2D? shimmerClipTexture;
        private TextureOverlayView? shimmerView;
        private AutoPolygonizeMaskOverlay? shimmerClipSource;
        private float shimmerDiagonalLow;
        private float shimmerDiagonalHigh;

        /// <summary>Angle, in radians, that sets which way this proposal's shimmer band sweeps. Chosen when the shimmer starts.</summary>
        private double shimmerAngle;

        private Vector2 shimmerGlowCentre;
        private float shimmerGlowSigma;

        /// <summary>Look of this proposal's shimmer (Sweep or Ripple, never Random). Chosen when the shimmer starts.</summary>
        private AutoPolygonizeShimmerStyle shimmerStyle;

        /// <summary>Ripple centre in mask texels; the middle of the polygon's bounding box. Set with the clip texture.</summary>
        private Vector2 shimmerRippleCentre;

        /// <summary>Ripple outer radius in mask texels: half the polygon bounding box's diagonal. Set with the clip texture.</summary>
        private float shimmerRippleOuterRadius;

        public AutoPolygonizeProposal(
            AutoCirclePolygonizeController controller,
            long locationId,
            int sectionNumber,
            DateTime lastModified,
            double circleRadius,
            Polygon polygon,
            IReadOnlyList<CurveView> ringViews,
            AutoPolygonizeMaskOverlay? maskOverlay = null,
            IReadOnlyList<long>? locationIds = null,
            long? parentId = null,
            int overlapResubmitRound = 0,
            IReadOnlyList<Geometry.Vector2>? foregroundPrompts = null,
            IReadOnlyList<WebAnnotation.UI.Commands.Segmentation.SegmentationSeed>? startingBoxes = null,
            IReadOnlyList<AutoPolygonizeMaskSource>? maskSources = null,
            IReadOnlyList<Polygon>? fixedPolygons = null,
            IReadOnlyList<AutoPolygonizeProposal>? mergedFrom = null)
        {
            MergedFrom = mergedFrom is { Count: > 0 } ? [.. mergedFrom] : [];
            this.controller = controller;
            LocationIds = locationIds is { Count: > 0 }
                ? [.. locationIds.Distinct().OrderBy(id => id)]
                : [locationId];
            LocationId = LocationIds[0];
            ParentID = parentId;
            OverlapResubmitRound = overlapResubmitRound;
            SectionNumber = sectionNumber;
            LastModified = lastModified;
            CircleRadius = circleRadius;
            Polygon = polygon;
            RingViews = ringViews;
            maskOverlayData = maskOverlay;
            ForegroundPrompts = foregroundPrompts is { Count: > 0 } ? [.. foregroundPrompts] : [];
            StartingBoxes = startingBoxes is { Count: > 0 } ? [.. startingBoxes] : [];
            // A caller that already chose sources (a group union) passes them in.
            // A single SegmentImage passes null and we keep that one raw field.
            MaskSources = maskSources is not null
                ? [.. maskSources.Where(source => source is not null)]
                : maskOverlay is null
                    ? []
                    : [new AutoPolygonizeMaskSource(maskOverlay, ForegroundPrompts)];
            FixedPolygons = fixedPolygons is { Count: > 0 }
                ? [.. fixedPolygons.Where(shape => shape is not null)]
                : [];
        }

        /// <summary>
        /// Raw server field for the optional debug overlay. Sibling merge ORs these with the
        /// group remask. Null when the SegmentImage had no decodable mask. Edge cleanup does
        /// not replace these bytes; the on-screen texture uses <see cref="SetDisplayMask"/>.
        /// </summary>
        public AutoPolygonizeMaskOverlay? MaskOverlay => maskOverlayData;

        /// <summary>
        /// Raw fields this ring was traced from. Empty when the proposal has no decodable mask
        /// (a refresh then leaves the ring alone). Group proposals flatten each member's sources.
        /// </summary>
        public IReadOnlyList<AutoPolygonizeMaskSource> MaskSources { get; }

        /// <summary>
        /// Rings unioned with <see cref="MaskSources"/> that have no mask of their own,
        /// such as a saved sibling polygon in an overlap group.
        /// </summary>
        public IReadOnlyList<Polygon> FixedPolygons { get; }

        /// <summary>
        /// The proposals this one replaced when overlapping circles were merged, kept so that changing or deleting one
        /// circle can put the others back on screen at once instead of leaving them blank until the next scan. Empty for
        /// a proposal that came straight from one request. A member may itself be a merged proposal.
        /// </summary>
        public IReadOnlyList<AutoPolygonizeProposal> MergedFrom { get; }

        /// <summary>Lowest ID in <see cref="LocationIds"/>; used for color and dictionary lookup.</summary>
        public long LocationId { get; }

        /// <summary>Every location this overlay stands for after a same-cell overlap resubmit, including saved sibling polygons.</summary>
        public IReadOnlyList<long> LocationIds { get; }

        /// <summary>Structure that owns the circles. Null orphans are never grouped.</summary>
        public long? ParentID { get; }

        /// <summary>0 = per-circle mask; 1 = first group resubmit; 2 = one expansion.</summary>
        public int OverlapResubmitRound { get; }

        public int SectionNumber { get; }

        /// <summary>
        /// Ticket of the segmentation request that produced this proposal, assigned before it is published.
        /// See <see cref="RequestSupersession"/>. <see cref="RequestSupersession.Untracked"/> when unset.
        /// </summary>
        public long RequestTicket { get; set; } = RequestSupersession.Untracked;

        public DateTime LastModified { get; }

        public double CircleRadius { get; }

        public Polygon Polygon { get; private set; }

        public IReadOnlyList<CurveView> RingViews { get; private set; }

        /// <summary>
        /// Rebuilds hollow rings after carving or after a cleanup-radius retrace.
        /// The stored server mask is left alone; pass a cleaned field to <see cref="SetDisplayMask"/>
        /// when the on-screen texture should match the new ring.
        /// </summary>
        public void ReplacePolygon(Polygon polygon, double downsample)
        {
            Polygon = polygon;
            ringsDrawnAsRefining = IsRefining;
            RingViews = CreateRingViews(
                polygon,
                ColorForLocation(LocationId, isHighlighted),
                CircleRadius,
                downsample,
                ringsDrawnAsRefining ? LineStyle.Dashed : LineStyle.Tubular);
        }

        /// <summary>Volume-space SAM2 label-1 clicks from the SegmentImage that produced this overlay.</summary>
        public IReadOnlyList<Geometry.Vector2> ForegroundPrompts { get; }

        /// <summary>
        /// Volume-space seed rectangles, sent as <c>foreground_feature.mask</c>, from the same SegmentImage (inscribed circle square or
        /// group seed box). Empty when the request had none. Kept with the proposal for the
        /// retired point placing <see cref="SegmentationCommand"/>.
        /// </summary>
        public IReadOnlyList<WebAnnotation.UI.Commands.Segmentation.SegmentationSeed> StartingBoxes { get; }

        /// <summary>
        /// True while a better mask for this proposal is on its way: it was drawn from one circle's
        /// segmentation and an overlap-group re-segmentation that will replace it has not finished.
        /// Such a proposal is drawn dashed and hatched in white, so it is not mistaken for the final mask.
        /// Read from the graphics thread, written from the controller's worker threads.
        /// </summary>
        public bool IsRefining => Volatile.Read(ref refiningCount) > 0;

        /// <summary>
        /// Marks one more pending refinement. Every call needs a matching <see cref="EndRefining"/>:
        /// several overlap groups can claim the same proposal, and it stays marked until all of them finish.
        /// </summary>
        public void BeginRefining() => Interlocked.Increment(ref refiningCount);

        /// <summary>
        /// Ends one pending refinement started by <see cref="BeginRefining"/>. Never goes below zero.
        /// </summary>
        public void EndRefining()
        {
            while (true)
            {
                int current = Volatile.Read(ref refiningCount);
                if (current <= 0)
                    return;

                if (Interlocked.CompareExchange(ref refiningCount, current - 1, current) == current)
                    return;
            }
        }

        public bool IsHighlighted
        {
            get => isHighlighted;
            set
            {
                if (isHighlighted == value)
                    return;

                isHighlighted = value;
                Color color = ColorForLocation(LocationId, isHighlighted);
                foreach (CurveView ringView in RingViews)
                    ringView.Color = color;
            }
        }

        public HelpEntry[] Help =>
        [
            HelpEntry.For(HelpInput.LeftDoubleClick, "Accept polygonalization"),
            HelpEntry.For(HelpInput.RightDoubleClick, "Proposal menu (Accept / Paint mask / Reject)"),
            .. (Global.AnnotationSettings.AutoPolygonizeButtonsEnabled ? ButtonHelp : Array.Empty<HelpEntry>()),
        ];

        /// <summary>
        /// The accept, hide, eye and paintbrush buttons inside a proposal, handled by <see cref="AutoCirclePolygonizeController.PressButtonAt"/>
        /// from the overlay's mouse-down and pen-contact handlers. Esc is in the overlay's key table.
        /// </summary>
        internal static readonly HelpEntry[] ButtonHelp =
        [
            HelpEntry.For(HelpInput.LeftClick, "Accept: click, then click the ? that appears", where: "on the green circle"),
            HelpEntry.For(HelpInput.LeftClick, "Hide until the circle changes: click, then click the ?", where: "on the red square"),
            HelpEntry.For(HelpInput.LeftClick, "Hide for a while (Insert brings it back)", where: "on the gray eye"),
            HelpEntry.For(HelpInput.LeftClick, "Paint a mask to fix the outline", where: "on the blue paintbrush"),
            HelpEntry.For(HelpInput.PenContact, "Tap a proposal's button, then tap its ? to accept or hide it; one tap on the eye hides it for a while, one on the paintbrush paints a mask"),
        ];

        /// <summary>
        /// Accept, adjust by painting a mask, or Reject for the ring.
        /// </summary>
        public ContextMenuStrip ContextMenu
        {
            get
            {
                ContextMenuStrip menu = new();
                ToolStripMenuItem accept = new("Accept polygonalization");
                accept.Click += (_, _) => controller.Accept(this);
                menu.Items.Add(accept);

                ToolStripMenuItem paintMask = new("Paint mask");
                paintMask.Click += (_, _) => controller.BeginPaintMask(this);
                menu.Items.Add(paintMask);

                ToolStripMenuItem reject = new("Reject proposal");
                reject.Click += (_, _) => controller.Dismiss(this);
                menu.Items.Add(reject);
                return menu;
            }
        }

        /// <summary>
        /// Shows <see cref="ContextMenu"/> at the cursor. Used when preferential overlay
        /// double-click hits the ring (annotation still owns single-click under the ring).
        /// </summary>
        public void ShowContextMenuAtCursor()
        {
            ContextMenu.Show(Control.MousePosition);
        }

        public bool HandleMouseDoubleClick(MouseButtons button, Geometry.Vector2 worldPosition)
        {
            if (button == MouseButtons.Left)
            {
                controller.Accept(this);
                return true;
            }

            // Right/middle: DefaultCommand opens IContextMenu when this is ObjectAtPosition.
            // Preferential overlay hits call ShowContextMenuAtCursor instead.
            return false;
        }

        /// <summary>
        /// How opaque the ring is drawn, 0 to 1. The controller sets it each frame while a ring that Del hid fades back in.
        /// At 0 nothing is drawn; below 1 only the ring is drawn.
        /// </summary>
        public float FadeIn { get; set; } = 1f;

        public bool TryHit(Geometry.Vector2 worldPosition, double worldThreshold, out double distance)
        {
            distance = AutoPolygonizeSelection.DistanceToAnyRing(Polygon, worldPosition);
            return distance <= worldThreshold;
        }

        /// <summary>
        /// True when decoded SAM2 bytes were kept. The GPU texture may still be missing
        /// until <see cref="EnsureMaskOverlay"/> runs on the graphics thread.
        /// </summary>
        public bool HasMaskSource => maskOverlayData?.MaskData is { Length: > 0 };

        /// <summary>
        /// Creates the mask texture when bytes were kept and the GPU view is missing.
        /// No-op without mask bytes. Must run on the graphics thread.
        /// </summary>
        public void EnsureMaskOverlay(GraphicsDevice? graphicsDevice)
        {
            if (maskOverlayView is not null || !HasMaskSource)
                return;

            AttachMaskOverlay(graphicsDevice);
        }

        /// <summary>
        /// Swaps the on-screen mask for a cleaned field built from the stored originals.
        /// Pass null to show the raw server field again. Must run on the graphics thread.
        /// Does nothing to the GPU texture until the overlay is on or a texture already exists.
        /// </summary>
        public void SetDisplayMask(AutoPolygonizeMaskOverlay? mask, GraphicsDevice? graphicsDevice)
        {
            displayMask = mask;
            if (graphicsDevice is null)
                return;

            if (maskTexture is null && !Global.AnnotationSettings.AutoPolygonizeOverlayMasks)
                return;

            AttachMaskOverlay(graphicsDevice);
        }

        /// <summary>
        /// Draws rings first, then the mask, then prompt dots. The mask is on top of the outline
        /// so a tight ring cannot cover it. Rings are skipped when masks are visible and
        /// <see cref="Global.AnnotationSettings.AutoPolygonizeHideSegmentationRings"/> is set.
        /// </summary>
        public void Draw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            if (FadeIn <= 0f)
                return;

            bool refining = IsRefining;
            EnsureRingStyle(refining, scene.Camera.Downsample);
            if (Global.AnnotationSettings.AutoPolygonizeShowSegmentationRings)
            {
                double lineWidth = AutoPolygonizeSelection.ProposalLineWidth(CircleRadius, scene.Camera.Downsample);
                foreach (CurveView ringView in RingViews)
                {
                    ringView.LineWidth = lineWidth;
                    float ringAlpha = ringView.Alpha;
                    if (FadeIn < 1f)
                        ringView.Alpha = ringAlpha * FadeIn;

                    ringView.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
                    if (FadeIn < 1f)
                        ringView.Alpha = ringAlpha;
                }
            }

            // While the ring fades back in only the ring shows; the mask, hatching, shimmer and prompts return with it.
            if (FadeIn < 1f)
                return;

            if (refining)
            {
                DrawRefiningHatch(graphicsDevice, scene);
            }
            else
            {
                DisposeRefiningHatch();
                DrawShimmer(graphicsDevice, scene);
            }

            if (Global.AnnotationSettings.AutoPolygonizeOverlayMasks)
            {
                EnsureMaskOverlay(graphicsDevice);
                DrawMaskOverlay(graphicsDevice, scene);
            }

            if (Global.AnnotationSettings.AutoPolygonizeOverlayPrompts)
                DrawPromptOverlays(graphicsDevice, scene);
        }

        /// <summary>
        /// Rebuilds the rings in the style that matches <paramref name="refining"/> when it changed:
        /// dashed while a better mask is on its way, solid once it is final.
        /// </summary>
        private void EnsureRingStyle(bool refining, double downsample)
        {
            if (refining == ringsDrawnAsRefining)
                return;

            ringsDrawnAsRefining = refining;
            RingViews = CreateRingViews(
                Polygon,
                ColorForLocation(LocationId, isHighlighted),
                CircleRadius,
                downsample,
                refining ? LineStyle.Dashed : LineStyle.Tubular);
        }

        /// <summary>
        /// Hatches the proposal's mask in white while a refinement is pending. This shows even when the
        /// debug mask overlay preference is off, because it is not the raw SAM2 mask: it tells the user the
        /// shape is provisional. Needs the decoded mask bytes; a proposal without them keeps only the dashed ring.
        /// Must run on the graphics thread.
        /// </summary>
        private void DrawRefiningHatch(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            if (hatchView is null)
            {
                AutoPolygonizeMaskOverlay? shown = displayMask ?? maskOverlayData;
                if (graphicsDevice is null || shown?.MaskData is null)
                    return;

                hatchTexture = CreateClipTexture(graphicsDevice, shown);
                if (hatchTexture is null)
                    return;

                hatchView = new TextureOverlayView(hatchTexture, shown.WorldBounds, Color.White);
            }

            DrawStripes(
                graphicsDevice,
                scene,
                hatchView,
                new Vector2(hatchTexture!.Width, hatchTexture.Height),
                new Vector2(1, 1),
                2 * RefiningHatchStripeTexels,
                Vector2.Zero,
                SegmentationMaskPolygonizer.SoftMaskForeground / 255f,
                RefiningHatchAlpha);
        }

        /// <summary>
        /// True while the one-shot shimmer is animating. The controller keeps invalidating the view while any
        /// proposal reports this, since nothing else would redraw an otherwise idle viewer.
        /// </summary>
        public bool IsShimmering => shimmerStartTimestamp != 0 && !shimmerDone;

        /// <summary>
        /// Plays the shimmer once, starting on the first frame this proposal is drawn in its final (non-refining) form.
        /// Sweep style: a soft white band crosses the mask at a random angle over a white glow that fades in and out.
        /// Ripple style: three rings spread from the polygon's centre to its edges like a drop of water. The style
        /// preference (Random picks one of the two) is read when the shimmer starts. Duration and brightness come from the preferences and are read when the
        /// shimmer starts. Skipped for good when the preference is off at that moment. Never replays for the same
        /// proposal, including after a mask rebuild. Needs the decoded mask bytes; without them it is skipped.
        /// Must run on the graphics thread.
        /// </summary>
        private void DrawShimmer(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            if (shimmerDone)
                return;

            AutoPolygonizeMaskOverlay? shown = displayMask ?? maskOverlayData;
            if (graphicsDevice is null || shown?.MaskData is null || shown.MaskData.Length != shown.Width * shown.Height)
            {
                shimmerDone = true;
                return;
            }

            if (shimmerStartTimestamp == 0)
            {
                if (!Global.AnnotationSettings.AutoPolygonizeShimmerEnabled)
                {
                    shimmerDone = true;
                    return;
                }

                shimmerDurationMs = Global.AnnotationSettings.AutoPolygonizeShimmerDurationMs;
                shimmerAngle = NextShimmerRandom() * 2.0 * Math.PI;
                // Ripple is kept for later; to offer it again, restore the style combo box in the preferences dialog
                // and use ChooseShimmerStyle(Global.AnnotationSettings.AutoPolygonizeShimmerStyle, NextShimmerRandom()).
                shimmerStyle = AutoPolygonizeShimmerStyle.Sweep;
                shimmerPeakAlpha = (float)Global.AnnotationSettings.AutoPolygonizeShimmerBrightness;
                shimmerStartTimestamp = Stopwatch.GetTimestamp();
            }

            double progress = (Stopwatch.GetTimestamp() - shimmerStartTimestamp) * 1000.0 / Stopwatch.Frequency / (shimmerDurationMs * (shimmerStyle == AutoPolygonizeShimmerStyle.Ripple ? ShimmerRippleDurationScale : ShimmerSweepDurationScale));
            if (progress >= 1.0)
            {
                shimmerDone = true;
                DisposeShimmer();
                return;
            }

            try
            {
                // The ring is the traced polygon, which can be much smaller than the raw mask (stray blobs,
                // filled holes), so clip to the polygon rather than to the mask. The clip is rasterized finer than
                // the mask so its edge follows the polygon closely once the shader filters it.
                if (shimmerView is null || !ReferenceEquals(shimmerClipSource, shown))
                {
                    DisposeShimmer();
                    int supersample = ShimmerClipSupersample(shown);
                    bool[] inside = RasterizePolygon(Polygon, shown, out _, out _, supersample);
                    byte[] clip = new byte[inside.Length];
                    for (int i = 0; i < inside.Length; i++)
                        clip[i] = inside[i] ? byte.MaxValue : byte.MinValue;

                    shimmerClipTexture = new Texture2D(
                        graphicsDevice, shown.Width * supersample, shown.Height * supersample, false, SurfaceFormat.Alpha8);
                    shimmerClipTexture.SetData(clip);
                    shimmerView = new TextureOverlayView(shimmerClipTexture, shown.WorldBounds, Color.White);
                    shimmerClipSource = shown;

                    (shimmerGlowCentre, shimmerGlowSigma) = ShimmerGlowShape(inside, shown.Width * supersample, shown.Height * supersample, supersample);
                    (shimmerDiagonalLow, shimmerDiagonalHigh) = ShimmerSweepRange(
                        inside, shown.Width * supersample, shown.Height * supersample, supersample, ShimmerSweepDirection(shimmerAngle));
                    (shimmerRippleCentre, shimmerRippleOuterRadius) = ShimmerRippleShape(inside, shown.Width * supersample, shown.Height * supersample, supersample);
                }
            }
            catch (Exception)
            {
                shimmerDone = true;
                DisposeShimmer();
                return;
            }

            if (shimmerStyle == AutoPolygonizeShimmerStyle.Ripple)
            {
                float ringHalfWidth = ShimmerRippleHalfWidth(shimmerRippleOuterRadius);
                float ringSpacing = ShimmerRippleSpacing(shimmerRippleOuterRadius);
                float leadingRadius = ShimmerRippleRadius(progress, shimmerRippleOuterRadius, ringSpacing, ringHalfWidth);
                DrawStripes(
                    graphicsDevice,
                    scene,
                    shimmerView!,
                    new Vector2(shown.Width, shown.Height),
                    new Vector2(1, 1),
                    0f,
                    Vector2.Zero,
                    0.5f,
                    shimmerPeakAlpha,
                    glow: default,
                    ripple: new Vector4(shimmerRippleCentre.X, shimmerRippleCentre.Y, leadingRadius, ringHalfWidth),
                    ripple2: new Vector4(ringSpacing, shimmerRippleOuterRadius, 0, 0));
                return;
            }

            // The band and the glow share one sine envelope, so the whole sweep rises from nothing to full brightness
            // halfway through and falls back to nothing, instead of holding at full brightness while the band crosses.
            float envelope = ShimmerGlowAlpha(shimmerPeakAlpha, progress);
            (float center, float halfWidth) = ShimmerBand(shimmerDiagonalLow, shimmerDiagonalHigh, progress);
            DrawStripes(
                graphicsDevice,
                scene,
                shimmerView!,
                new Vector2(shown.Width, shown.Height),
                ShimmerStripeNormal(shimmerAngle),
                0f,
                new Vector2(center, halfWidth),
                0.5f,
                envelope,
                new Vector4(shimmerGlowCentre.X, shimmerGlowCentre.Y, shimmerGlowSigma, envelope));
        }

        /// <summary>Releases the shimmer clip texture. Does not rearm the shimmer.</summary>
        private void DisposeShimmer()
        {
            shimmerView = null;
            shimmerClipTexture?.Dispose();
            shimmerClipTexture = null;
            shimmerClipSource = null;
        }

        /// <summary>
        /// Marks the texels of <paramref name="overlay"/> that fall inside <paramref name="polygon"/> (exterior ring
        /// minus holes, even-odd). Texel centres map to world space exactly as the merged mask does: row 0 is the top
        /// of <see cref="AutoPolygonizeMaskOverlay.WorldBounds"/>. <paramref name="diagonalLow"/> and
        /// <paramref name="diagonalHigh"/> are the smallest and largest x+y of any marked texel, so the shimmer sweeps
        /// only across the polygon (both 0 when nothing is marked). With <paramref name="supersample"/> above 1 the grid
        /// has that many texels per mask texel along each axis, and the diagonals are in those finer texels.
        /// </summary>
        internal static bool[] RasterizePolygon(
            Polygon polygon,
            AutoPolygonizeMaskOverlay overlay,
            out int diagonalLow,
            out int diagonalHigh,
            int supersample = 1)
        {
            supersample = Math.Max(1, supersample);
            int width = overlay.Width * supersample;
            int height = overlay.Height * supersample;
            bool[] inside = new bool[width * height];
            diagonalLow = int.MaxValue;
            diagonalHigh = int.MinValue;

            List<Geometry.Vector2[]> rings = [polygon.ExteriorRing, .. polygon.InteriorRings];
            Geometry.Rectangle bounds = overlay.WorldBounds;
            double worldWidth = Math.Max(bounds.Width, AutoPolygonizeMaskOverlay.MinWorldExtent);
            double worldHeight = Math.Max(bounds.Height, AutoPolygonizeMaskOverlay.MinWorldExtent);
            List<double> crossings = [];

            for (int y = 0; y < height; y++)
            {
                double worldY = bounds.Top - ((y + 0.5) / height * worldHeight);
                crossings.Clear();
                foreach (Geometry.Vector2[] ring in rings)
                {
                    for (int i = 0, j = ring.Length - 1; i < ring.Length; j = i++)
                    {
                        Geometry.Vector2 a = ring[j];
                        Geometry.Vector2 b = ring[i];
                        if ((a.Y > worldY) == (b.Y > worldY))
                            continue;

                        crossings.Add(a.X + ((worldY - a.Y) / (b.Y - a.Y) * (b.X - a.X)));
                    }
                }

                crossings.Sort();
                for (int c = 0; c + 1 < crossings.Count; c += 2)
                {
                    // Texel x is inside when its centre, Left + (x + 0.5) / width * worldWidth, lies between the pair.
                    int first = (int)Math.Ceiling(((crossings[c] - bounds.Left) / worldWidth * width) - 0.5);
                    int last = (int)Math.Floor(((crossings[c + 1] - bounds.Left) / worldWidth * width) - 0.5);
                    first = Math.Max(first, 0);
                    last = Math.Min(last, width - 1);
                    if (first > last)
                        continue;

                    for (int x = first; x <= last; x++)
                        inside[(y * width) + x] = true;
                    diagonalLow = Math.Min(diagonalLow, first + y);
                    diagonalHigh = Math.Max(diagonalHigh, last + y);
                }
            }

            if (diagonalLow > diagonalHigh)
                diagonalLow = diagonalHigh = 0;

            return inside;
        }

        private static readonly Random ShimmerRandom = new();

        /// <summary>A random number in [0, 1) for choosing a shimmer angle or style. Random is not thread safe and net48 has no Random.Shared.</summary>
        private static double NextShimmerRandom()
        {
            lock (ShimmerRandom)
                return ShimmerRandom.NextDouble();
        }

        /// <summary>
        /// Direction handed to the stripe shader for a shimmer angle of <paramref name="angle"/> radians. The shimmer draws
        /// no stripes (period zero), so this only fixes which way the band sweeps: the shader sweeps along it turned a
        /// quarter turn, see <see cref="ShimmerSweepDirection"/>. Its length is the square root of two, like the (1, -1)
        /// normal the shimmer used when it had stripes, so the band keeps the same scale at every angle.
        /// </summary>
        internal static Vector2 ShimmerStripeNormal(double angle)
        {
            double length = Math.Sqrt(2.0);
            return new Vector2((float)(length * Math.Cos(angle)), (float)(length * Math.Sin(angle)));
        }

        /// <summary>
        /// Direction the shimmer band travels for the direction <see cref="ShimmerStripeNormal"/>: rotated a quarter turn
        /// from it, with the same length. The stripe shader derives the same
        /// vector from its stripe direction, so keep the two in step. The (1, -1) normal gives (1, 1), the x + y sweep.
        /// </summary>
        internal static Vector2 ShimmerSweepDirection(double angle)
        {
            Vector2 normal = ShimmerStripeNormal(angle);
            return new Vector2(-normal.Y, normal.X);
        }

        /// <summary>
        /// Brightness of the sweep shimmer, both its band and its glow: none when the shimmer starts, the most halfway
        /// through, none again when it ends, following a sine so it eases in and out.
        /// </summary>
        internal static float ShimmerGlowAlpha(float peakAlpha, double progress)
        {
            double clamped = Math.Min(1.0, Math.Max(0.0, progress));
            return (float)(peakAlpha * ShimmerGlowPeakFraction * Math.Sin(Math.PI * clamped));
        }

        /// <summary>
        /// Centre and standard deviation, in mask texels, of the round glow under the shimmer: the middle of the marked
        /// texels' bounding box, with a deviation of a third of its longer side (at least one texel) so the glow fades
        /// out near the polygon's edge. The grid arguments are as for <see cref="ShimmerSweepRange"/>.
        /// </summary>
        internal static (Vector2 Centre, float Sigma) ShimmerGlowShape(bool[] inside, int width, int height, int supersample)
        {
            if (!MarkedBounds(inside, width, height, out int minX, out int maxX, out int minY, out int maxY))
                return (Vector2.Zero, 1f);

            float centreX = (minX + maxX + 1) / 2f / supersample;
            float centreY = (minY + maxY + 1) / 2f / supersample;
            float longerSide = Math.Max(maxX - minX + 1, maxY - minY + 1) / (float)supersample;
            return (new Vector2(centreX, centreY), Math.Max(1f, longerSide / 3f));
        }

        /// <summary>
        /// Inclusive bounding box, in clip texels, of the marked texels of a <paramref name="width"/> by
        /// <paramref name="height"/> grid. False (and the bounds meaningless) when nothing is marked.
        /// </summary>
        private static bool MarkedBounds(bool[] inside, int width, int height, out int minX, out int maxX, out int minY, out int maxY)
        {
            minX = int.MaxValue;
            maxX = int.MinValue;
            minY = int.MaxValue;
            maxY = int.MinValue;
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    if (!inside[(y * width) + x])
                        continue;

                    minX = Math.Min(minX, x);
                    maxX = Math.Max(maxX, x);
                    minY = Math.Min(minY, y);
                    maxY = Math.Max(maxY, y);
                }
            }

            return minX <= maxX;
        }

        /// <summary>
        /// Centre and outer radius, in mask texels, of the ripple shimmer: the middle of the marked texels' bounding box
        /// and half its diagonal (at least one texel), so a ring at the outer radius has left every marked texel. The grid
        /// arguments are as for <see cref="ShimmerSweepRange"/>.
        /// </summary>
        internal static (Vector2 Centre, float OuterRadius) ShimmerRippleShape(bool[] inside, int width, int height, int supersample)
        {
            if (!MarkedBounds(inside, width, height, out int minX, out int maxX, out int minY, out int maxY))
                return (Vector2.Zero, 1f);

            float centreX = (minX + maxX + 1) / 2f / supersample;
            float centreY = (minY + maxY + 1) / 2f / supersample;
            float boxWidth = (maxX - minX + 1) / (float)supersample;
            float boxHeight = (maxY - minY + 1) / (float)supersample;
            float outerRadius = (float)Math.Sqrt((boxWidth * boxWidth) + (boxHeight * boxHeight)) / 2f;
            return (new Vector2(centreX, centreY), Math.Max(1f, outerRadius));
        }

        /// <summary>Half width, in mask texels, of each ripple ring for a ripple of <paramref name="outerRadius"/>.</summary>
        internal static float ShimmerRippleHalfWidth(float outerRadius) => Math.Max(ShimmerRippleMinHalfWidth, outerRadius * ShimmerRippleHalfWidthFraction);

        /// <summary>Distance, in mask texels, between successive ripple rings for a ripple of <paramref name="outerRadius"/>.</summary>
        internal static float ShimmerRippleSpacing(float outerRadius) => outerRadius * ShimmerRippleSpacingFraction;

        /// <summary>
        /// Radius, in mask texels, of the leading ripple ring at <paramref name="progress"/> (0 to 1, clamped). It eases
        /// out like water: fast at first, slowing as it spreads. At 0 it is 0, so no ring shows yet; at 1 it is
        /// outerRadius + 2 * spacing + halfWidth, so the last of the three rings has its inner edge on the outer radius,
        /// where the shader fades rings to nothing, and the ripple has left the polygon.
        /// </summary>
        internal static float ShimmerRippleRadius(double progress, float outerRadius, float spacing, float halfWidth)
        {
            double clamped = Math.Min(1.0, Math.Max(0.0, progress));
            double eased = 1.0 - ((1.0 - clamped) * (1.0 - clamped));
            return (float)(eased * (outerRadius + (2.0 * spacing) + halfWidth));
        }

        /// <summary>
        /// Concrete shimmer style for a new shimmer: <paramref name="setting"/> itself for Sweep or Ripple; for Random,
        /// Sweep when <paramref name="randomValue"/> (expected in [0, 1)) is below one half and Ripple otherwise. Unknown
        /// values give Sweep. Never returns Random.
        /// </summary>
        internal static AutoPolygonizeShimmerStyle ChooseShimmerStyle(AutoPolygonizeShimmerStyle setting, double randomValue) => setting switch
        {
            AutoPolygonizeShimmerStyle.Ripple => AutoPolygonizeShimmerStyle.Ripple,
            AutoPolygonizeShimmerStyle.Random => randomValue < 0.5 ? AutoPolygonizeShimmerStyle.Sweep : AutoPolygonizeShimmerStyle.Ripple,
            _ => AutoPolygonizeShimmerStyle.Sweep,
        };

        /// <summary>
        /// Smallest and largest position of any marked texel along <paramref name="sweep"/>, in mask texels, so the band
        /// can start just before the polygon and end just past it. <paramref name="inside"/> is a grid of
        /// <paramref name="width"/> by <paramref name="height"/> clip texels with <paramref name="supersample"/> of them
        /// per mask texel along each axis. Positions are those of texel centres, matching the shader's
        /// dot(texel, sweep); both are 0 when nothing is marked.
        /// </summary>
        internal static (float Low, float High) ShimmerSweepRange(bool[] inside, int width, int height, int supersample, Vector2 sweep)
        {
            double low = double.MaxValue;
            double high = double.MinValue;
            for (int y = 0; y < height; y++)
            {
                int first = -1;
                int last = -1;
                for (int x = 0; x < width; x++)
                {
                    if (!inside[(y * width) + x])
                        continue;

                    if (first < 0)
                        first = x;
                    last = x;
                }

                if (first < 0)
                    continue;

                // The projection is linear in x, so a row's extremes are at its first and last marked texel.
                foreach (int x in new[] { first, last })
                {
                    double position = ((sweep.X * (x + 0.5)) + (sweep.Y * (y + 0.5))) / supersample;
                    low = Math.Min(low, position);
                    high = Math.Max(high, position);
                }
            }

            return low > high ? (0f, 0f) : ((float)low, (float)high);
        }

        /// <summary>
        /// Centre and half width, in mask texels along the sweep direction, of the shimmer band at <paramref name="progress"/>.
        /// The band starts just before <paramref name="diagonalLow"/> (progress 0) and ends just past
        /// <paramref name="diagonalHigh"/> (progress 1), so it enters and leaves the polygon fully.
        /// </summary>
        internal static (float Center, float HalfWidth) ShimmerBand(float diagonalLow, float diagonalHigh, double progress)
        {
            double span = Math.Max(1, diagonalHigh - diagonalLow);
            double halfBand = Math.Max(2.0, span * ShimmerBandFraction / 2.0);
            double center = diagonalLow - halfBand + (progress * (span + (2.0 * halfBand)));
            return ((float)center, (float)halfBand);
        }

        /// <summary>
        /// Clip texels per mask texel for the shimmer: two per image pixel, at most
        /// <see cref="ShimmerClipMaxSupersample"/>, and small enough that no side passes <see cref="ShimmerClipMaxTexels"/>.
        /// </summary>
        internal static int ShimmerClipSupersample(AutoPolygonizeMaskOverlay overlay)
        {
            int wanted = Math.Max(1, Math.Min(ShimmerClipMaxSupersample, overlay.PixelScale * 2));
            int largest = Math.Max(1, Math.Max(overlay.Width, overlay.Height));
            return Math.Max(1, Math.Min(wanted, ShimmerClipMaxTexels / largest));
        }

        /// <summary>
        /// Draws white stripes over <paramref name="view"/> with the stripe shader, inside the area where the view's
        /// texture alpha is above <paramref name="clipLevel"/>. The shader anti-aliases the stripe and clip edges per
        /// pixel. <paramref name="texelCount"/> is the mask size the other lengths are measured in; see
        /// <see cref="OverlayShaderEffect.Techniques.StripeOverlayEffect"/>. <paramref name="ripple"/> and
        /// <paramref name="ripple2"/> are <see cref="OverlayShaderEffect.StripeRipple"/> and
        /// <see cref="OverlayShaderEffect.StripeRipple2"/>; the default leaves the rings off. Both are written on every
        /// call because the effect is shared per device, so a ripple must not leak into a later hatch or sweep draw.
        /// </summary>
        private static void DrawStripes(
            GraphicsDevice graphicsDevice,
            VikingXNA.Scene scene,
            TextureOverlayView view,
            Vector2 texelCount,
            Vector2 direction,
            float period,
            Vector2 band,
            float clipLevel,
            float alpha,
            Vector4 glow = default,
            Vector4 ripple = default,
            Vector4 ripple2 = default)
        {
            OverlayShaderEffect? effect = DeviceEffectsStore<OverlayShaderEffect>.TryGet(graphicsDevice);
            if (effect is null || view.Texture is null)
                return;

            effect.Technique = OverlayShaderEffect.Techniques.StripeOverlayEffect;
            effect.StripeClipTexture = view.Texture;
            effect.StripeTexelCount = texelCount;
            effect.StripeDirection = direction;
            effect.StripePeriod = period;
            effect.StripeBand = band;
            effect.StripeClipLevel = clipLevel;
            effect.StripeAlpha = alpha;
            effect.StripeGlow = glow;
            effect.StripeRipple = ripple;
            effect.StripeRipple2 = ripple2 == default ? new Vector4(1, 1, 0, 0) : ripple2;

            DepthStencilState previous = graphicsDevice.DepthStencilState;
            graphicsDevice.DepthStencilState = MaskOverlayDepthState;
            try
            {
                TextureOverlayView.Draw(graphicsDevice, scene, effect, [view], MaskOverlayDepthState);
            }
            finally
            {
                graphicsDevice.DepthStencilState = previous;
            }
        }

        /// <summary>Releases the refining hatch. Called when refinement ends and when the proposal goes away.</summary>
        private void DisposeRefiningHatch()
        {
            hatchView = null;
            hatchTexture?.Dispose();
            hatchTexture = null;
        }

        /// <summary>
        /// The mask's soft field as an Alpha8 texture, for the stripe shader to clip to. The shader filters it
        /// linearly, so the clip edge is a smooth contour through the field rather than a staircase of texels.
        /// </summary>
        internal static Texture2D? CreateClipTexture(GraphicsDevice graphicsDevice, AutoPolygonizeMaskOverlay overlay)
        {
            if (overlay.MaskData.Length != overlay.Width * overlay.Height)
                return null;

            try
            {
                Texture2D texture = new(graphicsDevice, overlay.Width, overlay.Height, false, SurfaceFormat.Alpha8);
                texture.SetData(overlay.MaskData);
                return texture;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Draws the SAM2 texture with the depth test forced to pass and stencil disabled.
        /// </summary>
        private void DrawMaskOverlay(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            if (maskOverlayView is null)
                return;

            DepthStencilState previous = graphicsDevice.DepthStencilState;
            graphicsDevice.DepthStencilState = MaskOverlayDepthState;
            try
            {
                maskOverlayView.Draw(graphicsDevice, scene, OverlayStyle.Alpha, MaskOverlayDepthState);
            }
            finally
            {
                graphicsDevice.DepthStencilState = previous;
            }
        }

        /// <summary>
        /// Blue foreground circles matching interactive Segment. The request had no background clicks: the other
        /// structures were sent as background shapes, which are not drawn here. Depth is
        /// disabled so the dots sit above annotations. Radius tracks live downsample.
        /// Drawn only when <see cref="Global.AnnotationSettings.AutoPolygonizeOverlayPrompts"/> is on.
        /// </summary>
        private void DrawPromptOverlays(GraphicsDevice graphicsDevice, VikingXNA.Scene scene)
        {
            double radius = Global.AnnotationSettings.SegmentationPointRadius * scene.Camera.Downsample;
            EnsurePromptView(ref foregroundPointsView, ForegroundPrompts, Commands.Segmentation.SegmentationCommand.ForegroundPromptColor, radius);

            DepthStencilState previous = graphicsDevice.DepthStencilState;
            graphicsDevice.DepthStencilState = DepthStencilState.None;
            foregroundPointsView?.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
            graphicsDevice.DepthStencilState = previous;
        }

        private static void EnsurePromptView(
            ref PointSetView? view,
            IReadOnlyList<Geometry.Vector2> points,
            Color color,
            double radius)
        {
            if (points is null || points.Count == 0)
                return;

            if (view is null)
            {
                view = new PointSetView(color, radius)
                {
                    Points = [.. points]
                };
                return;
            }

            if (Math.Abs(view.PointRadius - radius) > 1e-6)
                view.PointRadius = radius;
        }

        /// <summary>
        /// Creates the mask <see cref="Texture2D"/> on the graphics thread. Safe to call more than once.
        /// </summary>
        public void AttachMaskOverlay(GraphicsDevice graphicsDevice)
        {
            DisposeMaskOverlay();
            AutoPolygonizeMaskOverlay? shown = displayMask ?? maskOverlayData;
            if (graphicsDevice is null || shown?.MaskData is null)
                return;

            Color color = ColorForLocation(LocationId).SetAlpha(MaskOverlayAlpha);
            maskTexture = CreateMaskTexture(graphicsDevice, shown, color);
            if (maskTexture is null)
                return;

            maskOverlayView = new TextureOverlayView(maskTexture, shown.WorldBounds, color);
        }

        /// <summary>
        /// Releases the GPU texture. Called when the proposal is removed or overlay preference turns off.
        /// </summary>
        public void DisposeMaskOverlay()
        {
            maskOverlayView = null;
            maskTexture?.Dispose();
            maskTexture = null;
            DisposeRefiningHatch();
            DisposeShimmer();
        }

        /// <summary>
        /// Packs the soft field into a Color texture. Samples on the inside of the iso level
        /// use <paramref name="color"/>; the outside halo stays transparent.
        /// </summary>
        private static Texture2D? CreateMaskTexture(
            GraphicsDevice graphicsDevice,
            AutoPolygonizeMaskOverlay overlay,
            Color color)
        {
            if (overlay.MaskData.Length != overlay.Width * overlay.Height)
                return null;

            try
            {
                Texture2D texture = new(graphicsDevice, overlay.Width, overlay.Height);
                Color[] pixels = new Color[overlay.MaskData.Length];
                for (int i = 0; i < overlay.DisplayData.Length; i++)
                    pixels[i] = overlay.DisplayData[i] >= SegmentationMaskPolygonizer.SoftMaskForeground
                        ? color
                        : Color.Transparent;

                texture.SetData(pixels);
                return texture;
            }
            catch (Exception)
            {
                return null;
            }
        }

        /// <summary>
        /// Builds exterior and hole <see cref="CurveView"/>s using the circle-resize line width
        /// and Catmull-Rom display interpolations so the overlay matches a saved CURVEPOLYGON.
        /// </summary>
        public static IReadOnlyList<CurveView> CreateRingViews(
            Polygon polygon,
            Color color,
            double circleRadius,
            double downsample,
            LineStyle lineStyle = LineStyle.Tubular)
        {
            double lineWidth = AutoPolygonizeSelection.ProposalLineWidth(circleRadius, downsample);
            Color ringColor = color;
            List<CurveView> rings =
            [
                CreateRingView(polygon.ExteriorRing, ringColor, lineWidth, lineStyle)
            ];

            foreach (Geometry.Vector2[] hole in polygon.InteriorRings)
                rings.Add(CreateRingView(hole, ringColor, lineWidth, lineStyle));

            return rings;
        }

        private static CurveView CreateRingView(
            ICollection<Geometry.Vector2> ring,
            Color color,
            double lineWidth,
            LineStyle lineStyle) =>
            new(
                ring,
                color,
                TryToClose: true,
                numInterpolations: Global.NumClosedCurveInterpolationPointsForDisplay,
                lineWidth: lineWidth,
                lineStyle: lineStyle,
                ShowControlPoints: false);

        /// <summary>
        /// Ring color for a location. A cell uses that structure's hue with the ring lightness and alpha. Other locations keep a stable hue from the location id so a refresh does not recolor the ring. Highlighted (cursor over the ring) is lighter and fully opaque.
        /// </summary>
        public static Color ColorForLocation(long locationId, bool highlighted = false)
        {
            float lightness = highlighted ? HighlightLightness : DefaultLightness;
            float alpha = highlighted ? HighlightAlpha : DefaultAlpha;
            LocationObj location = Store.Locations.GetObjectByID(locationId, false);
            if (location?.Parent is { TypeID: 1 } cell)
            {
                return SegmentationDistinctColors.ColorFromHsl(
                    HueOf(cell.Color.ToXNAColor(1f)), RingSaturation, lightness, alpha);
            }

            float hue = (float)((locationId * 0.6180339887) % 1.0);
            return SegmentationDistinctColors.ColorFromHsl(hue, RingSaturation, lightness, alpha);
        }

        /// <summary>
        /// Hue in 0..1 from an RGB color. Autoseg uses this so a cell ring matches <see cref="StructureObj.Color"/> while keeping ring lightness.
        /// </summary>
        private static float HueOf(Color color)
        {
            float r = color.R / 255f;
            float g = color.G / 255f;
            float b = color.B / 255f;
            float max = Math.Max(r, Math.Max(g, b));
            float min = Math.Min(r, Math.Min(g, b));
            float delta = max - min;
            if (delta <= 0f)
                return 0f;

            float hue = max == r
                ? ((g - b) / delta) % 6f
                : max == g
                    ? ((b - r) / delta) + 2f
                    : ((r - g) / delta) + 4f;
            hue /= 6f;
            return hue < 0f ? hue + 1f : hue;
        }
    }
}
