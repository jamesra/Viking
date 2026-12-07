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
    }
}
