using Geometry;
using Geometry.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Reflection;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// In a chained transform group (RC1, RC2: <c>0003-0002_grid_16.stos</c>) a section reaches the volume only through its
    /// neighbour's transform. When the neighbour's .stos fails to load, every section registered through it has no volume
    /// basis either: <see cref="Volume.CreateVolumeTransforms"/> must flag them <see cref="Volume.StosLoadFailed"/> like the
    /// failed section, so saves and Update Volume Positions refuse them instead of writing a cache in the failed section's space.
    /// </summary>
    [TestClass]
    public class StosChainFailureTests
    {
        private const string Group = "Grid";

        /// <summary>A .stos mapping <paramref name="mapped"/> onto <paramref name="control"/>; its points do not matter here.</summary>
        private static MeshTransform Stos(int control, int mapped) =>
            new([
                    new MappingVector2(new Vector2(0, 0), new Vector2(0, 0)),
                    new MappingVector2(new Vector2(1000, 0), new Vector2(1000, 0)),
                    new MappingVector2(new Vector2(0, 1000), new Vector2(0, 1000)),
                    new MappingVector2(new Vector2(1000, 1000), new Vector2(1000, 1000)),
                ],
                new StosTransformInfo(control, mapped));

        private static T Uninitialized<T>() =>
#if NET
            (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
#else
            (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
#endif

        /// <summary>
        /// Sections 1 (A, the reference), 2 (B), 3 (C) and 4 (D) with C and D registered to B, and 5 (E) registered to A.
        /// B's .stos (2 onto 1) did not load, so the group has entries for C, D and E only.
        /// </summary>
        private static Volume ChainWithMissingB()
        {
            Volume volume = NewVolume(new() { [3] = Stos(2, 3), [4] = Stos(2, 4), [5] = Stos(1, 5) });
            volume.RecordStosLoadFailure(Group, 2);
            return volume;
        }

        /// <summary>A volume of sections 1 to 5 whose only transform group holds <paramref name="stos"/>.</summary>
        private static Volume NewVolume(SortedList<int, ITransform> stos)
        {
            Volume volume = Uninitialized<Volume>();
            // The constructor is skipped; give the volume the map CreateVolumeTransforms fills.
            typeof(Volume).GetField("SectionToReferenceSectionBelow", BindingFlags.NonPublic | BindingFlags.Instance)!
                          .SetValue(volume, new Dictionary<int, int>());
            volume.Sections = [];
            for (int section = 1; section <= 5; section++)
                volume.Sections.Add(section, Uninitialized<Section>());

            volume.Transforms = new SortedList<string, SortedList<int, ITransform>> { [Group] = stos };
            return volume;
        }

        [TestMethod]
        public void SectionsRegisteredThroughAFailedStosAreFlaggedLikeIt()
        {
            Volume volume = ChainWithMissingB();
            ITransform rawC = volume.Transforms[Group][3];

            volume.CreateVolumeTransforms(null);

            Assert.IsTrue(volume.StosLoadFailed(Group, 2), "B, whose .stos failed");
            Assert.IsTrue(volume.StosLoadFailed(Group, 3), "C maps only onto B: no volume basis");
            Assert.IsTrue(volume.StosLoadFailed(Group, 4), "D, also registered to B");
            Assert.IsFalse(volume.StosLoadFailed(Group, 1), "A, the reference section, is not affected");
            Assert.IsFalse(volume.StosLoadFailed(Group, 5), "E registers to A, not through B");
            Assert.IsFalse(volume.StosLoadFailed("Rigid", 3), "only the group with the failure");
            CollectionAssert.AreEqual(new[] { 2, 3, 4 }, (System.Collections.ICollection)volume.StosLoadFailedSectionNumbers,
                "the sections the Transforms Missing warning lists");
            Assert.AreSame(rawC, volume.Transforms[Group][3],
                "C keeps its transform onto B for drawing (B is drawn by identity); the flag is what keeps it out of the cache");
        }

        [TestMethod]
        public void ARootWhoseStosDidNotFailFlagsNothing()
        {
            // Section 2 is a root here too (a volume registered in parts), but nothing failed to load.
            Volume volume = NewVolume(new() { [3] = Stos(2, 3), [5] = Stos(1, 5) });

            volume.CreateVolumeTransforms(null);

            Assert.AreEqual(0, volume.StosLoadFailedSectionNumbers.Count);
        }
    }
}
