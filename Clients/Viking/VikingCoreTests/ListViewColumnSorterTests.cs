using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;

namespace VikingCoreTests
{
    /// <summary>List columns sort names with IDs numerically (Docs RC, 2026-12-06).</summary>
    [TestClass]
    public class ListViewColumnSorterTests
    {
        [DataTestMethod]
        [DataRow("Cell 9", "Cell 10")]
        [DataRow("9", "10")]
        [DataRow("C 143", "C 1467207")]
        [DataRow("abc", "abd")]
        [DataRow("Cell 7", "Cell 07a")]
        public void NaturalCompare_SortsDigitRunsAsNumbers(string smaller, string larger)
        {
            Assert.IsTrue(ListViewColumnSorter.NaturalCompare(smaller, larger) < 0);
            Assert.IsTrue(ListViewColumnSorter.NaturalCompare(larger, smaller) > 0);
        }

        [TestMethod]
        public void NaturalCompare_Equal() => Assert.AreEqual(0, ListViewColumnSorter.NaturalCompare("Cell 12", "Cell 12"));
    }
}
