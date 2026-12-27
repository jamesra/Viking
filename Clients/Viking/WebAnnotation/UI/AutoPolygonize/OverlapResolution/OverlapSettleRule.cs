#nullable enable

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// The numbers of the overlap settling rule James approved on 2026-12-27 (review batch overlap-settling-2026-12-23a,
    /// q002354-q002373, all approved). The rule and its measurements come from the prototype
    /// <c>VikingSlackUsersAI\Automatic Improvement Reports\Client\overlap-settling-prototype\settle_overlaps.py</c>, whose
    /// ablation (<c>abl\README.md</c>) scored each stage on the 28 borders James traced or approved (mean / p90 distance from
    /// his border, px). The prototype ran at downsample 1, where a grid pixel is a section pixel; here every length is in grid
    /// pixels of the tiles the runs use and is multiplied by their downsample.
    /// </summary>
    internal static class OverlapSettleRule
    {
        /// <summary>
        /// Grid pixels per SAM2 logit sample: the server returns one logit per 4×4 grid pixels (SAM2's 256² mask for a 1024²
        /// tile).
        /// </summary>
        public const int LogitPixels = 4;

        /// <summary>
        /// A seed is its cell's own area (not the other cell's) more than this far from the overlap (q002312, "I think we want
        /// larger seed areas"). Two logit samples: one so the lattice-rounded seed edge stays off the overlap, one for the reach of
        /// the logit smoothing. Measured: 4 px 4.17 / 7.94, 8 px 4.09 / 7.71, 12 px 4.75 / 8.76, 16 px 4.76 / 8.60.
        /// </summary>
        public const double SeedMarginPixels = 2 * LogitPixels;

        /// <summary>The server's smallest island, grid pixels squared: smaller seed components are dropped.</summary>
        public const double MinIslandPixels = 16;

        /// <summary>
        /// Outlines this close beside the overlap count as overlap before padding (James, 2026-12-16, q001999: "Count outlines
        /// within 8 px of each other as overlap"). Switched off, the reviewed borders scored 7.17 / 18.06 instead of 4.09 / 7.71.
        /// </summary>
        public const double NearTouchPixels = 8;

        /// <summary>
        /// Grid pixels the crop reaches past the padded overlap on every side. PROVISIONAL: the prototype's brief chose 64 px;
        /// it must stay above <see cref="BlendOutPixels"/> so the fade ends inside the crop.
        /// </summary>
        public const double CropPaddingPixels = 64;

        /// <summary>
        /// Where both runs claim a pixel and their probabilities differ by less than this, the older outline (the existing
        /// neighbour B) keeps it: a near tie is no evidence to move an existing border (q002312 review). Measured: off 4.09 /
        /// 7.71, 0.1 3.90 / 7.30, 0.2 3.92 / 7.30, 0.3 3.95 / 7.37, 0.5 and 1.0 3.98 / 7.42; 0.1-0.3 agree within 0.05 px.
        /// </summary>
        public const double TieToOlder = 0.2;

        /// <summary>
        /// Not settled when neither run returned anything over more than this share of the overlap: the outlines would only be
        /// cut along each other's old outline (q002289). PROVISIONAL: the half has no measurement yet.
        /// </summary>
        public const double UnseenMax = 0.5;

        /// <summary>Within this distance of the reassigned area the segmentation decides each outline. PROVISIONAL.</summary>
        public const double BlendInPixels = 8;

        /// <summary>
        /// From this distance of the reassigned area the old outline stands; between it and <see cref="BlendInPixels"/> the
        /// change fades out (smoothstep). PROVISIONAL.
        /// </summary>
        public const double BlendOutPixels = 40;

        /// <summary>Near the overlap each cell stays at least this far back from the other. PROVISIONAL.</summary>
        public const double MinSeparationPixels = 0.5;

        /// <summary>Sample spacing along an outline for the normal-graph rebuild.</summary>
        public const double GraphStepPixels = 0.5;

        /// <summary>
        /// Gaussian sigma, along the outline, of the reference curve and of the offsets. Switched off together with the slope
        /// limit the review deleted, the 40 pairs had 24 switchbacks and 7 hairpins instead of 6 and 0. PROVISIONAL value.
        /// </summary>
        public const double GraphSmoothPixels = 3;

        /// <summary>Normal-graph passes at most; each stops at the current medial axis. PROVISIONAL.</summary>
        public const int GraphPasses = 6;

        /// <summary>A point on a normal counts as the sample's own while its distance to the outline is at least |s| minus this.</summary>
        public const double GraphTolerancePixels = 0.5;

        /// <summary>Step along each normal when the rebuild looks for the target edge.</summary>
        public const double RayStepPixels = 0.25;

        /// <summary>
        /// Signed distances are exact up to this and capped beyond it: the rays reach <see cref="BlendOutPixels"/> each way from
        /// an outline that may itself have moved, plus a margin of two logit samples.
        /// </summary>
        public const double SignedReachPixels = (2 * BlendOutPixels) + (2 * LogitPixels);

        /// <summary>
        /// The moved stretch of a rebuilt outline is thinned with this Douglas-Peucker tolerance before it is saved: half the
        /// rebuild's own <see cref="GraphTolerancePixels"/>, so the saved outline stays within the rebuild's precision.
        /// </summary>
        public const double SaveSimplifyPixels = GraphTolerancePixels / 2;

        /// <summary>A cell losing more than this share of its area near the overlap is reported, not refused (James, 2026-12-11).</summary>
        public const double ReportLossFraction = 0.5;

        /// <summary>The largest overlap parts of a pair settled; the rest keep the trim. PROVISIONAL (prototype's limit).</summary>
        public const int MaxParts = 6;
    }
}
