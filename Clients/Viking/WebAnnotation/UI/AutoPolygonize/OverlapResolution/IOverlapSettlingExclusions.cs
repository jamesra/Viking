#nullable enable

namespace WebAnnotation.UI.AutoPolygonize.OverlapResolution
{
    /// <summary>
    /// Neighbours an overlap is never settled against: the edit keeps today's geometric trim instead (review q001393).
    /// </summary>
    internal interface IOverlapSettlingExclusions
    {
        /// <summary>True when neighbour location <paramref name="locationId"/> of structure <paramref name="structureId"/> must not give way.</summary>
        bool IsExcluded(long locationId, long structureId);
    }

    /// <summary>
    /// The exclusions in force: a locked structure (<see cref="StructureLockPolicy.IsLocked"/>, the structure or an ancestor has
    /// a <c>Lock</c> tag) and a location in the gold-standard list for segmentation training.
    /// </summary>
    /// <remarks>
    /// The gold-standard sets are kept by the annotation gallery (Sam2Trainer <c>annotation-gallery/gold</c>), as location ids in
    /// folders under the gallery host's <c>GALLERY_GOLD_ROOT</c>; neither the annotation database nor any service the client
    /// talks to holds them, so <see cref="IsGoldStandard"/> answers false until such a list is published to the client.
    /// </remarks>
    internal sealed class OverlapSettlingExclusions : IOverlapSettlingExclusions
    {
        public bool IsExcluded(long locationId, long structureId) => StructureLockPolicy.IsLocked(structureId) || IsGoldStandard(locationId);

        /// <summary>True when <paramref name="locationId"/> is in a gold-standard set. Not reachable from the client yet: always false.</summary>
        public static bool IsGoldStandard(long locationId) => false;
    }
}
