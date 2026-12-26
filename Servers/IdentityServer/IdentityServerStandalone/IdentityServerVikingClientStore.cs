using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Duende.IdentityServer;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Microsoft.Extensions.Options;
using Viking.Identity.Data;
using Viking.Identity.Server;

namespace Viking.Identity
{
    public class IdentityServerVikingClientStoreConfig
    {
        public string ClientId { get; set; } 
    }

    public class IdentityServerVikingClientStore : IClientStore
    {
        /// <summary>Client id issued to the third-party sbfsem-tools web application.</summary>
        public const string SbfsemToolsClientId = VikingOAuthClients.SbfsemTools;

        /// <summary>
        /// Client id shared by correction service containers. It carries only the Viking.Annotation scope so the
        /// Permissions API can introspect its token; the endpoint it may call checks this client id explicitly.
        /// </summary>
        public const string CorrectionClientId = "correction";

        /// <summary>
        /// Client id shared by segmentation server containers, to list the annotation contexts they read tiles for.
        /// Like <see cref="CorrectionClientId"/> it carries only the Viking.Annotation scope.
        /// </summary>
        public const string SegmentationClientId = "segmentation";

        /// <summary>Client ids of the SAM2 annotation galleries: confidential web apps that sign users in.</summary>
        public const string GalleryTemClientId = "sam2-gallery-tem";
        public const string GallerySemClientId = "sam2-gallery-sem";

        /// <summary>Client id of the review site's browser login (authorization code with PKCE) and its own calls to the WebApi (client credentials, scope review.scope).</summary>
        public const string ReviewKitClientId = VikingOAuthClients.ReviewKit;

        /// <summary>Client ids of the review site's agents: client credentials, scope review.api only.</summary>
        public const string ReviewKitAgentWorkstationClientId = VikingOAuthClients.ReviewKitAgentWorkstation;
        public const string ReviewKitAgentBuild2ClientId = VikingOAuthClients.ReviewKitAgentBuild2;
        public const string PyreReviewClientId = VikingOAuthClients.PyreReview;

        /// <summary>Client id of the NAS capture watcher: client credentials, scopes identity.volumes.create and identity.organizations.create only.</summary>
        public const string CaptureWatcherClientId = VikingOAuthClients.CaptureWatcher;

        ApplicationDbContext _context;
        IResourceStore _resourceStore;
        private readonly VikingIdentityServerOptions _options;
        private readonly Uri _redirectUri;

        public IdentityServerVikingClientStore(ApplicationDbContext context, IResourceStore resourceStore, IOptions<VikingIdentityServerOptions> serverOptions)
        {
            _options = serverOptions.Value;
            _redirectUri = new Uri(_options.Authority);
            _context = context;
            _resourceStore = resourceStore;
        }

        public async Task<Client> FindClientByIdAsync(string clientId)
        {
            if (clientId != "ro.viking" && clientId != "mvc" && clientId != "Viking" && clientId != "api" &&
                clientId != SbfsemToolsClientId && clientId != CorrectionClientId && clientId != SegmentationClientId &&
                clientId != GalleryTemClientId && clientId != GallerySemClientId &&
                clientId != ReviewKitClientId && clientId != ReviewKitAgentWorkstationClientId &&
                clientId != ReviewKitAgentBuild2ClientId && clientId != PyreReviewClientId &&
                clientId != CaptureWatcherClientId)
                return null;

            // GetClientSecret throws when a secret is unconfigured. For the third-party client that
            // would surface as a 500 on every lookup, so treat "not configured" as "not registered".
            if (clientId == SbfsemToolsClientId && string.IsNullOrWhiteSpace(_options.SbfsemToolsClientSecret))
                return null;
            if (clientId == CorrectionClientId && string.IsNullOrWhiteSpace(_options.CorrectionServiceClientSecret))
                return null;
            if (clientId == SegmentationClientId && string.IsNullOrWhiteSpace(_options.SegmentationServiceClientSecret))
                return null;
            if (clientId == GalleryTemClientId && string.IsNullOrWhiteSpace(_options.GalleryTemClientSecret))
                return null;
            if (clientId == GallerySemClientId && string.IsNullOrWhiteSpace(_options.GallerySemClientSecret))
                return null;
            // review-kit has no default redirect URI: without one it could not complete a login, so it is not served.
            if (clientId == ReviewKitClientId &&
                (string.IsNullOrWhiteSpace(_options.ReviewKitClientSecret) || !HasAny(_options.ReviewKitRedirectUris)))
                return null;
            if (clientId == ReviewKitAgentWorkstationClientId && string.IsNullOrWhiteSpace(_options.ReviewKitAgentWorkstationSecret))
                return null;
            if (clientId == ReviewKitAgentBuild2ClientId && string.IsNullOrWhiteSpace(_options.ReviewKitAgentBuild2Secret))
                return null;
            if (clientId == PyreReviewClientId && string.IsNullOrWhiteSpace(_options.PyreReviewClientSecret))
                return null;
            if (clientId == CaptureWatcherClientId && string.IsNullOrWhiteSpace(_options.CaptureWatcherClientSecret))
                return null;

            // Rebuild AllowedScopes from the live resource store on every lookup so newly
            // created volumes (e.g. Yiu) are usable without restarting Identity Server.
            var allResources = await _resourceStore.GetAllResourcesAsync();

            // review.api belongs to the review-kit agents alone, review.scope to review-kit alone,
            // identity.volumes.create to capture-watcher alone.
            var scopes = allResources.ApiScopes.Where(s => s != null)
                .Select(s => s.Name)
                .Except(IdentityServerCustomResourceStore.RestrictedScopeNames)
                .ToList();

            var readonlyScopes = new List<string>
            {
                IdentityServerConstants.StandardScopes.OpenId,
                IdentityServerConstants.StandardScopes.Profile
            };

            readonlyScopes.AddRange(allResources.ApiScopes.Where(s => s.Name.ToLower().Contains(".read")).Select(s => s.Name));
            readonlyScopes.AddRange(IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name));

