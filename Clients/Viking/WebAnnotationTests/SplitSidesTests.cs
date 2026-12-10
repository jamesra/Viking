using System;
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
        /// reached the kept end and the whole cell got the new ID. The other chain is found so the Split window removes only the
        /// link instead.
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

        /// <summary>
        /// With another chain left, the Split window removes only the link and says so (James, 2026-12-07): both ends, that
        /// the structure was not split, the chain from the kept end with sections, and what to do next.
        /// </summary>
        [TestMethod]
        public void TheLinkRemovedMessageListsAShortChainFromTheKeptEndWithSections()
        {
            // OtherPath gives the split end first: 2, 3, 4, 1.
            Dictionary<long, int> sections = new() { [1] = 50, [2] = 51, [3] = 52, [4] = 51 };
            string text = SplitSides.LinkRemovedMessage(1, 2, [2, 3, 4, 1], sections);

            StringAssert.Contains(text, "The link between locations #1 and #2 was removed, but the structure was not split.");
            StringAssert.Contains(text, "another chain of 4 locations");
            StringAssert.Contains(text,
                string.Join(Environment.NewLine, "  #1 (section 50)", "  #4 (section 51)", "  #3 (section 52)", "  #2 (section 51)"));
            StringAssert.Contains(text, "choose Split structure");
            Assert.IsFalse(text.Contains("more locations"));
        }

        [TestMethod]
        public void ALongChainShowsItsEndsAndHowManyAreLeftOut()
        {
            List<long> path = [];
            for (long id = 100; id < 130; id++)
                path.Add(id);

            string text = SplitSides.LinkRemovedMessage(129, 100, path, new Dictionary<long, int> { [129] = 7 });
            StringAssert.Contains(text, "#129 and #100");
            StringAssert.Contains(text, "another chain of 30 locations");
            StringAssert.Contains(text, string.Join(Environment.NewLine,
                "  #129 (section 7)", "  #128", "  #127", "  #126", "  ... 22 more locations ...", "  #103", "  #102", "  #101", "  #100"));
            Assert.IsFalse(text.Contains("#110"));
        }

        [TestMethod]
        public void TheLinkNotRemovedMessageSaysNothingChanged()
        {
            string text = SplitSides.LinkNotRemovedMessage(1, 2, [2, 3, 1], new Dictionary<long, int>());
            StringAssert.StartsWith(text, "Nothing was changed.");
            StringAssert.Contains(text, "the link between locations #1 and #2 could not be removed");
            StringAssert.Contains(text, string.Join(Environment.NewLine, "  #1", "  #3", "  #2"));
        }

        /// <summary>The server's "connected to the entire keep cell" refusal is reworded (q001402); other failures are not.</summary>
        [TestMethod]
        public void ServerStillConnectedRefusalIsReworded()
        {
            // The stored procedure's text, double space included, as the WCF fault carries it, wrapped by the caller.
            Exception fault = new System.ServiceModel.FaultException(
                "The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again");
            string? text = SplitSides.ServerRefusalMessage(10, 20, new InvalidOperationException("wrapper", fault));

            Assert.IsNotNull(text);
            StringAssert.StartsWith(text, "Nothing was changed.");
            StringAssert.Contains(text, "#10 and #20 are still joined by another chain");
            Assert.IsNull(SplitSides.ServerRefusalMessage(10, 20, new TimeoutException("The server did not answer")));
        }
    }
}
