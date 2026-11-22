#nullable enable
using System;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;

namespace CommonTests
{
    /// <summary>
    /// Pins <see cref="ConditionalGet"/> coverage not in VikingCoreTests: the <c>Local</c> and <c>Utc</c>
    /// <see cref="DateTime"/> kinds, empty-string paths in both overloads, the <see cref="HttpClient.Timeout"/>
    /// code-path (distinct from caller cancellation), and the null-argument guards on
    /// <see cref="ConditionalGet.SendAsync(HttpClient,Uri,DateTimeOffset?,CancellationToken)"/>.
    /// </summary>
    [TestClass]
    public class ConditionalGetTests
    {
        private string _folder = "";

        [TestInitialize]
        public void Initialize()
        {
            _folder = Path.Combine(Path.GetTempPath(), "CG-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { if (Directory.Exists(_folder)) Directory.Delete(_folder, true); }
            catch (IOException) { }
        }

        private string NewFile(byte[] content)
        {
            string path = Path.Combine(_folder, Guid.NewGuid().ToString("N") + ".dat");
            File.WriteAllBytes(path, content);
            return path;
        }

        private static readonly Uri Resource = new Uri("http://server.test/tile.png");

        // ── ValidatorFor(string?) ──────────────────────────────────────────────────

        /// <summary>
        /// An empty string is <see cref="string.IsNullOrEmpty"/> so the method must return null.
        /// </summary>
        [TestMethod]
        public void ValidatorFor_EmptyString_ReturnsNull()
        {
            Assert.IsNull(ConditionalGet.ValidatorFor(""));
        }

        // ── ValidatorFor(DateTime) ────────────────────────────────────────────────

        /// <summary>
        /// A <see cref="DateTimeKind.Local"/> value must be converted to UTC before wrapping.
        /// </summary>
        [TestMethod]
        public void ValidatorFor_LocalKind_ConvertsToUtc()
        {
            DateTime local = new DateTime(2026, 11, 5, 19, 6, 38, DateTimeKind.Local);
            DateTimeOffset? result = ConditionalGet.ValidatorFor(local);

            Assert.IsNotNull(result);
            Assert.AreEqual(local.ToUniversalTime(), result!.Value.UtcDateTime,
                "UTC component must equal the local time converted to UTC");
            Assert.AreEqual(TimeSpan.Zero, result.Value.Offset,
                "result offset must always be zero (server time is stored as UTC)");
        }

        /// <summary>
        /// A <see cref="DateTimeKind.Utc"/> value must be wrapped directly with no conversion.
        /// </summary>
        [TestMethod]
        public void ValidatorFor_UtcKind_WrapsDirectly()
        {
            DateTime utc = new DateTime(2026, 9, 9, 1, 36, 11, DateTimeKind.Utc);
            DateTimeOffset? result = ConditionalGet.ValidatorFor(utc);

            Assert.IsNotNull(result);
            Assert.AreEqual(utc, result!.Value.UtcDateTime);
            Assert.AreEqual(TimeSpan.Zero, result.Value.Offset);
        }

        // ── StampCacheFile ────────────────────────────────────────────────────────

        /// <summary>
        /// An empty string path satisfies <see cref="string.IsNullOrEmpty"/> so stamp must return false
        /// and leave any file on disk unchanged.
        /// </summary>
        [TestMethod]
        public void StampCacheFile_EmptyPath_ReturnsFalse()
        {
            Assert.IsFalse(ConditionalGet.StampCacheFile("", DateTimeOffset.UtcNow));
        }

        // ── SendAsync: null guards ─────────────────────────────────────────────────

        /// <summary>
        /// Passing a null <see cref="HttpClient"/> must throw <see cref="ArgumentNullException"/>.
        /// </summary>
        [TestMethod]
        public void SendAsync_NullClient_ThrowsArgumentNullException()
        {
            var e = Assert.ThrowsException<AggregateException>(() =>
                ConditionalGet.SendAsync(null!, Resource, (DateTimeOffset?)null, CancellationToken.None).Wait());
            Assert.IsInstanceOfType(e.InnerException, typeof(ArgumentNullException));
        }

        /// <summary>
        /// Passing a null <see cref="Uri"/> must throw <see cref="ArgumentNullException"/>.
        /// </summary>
        [TestMethod]
        public void SendAsync_NullUri_ThrowsArgumentNullException()
        {
            var e = Assert.ThrowsException<AggregateException>(() =>
                ConditionalGet.SendAsync(new HttpClient(), null!, (DateTimeOffset?)null, CancellationToken.None).Wait());
            Assert.IsInstanceOfType(e.InnerException, typeof(ArgumentNullException));
        }

        // ── SendAsync: HttpClient.Timeout ─────────────────────────────────────────

        /// <summary>
        /// A handler that blocks until its <see cref="CancellationToken"/> fires, simulating a
        /// server that never responds within <see cref="HttpClient.Timeout"/>.
        /// </summary>
        private sealed class HangingHandler : HttpMessageHandler
        {
            protected override async Task<HttpResponseMessage> SendAsync(
                HttpRequestMessage request, CancellationToken cancellationToken)
            {
                // Block until the linked token (HttpClient.Timeout) fires.
                await Task.Delay(Timeout.Infinite, cancellationToken).ConfigureAwait(false);
                // Unreachable, but satisfies the compiler.
                return new HttpResponseMessage(HttpStatusCode.OK);
            }
        }

        /// <summary>
        /// When <see cref="HttpClient.Timeout"/> fires before the server responds, the method must
        /// return <see cref="ConditionalGetOutcome.Failed"/> rather than propagating
        /// <see cref="OperationCanceledException"/> to the caller.
        /// </summary>
        [TestMethod]
        public void HttpClientTimeout_ReturnsFailedNotAnException()
        {
            using var client = new HttpClient(new HangingHandler()) { Timeout = TimeSpan.FromMilliseconds(100) };

            using ConditionalGetResult result = ConditionalGet.SendAsync(
                client, Resource, (DateTimeOffset?)null, CancellationToken.None).Result;

            Assert.AreEqual(ConditionalGetOutcome.Failed, result.Outcome,
                "HttpClient.Timeout must map to Failed, not bubble up as OperationCanceledException");
            Assert.IsNull(result.StatusCode, "no HTTP status is available after a timeout");
        }
    }
}
