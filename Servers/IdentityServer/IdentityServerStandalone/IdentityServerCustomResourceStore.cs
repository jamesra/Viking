using IdentityModel;
using Duende.IdentityServer.Models;
using Duende.IdentityServer.Stores;
using Microsoft.EntityFrameworkCore;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Viking.Identity.Data;
using Viking.Identity.Models;
using Viking.Identity.Server;
using Resource = Viking.Identity.Models.Resource;

namespace Viking.Identity
{
    public class IdentityServerCustomResourceStore : IResourceStore
    {
        private static readonly string[] ApiFacingResourceTypeIds = Special.ResourceTypes.ApiFacing;

        private readonly ApplicationDbContext _context;
        private readonly Secret _Secret;
        private readonly ILogger<IdentityServerCustomResourceStore> _logger;

        internal static ApiScope[] StandardScopes = new ApiScope[]
        {  
            new ApiScope("Viking.Annotation")
        };

        /// <summary>
        /// Scopes of the review site's API (<see cref="IdentityApiResources.ReviewKitApiResourceName"/>). Kept apart
        /// from <see cref="StandardScopes"/>, which most clients receive: only the review-kit agent clients get these.
        /// </summary>
        internal static ApiScope[] ReviewKitScopes = new ApiScope[]
        {
            new ApiScope(IdentityApiResources.ReviewApiScope, "Review site API")
        };

        /// <summary>
        /// Scopes of the WebApi's registration endpoints (volumes, organizational units). Part of the
        /// Viking.Annotation resource (the WebApi's audience) but, like <see cref="ReviewKitScopes"/>, kept out of
        /// every client except capture-watcher.
        /// </summary>
        internal static ApiScope[] CaptureWatcherScopes = new ApiScope[]
        {
            new ApiScope(IdentityApiResources.VolumeCreateScope, "Register volumes in allowed organizational units"),
            new ApiScope(IdentityApiResources.OrganizationCreateScope, "Create organizational units with an owner")
        };

        /// <summary>
        /// Scope of the WebApi's review scope endpoint, for the review site itself (the review-kit client). Part of
        /// the Viking.Annotation resource, like <see cref="CaptureWatcherScopes"/>.
        /// </summary>
        internal static ApiScope[] ReviewSiteScopes = new ApiScope[]
        {
            new ApiScope(IdentityApiResources.ReviewScopeScope, "Read which volumes a person is a Domain Expert for")
        };

        /// <summary>Scopes that only their dedicated clients may request.</summary>
        internal static IEnumerable<ApiScope> RestrictedScopes =>
            ReviewKitScopes.Concat(CaptureWatcherScopes).Concat(ReviewSiteScopes);

        internal static IEnumerable<string> RestrictedScopeNames => RestrictedScopes.Select(s => s.Name);

        /// <summary>
        /// ApiResource name used for Permissions WebApi introspection (client_id at /connect/introspect).
        /// Must match <see cref="StandardResources"/>; must not be the OAuth client id "api".
        /// </summary>
        public const string PermissionsApiResourceName = IdentityApiResources.PermissionsApiResourceName;

        internal readonly ApiResource[] StandardResources;

        internal IdentityResource[] StandardIdentityResources = new IdentityResource[]
        {
            new IdentityResources.OpenId(),
            new IdentityResources.Address(),
            new IdentityResources.Email(),
            new IdentityResources.Phone(),
            new IdentityResources.Profile(),
            // The user's ASP.NET roles as "role" claims; requested only by the review site, which admits Domain Experts.
            new IdentityResource(RolesScope, "Your roles", new[] { JwtClaimTypes.Role })
        };

        /// <summary>Identity scope carrying the user's roles (<see cref="Special.Roles"/>).</summary>
        public const string RolesScope = "roles";


