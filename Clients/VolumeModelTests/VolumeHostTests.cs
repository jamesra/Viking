using System.IO;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>Where a volume's images are looked for: the Volume element's path, or the VikingXML's own folder.</summary>
    [TestClass]
    public class VolumeHostTests
    {
        private static Volume Load(string address, string volumeElement) =>
            new(address, Path.GetTempPath(), XDocument.Parse(volumeElement));

        [TestMethod]
        public void WithoutAPathTheImagesAreNextToTheVikingXml()
        {
            Volume volume = Load("https://example.org/data/RC9/Volume.VikingXML", "<Volume Name=\"RC9\"/>");

            Assert.AreEqual("https://example.org/data/RC9", volume.Host);
        }

        [TestMethod]
        public void ThePathAttributeWins()
        {
            Volume volume = Load("https://example.org/data/RC9/Volume.VikingXML", "<Volume Name=\"RC9\" Path=\"https://tiles.example.org/RC9/\"/>");

            Assert.AreEqual("https://tiles.example.org/RC9", volume.Host);
        }

        [DataTestMethod]
        [DataRow("https://x/RC1/SliceToVolume.VikingXML", true)]
        [DataRow("https://x/RC1/volume.xml?v=2", true)]
        [DataRow("https://x/RC1", false)]
        public void DescriptionFilesAreRecognised(string address, bool expected) =>
            Assert.AreEqual(expected, Volume.IsVolumeDescriptionFile(address));
    }
}
