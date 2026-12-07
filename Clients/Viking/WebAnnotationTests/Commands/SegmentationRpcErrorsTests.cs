using Grpc.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotationTests.Commands
{
    [TestClass]
    public class SegmentationRpcErrorsTests
    {
        private static RpcException Failure(StatusCode code, string detail = "")
            => new(new Status(code, detail));

        [TestMethod]
        public void DeadlineExceededSaysTheServerTimedOutAndKeepsItsDetail()
        {
            string? text = SegmentationRpcErrors.Describe(
                Failure(StatusCode.DeadlineExceeded, "No TilesAnswer within 60s of TilesNeeded."));

            Assert.IsNotNull(text);
            StringAssert.Contains(text, "timed out");
            StringAssert.Contains(text, "try again");
            StringAssert.Contains(text, "No TilesAnswer within 60s");
        }

        [TestMethod]
        public void ResourceExhaustedSaysTheServerIsBusyOrOverALimit()
        {
            string? text = SegmentationRpcErrors.Describe(
                Failure(StatusCode.ResourceExhausted, "Request has 70 tiles; the server accepts at most 64 (SEGMENTATION_MAX_TILES)."));

            Assert.IsNotNull(text);
            StringAssert.Contains(text, "busy");
            StringAssert.Contains(text, "SEGMENTATION_MAX_TILES");
        }

        [TestMethod]
        public void AMissingDetailLeavesNoEmptyParentheses()
        {
            string? text = SegmentationRpcErrors.Describe(Failure(StatusCode.ResourceExhausted));

            Assert.IsNotNull(text);
            Assert.IsFalse(text.Contains("()"));
        }

        [TestMethod]
        public void UnavailableNamesTheServiceAndTheProxyRoute()
        {
            string? text = SegmentationRpcErrors.Describe(
                Failure(StatusCode.Unavailable, "failed to connect to all addresses"), "https://seg-rc1.example.org:8443/");

            Assert.AreEqual(
                "the segmentation service seg-rc1.example.org:8443 didn't answer; ask the operator to check the proxy route for seg-rc1.example.org:8443",
                text);
        }

        /// <summary>A name that doesn't resolve points at DNS, not the proxy route (Docs RC).</summary>
        [TestMethod]
        public void DnsFailureNamesTheHostAndItsDnsRecord()
        {
            Assert.AreEqual(
                "the name seg-rc1.example.org doesn't resolve; ask the operator to check its DNS record",
                SegmentationRpcErrors.Describe(
                    Failure(StatusCode.Unavailable, "DNS resolution failed for service: seg-rc1.example.org:8443"),
                    "https://seg-rc1.example.org:8443/"));
            Assert.AreEqual(
                "the segmentation service's name doesn't resolve; ask the operator to check its DNS record",
                SegmentationRpcErrors.Describe(Failure(StatusCode.Unavailable, "dns resolution failed")));
            StringAssert.StartsWith(
                SegmentationRpcErrors.Describe(Failure(StatusCode.Unavailable, "Error connecting to subchannel. (No such host is known. (seg:443))"), "seg:443"),
                "the name seg doesn't resolve");
        }

        [TestMethod]
        public void UnavailableWithoutAnEndpointStillSaysWhatToCheck()
        {
            Assert.AreEqual(
                "the segmentation service didn't answer; ask the operator to check its proxy route",
                SegmentationRpcErrors.Describe(Failure(StatusCode.Unavailable, "x")));
            StringAssert.Contains(SegmentationRpcErrors.UnavailableMessage("seg.example.org:443"), "seg.example.org:443");
            StringAssert.Contains(SegmentationRpcErrors.UnavailableMessage("https://seg.example.org"), "for seg.example.org");
        }

        [DataTestMethod]
        [DataRow(StatusCode.NotFound)]
        [DataRow(StatusCode.Internal)]
        public void OtherStatusesKeepTheGenericHandling(StatusCode code)
        {
            Assert.IsNull(SegmentationRpcErrors.Describe(Failure(code, "x")));
        }

        [TestMethod]
        public void ModelMismatchIsDescribedButNoMatchingMaskIsNot()
        {
            string? mismatch = SegmentationRpcErrors.Describe(Failure(StatusCode.FailedPrecondition, "MODEL_MISMATCH This server serves model 'b'; the request was built for 'a'."));
            Assert.IsNotNull(mismatch);
            StringAssert.Contains(mismatch, "different model");
            Assert.IsNull(SegmentationRpcErrors.Describe(Failure(StatusCode.FailedPrecondition, "NO_MATCHING_MASK: nothing fits")));
        }

        [TestMethod]
        public void OtherFailedPreconditionsShowTheServerText()
        {
            string? text = SegmentationRpcErrors.Describe(Failure(StatusCode.FailedPrecondition, "Section 12 of RC1 has no tileset."));
            Assert.IsNotNull(text);
            StringAssert.Contains(text, "Section 12 of RC1 has no tileset.");
            Assert.IsFalse(text!.Contains("different model"), text);
            StringAssert.Contains(SegmentationRpcErrors.Describe(Failure(StatusCode.FailedPrecondition, "This server serves model 'b' and requires model_id on every request.")), "different model");
        }
    }
}
