using System;
using System.Linq;
using System.Security.Claims;
using System.Threading.Tasks;
using Duende.IdentityServer.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Viking.Identity;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server;
using Xunit;

namespace TestIdentityModel
{
    /// <summary>
    /// Which OAuth clients the issuer serves and what they may do: the SAM2 galleries and the review site
    /// (review-kit browser login and its two agents).
    /// </summary>
    public class IdentityServerVikingClientStoreTests
    {
        private static readonly string[] ReviewKitCallback = { "https://review.codepharm.net/auth/callback" };

        private static VikingIdentityServerOptions Options(Action<VikingIdentityServerOptions> configure = null)
        {
            var options = new VikingIdentityServerOptions
            {
                Authority = "https://identity.example/",
                ApiSecret = "api-secret",
                MvcSecret = "mvc-secret",
                GalleryTemClientSecret = "gallery-tem-secret",
                ReviewKitClientSecret = "review-secret",
                ReviewKitRedirectUris = ReviewKitCallback,
                ReviewKitPostLogoutRedirectUris = new[] { "https://review.codepharm.net/" },
                ReviewKitAgentWorkstationSecret = "agent-workstation-secret",
                ReviewKitAgentBuild2Secret = "agent-build2-secret",
                PyreReviewClientSecret = "pyre-review-secret",
                CaptureWatcherClientSecret = "capture-watcher-secret"
            };
            configure?.Invoke(options);
            return options;
        }

        /// <summary>The real resource store over an empty in-memory database, so the standard scopes are all there is.</summary>
        private static (IdentityServerVikingClientStore Clients, IdentityServerCustomResourceStore Resources) Stores(VikingIdentityServerOptions options)
        {
            var dbOptions = new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseInMemoryDatabase("ClientStore-" + Guid.NewGuid().ToString("N"))
                .Options;
            var db = new ApplicationDbContext(dbOptions, new PasswordHasher<ApplicationUser>());
            var wrapped = Microsoft.Extensions.Options.Options.Create(options);
            var resources = new IdentityServerCustomResourceStore(db, wrapped, NullLogger<IdentityServerCustomResourceStore>.Instance);
            return (new IdentityServerVikingClientStore(db, resources, wrapped), resources);
        }

        private static Task<Client> Find(string clientId, VikingIdentityServerOptions options) =>
            Stores(options).Clients.FindClientByIdAsync(clientId);

        [Fact]
        public async Task RolesScope_IsAnIdentityResourceCarryingTheRoleClaim()
        {
            var roles = Assert.Single(await Stores(Options()).Resources.FindIdentityResourcesByScopeNameAsync(new[] { "roles" }));
            Assert.Equal(new[] { IdentityModel.JwtClaimTypes.Role }, roles.UserClaims);
        }

        [Fact]
        public async Task Gallery_IsServedOnlyWithItsSecret()
        {
            Assert.NotNull(await Find(VikingOAuthClients.GalleryTem, Options()));
            Assert.Null(await Find(VikingOAuthClients.GalleryTem, Options(o => o.GalleryTemClientSecret = "")));
        }

        [Fact]
        public async Task ReviewKit_IsServedWithSecretAndRedirectUris()
        {
            var client = await Find(VikingOAuthClients.ReviewKit, Options());
            Assert.NotNull(client);
            Assert.Equal("Review site (review-kit)", client.ClientName);
            Assert.Equal(ReviewKitCallback, client.RedirectUris);
            Assert.Equal(new[] { "https://review.codepharm.net/" }, client.PostLogoutRedirectUris);
        }

        [Fact]
        public async Task ReviewKit_IsNotServedWithoutSecret()
        {
            Assert.Null(await Find(VikingOAuthClients.ReviewKit, Options(o => o.ReviewKitClientSecret = "")));
        }

        [Fact]
        public async Task ReviewKit_IsNotServedWithoutRedirectUris()
        {
            Assert.Null(await Find(VikingOAuthClients.ReviewKit, Options(o => o.ReviewKitRedirectUris = Array.Empty<string>())));
            Assert.Null(await Find(VikingOAuthClients.ReviewKit, Options(o => o.ReviewKitRedirectUris = null)));
            Assert.Null(await Find(VikingOAuthClients.ReviewKit, Options(o => o.ReviewKitRedirectUris = new[] { " " })));
        }

        [Fact]
        public void ReviewKit_RedirectUrisDefaultEmpty()
        {
            var options = new VikingIdentityServerOptions();
            Assert.Empty(options.ReviewKitRedirectUris);
            Assert.Empty(options.ReviewKitPostLogoutRedirectUris);
        }

