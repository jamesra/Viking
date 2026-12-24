using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Text;

namespace HamrTests
{
    /// <summary>Which published correction belongs to a volume's stored positions.</summary>
    [TestClass]
    public class CorrectionGroupsTests
    {
        static string Default(string xml) => CorrectionGroups.DefaultStosGroup(new MemoryStream(Encoding.UTF8.GetBytes(xml)));

        [DataTestMethod]
        [DataRow("<Volume defaultstosgroup='b'><StosGroup Name='a'/></Volume>", "b", DisplayName = "The named default wins")]
        [DataRow("<Volume><StosGroup Name='a'/><StosGroup Name='b'/></Volume>", "a", DisplayName = "Else the first group")]
        [DataRow("<Volume><stos GroupName='grid16'/><StosGroup Name='a'/></Volume>", "grid16", DisplayName = "A stos outside a group counts")]
        [DataRow("<Volume><Section Name='x'/></Volume>", null, DisplayName = "None listed")]
        public void TheVolumeFileNamesItsGroup(string xml, string expected) => Assert.AreEqual(expected, Default(xml));

        [TestMethod]
        public void AGroupTheVolumeDoesNotUseIsNeverPicked()
        {
            CorrectionGroup[] groups = [new("grid16", 342), new("SliceToVolume1", 338)];
            Assert.AreEqual("grid16", CorrectionGroups.Choose(groups, "Grid16").Default.Name);
            Assert.IsNull(CorrectionGroups.Choose(groups, "other").Default);
        }
    }
}
