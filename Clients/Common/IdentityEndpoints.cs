#nullable enable annotations

using System;

namespace Viking.Common
{
    /// <summary>
    /// VikingXML IdentityApi/Authentication often copies the public Identity host.
    /// Permissions live on the WebApi, not IdentityServerStandalone. Two layouts are supported:
    /// <list type="bullet">
    /// <item>Port-per-app (legacy, e.g. identity.codepharm.net): issuer :5001 (or http :5000), WebApi :6001, both HTTPS
    /// only (an http:// identity URL is upgraded to https).</item>
    /// <item>Path-per-app (viking-proxy on 443, e.g. identity.connectomes.pitt.edu, and the DevTest Identity of the local
    /// test stack on :5020): issuer at /, WebApi at /webapi/ on the same host and port, management at /manage/.</item>
    /// </list>
    /// Only the legacy issuer ports select the port layout; every other port, the default one included, selects the path
    /// layout. (Any explicit port used to select the port layout, so the pickers sent DevTest's token to :6001.)
    /// </summary>
    public static class IdentityEndpoints
    {
        public const int PermissionsApiHttpsPort = 6001;

        /// <summary>The legacy port-per-app issuer ports: HTTPS 5001 and its old plain-HTTP twin 5000.</summary>
        static bool IsLegacyIssuerPort(int port) => port == 5001 || port == 5000;

        /// <summary>WebApi path prefix when Identity is served on the default port through viking-proxy.</summary>
        public const string PermissionsApiPathBase = "/webapi/";

        /// <summary>
        /// Returns the WebApi base URL for /Permissions.
        /// Called by login and VikingAU after reading VolumeToEndpoint, and by token helpers
        /// that already know the IdentityServer authority.
        /// Same host as IdentityServer is rewritten to the WebApi location (port 6001, or
        /// /webapi/ when the issuer is on the default port) unless it already points there.
        /// A different host is left unchanged (dedicated API proxy).
        /// </summary>
        public static Uri ResolvePermissionsApiUrl(Uri identityApiFromXml, Uri identityServerUrl)
        {
            if (identityServerUrl == null)
                return identityApiFromXml;

            if (identityApiFromXml == null || ShouldRewriteToPermissionsApi(identityApiFromXml, identityServerUrl))
                return FromIdentityServer(identityServerUrl);

            return identityApiFromXml;
        }

        /// <summary>
        /// WebApi URL on the IdentityServer host. Used by volume/segmentation pickers that never read VikingXML.
        /// </summary>
        public static Uri FromIdentityServer(Uri identityServerUrl)
        {
            if (identityServerUrl == null)
                throw new ArgumentNullException(nameof(identityServerUrl));

            if (!IsLegacyIssuerPort(identityServerUrl.Port))
            {
                return new UriBuilder(identityServerUrl)
                {
                    Port = identityServerUrl.IsDefaultPort ? -1 : identityServerUrl.Port,
                    Path = PermissionsApiPathBase,
                    Query = string.Empty,
                    Fragment = string.Empty
                }.Uri;
            }

            // Identity is HTTPS only (.cursor/rules/https-only-servers.mdc): an http:// issuer URL is upgraded.
            return new UriBuilder(identityServerUrl)
            {
                Scheme = Uri.UriSchemeHttps,
                Port = PermissionsApiHttpsPort,
                Path = "/",
                Query = string.Empty,
                Fragment = string.Empty
            }.Uri;
        }

        static bool ShouldRewriteToPermissionsApi(Uri identityApi, Uri identityServer)
        {
            if (!string.Equals(identityApi.Host, identityServer.Host, StringComparison.OrdinalIgnoreCase))
                return false;

            if (string.Equals(identityApi.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase))
                return true;

            if (IsPermissionsApiPort(identityApi.Port))
                return false;

            return !IsPermissionsApiPath(identityApi);
        }

        static bool IsPermissionsApiPort(int port)
            => port == PermissionsApiHttpsPort;

        static bool IsPermissionsApiPath(Uri uri)
            => uri.AbsolutePath.StartsWith(PermissionsApiPathBase.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// OAuth scope resource key for Read/Annotate/Review: Identity <c>AnnotationServerName</c> when set,
        /// otherwise the VikingXML or Identity volume display name.
        /// </summary>
        public static string ResolveScopeResourceName(string volumeName, string? annotationServerName)
        {
            if (!string.IsNullOrWhiteSpace(annotationServerName))
                return annotationServerName!.Trim();

            return volumeName ?? string.Empty;
        }

        /// <summary>
        /// Parses Identity <c>AnnotationEndpoint</c> when it is an absolute URI.
        /// </summary>
        public static bool TryResolveAnnotationEndpointUri(string? annotationEndpointFromIdentity, out Uri endpoint)
        {
            endpoint = null!;
            if (string.IsNullOrWhiteSpace(annotationEndpointFromIdentity))
                return false;

            return Uri.TryCreate(annotationEndpointFromIdentity!.Trim(), UriKind.Absolute, out endpoint!);
        }

        /// <summary>
        /// Annotation service base URL: Identity <c>AnnotationEndpoint</c> when present, else VikingXML <c>VolumeToEndpoint</c>.
        /// </summary>
        public static Uri? ResolveAnnotationServiceEndpoint(Uri? volumeXmlEndpoint, string? annotationEndpointFromIdentity)
        {
            if (TryResolveAnnotationEndpointUri(annotationEndpointFromIdentity, out Uri identityEndpoint))
                return identityEndpoint;

            return volumeXmlEndpoint;
        }
    }
}