        [Fact]
        public async Task ReviewKit_IsCodeFlowWithPkceAndSecret_PlusItsOwnReviewScopeToken()
        {
            var client = await Find(VikingOAuthClients.ReviewKit, Options());
            Assert.Equal(new[] { GrantType.AuthorizationCode, GrantType.ClientCredentials }, client.AllowedGrantTypes);
            Assert.True(client.RequirePkce);
            Assert.True(client.RequireClientSecret);
            Assert.Single(client.ClientSecrets);
            Assert.False(client.AllowOfflineAccess);
            // Viking.Annotation lets the site call GET /webapi/Permissions with the signed-in user's token; "roles"
            // carries the Domain Expert role the site requires; review.scope is for GET /api/review-scope.
            Assert.Equal(new[] { IdentityApiResources.PermissionsApiResourceName, "openid", "profile", IdentityApiResources.ReviewScopeScope, "roles" },
                client.AllowedScopes.OrderBy(s => s, StringComparer.Ordinal));
        }

        [Theory]
        [InlineData(VikingOAuthClients.ReviewKitAgentWorkstation)]
        [InlineData(VikingOAuthClients.ReviewKitAgentBuild2)]
        [InlineData(VikingOAuthClients.PyreReview)]
        public async Task ReviewAgent_IsServedOnlyWithItsSecret(string clientId)
        {
            Assert.NotNull(await Find(clientId, Options()));

            // Each agent depends on its own secret alone.
            var noOwnSecret = Options(o =>
            {
                if (clientId == VikingOAuthClients.ReviewKitAgentWorkstation)
                    o.ReviewKitAgentWorkstationSecret = "";
                else if (clientId == VikingOAuthClients.ReviewKitAgentBuild2)
                    o.ReviewKitAgentBuild2Secret = "";
                else
                    o.PyreReviewClientSecret = "";
            });
            Assert.Null(await Find(clientId, noOwnSecret));
        }

        [Fact]
        public async Task ReviewAgents_DoNotDependOnEachOthersSecret()
        {
            Assert.NotNull(await Find(VikingOAuthClients.ReviewKitAgentWorkstation, Options(o => o.ReviewKitAgentBuild2Secret = "")));
            Assert.NotNull(await Find(VikingOAuthClients.ReviewKitAgentBuild2, Options(o => o.ReviewKitAgentWorkstationSecret = "")));
            Assert.NotNull(await Find(VikingOAuthClients.PyreReview, Options(o =>
            {
                o.ReviewKitAgentWorkstationSecret = "";
                o.ReviewKitAgentBuild2Secret = "";
            })));
        }

        [Theory]
        [InlineData(VikingOAuthClients.ReviewKitAgentWorkstation)]
        [InlineData(VikingOAuthClients.ReviewKitAgentBuild2)]
        [InlineData(VikingOAuthClients.PyreReview)]
        public async Task ReviewAgent_IsClientCredentialsOnly_WithExactlyReviewApi(string clientId)
        {
            var client = await Find(clientId, Options());
            Assert.Equal(new[] { GrantType.ClientCredentials }, client.AllowedGrantTypes);
            Assert.Equal(new[] { IdentityApiResources.ReviewApiScope }, client.AllowedScopes);
            Assert.False(client.AllowOfflineAccess);
        }

        [Theory]
        [InlineData("mvc")]
        [InlineData("api")]
        [InlineData(VikingOAuthClients.GalleryTem)]
        [InlineData(VikingOAuthClients.ReviewKit)]
        public async Task OtherClients_DoNotGetReviewApi(string clientId)
        {
            var client = await Find(clientId, Options());
            Assert.NotNull(client);
            Assert.DoesNotContain(IdentityApiResources.ReviewApiScope, client.AllowedScopes);
        }

        [Fact]
        public async Task ReviewApi_BelongsToApiResourceReviewKitApi()
        {
            var resources = Stores(Options()).Resources;

            var byScope = await resources.FindApiResourcesByScopeNameAsync(new[] { IdentityApiResources.ReviewApiScope });
            var resource = Assert.Single(byScope);
            Assert.Equal(IdentityApiResources.ReviewKitApiResourceName, resource.Name);
            Assert.Equal(new[] { IdentityApiResources.ReviewApiScope }, resource.Scopes);

            var scopes = await resources.FindApiScopesByNameAsync(new[] { IdentityApiResources.ReviewApiScope });
            Assert.Equal(IdentityApiResources.ReviewApiScope, Assert.Single(scopes).Name);

            var all = await resources.GetAllResourcesAsync();
            Assert.Contains(all.ApiScopes, s => s.Name == IdentityApiResources.ReviewApiScope);
        }