        public IdentityServerCustomResourceStore(
            ApplicationDbContext context,
            IOptions<VikingIdentityServerOptions> serverOptions,
            ILogger<IdentityServerCustomResourceStore> logger)
        {
            var options = serverOptions.Value;
            _Secret = new Secret(options.GetClientSecret("api").Sha256());
            _context = context;
            _logger = logger;

            StandardResources = new ApiResource[]
            {
                new ApiResource(PermissionsApiResourceName, "Viking Annotation API")
                {
                    UserClaims = { JwtClaimTypes.Role, JwtClaimTypes.Id, JwtClaimTypes.Name},
                    ApiSecrets = { _Secret },
                    Scopes = options.ApiScopes.Select(s => s.Name).Append("Viking.Annotation")
                        .Concat(CaptureWatcherScopes.Concat(ReviewSiteScopes).Select(s => s.Name)).Distinct().ToArray()
                },
                // No ApiSecrets: its tokens are JWTs the review site validates against the issuer's keys with
                // audience review-kit-api, so it needs no introspection secret.
                new ApiResource(IdentityApiResources.ReviewKitApiResourceName, "Review site API")
                {
                    UserClaims = { JwtClaimTypes.Role, JwtClaimTypes.Id, JwtClaimTypes.Name},
                    Scopes = ReviewKitScopes.Select(s => s.Name).ToArray()
                },
            };
        }

        private static bool IsApiFacingResource(Resource r) =>
            ApiFacingResourceTypeIds.Contains(r.ResourceTypeId);

        /// <summary>
        /// Keeps only API-facing rows and collapses duplicate names so Duende discovery stays valid.
        /// Volume names stay usable as scope prefixes; when a volume shares its name with its own annotation
        /// server the two produce the same scopes, so the annotation server is kept without a warning.
        /// </summary>
        private List<Resource> SelectUniqueApiFacingResources(IEnumerable<Resource> resources)
        {
            var apiFacing = resources.Where(IsApiFacingResource).ToList();
            var duplicates = apiFacing
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Where(g => g.Count() > 1 && !IsAnnotationServerWithItsVolumes(g))
                .ToList();

            foreach (var group in duplicates)
            {
                _logger.LogWarning(
                    "Duplicate API-facing resource name {ResourceName} found for ids {ResourceIds}; using first entry only",
                    group.Key,
                    string.Join(", ", group.Select(r => r.Id)));
            }

            return apiFacing
                .GroupBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
                .Select(g => g.OrderBy(r => Array.IndexOf(ApiFacingResourceTypeIds, r.ResourceTypeId)).ThenBy(r => r.Id).First())
                .ToList();
        }

        private static bool IsAnnotationServerWithItsVolumes(IEnumerable<Resource> sameName)
        {
            var servers = sameName.OfType<AnnotationServer>().ToList();
            return servers.Count == 1
                && sameName.All(r => r is AnnotationServer || (r is AnnotationContext v && v.AnnotationServerId == servers[0].Id));
        }

        /// <summary>
        /// Converts a Resource to an ApiResource
        /// </summary>
        private ApiResource ResourceToResourceApi(Resource r)
        {
            return new ApiResource()
            {
                Name = r.Name,
                UserClaims = { JwtClaimTypes.Role, JwtClaimTypes.Id, JwtClaimTypes.Name },
                Description = r.Description,
                Scopes = r.AvailablePermissions.Select(permission => $"{r.Name}.{permission.PermissionId}").ToList(),
                ApiSecrets = { _Secret }
            };
        }

        /// <summary>
        /// Converts an IEnumerable of Resources to ApiResources
        /// </summary>
        private IEnumerable<ApiResource> ResourceToResourceApi(IEnumerable<Resource> resources)
        {
            return SelectUniqueApiFacingResources(resources).Select(ResourceToResourceApi);
        }

        /// <summary>
        /// This is a bit ambiguous, it expects only the resource name as it appears in the database column "Name".
        /// It does not work for apiscope names such as RC1.Annotate
        /// </summary>
        private async Task<IEnumerable<ApiResource>> FindApiResourcesByNameOnlyAsync(IEnumerable<string> apiResourceNames)
        {
            var resources = await _context.Resource.Include(r => r.ResourceType).ThenInclude(rt => rt.Permissions)
                .Where(r => ApiFacingResourceTypeIds.Contains(r.ResourceTypeId) && apiResourceNames.Contains(r.Name))
                .ToListAsync();

            return ResourceToResourceApi(resources);
        }

        public async Task<IEnumerable<ApiResource>> FindApiResourcesByNameAsync(IEnumerable<string> apiResourceNames)
        {
            if (apiResourceNames == null) throw new ArgumentNullException(nameof(apiResourceNames));

            var standard_resources = StandardResources.Where(r => apiResourceNames.Contains(r.Name)).ToList(); 
            
            var resource_scopes = ParseScopeNames(apiResourceNames).Where(r => r.ResourceName != null);

            var resource_names = resource_scopes.Select(r => r.ResourceName).ToList();

            var resources = await _context.Resource.Include(r => r.ResourceType).ThenInclude(rt => rt.Permissions)
                .Where(r => ApiFacingResourceTypeIds.Contains(r.ResourceTypeId) && resource_names.Contains(r.Name))
                .ToListAsync();

            standard_resources.AddRange(ResourceToResourceApi(resources));
            return standard_resources;
        }

