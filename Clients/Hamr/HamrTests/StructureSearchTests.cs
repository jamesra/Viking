using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;

namespace HamrTests
{
    /// <summary>What a person can type to say which structures to mesh.</summary>
    [TestClass]
    public class StructureSearchTests
    {
        static readonly LabelledStructure[] Volume =
        [
            new(1, "CBb3", "Cell"), new(2, "CBb3n", "Cell"), new(3, "CBb4", "Cell"), new(4, "GC ON", "Cell"),
            new(5, "gc on", "Cell"), new(6, "yAC ON+OFF", "Cell"), new(7, "49080", "Cell")
        ];

        static ulong[] Found(string text) => [.. StructureSearch.Parse(text).Match(Volume).Select(s => s.ID).Order()];

        [DataTestMethod]
        [DataRow("180 5-7", new ulong[] { 180, 5, 6, 7 })]
        [DataRow("180, 181;182\n183", new ulong[] { 180, 181, 182, 183 })]
        [DataRow("5 - 7", new ulong[] { 5, 6, 7 })]
        [DataRow("5\u20137", new ulong[] { 5, 6, 7 })]
        [DataRow("180-181 184", new ulong[] { 180, 181, 184 })]
        public void NumbersAndRangesNeedNoLabels(string text, ulong[] ids)
        {
            StructureSearch search = StructureSearch.Parse(text);
            CollectionAssert.AreEqual(ids, search.IDs);
            Assert.IsFalse(search.HasLabels);
        }

        [DataTestMethod]
        [DataRow("cbb3", new ulong[] { 1, 2 }, DisplayName = "Text is found anywhere in a label, ignoring case")]
        [DataRow("GC ON", new ulong[] { 4, 5 }, DisplayName = "A label keeps its spaces")]
        [DataRow("ON+OFF", new ulong[] { 6 }, DisplayName = "Signs are ordinary characters")]
        [DataRow("CBb?", new ulong[] { 1, 3 }, DisplayName = "Wildcards fit the whole label")]
        [DataRow("CB*n", new ulong[] { 2 }, DisplayName = "A star is any number of characters")]
        [DataRow("\"CBb3\"", new ulong[] { 1 }, DisplayName = "Quotes ask for the exact label")]
        [DataRow("\"49080\"", new ulong[] { 7 }, DisplayName = "Quotes make a number a label")]
        [DataRow("/^cbb[34]$/", new ulong[] { 1, 3 }, DisplayName = "A regular expression")]
        [DataRow("/^CBb3n{0,1}$/, GC", new ulong[] { 1, 2, 4, 5 }, DisplayName = "A comma inside an expression does not end it")]
        public void LabelsAreFound(string text, ulong[] ids) => CollectionAssert.AreEqual(ids, Found(text));

        [TestMethod]
        public void IDsAndLabelsMix()
        {
            StructureSearch search = StructureSearch.Parse("180 181, CBb4, 9");
            CollectionAssert.AreEqual(new ulong[] { 180, 181, 9 }, search.IDs);
            CollectionAssert.AreEqual(new[] { "CBb4" }, search.LabelTexts.ToArray());
        }

        [TestMethod]
        public void SearchesThatFindNothingAreNamed() =>
            CollectionAssert.AreEqual(new[] { "rod", "x*" }, StructureSearch.Parse("CBb, rod, x*").Unmatched(Volume));

        [TestMethod]
        public void ABrokenExpressionIsNamed() =>
            StringAssert.StartsWith(Assert.ThrowsException<ArgumentException>(() => StructureSearch.Parse("/CBb[/")).Message, "/CBb[/ is not a regular expression");

        [TestMethod]
        public void EmptyTextAsksForNothing()
        {
            StructureSearch search = StructureSearch.Parse(" , ");
            Assert.IsFalse(search.HasLabels || search.IDs.Count > 0);
        }
    }
}
