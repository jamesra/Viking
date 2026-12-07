using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// Every segmentation request carries a non-zero id, so the server's log line joins to <c>viking-seg-diag.log</c>.
    /// </summary>
    [TestClass]
    public class SegmentationRequestIdTests
    {
        [TestMethod]
        public void NoIdGivenGetsTheNextNonZeroId()
        {
            ulong first = SegmentationViewportSession.RequestIdOrNext(0);
            ulong second = SegmentationViewportSession.RequestIdOrNext(0);

            Assert.AreNotEqual(0UL, first);
            Assert.IsTrue(second > first);
        }

        [TestMethod]
        public void CallersIdIsKept()
        {
            Assert.AreEqual(42UL, SegmentationViewportSession.RequestIdOrNext(42));
        }
    }
}
