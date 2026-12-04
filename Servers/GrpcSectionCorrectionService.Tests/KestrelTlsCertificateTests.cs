using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Reflection;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Viking.Servers.Tls;

namespace GrpcSectionCorrectionService.Tests
{
    /// <summary>
    /// The TLS chain loader shared by the Kestrel servers (Servers/Shared/KestrelTlsCertificate.cs): it must send
    /// fullchain.pem as written, so the cross-certificate viking-certs appends for Grpc.Core clients is not trimmed.
    /// </summary>
    [TestClass]
    public class KestrelTlsCertificateTests
    {
        static readonly DateTimeOffset From = DateTimeOffset.UtcNow.AddDays(-1);
        static readonly DateTimeOffset To = DateTimeOffset.UtcNow.AddDays(30);

        [TestMethod]
        public void TryLoad_UnsetOrMissingFiles_ReturnsNull()
        {
            Assert.IsNull(KestrelTlsCertificate.TryLoad(null, null));
            Assert.IsNull(KestrelTlsCertificate.TryLoad("", "key.pem"));
            string missing = Path.Combine(Path.GetTempPath(), "missing-" + Guid.NewGuid().ToString("N") + ".pem");
            Assert.IsNull(KestrelTlsCertificate.TryLoad(missing, missing));
        }

