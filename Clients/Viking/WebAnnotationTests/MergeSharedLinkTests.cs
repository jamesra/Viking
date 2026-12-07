using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI;

namespace WebAnnotationTests
{
    /// <summary>Merge Structures names the partners both structures link to, which the server's unique link constraint rejects.</summary>
    [TestClass]
    public class MergeSharedLinkTests
    {
        [TestMethod]
        public void SameDirectionPartnersAreShared()
        {
            // RC1 ribbons 40654 (keep) and 125090 (merge), both source of links to the same postsynapses.
            long[] shared = MergeStructuresForm.SharedLinkPartners(40654, 125090,
                [(40654, 7), (40654, 8), (40654, 9)],
                [(125090, 9), (125090, 8), (125090, 10)]);
            CollectionAssert.AreEqual(new long[] { 8, 9 }, shared);
        }

        [TestMethod]
        public void IncomingLinksAreComparedOnTheirOwnSide()
        {
            long[] shared = MergeStructuresForm.SharedLinkPartners(1, 2, [(5, 1), (1, 6)], [(5, 2), (2, 7), (6, 2)]);
            CollectionAssert.AreEqual(new long[] { 5 }, shared);
        }

        [TestMethod]
        public void ALinkBetweenTheTwoIsNotShared()
        {
            long[] shared = MergeStructuresForm.SharedLinkPartners(1, 2, [(1, 2)], [(1, 2)]);
            Assert.AreEqual(0, shared.Length);
        }
    }
}
