using System;
using System.Collections.Generic;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text.RegularExpressions;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.UI.WPF.Services;

namespace VikingTests
{
    /// <summary>
    /// Every Grpc.Core channel trusts Grpc.Core's bundled roots plus the Windows root stores (<see cref="GrpcTrust"/>), so a
    /// server whose certificate chains to a root newer than Grpc.Core's 2022 roots.pem (the Pitt segmentation server's
    /// SSL.com TLS RSA Root CA 2022) still connects when Windows trusts that root.
    /// </summary>
    [TestClass]
    public class GrpcTrustTests
    {
        private static readonly Regex PemBlock = new("-----BEGIN CERTIFICATE-----(.*?)-----END CERTIFICATE-----", RegexOptions.Singleline);

        private static List<X509Certificate2> ParsePem(string pem) =>
            PemBlock.Matches(pem).Cast<Match>()
                .Select(m => new X509Certificate2(Convert.FromBase64String(Regex.Replace(m.Groups[1].Value, @"\s", ""))))
                .ToList();

        [TestMethod]
        public void TheBundledRootsAreRead()
        {
            List<X509Certificate2> bundled = ParsePem(GrpcTrust.ReadBundledRoots());

            Assert.IsTrue(bundled.Count > 100, $"Grpc.Core's roots.pem should hold over 100 roots, read {bundled.Count}");
        }

        [TestMethod]
        public void TheTrustedRootsAreTheBundledRootsPlusTheWindowsRoots()
        {
            HashSet<string> trusted = new(ParsePem(GrpcTrust.TrustedRootsPem).Select(c => c.Thumbprint), StringComparer.OrdinalIgnoreCase);

            foreach (X509Certificate2 bundled in ParsePem(GrpcTrust.ReadBundledRoots()))
                Assert.IsTrue(trusted.Contains(bundled.Thumbprint), $"Bundled root {bundled.Subject} missing");
            foreach (X509Certificate2 windows in GrpcTrust.ReadWindowsRoots(DateTime.Now))
                Assert.IsTrue(trusted.Contains(windows.Thumbprint), $"Windows root {windows.Subject} missing");
        }

        [TestMethod]
        public void WindowsRootsAreCurrentAndListedOnce()
        {
            DateTime now = DateTime.Now;
            IReadOnlyList<X509Certificate2> roots = GrpcTrust.ReadWindowsRoots(now);

            Assert.IsTrue(roots.Count > 0, "This computer's Root store should not be empty");
            Assert.AreEqual(roots.Count, roots.Select(c => c.Thumbprint).Distinct(StringComparer.OrdinalIgnoreCase).Count());
            Assert.IsTrue(roots.All(c => c.NotBefore <= now && c.NotAfter >= now));
        }

        [TestMethod]
        public void EachCertificateIsWrittenAsAPemBlockAfterTheBundle()
        {
            X509Certificate2 root = GrpcTrust.ReadWindowsRoots(DateTime.Now).First();

            string pem = GrpcTrust.CombinePem("bundle-without-newline", [root]);

            StringAssert.StartsWith(pem, "bundle-without-newline\n-----BEGIN CERTIFICATE-----\n");
            List<X509Certificate2> parsed = ParsePem(pem);
            Assert.AreEqual(1, parsed.Count);
            Assert.AreEqual(root.Thumbprint, parsed[0].Thumbprint);
            Assert.IsTrue(pem.Split('\n').All(line => line.Length <= 64 || line.StartsWith("-----")), "PEM lines are at most 64 characters");
        }

        [TestMethod]
        public void TheCredentialsAreSharedForTheProcess()
        {
            Assert.AreSame(GrpcTrust.Credentials, GrpcTrust.Credentials);
            Assert.AreEqual(GrpcTrust.TrustedRootsPem, GrpcTrust.Credentials.RootCertificates);
        }
    }
}