            scopes.Add(IdentityServerConstants.StandardScopes.OpenId);
            scopes.Add(IdentityServerConstants.StandardScopes.Profile);
            scopes.AddRange(IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name));

            var clientSecret = new Secret(_options.GetClientSecret(clientId).Sha256());

            if (clientId == "mvc")  /* The MVC client is used for the Identity Management Site */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = "MVC Client",
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode, GrantType.ResourceOwnerPassword, GrantType.ClientCredentials },
                    RequireConsent = false,
                    ClientSecrets = { clientSecret },
                    RedirectUris = { new Uri(_redirectUri, "signin-oidc").ToString() },
                    FrontChannelLogoutUri = new Uri(_redirectUri,"signout-oidc").ToString(),
                    PostLogoutRedirectUris = { new Uri(_redirectUri,"signout-callback-oidc").ToString() },
                    AllowedScopes = scopes,
                    AllowOfflineAccess = true
                };
            }
            else if (clientId == "api") /* Clients of the API*/
            {
                return new Client
                {
                    ClientId = clientId,
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode, GrantType.ResourceOwnerPassword, GrantType.ClientCredentials, VikingUserTokenGrantValidator.VikingUserTokenGrantType },
                    RequireConsent = false,
                    ClientSecrets = { clientSecret },
                    RedirectUris = { new Uri(_redirectUri, "signin-oidc").ToString() },
                    PostLogoutRedirectUris = { new Uri(_redirectUri,"signout-callback-oidc").ToString() },
                    AllowedScopes = scopes,
                    AllowOfflineAccess = true,
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == CorrectionClientId || clientId == SegmentationClientId) /* Correction and segmentation service containers (machine to machine) */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = clientId == CorrectionClientId ? "Correction Service" : "Segmentation Service",
                    AllowedGrantTypes = GrantTypes.ClientCredentials,
                    ClientSecrets = { clientSecret },
                    AllowedScopes = IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name).ToList(),
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == GalleryTemClientId || clientId == GallerySemClientId) /* SAM2 annotation galleries */
            {
                var isTem = clientId == GalleryTemClientId;
                return new Client
                {
                    ClientId = clientId,
                    ClientName = isTem ? "SAM2 Annotation Gallery (TEM)" : "SAM2 Annotation Gallery (SEM)",
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode },
                    // The gallery's backend authenticates with the client secret; it does not send a PKCE challenge.
                    RequirePkce = false,
                    RequireConsent = false,
                    ClientSecrets = { clientSecret },
                    RedirectUris = isTem ? _options.GalleryTemRedirectUrisOrDefault() : _options.GallerySemRedirectUrisOrDefault(),
                    // Volume scopes are omitted: the Permissions API authorizes on the user, not the scope.
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile
                    }.Concat(IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name)).ToList(),
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == ReviewKitClientId) /* Review site: browser login through its confidential backend, and the backend's own calls */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = "Review site (review-kit)",
                    // Client credentials: the site asks GET /api/review-scope with its own token (review.scope).
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode, GrantType.ClientCredentials },
                    RequirePkce = true,
                    RequireConsent = false,
                    ClientSecrets = { clientSecret },
                    RedirectUris = _options.ReviewKitRedirectUris,
                    PostLogoutRedirectUris = _options.ReviewKitPostLogoutRedirectUris ?? Array.Empty<string>(),
                    // Sign-in plus the Permissions API (Viking.Annotation), so the site can read the user's own
                    // volume rights (GET /webapi/Permissions) with the user's token, as the galleries do. Not
                    // review.api: the agents hold that. "roles" carries the Domain Expert role the site requires.
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile,
                        IdentityServerCustomResourceStore.RolesScope
                    }.Concat(IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name))
                     .Concat(IdentityServerCustomResourceStore.ReviewSiteScopes.Select(s => s.Name)).ToList(),
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == ReviewKitAgentWorkstationClientId || clientId == ReviewKitAgentBuild2ClientId ||
                     clientId == PyreReviewClientId) /* Review site agents (machine to machine) */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = clientId == ReviewKitAgentWorkstationClientId ? "Review site agent (workstation)"
                        : clientId == ReviewKitAgentBuild2ClientId ? "Review site agent (build2)"
                        : "Review site agent (Pyre)",
                    AllowedGrantTypes = GrantTypes.ClientCredentials,
                    ClientSecrets = { clientSecret },
                    // Exactly review.api: no identity scopes, no Viking.Annotation, no volume scopes.
                    AllowedScopes = IdentityServerCustomResourceStore.ReviewKitScopes.Select(s => s.Name).ToList()
                };
            }
            else if (clientId == CaptureWatcherClientId) /* NAS capture watcher (machine to machine) */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = "NAS capture watcher",
                    AllowedGrantTypes = GrantTypes.ClientCredentials,
                    ClientSecrets = { clientSecret },
                    // Exactly identity.volumes.create and identity.organizations.create: no identity scopes, no Viking.Annotation, no volume scopes.
                    AllowedScopes = IdentityServerCustomResourceStore.CaptureWatcherScopes.Select(s => s.Name).ToList(),
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == SbfsemToolsClientId) /* Third party web tool with a confidential backend */
            {
                return new Client
                {
                    ClientId = clientId,
                    ClientName = "sbfsem-tools",
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode },
                    RequirePkce = true,
                    RequireConsent = false,
                    ClientSecrets = { clientSecret },
                    RedirectUris = _options.SbfsemToolsRedirectUrisOrDefault(),
                    PostLogoutRedirectUris = _options.SbfsemToolsPostLogoutRedirectUrisOrDefault(),
                    // Volume scopes are omitted: the Permissions API authorizes on the user, not the scope.
                    AllowedScopes = new List<string>
                    {
                        IdentityServerConstants.StandardScopes.OpenId,
                        IdentityServerConstants.StandardScopes.Profile
                    }.Concat(IdentityServerCustomResourceStore.StandardScopes.Select(s => s.Name)).ToList(),
                    AllowOfflineAccess = true,
                    AccessTokenType = AccessTokenType.Reference
                };
            }
            else if (clientId == "Viking") /* The Viking client is used for the Viking Application */
            {
                return new Client
                {
                    ClientId = clientId,
                    AllowedGrantTypes = new[] { GrantType.AuthorizationCode, GrantType.ResourceOwnerPassword, GrantType.ClientCredentials },
                    ClientSecrets = { clientSecret },
                    RedirectUris = { new Uri(_redirectUri, "signin-oidc").ToString() },
                    FrontChannelLogoutUri = new Uri(_redirectUri,"signout-oidc").ToString(),
                    PostLogoutRedirectUris = { new Uri(_redirectUri,"signout-callback-oidc").ToString() },
                    AllowedScopes = scopes
                };
            }
            else // ro.viking = Read only tools/applications that access Viking Data
            {
                return new Client
                {
                    ClientId = clientId,
                    AllowedGrantTypes = new[] { GrantType.ResourceOwnerPassword, GrantType.ClientCredentials },
                    ClientSecrets = { clientSecret },
                    AllowedScopes = readonlyScopes,
                    RedirectUris = { new Uri(_redirectUri, "signin-oidc").ToString() },
                    FrontChannelLogoutUri = new Uri(_redirectUri,"signout-oidc").ToString(),
                    PostLogoutRedirectUris = { new Uri(_redirectUri,"signout-callback-oidc").ToString() },
                };
            }
        }

        private static bool HasAny(string[] uris) => uris != null && uris.Any(u => !string.IsNullOrWhiteSpace(u));
    }
}