        public async Task<IEnumerable<ApiResource>> FindApiResourcesByScopeNameAsync(IEnumerable<string> scopeNames)
        {
            if (scopeNames == null) throw new ArgumentNullException(nameof(scopeNames));

            var standard_resources = StandardResources.Where(r => r.Scopes.Any(s => scopeNames.Contains(s))).ToList();

            var remaining_scopes = scopeNames.Where(scope_name => standard_resources.Any(stand => stand.Scopes.Any(s => s == scope_name) == false)).ToList();

            var resourceNames = ParseScopeNames(remaining_scopes).Where(r => r.ResourceName != null).Select(r => r.ResourceName);

            var resources = await FindApiResourcesByNameOnlyAsync(resourceNames);

            standard_resources.AddRange(resources);
            return standard_resources;
        }
         

        public async Task<IEnumerable<ApiScope>> FindApiScopesByNameAsync(IEnumerable<string> scopeNames)
        {
            if (scopeNames == null) throw new ArgumentNullException(nameof(scopeNames));

            var scopeNameList = scopeNames.ToList();
            var standard_scopes = StandardScopes.Concat(RestrictedScopes).Where(s => scopeNameList.Contains(s.Name)).ToList();

            var resource_scope = ParseScopeNames(scopeNameList.Where(n => !RestrictedScopeNames.Contains(n)))
                .Where(r => r.ResourceName != null && !string.Equals(r.ResourceName, "Viking", StringComparison.OrdinalIgnoreCase))
                .ToList();

            if (resource_scope.Count == 0)
                return standard_scopes;

            var resourceNames = resource_scope.Select(r => r.ResourceName).Distinct().ToList();
            var api_resources = await FindApiResourcesByNameOnlyAsync(resourceNames);

            var resource_api_scopes = api_resources
                .SelectMany(r => r.Scopes.Where(s => scopeNameList.Contains(s)).Select(s => new ApiScope(s)));

            standard_scopes.AddRange(resource_api_scopes);
            return standard_scopes;
        }

        public Task<IEnumerable<IdentityResource>> FindIdentityResourcesByScopeNameAsync(IEnumerable<string> scopeNames)
        {
            return Task<IEnumerable<IdentityResource>>.Run(() => { return StandardIdentityResources.Where(sr => scopeNames.Contains(sr.Name)); });
        }

        private struct ResourceScope
        {
            public string ResourceName;
            public string ScopeName;
        }

        private IEnumerable<ResourceScope> ParseScopeNames(IEnumerable<string> scopeNames)
        {
            return scopeNames.Select(scope =>
            {
                var parts = scope.Split('.');
                if (parts.Length == 2)
                {
                    return new ResourceScope() { ResourceName = parts[0], ScopeName = parts[1] };
                }
                else if (parts.Length == 1)
                {
                    return new ResourceScope() { ScopeName = scope, ResourceName = null };
                }
                else
                {
                    return new ResourceScope() { ScopeName = null, ResourceName = null };
                }
            });
        }

        public async Task<Resources> GetAllResourcesAsync()
        {
            var resources = await _context.Resource
                                .Include(r => r.ResourceType).ThenInclude(rt => rt.Permissions)
                                .Where(r => ApiFacingResourceTypeIds.Contains(r.ResourceTypeId))
                                .ToListAsync();

            var uniqueResources = SelectUniqueApiFacingResources(resources);

            var results = uniqueResources.Select(r => new
            {
                ApiResource = ResourceToResourceApi(r),
                ApiScopes = r.AvailablePermissions.Select(p => new ApiScope()
                {
                    Name = $"{r.Name}.{p.PermissionId}",
                    Description = p.Description,
                    UserClaims = { JwtClaimTypes.Role, JwtClaimTypes.Id, JwtClaimTypes.Name }
                }).ToArray()
            }).ToList();

            var ApiScopes = results.SelectMany(r => r.ApiScopes).ToList();
            ApiScopes.AddRange(StandardScopes);
            ApiScopes.AddRange(RestrictedScopes);
              
            return new Resources(StandardIdentityResources,
                results.Select(r => r.ApiResource),
                ApiScopes.ToList()
                );
        }
    }
}
