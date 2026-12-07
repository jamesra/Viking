using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>A .stos the volume root does not serve is looked up in its group's folder beside the group's zip.</summary>
    [TestClass]
    public class GroupFolderStosUriTests
    {
        [TestMethod]
        public void GroupFolderIsBesideTheZip()
        {
            var uri = Volume.GroupFolderStosUri("https://host/RC1", "TEM/SliceToVolume1.zip", "SliceToVolume1", "0003-0002_grid_16.stos");
            Assert.AreEqual("https://host/RC1/TEM/SliceToVolume1/0003-0002_grid_16.stos", uri!.ToString());
        }

        [TestMethod]
        public void ZipAtTheRootGivesAGroupFolderAtTheRoot()
        {
            var uri = Volume.GroupFolderStosUri("https://host/RC1", "G.zip", "G", "a.stos");
            Assert.AreEqual("https://host/RC1/G/a.stos", uri!.ToString());
        }

        [TestMethod]
        public void NoZipOrAPathInTheNameGivesNothing()
        {
            Assert.IsNull(Volume.GroupFolderStosUri("https://host/RC1", null, "G", "a.stos"));
            Assert.IsNull(Volume.GroupFolderStosUri("https://host/RC1", "TEM/G.zip", "G", "TEM/G/a.stos"));
        }
    }
}
