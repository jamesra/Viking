using System;
using System.IO;
using System.Net.Security;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.AspNetCore.Server.Kestrel.Https;

namespace Viking.Servers.Tls
{
    /// <summary>
    /// The one place every Viking Kestrel server (Identity, the gRPC annotation service, the section-correction
    /// service) turns the viking-certs PEM files into the certificate chain it sends. Linked as source into each
    /// server project, so a TLS fix is made here once.
    /// </summary>
    /// <remarks>
    /// <para>
    /// The chain is sent as written in fullchain.pem. Kestrel's own path (<c>ServerCertificateChain</c>, or a leaf
    /// alone) goes through <see cref="SslStreamCertificateContext.Create(X509Certificate2, X509Certificate2Collection, bool)"/>,
    /// which rebuilds the chain against the container's trusted roots and drops the root it ends at. When the
    /// container trusts a root the clients lack, that drops the certificate the clients need: the aspnet image
    /// trusts "SSL.com TLS RSA Root CA 2022", so the cross-certificate viking-certs appends (that root signed by
    /// "SSL.com EV Root Certification Authority RSA R2") was not sent, and Grpc.Core 2.38 in the released Viking
    /// client, whose bundled roots lack the 2022 root, could not verify the server (2026-12-04, HypV1).
    /// </para>
    /// <para>
    /// Here the chain is built against a trust store holding only a throwaway self-signed certificate, so no root
    /// anchors it: the build stops as a partial chain after the last certificate in the file, and every
    /// intermediate that links is kept, none trimmed. That is the whole file, in its order, for both a
    /// Let's Encrypt chain and an SSL.com chain with its cross-certificate. The trust store affects only which
    /// certificates are sent; the server validates no client certificates.
    /// </para>
    /// </remarks>
    public static class KestrelTlsCertificate
    {
        /// <summary>
        /// Loads fullchain.pem and privkey.pem. Returns null when either path is unset or the file is absent,
        /// so the caller can keep a development certificate and still start.
        /// </summary>
        /// <param name="certPath">fullchain.pem: the leaf first, then the intermediates to send.</param>
        /// <param name="keyPath">privkey.pem matching the leaf.</param>
        public static SslStreamCertificateContext TryLoad(string certPath, string keyPath)
        {
            if (string.IsNullOrWhiteSpace(certPath) || string.IsNullOrWhiteSpace(keyPath))
                return null;
            if (!File.Exists(certPath) || !File.Exists(keyPath))
                return null;

            // Round-trip through PKCS#12: SslStream on Linux needs a persisted key, which a PEM-loaded ephemeral
            // key is not.
            X509Certificate2 leaf;
            using (X509Certificate2 pem = X509Certificate2.CreateFromPemFile(certPath, keyPath))
            {
                leaf = X509CertificateLoader.LoadPkcs12(pem.Export(X509ContentType.Pfx), password: null);
            }

            return CreateContext(leaf, LoadIntermediates(certPath, leaf));
        }

        /// <summary>
        /// The certificates in <paramref name="certPath"/> other than <paramref name="leaf"/>, in file order.
        /// Empty when the file is missing or holds only the leaf.
        /// </summary>
        public static X509Certificate2Collection LoadIntermediates(string certPath, X509Certificate2 leaf)
        {
            X509Certificate2Collection intermediates = new();
            if (string.IsNullOrWhiteSpace(certPath) || !File.Exists(certPath))
                return intermediates;

            X509Certificate2Collection all = new();
            try
            {
                all.ImportFromPemFile(certPath);
            }
            catch (CryptographicException)
            {
                // A PFX or DER file holds no PEM chain to send.
                return intermediates;
            }

            foreach (X509Certificate2 certificate in all)
            {
                if (certificate.Thumbprint != leaf.Thumbprint)
                    intermediates.Add(certificate);
            }

            return intermediates;
        }

        /// <summary>
        /// A TLS context that sends <paramref name="intermediates"/> after <paramref name="leaf"/> as given (as far
        /// as each one issues the one before it), with no certificate trimmed or added from the machine's stores.
        /// </summary>
        /// <param name="leaf">The server certificate, with its private key.</param>
        /// <param name="intermediates">The rest of fullchain.pem, in order.</param>
        public static SslStreamCertificateContext CreateContext(X509Certificate2 leaf, X509Certificate2Collection intermediates)
        {
            ArgumentNullException.ThrowIfNull(leaf);
            SslCertificateTrust noAnchor = SslCertificateTrust.CreateForX509Collection(
                new X509Certificate2Collection(NoAnchor.Value), sendTrustInHandshake: false);
            return SslStreamCertificateContext.Create(leaf, intermediates ?? new X509Certificate2Collection(), offline: true, noAnchor);
        }

        /// <summary>
        /// Serves HTTPS on <paramref name="listen"/> with <paramref name="context"/>. Kestrel still negotiates
        /// HTTP/2 and HTTP/1.1 by ALPN from the listener's protocols.
        /// </summary>
        public static ListenOptions UseHttpsWithFullChain(this ListenOptions listen, SslStreamCertificateContext context)
        {
            ArgumentNullException.ThrowIfNull(context);
            return listen.UseHttps(new TlsHandshakeCallbackOptions
            {
                OnConnection = _ => ValueTask.FromResult(new SslServerAuthenticationOptions
                {
                    ServerCertificateContext = context,
                }),
            });
        }

        /// <summary>
        /// A self-signed certificate that signs nothing, used as the only trust anchor so chain building never
        /// reaches a machine root. Its key is discarded.
        /// </summary>
        static readonly Lazy<X509Certificate2> NoAnchor = new(() =>
        {
            using ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
            var request = new CertificateRequest("CN=Viking TLS chain builder (no trust anchor)", key, HashAlgorithmName.SHA256);
            using X509Certificate2 withKey = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(100));
            return X509CertificateLoader.LoadCertificate(withKey.RawData);
        });
    }
}
