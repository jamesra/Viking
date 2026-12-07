using AnnotationVizLib;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;

namespace AnnotationVizLibTests
{
    /// <summary>
    /// Tags come from a SQL xml column, which also stores text and fragments. Unreadable tags read as no tags, so one
    /// bad row (RC1 location 591402 holds ";") cannot fail a Morphology, TLP or network export.
    /// </summary>
    [TestClass]
    public class ObjAttributeParseTests
    {
        [DataTestMethod]
        [DataRow(";")]
        [DataRow(";;  ;")]
        [DataRow("")]
        [DataRow("<Attrib Name=\"A\"/><Attrib Name=\"B\"/>")]  // fragment: two roots
        [DataRow("<Structure><Attrib Name=\"A\"></Structure>")]  // not well formed
        public void UnreadableOrEmptyTags_AreNoTags(string tags)
        {
            List<ObjAttribute> parsed = ObjAttribute.Parse(tags, "location", 591402);
            Assert.AreEqual(0, parsed.Count);
            Assert.AreEqual("", ObjAttribute.AttributesToString(tags, "location", 591402));
        }

        [TestMethod]
        public void AttribWithoutName_IsSkipped()
        {
            List<ObjAttribute> parsed = ObjAttribute.Parse("<Structure><Attrib Value=\"x\"/><Attrib Name=\"Untraceable\"/></Structure>");
            Assert.AreEqual(1, parsed.Count);
            Assert.AreEqual("Untraceable", parsed[0].Name);
        }

        [TestMethod]
        public void DuplicateNames_KeepTheFirstValue()
        {
            Dictionary<string, string> dict = ObjAttribute.ToDictionary(
                ObjAttribute.Parse("<Structure><Attrib Name=\"A\" Value=\"1\"/><Attrib Name=\"A\" Value=\"2\"/></Structure>"));
            Assert.AreEqual(1, dict.Count);
            Assert.IsTrue(dict.ContainsKey("A"));
        }

        [TestMethod]
        public void ValidTags_StillParse()
        {
            List<ObjAttribute> parsed = ObjAttribute.Parse("<Structure><Attrib Name=\"Varicosity Cap\"/><Attrib Name=\"K\" Value=\"v\"/></Structure>");
            Assert.AreEqual(2, parsed.Count);
            CollectionAssert.AreEquivalent(new[] { "K", "Varicosity Cap" }, new[] { parsed[0].Name, parsed[1].Name });
        }
    }
}
