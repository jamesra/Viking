using System.Threading;
using System.Threading.Tasks;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// The login window and splash share one HTTP VikingXML body so the multi‑megabyte file is not downloaded twice.
    /// </summary>
    [TestClass]
    public class VolumeHttpXmlCacheTests
    {
        [TestCleanup]
        public void ClearCache() => Volume.ClearHttpXmlCacheForTests();

        [TestMethod]
        public async Task LoadXDocumentAsync_ReusesSeededHttpBodyWithoutASecondNetworkTrip()
        {
            const string url = "https://cache-test.example/Volume.VikingXML";
            Volume.SeedHttpXmlCacheForTests(url, "<Volume Name=\"Cached\"/>");

            XDocument doc = await Volume.LoadXDocumentAsync(url, CancellationToken.None);

            Assert.AreEqual("Cached", doc.Root?.Attribute("Name")?.Value);
        }

        [TestMethod]
        public async Task LoadXDocumentAsync_DoesNotReuseBodyForADifferentUrl()
        {
            Volume.SeedHttpXmlCacheForTests(
                "https://cache-test.example/A.VikingXML",
                "<Volume Name=\"A\"/>");

            // A different URL must not return A's body; without a server this throws on connect.
            try
            {
                await Volume.LoadXDocumentAsync(
                    "https://cache-test.example/B.VikingXML",
                    CancellationToken.None);
                Assert.Fail("Expected a network failure for an uncached URL.");
            }
            catch (System.Net.WebException)
            {
                // Expected: no cache hit, download attempted.
            }
        }
    }
}
