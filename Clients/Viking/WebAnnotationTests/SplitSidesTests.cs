using System.Collections.Generic;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI;

namespace WebAnnotationTests
{
    /// <summary>The Split window keeps the end of the link with more locations (q000967).</summary>
    [TestClass]
    public class SplitSidesTests
    {
        private static Dictionary<long, IEnumerable<long>> Graph(params (long, long)[] edges)
        {
            Dictionary<long, List<long>> g = [];
            foreach ((long x, long y) in edges)
            {
                if (!g.ContainsKey(x)) g[x] = [];
                if (!g.ContainsKey(y)) g[y] = [];
                g[x].Add(y);
                g[y].Add(x);
            }

            Dictionary<long, IEnumerable<long>> result = [];
            foreach (var kv in g)
                result[kv.Key] = kv.Value;
            return result;
        }

        [TestMethod]
        public void TheLowerIdOnTheBigSideIsKept()
        {
            // 1 is linked to 2..5; the link 1-9 leads to a lone location 9.
            var g = Graph((1, 2), (2, 3), (3, 4), (4, 5), (1, 9));
            Assert.AreEqual((1L, 9L), SplitSides.Choose(1, 9, g));
        }

        [TestMethod]
        public void TheHigherIdOnTheBigSideIsKept()
        {
            var g = Graph((1, 9), (9, 10), (10, 11));
            Assert.AreEqual((9L, 1L), SplitSides.Choose(1, 9, g));
        }

        [TestMethod]
        public void ATieOrALoopKeepsTheOldDefault()
        {
            Assert.AreEqual((2L, 1L), SplitSides.Choose(1, 2, Graph((1, 2))));
            Assert.AreEqual((2L, 1L), SplitSides.Choose(1, 2, Graph((1, 2), (2, 3), (3, 1), (1, 4), (4, 5))));
        }

        [TestMethod]
        public void AnUnknownEndKeepsTheOldDefault() =>
            Assert.AreEqual((2L, 1L), SplitSides.Choose(1, 2, Graph((1, 3))));

        /// <summary>
        /// A link that is the only connection has no other path, so the split may go ahead (#ai-requests 1796673431.594789).
        /// </summary>
        [TestMethod]
        public void ABridgeLinkHasNoOtherPath()
        {
            var g = Graph((1, 2), (2, 3), (3, 4), (2, 9), (9, 10));
            Assert.IsNull(SplitSides.OtherPath(2, 9, g));
        }

        /// <summary>
        /// Regression (#ai-requests 1796673431.594789): with a loop through the link, the server's walk from the split end
        /// reached the kept end and the whole cell got the new ID. The other chain is found so the split can be refused.
        /// </summary>
        [TestMethod]
        public void ALoopThroughTheLinkGivesTheOtherChain()
        {
            // 1-2-3-4-1 is a loop; 4-5 hangs off it.
            var g = Graph((1, 2), (2, 3), (3, 4), (4, 1), (4, 5));
            CollectionAssert.AreEqual(new long[] { 2, 3, 4, 1 }, new List<long>(SplitSides.OtherPath(1, 2, g)!));
        }

        [TestMethod]
        public void AnUnknownEndHasNoOtherPath() =>
            Assert.IsNull(SplitSides.OtherPath(1, 2, Graph((1, 3))));

        [TestMethod]
        public void TheRefusalNamesBothLocationsAndShortensALongChain()
        {
            List<long> path = [];
            for (long id = 100; id < 130; id++)
                path.Add(id);

            string text = SplitStructuresForm.StillConnectedMessage(129, 100, path);
            StringAssert.Contains(text, "#129 and #100");
            StringAssert.Contains(text, "#100 - #101");
            StringAssert.Contains(text, " - ... - ");
            StringAssert.Contains(text, "#128 - #129");
            Assert.IsFalse(text.Contains("#110"));
        }
    }
}
