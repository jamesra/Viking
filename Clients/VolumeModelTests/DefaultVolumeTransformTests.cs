using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>The default volume transform does not depend on which .stos loads first (Docs RC, 2026-12-06).</summary>
    [TestClass]
    public class DefaultVolumeTransformTests
    {
        private static readonly List<string> Loaded = ["None", "SliceToVolumeLinear1", "SliceToVolume1"];

        [TestMethod]
        public void DefaultStosGroupWins() =>
            Assert.AreEqual("SliceToVolumeLinear1", Volume.ChooseDefaultVolumeTransform("SliceToVolumeLinear1",
                ["SliceToVolume1", "SliceToVolumeLinear1"], Loaded, "SliceToVolume1"));

        [TestMethod]
        public void WithoutDefaultStosGroup_FirstGroupInFileOrder() =>
            Assert.AreEqual("SliceToVolume1", Volume.ChooseDefaultVolumeTransform(null,
                ["SliceToVolume1", "SliceToVolumeLinear1"], Loaded, "SliceToVolumeLinear1"));

        [TestMethod]
        public void UnloadedDefaultStosGroup_FallsBackToFileOrder() =>
            Assert.AreEqual("SliceToVolume1", Volume.ChooseDefaultVolumeTransform("Missing",
                ["Gone", "SliceToVolume1"], Loaded, "SliceToVolumeLinear1"));

        [TestMethod]
        public void NoStosGroups_KeepsFallback() =>
            Assert.AreEqual("Grid 1", Volume.ChooseDefaultVolumeTransform(null, [], new List<string> { "None", "Grid 1" }, "Grid 1"));
    }
}
