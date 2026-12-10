using System;
using System.Linq;
using Duende.IdentityServer.Models;

namespace Viking.Identity.Server
{
    public class VikingIdentityServerOptions
    {
        /// <summary>
        /// OAuth client secret for the Viking desktop client only.
        /// Must not be reused for api, mvc, or ro.viking.
        /// </summary>
        public string Secret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the api client (launch-exchange, viking_user_token, introspection).
        /// </summary>
        public string ApiSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the mvc (WebManagement) client.
        /// </summary>
        public string MvcSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the ro.viking client.
        /// </summary>
        public string RoVikingSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the third-party sbfsem-tools web application.
        /// When empty the client is not served at all.
        /// </summary>
        public string SbfsemToolsClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the "correction" client used by correction service containers to list their
        /// assigned annotation contexts. When empty the client is not served at all.
        /// </summary>
        public string CorrectionServiceClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the "segmentation" client used by segmentation server containers to list the
        /// annotation contexts they read tiles for. When empty the client is not served at all.
        /// </summary>
        public string SegmentationServiceClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Confidential secret for the "sam2-gallery-tem" client (https://tem.gallery.codepharm.net, SAM2 annotation
        /// gallery for TEM). When empty the client is not served at all.
        /// </summary>
        public string GalleryTemClientSecret { get; set; } = string.Empty;

        /// <summary>Same for "sam2-gallery-sem" (https://sem.gallery.codepharm.net).</summary>
        public string GallerySemClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Redirect URIs accepted for the sam2-gallery-tem authorization code flow; empty means
        /// <see cref="DefaultGalleryTemRedirectUris"/> (read it through <see cref="GalleryTemRedirectUrisOrDefault"/>).
        /// The redirect URI lists start empty because configuration binding appends to an array it finds filled: a
        /// default here would stay accepted next to every configured URI and could never be removed.
        /// </summary>
        public string[] GalleryTemRedirectUris { get; set; } = Array.Empty<string>();

        /// <summary>Redirect URIs accepted for the sam2-gallery-sem authorization code flow; empty means the default.</summary>
        public string[] GallerySemRedirectUris { get; set; } = Array.Empty<string>();

        public static readonly string[] DefaultGalleryTemRedirectUris = { "https://tem.gallery.codepharm.net/callback" };
        public static readonly string[] DefaultGallerySemRedirectUris = { "https://sem.gallery.codepharm.net/callback" };

        public string[] GalleryTemRedirectUrisOrDefault() => OrDefault(GalleryTemRedirectUris, DefaultGalleryTemRedirectUris);
        public string[] GallerySemRedirectUrisOrDefault() => OrDefault(GallerySemRedirectUris, DefaultGallerySemRedirectUris);

        /// <summary>The configured URIs (blank entries dropped), or the defaults when none are configured.</summary>
        private static string[] OrDefault(string[] configured, string[] defaults)
        {
            var set = configured?.Where(u => !string.IsNullOrWhiteSpace(u)).ToArray() ?? Array.Empty<string>();
            return set.Length > 0 ? set : defaults;
        }

        /// <summary>
        /// Confidential secret for the "review-kit" browser client (the review site, authorization code flow with
        /// PKCE). The client is not served when this secret is empty, nor when <see cref="ReviewKitRedirectUris"/>
        /// is empty.
        /// </summary>
        public string ReviewKitClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Redirect URIs accepted for the review-kit authorization code flow. Empty by default; while it is empty
        /// the review-kit client is not served, even with a secret.
        /// </summary>
        public string[] ReviewKitRedirectUris { get; set; } = Array.Empty<string>();

        /// <summary>Post logout redirect URIs accepted for the review-kit client. Empty by default.</summary>
        public string[] ReviewKitPostLogoutRedirectUris { get; set; } = Array.Empty<string>();

        /// <summary>
        /// Secret for the "review-kit-agent-workstation" client (client credentials, scope review.api only).
        /// When empty the client is not served at all.
        /// </summary>
        public string ReviewKitAgentWorkstationSecret { get; set; } = string.Empty;

        /// <summary>
        /// Secret for the "review-kit-agent-build2" client (client credentials, scope review.api only).
        /// When empty the client is not served at all.
        /// </summary>
        public string ReviewKitAgentBuild2Secret { get; set; } = string.Empty;

        /// <summary>
        /// Secret for the "pyre-review" client (Pyre's review site agent: client credentials, scope review.api only).
        /// When empty the client is not served at all.
        /// </summary>
        public string PyreReviewClientSecret { get; set; } = string.Empty;

        /// <summary>
        /// Secret for the "capture-watcher" client (client credentials, scope identity.volumes.create only).
        /// When empty the client is not served at all.
        /// </summary>
        public string CaptureWatcherClientSecret { get; set; } = string.Empty;

        /// <summary>Redirect URIs accepted for the sbfsem-tools authorization code flow; empty means the default.</summary>
        public string[] SbfsemToolsRedirectUris { get; set; } = Array.Empty<string>();

        /// <summary>Post logout redirect URIs accepted for the sbfsem-tools client; empty means the default.</summary>
        public string[] SbfsemToolsPostLogoutRedirectUris { get; set; } = Array.Empty<string>();

        public static readonly string[] DefaultSbfsemToolsRedirectUris =
        {
            "https://sbfsem-tools.com/auth/callback",
            "http://localhost:8765/auth/callback",
            "http://127.0.0.1:8765/auth/callback"
        };

        public static readonly string[] DefaultSbfsemToolsPostLogoutRedirectUris = { "https://sbfsem-tools.com/" };

        public string[] SbfsemToolsRedirectUrisOrDefault() => OrDefault(SbfsemToolsRedirectUris, DefaultSbfsemToolsRedirectUris);
        public string[] SbfsemToolsPostLogoutRedirectUrisOrDefault() =>
            OrDefault(SbfsemToolsPostLogoutRedirectUris, DefaultSbfsemToolsPostLogoutRedirectUris);

        public string Authority { get; set; }

        /// <summary>
        /// Public base URL of the management site (e.g. https://identity.codepharm.net:4001/).
        /// Duende sends interactive login there; authorize still completes on <see cref="Authority"/>.
        /// Email confirmation, password reset, and invite links must use this URL, not <see cref="Authority"/>.
        /// </summary>
        public string ManagementPublicUrl { get; set; }

        public string MetadataAddress { get; set; }

        /// <summary>Trailing-slash public base URL for management UI links (email, invites).</summary>
        public string GetManagementPublicBaseUrl()
        {
            if (string.IsNullOrWhiteSpace(ManagementPublicUrl))
            {
                throw new InvalidOperationException(
                    "VikingIdentityServerOptions.ManagementPublicUrl must be configured for management-site absolute links.");
            }

            return ManagementPublicUrl.TrimEnd('/') + "/";
        }

        /// <summary>Absolute LoginUrl for Duende UserInteraction (management Account/Login).</summary>
        public string GetManagementLoginUrl()
        {
            return $"{GetManagementPublicBaseUrl().TrimEnd('/')}/Account/Login";
        }

        public ApiScope[] ApiScopes { get; set; } = new ApiScope[]
        {
            new ApiScope(name: "Viking.Annotation", displayName:"Access to Annotate a volume")
        };

        /// <summary>Space-separated API scope names for token requests (e.g. launch code exchange).</summary>
        public string ApiScopeNames => ApiScopes != null && ApiScopes.Length > 0
            ? string.Join(" ", ApiScopes.Select(s => s.Name))
            : "Viking.Annotation";

        /// <summary>
        /// Returns the dedicated secret for an OAuth client id.
        /// api/mvc/ro.viking must not fall back to <see cref="Secret"/>; a leaked Viking
        /// desktop secret must not authenticate those clients.
        /// </summary>
        public string GetClientSecret(string clientId)
        {
            ArgumentException.ThrowIfNullOrEmpty(clientId);

            var (value, propertyName) = clientId switch
            {
                "Viking" => (Secret, nameof(Secret)),
                "api" => (ApiSecret, nameof(ApiSecret)),
                "mvc" =>(MvcSecret, nameof(MvcSecret)),
                "ro.viking" => (RoVikingSecret, nameof(RoVikingSecret)),
                "sbfsem-tools" => (SbfsemToolsClientSecret, nameof(SbfsemToolsClientSecret)),
                "correction" => (CorrectionServiceClientSecret, nameof(CorrectionServiceClientSecret)),
                "segmentation" => (SegmentationServiceClientSecret, nameof(SegmentationServiceClientSecret)),
                "sam2-gallery-tem" => (GalleryTemClientSecret, nameof(GalleryTemClientSecret)),
                "sam2-gallery-sem" => (GallerySemClientSecret, nameof(GallerySemClientSecret)),
                "review-kit" => (ReviewKitClientSecret, nameof(ReviewKitClientSecret)),
                "review-kit-agent-workstation" => (ReviewKitAgentWorkstationSecret, nameof(ReviewKitAgentWorkstationSecret)),
                "review-kit-agent-build2" => (ReviewKitAgentBuild2Secret, nameof(ReviewKitAgentBuild2Secret)),
                "pyre-review" => (PyreReviewClientSecret, nameof(PyreReviewClientSecret)),
                "capture-watcher" => (CaptureWatcherClientSecret, nameof(CaptureWatcherClientSecret)),
                _ => throw new InvalidOperationException($"Unknown OAuth client id '{clientId}'.")
            };

            if (string.IsNullOrWhiteSpace(value))
            {
                throw new InvalidOperationException(
                    $"VikingIdentityServerOptions.{propertyName} must be configured for client '{clientId}'.");
            }

            return value;
        }
    }
}
