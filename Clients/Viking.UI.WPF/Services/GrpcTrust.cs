using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using Grpc.Core;

#nullable enable

namespace Viking.UI.WPF.Services
{
    /// <summary>
    /// The TLS credentials every Grpc.Core channel in Viking uses (segmentation, its status probe, section correction).
    /// A bare <c>new SslCredentials()</c> trusts only the roots.pem compiled into Grpc.Core, which dates from 2022, so a
    /// server whose certificate chains to a newer root (SSL.com TLS RSA Root CA 2022, used by the Pitt segmentation
    /// server's CertiNext certificate) fails with "failed to connect to all addresses" although Windows trusts it. These
    /// credentials trust Grpc.Core's bundled roots plus the Windows root stores, so Viking trusts what Windows trusts.
    /// </summary>
    /// <remarks>
    /// The roots are read once per process. Windows installs some third-party roots only when a Windows TLS client first
    /// meets them (AuthRoot automatic update), so a root no Windows program on this computer has used yet is not in the
    /// stores and is not trusted here either; the bundled roots still apply.
    /// </remarks>
    public static class GrpcTrust
    {
        private const string BundledRootsResource = "Grpc.Core.roots.pem";

        private static readonly Lazy<string> TrustedRoots = new(BuildTrustedRootsPem);
        private static readonly Lazy<SslCredentials> Shared = new(() => new SslCredentials(TrustedRoots.Value));

        /// <summary>TLS credentials that trust Grpc.Core's bundled roots and the Windows root stores; one instance per process.</summary>
        public static SslCredentials Credentials => Shared.Value;

        /// <summary>The PEM bundle <see cref="Credentials"/> trusts.</summary>
        public static string TrustedRootsPem => TrustedRoots.Value;

        private static string BuildTrustedRootsPem()
        {
            Stopwatch stopwatch = Stopwatch.StartNew();
            string bundled = ReadBundledRoots();
            IReadOnlyList<X509Certificate2> windowsRoots = ReadWindowsRoots(DateTime.Now);
            string pem = CombinePem(bundled, windowsRoots);
            Trace.WriteLine($"[GrpcTrust] Trusting Grpc.Core's bundled roots plus {windowsRoots.Count} Windows roots ({stopwatch.ElapsedMilliseconds} ms)");
            return pem;
        }

        /// <summary>The roots.pem Grpc.Core trusts by default, or an empty string if the resource is missing.</summary>
        public static string ReadBundledRoots()
        {
            using Stream? stream = typeof(Channel).Assembly.GetManifestResourceStream(BundledRootsResource);
            if (stream is null)
            {
                Trace.WriteLine($"[GrpcTrust] {BundledRootsResource} not found in Grpc.Core; trusting the Windows roots only");
                return string.Empty;
            }

            using StreamReader reader = new(stream, Encoding.ASCII);
            return reader.ReadToEnd();
        }

        /// <summary>
        /// The certificates in the LocalMachine and CurrentUser Root stores and the LocalMachine AuthRoot store, once each,
        /// leaving out those not valid at <paramref name="now"/> and those Windows lists as untrusted (Disallowed).
        /// </summary>
        public static IReadOnlyList<X509Certificate2> ReadWindowsRoots(DateTime now)
        {
            HashSet<string> disallowed = new(StringComparer.OrdinalIgnoreCase);
            foreach (X509Certificate2 certificate in ReadStore(StoreName.Disallowed, StoreLocation.LocalMachine)
                         .Concat(ReadStore(StoreName.Disallowed, StoreLocation.CurrentUser)))
                disallowed.Add(certificate.Thumbprint);

            List<X509Certificate2> roots = [];
            HashSet<string> seen = new(StringComparer.OrdinalIgnoreCase);
            IEnumerable<X509Certificate2> candidates = ReadStore(StoreName.Root, StoreLocation.LocalMachine)
                .Concat(ReadStore(StoreName.Root, StoreLocation.CurrentUser))
                .Concat(ReadStore(StoreName.AuthRoot, StoreLocation.LocalMachine));
            foreach (X509Certificate2 certificate in candidates)
            {
                if (certificate.NotBefore > now || certificate.NotAfter < now)
                    continue;
                if (disallowed.Contains(certificate.Thumbprint) || !seen.Add(certificate.Thumbprint))
                    continue;

                roots.Add(certificate);
            }

            return roots;
        }

        /// <summary>The bundled PEM followed by each certificate as a PEM block.</summary>
        public static string CombinePem(string bundledPem, IEnumerable<X509Certificate2> certificates)
        {
            StringBuilder pem = new(bundledPem.Length + 2048);
            pem.Append(bundledPem);
            if (pem.Length > 0 && pem[pem.Length - 1] != '\n')
                pem.Append('\n');

            foreach (X509Certificate2 certificate in certificates)
                AppendPem(pem, certificate);

            return pem.ToString();
        }

        private static void AppendPem(StringBuilder pem, X509Certificate2 certificate)
        {
            string base64 = Convert.ToBase64String(certificate.RawData);
            pem.Append("-----BEGIN CERTIFICATE-----\n");
            for (int i = 0; i < base64.Length; i += 64)
                pem.Append(base64, i, Math.Min(64, base64.Length - i)).Append('\n');
            pem.Append("-----END CERTIFICATE-----\n");
        }

        private static IEnumerable<X509Certificate2> ReadStore(StoreName name, StoreLocation location)
        {
            X509Store store = new(name, location);
            try
            {
                store.Open(OpenFlags.ReadOnly | OpenFlags.OpenExistingOnly);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[GrpcTrust] Could not open {location}\\{name}: {ex.Message}");
                store.Dispose();
                return [];
            }

            try
            {
                X509Certificate2[] certificates = new X509Certificate2[store.Certificates.Count];
                store.Certificates.CopyTo(certificates, 0);
                return certificates;
            }
            finally
            {
                store.Dispose();
            }
        }
    }
}