        [TestMethod]
        public void TryLoad_LeafOnly_ServesLeafWithKeyAndNoIntermediates()
        {
            using RSA key = RSA.Create(2048);
            using X509Certificate2 self = new CertificateRequest("CN=sectioncorrection.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1)
                .CreateSelfSigned(From, To);

            SslStreamCertificateContext context = LoadFromFiles(key, self);

            Assert.IsTrue(context.TargetCertificate.HasPrivateKey);
            Assert.AreEqual(self.Thumbprint, context.TargetCertificate.Thumbprint);
            Assert.AreEqual(0, context.IntermediateCertificates.Count);
        }

        /// <summary>
        /// A Let's Encrypt-shaped fullchain.pem (leaf, intermediate) is sent unchanged.
        /// </summary>
        [TestMethod]
        public void TryLoad_LeafAndIntermediate_SendsTheIntermediate()
        {
            using RSA rootKey = RSA.Create(2048);
            using X509Certificate2 root = CreateCa("CN=Test Root", rootKey, issuer: null);
            using RSA intermediateKey = RSA.Create(2048);
            using X509Certificate2 intermediate = CreateCa("CN=Test Intermediate", intermediateKey, root);
            using RSA leafKey = RSA.Create(2048);
            using X509Certificate2 leaf = CreateLeaf(leafKey, intermediate);

            SslStreamCertificateContext context = LoadFromFiles(leafKey, leaf, intermediate);

            CollectionAssert.AreEqual(new[] { intermediate.Thumbprint }, Thumbprints(context));
        }

        /// <summary>
        /// The SSL.com shape: leaf, issuing CA under a new root, and the new root cross-signed by an old root the
        /// client trusts. When the server's machine trusts the new root (the aspnet image trusts "SSL.com TLS RSA
        /// Root CA 2022"), .NET's own chain building trims the cross-certificate: shown here by giving
        /// <see cref="SslStreamCertificateContext.Create(X509Certificate2, X509Certificate2Collection, bool, SslCertificateTrust)"/>
        /// the new root as trust, which is what HypV1 served on 2026-12-04. The shared loader sends all three, and
        /// a client that trusts only the old root can build the path from what was sent.
        /// </summary>
        [TestMethod]
        public void TryLoad_CrossSignedChain_SendsCrossCertificateThatTrimmingWouldDrop()
        {
            using RSA oldRootKey = RSA.Create(2048);
            using X509Certificate2 oldRoot = CreateCa("CN=Old Root", oldRootKey, issuer: null);
            using RSA newRootKey = RSA.Create(2048);
            using X509Certificate2 newRoot = CreateCa("CN=New Root 2022", newRootKey, issuer: null);
            using X509Certificate2 cross = CreateCa("CN=New Root 2022", newRootKey, oldRoot);
            using RSA issuingKey = RSA.Create(2048);
            using X509Certificate2 issuing = CreateCa("CN=Issuing R1", issuingKey, newRoot);
            using RSA leafKey = RSA.Create(2048);
            using X509Certificate2 leaf = CreateLeaf(leafKey, issuing);

            SslStreamCertificateContext context = LoadFromFiles(leafKey, leaf, issuing, cross);
            CollectionAssert.AreEqual(new[] { issuing.Thumbprint, cross.Thumbprint }, Thumbprints(context));

            SslStreamCertificateContext trimmed = SslStreamCertificateContext.Create(
                context.TargetCertificate, new X509Certificate2Collection { issuing, cross }, offline: true,
                SslCertificateTrust.CreateForX509Collection(new X509Certificate2Collection(newRoot)));
            CollectionAssert.DoesNotContain(Thumbprints(trimmed), cross.Thumbprint,
                "Default chain building kept the cross-certificate; this test no longer shows the trimming it guards against.");

            // (Whether the trimmed chain fails is not asserted: Windows' chain engine caches the cross-certificate it saw.)
            Assert.IsTrue(BuildsTo(leaf, context.IntermediateCertificates, oldRoot), "A client trusting only the old root cannot verify what is sent.");
        }

        /// <summary>
        /// The real certificates: Grpc.Core 2.38 (the released Viking client) bundles roots that lack "SSL.com TLS
        /// RSA Root CA 2022", and the cross-certificate viking-certs appends
        /// (Servers/certbot/cross-certs) chains that root to "SSL.com EV Root Certification Authority RSA R2", which
        /// they have.
        /// </summary>
        [TestMethod]
        public void SslComCrossCertificate_ChainsToARootInGrpcCore238Roots()
        {
            X509Certificate2Collection grpcRoots = GrpcCore238Roots();
            Assert.IsTrue(grpcRoots.Count > 100, $"Read only {grpcRoots.Count} roots from Grpc.Core 2.38.");
            Assert.IsFalse(grpcRoots.Any(r => r.Subject.Contains("CN=SSL.com TLS RSA Root CA 2022")),
                "Grpc.Core's roots now include the 2022 root; the cross-certificate is no longer needed for it.");

            string crossPath = Path.Combine(AppContext.BaseDirectory, "cross-certs", "SSLcom-TLS-Root-2022-RSA_cross.pem");
            X509Certificate2 cross = X509Certificate2.CreateFromPem(File.ReadAllText(crossPath));
            Assert.AreEqual("6BCB147D41E9B577F40002A5C4BA08846737805AAFE8554DD0E72204F6007BA7",
                cross.GetCertHashString(HashAlgorithmName.SHA256));

            using X509Chain chain = new();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.AddRange(grpcRoots);
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            Assert.IsTrue(chain.Build(cross), string.Join("; ", chain.ChainStatus.Select(s => s.StatusInformation)));
            StringAssert.Contains(chain.ChainElements[^1].Certificate.Subject, "SSL.com EV Root Certification Authority RSA R2");
        }

        static X509Certificate2Collection GrpcCore238Roots()
        {
            string dll = typeof(KestrelTlsCertificateTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
                .Single(a => a.Key == "GrpcCore238Dll").Value;
            Assembly grpcCore = Assembly.Load(File.ReadAllBytes(dll));
            using Stream stream = grpcCore.GetManifestResourceStream("Grpc.Core.roots.pem");
            Assert.IsNotNull(stream, $"No Grpc.Core.roots.pem in {dll}.");
            using StreamReader reader = new(stream);
            X509Certificate2Collection roots = new();
            roots.ImportFromPem(reader.ReadToEnd());
            return roots;
        }

        static bool BuildsTo(X509Certificate2 leaf, System.Collections.Generic.IEnumerable<X509Certificate2> sent, X509Certificate2 trustedRoot)
        {
            using X509Chain chain = new();
            chain.ChainPolicy.TrustMode = X509ChainTrustMode.CustomRootTrust;
            chain.ChainPolicy.CustomTrustStore.Add(trustedRoot);
            chain.ChainPolicy.ExtraStore.AddRange(sent.ToArray());
            chain.ChainPolicy.RevocationMode = X509RevocationMode.NoCheck;
            chain.ChainPolicy.DisableCertificateDownloads = true;
            return chain.Build(leaf);
        }

        static string[] Thumbprints(SslStreamCertificateContext context) =>
            context.IntermediateCertificates.Select(c => c.Thumbprint).ToArray();

        /// <summary>Writes fullchain.pem (leaf, then <paramref name="chain"/>) and privkey.pem, and loads them.</summary>
        static SslStreamCertificateContext LoadFromFiles(RSA leafKey, X509Certificate2 leaf, params X509Certificate2[] chain)
        {
            string dir = Path.Combine(Path.GetTempPath(), "tls-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string certPath = Path.Combine(dir, "fullchain.pem");
                string keyPath = Path.Combine(dir, "privkey.pem");
                File.WriteAllText(certPath, string.Concat(new[] { leaf }.Concat(chain).Select(c => c.ExportCertificatePem() + "\n")));
                File.WriteAllText(keyPath, leafKey.ExportPkcs8PrivateKeyPem());
                return KestrelTlsCertificate.TryLoad(certPath, keyPath);
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }

        static X509Certificate2 CreateLeaf(RSA key, X509Certificate2 issuer)
        {
            var request = new CertificateRequest("CN=sectioncorrection.test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
            return request.Create(issuer, From, To, Guid.NewGuid().ToByteArray());
        }

        static X509Certificate2 CreateCa(string subject, RSA key, X509Certificate2 issuer)
        {
            var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
            request.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, false, 0, true));
            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
            request.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(request.PublicKey, false));
            if (issuer is null)
                return request.CreateSelfSigned(From, To);

            using X509Certificate2 publicOnly = request.Create(issuer, From, To, Guid.NewGuid().ToByteArray());
            return publicOnly.CopyWithPrivateKey(key);
        }
    }
}
