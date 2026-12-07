using Grpc.Core;
using System;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// Turns the segmentation server's refusal statuses into text a user can act on. Without this the
    /// status bar shows <c>Status(StatusCode="DeadlineExceeded", Detail="...")</c>.
    /// </summary>
    internal static class SegmentationRpcErrors
    {
        /// <summary>
        /// A readable reason for <see cref="StatusCode.DeadlineExceeded"/>, <see cref="StatusCode.ResourceExhausted"/> and
        /// <see cref="StatusCode.FailedPrecondition"/> (except <c>NO_MATCHING_MASK</c>, which callers handle), or null for any
        /// other status so the caller keeps its generic handling.
        /// </summary>
        /// <remarks>
        /// DeadlineExceeded means the server gave up waiting for tiles it asked for, or the conversation went the
        /// client's idle limit with no tile or answer moving either way. ResourceExhausted means the request went over a server limit, the server is
        /// working on its maximum number of calls, or its image cache is full of tiles other calls are still
        /// using. In every case the request itself was fine and trying again shortly can succeed. The server's
        /// own detail is appended because it names the limit that was hit.
        /// FailedPrecondition is a model mismatch only when the detail says so (<c>MODEL_MISMATCH</c> prefix, or the
        /// server's earlier "This server serves model" text); the server also uses it for an unreadable VikingXML or
        /// section, a missing OData root or tileset and a missing result cache, so those show the server's own text.
        /// </remarks>
        /// <param name="endpoint">The segmentation service address, named in the <see cref="StatusCode.Unavailable"/> text.</param>
        public static string? Describe(RpcException error, string? endpoint = null)
        {
            string detail = (error.Status.Detail ?? string.Empty).Trim();
            string suffix = detail.Length == 0 ? string.Empty : $" ({detail})";
            return error.StatusCode switch
            {
                // Everything after DNS (no route at the proxy, unknown container, refused port, wrong certificate)
                // arrives as Unavailable "failed to connect to all addresses"; the raw status stays in the trace log.
                // A name that doesn't resolve is a DNS record to fix, not a proxy route.
                StatusCode.Unavailable when IsDnsFailure(detail) => DnsFailureMessage(endpoint),
                StatusCode.Unavailable => UnavailableMessage(endpoint),
                StatusCode.DeadlineExceeded =>
                    "the segmentation request timed out; try again" + suffix,
                StatusCode.ResourceExhausted =>
                    "the segmentation server is busy or the request was over a limit; try again in a moment" + suffix,
                StatusCode.FailedPrecondition when IsModelMismatch(detail) =>
                    "the segmentation server is serving a different model than this request was built for; try again" + suffix,
                StatusCode.FailedPrecondition when !detail.StartsWith("NO_MATCHING_MASK", StringComparison.Ordinal) =>
                    "the segmentation server cannot do this request" + (detail.Length == 0 ? string.Empty : ": " + detail),
                _ => null
            };
        }

        /// <summary>
        /// "The service didn't answer" naming the service by its host (and port), so the operator knows which proxy route
        /// to check. Lower case first: it follows "Segment failed: ".
        /// </summary>
        public static string UnavailableMessage(string? endpoint)
        {
            string name = ServiceName(endpoint);
            return name.Length == 0
                ? "the segmentation service didn't answer; ask the operator to check its proxy route"
                : $"the segmentation service {name} didn't answer; ask the operator to check the proxy route for {name}";
        }

        /// <summary>
        /// Grpc.Core says "DNS resolution failed"; Grpc.Net.Client passes on the socket error ("No such host is known" on
        /// Windows, "Name or service not known" on Linux).
        /// </summary>
        private static bool IsDnsFailure(string detail) =>
            detail.IndexOf("DNS resolution failed", StringComparison.OrdinalIgnoreCase) >= 0 ||
            detail.IndexOf("No such host is known", StringComparison.OrdinalIgnoreCase) >= 0 ||
            detail.IndexOf("Name or service not known", StringComparison.OrdinalIgnoreCase) >= 0;

        /// <summary>The service's host name does not resolve: name the host and point at its DNS record.</summary>
        public static string DnsFailureMessage(string? endpoint)
        {
            // DNS resolves the host alone, so drop a ":port" ("seg.example.org:8443" -> "seg.example.org").
            string host = System.Text.RegularExpressions.Regex.Replace(ServiceName(endpoint), @":\d+$", string.Empty);
            return host.Length == 0
                ? "the segmentation service's name doesn't resolve; ask the operator to check its DNS record"
                : $"the name {host} doesn't resolve; ask the operator to check its DNS record";
        }

        private static string ServiceName(string? endpoint)
        {
            string text = (endpoint ?? string.Empty).Trim();
            if (text.Length == 0)
                return string.Empty;
            return Uri.TryCreate(text, UriKind.Absolute, out Uri? uri) && !string.IsNullOrEmpty(uri.Host)
                ? (uri.IsDefaultPort ? uri.Host : $"{uri.Host}:{uri.Port}")
                : text;
        }

        private static bool IsModelMismatch(string detail) =>
            detail.StartsWith("MODEL_MISMATCH", StringComparison.Ordinal)
            || detail.StartsWith("This server serves model", StringComparison.Ordinal);
    }
}