        [Theory]
        [InlineData("mvc")]
        [InlineData("api")]
        [InlineData("Viking")]
        [InlineData("ro.viking")]
        [InlineData(VikingOAuthClients.GalleryTem)]
        [InlineData(VikingOAuthClients.ReviewKitAgentWorkstation)]
        [InlineData(VikingOAuthClients.ReviewKitAgentBuild2)]
        [InlineData(VikingOAuthClients.PyreReview)]
        [InlineData(VikingOAuthClients.CaptureWatcher)]
        public async Task OtherClients_DoNotGetReviewScope(string clientId)
        {
            var client = await Find(clientId, Options(o =>
            {
                o.Secret = "viking-secret";
                o.RoVikingSecret = "ro-secret";
            }));
            Assert.NotNull(client);
            Assert.DoesNotContain(IdentityApiResources.ReviewScopeScope, client.AllowedScopes);
        }

        [Fact]
        public async Task ReviewScope_BelongsToTheWebApiResource()
        {
            var resources = Stores(Options()).Resources;
            var scope = new[] { IdentityApiResources.ReviewScopeScope };

            Assert.Equal(IdentityApiResources.PermissionsApiResourceName, Assert.Single(await resources.FindApiResourcesByScopeNameAsync(scope)).Name);
            Assert.Equal(scope, (await resources.FindApiScopesByNameAsync(scope)).Select(s => s.Name));
            Assert.Contains((await resources.GetAllResourcesAsync()).ApiScopes, s => s.Name == scope[0]);
        }

        [Theory]
        [InlineData(VikingOAuthClients.ReviewKit, null, true)]
        [InlineData(VikingOAuthClients.ReviewKit, "sub", false)]
        [InlineData(VikingOAuthClients.ReviewKit, ClaimTypes.NameIdentifier, false)]
        [InlineData(VikingOAuthClients.ReviewKitAgentWorkstation, null, false)]
        public void IsServiceTokenOf_RefusesOtherClientsAndPeople(string clientId, string subjectClaim, bool expected)
        {
            var identity = new ClaimsIdentity(new[] { new Claim("client_id", clientId) }, "test");
            if (subjectClaim != null)
                identity.AddClaim(new Claim(subjectClaim, "a-person"));
            Assert.Equal(expected, OAuthTokenClient.IsServiceTokenOf(new ClaimsPrincipal(identity), VikingOAuthClients.ReviewKit));
        }

        private static readonly string[] CaptureWatcherScopes =
            { IdentityApiResources.OrganizationCreateScope, IdentityApiResources.VolumeCreateScope };

        [Fact]
        public async Task CaptureWatcher_IsClientCredentialsOnly_WithExactlyItsTwoScopes()
        {
            var client = await Find(VikingOAuthClients.CaptureWatcher, Options());
            Assert.Equal(new[] { GrantType.ClientCredentials }, client.AllowedGrantTypes);
            Assert.Equal(CaptureWatcherScopes, client.AllowedScopes.OrderBy(s => s, StringComparer.Ordinal));
            Assert.Equal(AccessTokenType.Reference, client.AccessTokenType);
            Assert.False(client.AllowOfflineAccess);
        }

        [Fact]
        public async Task CaptureWatcher_IsNotServedWithoutSecret()
        {
            Assert.Null(await Find(VikingOAuthClients.CaptureWatcher, Options(o => o.CaptureWatcherClientSecret = "")));
        }

        [Theory]
        [InlineData("mvc")]
        [InlineData("api")]
        [InlineData("Viking")]
        [InlineData("ro.viking")]
        [InlineData(VikingOAuthClients.GalleryTem)]
        [InlineData(VikingOAuthClients.ReviewKit)]
        [InlineData(VikingOAuthClients.ReviewKitAgentWorkstation)]
        public async Task OtherClients_DoNotGetCaptureWatcherScopes(string clientId)
        {
            var client = await Find(clientId, Options(o =>
            {
                o.Secret = "viking-secret";
                o.RoVikingSecret = "ro-secret";
            }));
            Assert.NotNull(client);
            foreach (var scope in CaptureWatcherScopes)
                Assert.DoesNotContain(scope, client.AllowedScopes);
        }

        [Fact]
        public async Task CaptureWatcherScopes_BelongToTheWebApiResource()
        {
            var resources = Stores(Options()).Resources;

            var byScope = await resources.FindApiResourcesByScopeNameAsync(CaptureWatcherScopes);
            var resource = Assert.Single(byScope);
            Assert.Equal(IdentityApiResources.PermissionsApiResourceName, resource.Name);
            Assert.NotEmpty(resource.ApiSecrets);

            var scopes = await resources.FindApiScopesByNameAsync(CaptureWatcherScopes);
            Assert.Equal(CaptureWatcherScopes, scopes.Select(s => s.Name).OrderBy(s => s, StringComparer.Ordinal));

            var all = await resources.GetAllResourcesAsync();
            foreach (var scope in CaptureWatcherScopes)
                Assert.Contains(all.ApiScopes, s => s.Name == scope);
        }
    }
}
