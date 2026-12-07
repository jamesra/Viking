using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotationModel;

namespace WebAnnotationTests
{
    /// <summary>The WCF client reads unreadable Tags (SQL xml fragments, malformed XML) as no tags instead of throwing.</summary>
    [TestClass]
    public class ObjAttributeUnreadableTagsTests
    {
        [TestMethod]
        public void FragmentWithTwoRootsReadsAsNoTags() =>
            Assert.AreEqual(0, ObjAttribute.Parse("<Structure/><Structure/>", "location", 1).Count);

        [TestMethod]
        public void MalformedXmlReadsAsNoTags() =>
            Assert.AreEqual(0, ObjAttribute.Parse("<Structure><Attrib Name=\"a\"></Structure>", "location", 2).Count);

        [TestMethod]
        public void SemicolonReadsAsNoTags() =>
            Assert.AreEqual(0, ObjAttribute.Parse(";", "location", 591402).Count);

        [TestMethod]
        public void ValidTagsStillRead()
        {
            var tags = ObjAttribute.Parse("<Structure><Attrib Name=\"Done\"/><Attrib Value=\"x\"/></Structure>");
            Assert.AreEqual(1, tags.Count);
            Assert.AreEqual("Done", tags[0].Name);
        }
    }
}
