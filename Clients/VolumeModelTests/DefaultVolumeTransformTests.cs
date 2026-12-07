using System.Collections.Generic;
using System.Xml.Linq;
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

        /// <summary>
        /// RPC3's shape: bare &lt;stos&gt; elements (no &lt;StosGroup&gt;) of SliceToVolumeLinear1 come first in the file, then
        /// SliceToVolume1. The first group in file order wins, whichever .stos finished loading first (the fallback).
        /// </summary>
        [TestMethod]
        public void BareStos_FirstGroupInFileOrder()
        {
            XElement[] bare =
            [
                XElement.Parse("<stos GroupName=\"SliceToVolumeLinear1\" controlSection=\"450\" mappedSection=\"2\" pixelspacing=\"1\" type=\"Grid\"/>"),
                XElement.Parse("<stos GroupName=\"SliceToVolume1\" controlSection=\"450\" mappedSection=\"2\" pixelspacing=\"1\" type=\"Grid\"/>"),
                XElement.Parse("<stos GroupName=\"SliceToVolumeLinear1\" controlSection=\"450\" mappedSection=\"3\" pixelspacing=\"1\" type=\"Grid\"/>"),
            ];
            List<string> order = [];
            foreach (XElement e in bare)
            {
                string group = Volume.BareStosGroupName(e);
                if (!order.Contains(group))
                    order.Add(group);
            }

            CollectionAssert.AreEqual(new[] { "SliceToVolumeLinear1", "SliceToVolume1" }, order);
            Assert.AreEqual("SliceToVolumeLinear1", Volume.ChooseDefaultVolumeTransform(null, order, Loaded, "SliceToVolume1"));
        }

        [TestMethod]
        public void BareStos_WithoutGroupName_IsTypeAndSpacing() =>
            Assert.AreEqual("Grid 16", Volume.BareStosGroupName(XElement.Parse("<stos type=\"Grid\" pixelSpacing=\"16\"/>")));

        [TestMethod]
        public void NoStosGroups_KeepsFallback() =>
            Assert.AreEqual("Grid 1", Volume.ChooseDefaultVolumeTransform(null, [], new List<string> { "None", "Grid 1" }, "Grid 1"));
    }
}
