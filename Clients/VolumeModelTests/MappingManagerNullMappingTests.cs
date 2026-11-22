#nullable enable
using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// <see cref="MappingManager.GetMapping"/> returns null when the requested section number is not in the
    /// volume — a real scenario for a multi-channel volume (e.g., ABOVE channel on the first section or BELOW
    /// channel on the last). This is the precondition that made the null guard added to
    /// <c>SectionViewerControl.SceneHasTextures</c> necessary: without it, calling <c>Mapping.Initialize</c>
    /// on the null result threw <see cref="System.NullReferenceException"/>.
    /// <para>
    /// <c>SceneHasTextures</c> itself cannot be tested directly — it requires a live MonoGame
    /// <c>SectionViewerControl</c> with a loaded volume — so this test documents the precondition at the
    /// nearest feasible layer.
    /// </para>
    /// </summary>
    [TestClass]
    public class MappingManagerNullMappingTests
    {
        /// <summary>
        /// Returns an uninitialized instance of <typeparamref name="T"/>, bypassing its constructor and all
        /// field initializers. Uses <c>RuntimeHelpers.GetUninitializedObject</c> on .NET 5+ and the now-obsolete
        /// <c>FormatterServices.GetUninitializedObject</c> on .NET Framework, matching the pattern used by
        /// <see cref="TilesToSectionMappingLoadTests"/>.
        /// </summary>
        private static T Uninitialized<T>() where T : class
        {
#if NETFRAMEWORK
            return (T)System.Runtime.Serialization.FormatterServices.GetUninitializedObject(typeof(T));
#else
            return (T)System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(T));
#endif
        }

        /// <summary>
        /// Creates a minimal <see cref="Volume"/> whose <see cref="Volume.Sections"/> dictionary contains only
        /// the given section numbers. Using <see cref="Uninitialized{T}"/> bypasses the constructor (which
        /// requires a loaded volume XML), and <see cref="Volume.Sections"/> is a public field whose initializer
        /// runs only when the constructor does, so it must be assigned here.
        /// </summary>
        private static Volume MinimalVolumeWithSections(params int[] sectionNumbers)
        {
            Volume volume = Uninitialized<Volume>();
            volume.Sections = new SortedList<int, Section>();
            foreach (int number in sectionNumbers)
            {
                // Section.Number is set from the XML element; use Uninitialized so the fake section's
                // Number field defaults to 0 — only the dictionary key matters here.
                Section section = Uninitialized<Section>();
                volume.Sections.Add(number, section);
            }

            return volume;
        }

        /// <summary>
        /// A section not in the volume has no tile mapping.
        /// <c>SceneHasTextures</c> encounters this when a channel (ABOVE, BELOW, or a fixed-number channel)
        /// has no section at the current Z level; without the null guard it would call
        /// <c>Initialize</c> on null and throw <see cref="System.NullReferenceException"/>.
        /// </summary>
        [TestMethod]
        public void GetMapping_SectionAbsentFromVolume_ReturnsNull()
        {
            Volume volume = MinimalVolumeWithSections(1, 2, 3);
            MappingManager manager = new(volume);

            MappingBase? result = manager.GetMapping("WarpedVikingTransform", 999, "TEM", "identity");

            Assert.IsNull(result,
                "GetMapping must return null for a section number not in the volume; " +
                "SceneHasTextures guards this null before calling Initialize.");
        }

        /// <summary>
        /// A volume with no sections at all returns null for every section number.
        /// This covers the degenerate case of an empty volume, also reached by the first
        /// Z level of a channel whose first section is higher than the displayed Z.
        /// </summary>
        [TestMethod]
        public void GetMapping_EmptyVolume_ReturnsNull()
        {
            Volume volume = MinimalVolumeWithSections();
            MappingManager manager = new(volume);

            Assert.IsNull(manager.GetMapping("WarpedVikingTransform", 1, "TEM", "identity"));
        }
    }
}
