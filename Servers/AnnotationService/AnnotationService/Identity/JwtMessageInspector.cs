using System;
using System.IdentityModel.Tokens.Jwt;
using System.Linq;
using System.Security.Claims;
using System.ServiceModel;
using System.ServiceModel.Channels;
using System.ServiceModel.Dispatcher;
using System.Text;
using System.Threading;
using Microsoft.IdentityModel.Tokens;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using System.Configuration;
using System.Web;
// Use aliases to resolve ambiguous references
using MicrosoftSecurityToken = Microsoft.IdentityModel.Tokens.SecurityToken;
using MicrosoftSecurityTokenExpiredException = Microsoft.IdentityModel.Tokens.SecurityTokenExpiredException;
using MicrosoftSecurityTokenInvalidAudienceException = Microsoft.IdentityModel.Tokens.SecurityTokenInvalidAudienceException;
using MicrosoftSecurityTokenInvalidIssuerException = Microsoft.IdentityModel.Tokens.SecurityTokenInvalidIssuerException;
using MicrosoftSecurityTokenSignatureKeyNotFoundException = Microsoft.IdentityModel.Tokens.SecurityTokenSignatureKeyNotFoundException;
using log4net;
using System.Collections.Generic;
using System.Security.Principal;
using Viking.ProductVersioning;

namespace Annotation.Identity
{
    public class JwtMessageInspector : IDispatchMessageInspector
    {
        private readonly string _authority;
        private readonly string _audience;
        private readonly IConfigurationManager<OpenIdConnectConfiguration> _configurationManager;
        private readonly string _volumeName;
        private readonly bool _validateIssuer;
        private readonly bool _validateAudience;
        private readonly bool _validateLifetime;
        private readonly bool _validateIssuerSigningKey;
        private readonly string _discoveryAddress;

        /// <summary>Least time between two forced fetches of Identity's signing keys for a token whose key id is unknown.</summary>
        public static readonly TimeSpan KeyRefetchInterval = TimeSpan.FromMinutes(5);
        private readonly object _refetchLock = new();
        private DateTime _lastKeyRefetchUtc = DateTime.MinValue;
        private OpenIdConnectConfiguration _refetchedConfiguration;

        public JwtMessageInspector()
        {
            _authority = ConfigurationManager.AppSettings["IdentityServer:authority"] ?? "https://identity.codepharm.net:5001/";
            _audience = ConfigurationManager.AppSettings["IdentityServer:audience"] ?? "Viking.Annotation.API";
            _validateLifetime = SettingOrTrue("IdentityServer:validateLifetime");
            _validateIssuer = SettingOrTrue("IdentityServer:validateIssuer");
            _validateAudience = SettingOrTrue("IdentityServer:validateAudience");
            _validateIssuerSigningKey = SettingOrTrue("IdentityServer:validateIssuerSigningKey");

            // Cache volume name at initialization (read once, use many times)
            _volumeName = ConfigurationManager.AppSettings["VolumeName"] ?? ConfigurationManager.AppSettings["DatabaseName"] ?? "Unknown";

            // Set up automatic retrieval of signing keys from Identity Server's discovery endpoint
            _discoveryAddress = $"{_authority.TrimEnd('/')}/.well-known/openid-configuration";
            _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                _discoveryAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever());
        }

        public JwtMessageInspector(string Authority,
                                   string Audience,
                                   bool ValidateIssuer = true,
                                   bool ValidateIssuerSigningKey = true,
                                   bool ValidateAudience = true,
                                   bool ValidateLifetime = true)
        {
            _authority = Authority;
            _audience = Audience;
            _validateAudience = ValidateAudience;
            _validateLifetime = ValidateLifetime;
            _validateIssuer = ValidateIssuer;
            _validateIssuerSigningKey = ValidateIssuerSigningKey;

            // Cache volume name at initialization (read once, use many times)
            _volumeName = ConfigurationManager.AppSettings["VolumeName"] ?? ConfigurationManager.AppSettings["DatabaseName"] ?? "Unknown";

            // Set up automatic retrieval of signing keys from Identity Server's discovery endpoint
            _discoveryAddress = $"{_authority.TrimEnd('/')}/.well-known/openid-configuration";
            _configurationManager = new ConfigurationManager<OpenIdConnectConfiguration>(
                _discoveryAddress,
                new OpenIdConnectConfigurationRetriever(),
                new HttpDocumentRetriever());
        }

        /// <summary>An appSettings switch that is on unless it is set to "false".</summary>
        private static bool SettingOrTrue(string key) =>
            !bool.TryParse(ConfigurationManager.AppSettings[key], out bool value) || value;

        /// <summary>
        /// The audience Identity puts in the Viking clients' tokens: the scope resource every Viking sign-in and launch
        /// exchange requests. Accepted besides the configured <c>IdentityServer:audience</c>.
        /// </summary>
        public const string VikingAnnotationAudience = "Viking.Annotation";

        /// <summary>The audiences a token may carry: the configured one and <see cref="VikingAnnotationAudience"/>.</summary>
        internal static string[] ValidAudiencesFor(string configuredAudience) =>
            new[] { configuredAudience, VikingAnnotationAudience }
                .Where(a => !string.IsNullOrWhiteSpace(a))
                .Distinct(StringComparer.Ordinal)
                .ToArray();

        public object AfterReceiveRequest(ref Message request, IClientChannel channel, InstanceContext instanceContext)
        {
            System.Diagnostics.Debug.WriteLine($"===== JwtMessageInspector.AfterReceiveRequest() CALLED =====");
            try
            {
                // Extract JWT token from the request
                var token = ExtractTokenFromMessage(request);

                if (!string.IsNullOrEmpty(token))
                {
                    // Validate the JWT token
                    var principal = ValidateToken(token);

                    if (principal != null)
                    {
                        // Convert ClaimsPrincipal to GenericPrincipal with roles for WCF compatibility
                        var wcfPrincipal = ConvertToGenericPrincipal(principal);

                        // Set the principal in the operation context
                        if (OperationContext.Current != null)
                        {
                            System.Diagnostics.Debug.WriteLine($"JwtMessageInspector: Setting Principal in IncomingMessageProperties");
                            OperationContext.Current.IncomingMessageProperties["Principal"] = wcfPrincipal;
                            System.Diagnostics.Debug.WriteLine($"JwtMessageInspector: Principal set. Key exists: {OperationContext.Current.IncomingMessageProperties.ContainsKey("Principal")}");
                        }
                        else
                        {
                            System.Diagnostics.Debug.WriteLine($"JwtMessageInspector: WARNING - OperationContext.Current is NULL!");
                        }

                        // Also set it in the HttpContext if available
                        if (HttpContext.Current != null)
                            HttpContext.Current.User = wcfPrincipal;

                        // Set Thread.CurrentPrincipal directly (backup in case RoleAuthorizationManager doesn't run)
                        Thread.CurrentPrincipal = wcfPrincipal;
                        System.Diagnostics.Debug.WriteLine($"JwtMessageInspector: Thread.CurrentPrincipal set to user '{wcfPrincipal.Identity?.Name}'");
                    }
                    else
                    {
                        System.Diagnostics.Debug.WriteLine($"JwtMessageInspector: WARNING - Principal from ValidateToken is NULL!");
                    }
                }
            }
            catch (Exception ex)
            {
                // Logged, not thrown, so the request goes on unauthenticated and the role check refuses it.
                IdentityLog.Write(_volumeName, "inspector", $"JWT inspection error: {ex.GetType().Name}: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Stamps <c>X-Service-Version</c> on HTTP replies so callers can see which
        /// AnnotationService build answered. Must not throw: a fault here would replace
        /// the operation reply. Runs on the identity-server endpoint behavior.
        /// </summary>
        public void BeforeSendReply(ref Message reply, object correlationState)
        {
            if (reply == null)
                return;

            try
            {
                HttpResponseMessageProperty httpResponse;
                if (reply.Properties.ContainsKey(HttpResponseMessageProperty.Name))
                {
                    httpResponse = (HttpResponseMessageProperty)reply.Properties[HttpResponseMessageProperty.Name];
                }
                else
                {
                    httpResponse = new HttpResponseMessageProperty();
                    reply.Properties.Add(HttpResponseMessageProperty.Name, httpResponse);
                }

                httpResponse.Headers["X-Service-Version"] = ProductVersion.VersionOf(typeof(JwtMessageInspector).Assembly);
            }
            catch (Exception)
            {
                // Version is advisory. Never fail the reply because the header could not be set.
            }
        }

        private string ExtractTokenFromMessage(Message message)
        {
            try
            {
                // Method 1: Try to extract from HTTP headers
                if (message.Properties.ContainsKey("httpRequest"))
                {
                    if (message.Properties["httpRequest"] is HttpRequestMessageProperty httpRequest)
                    {
                        var authHeader = httpRequest.Headers["Authorization"];
                        if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer "))
                        {
                            return authHeader.Substring("Bearer ".Length);
                        }
                    }
                }

                // Method 2: Try to extract from custom headers
                if (message.Properties.ContainsKey("httpRequest"))
                {
                    if (message.Properties["httpRequest"] is HttpRequestMessageProperty httpRequest)
                    {
                        var token = httpRequest.Headers["X-JWT-Token"];
                        if (!string.IsNullOrEmpty(token))
                        {
                            return token;
                        }
                    }
                }

                // Method 3: Try to extract from message headers
                var headerIndex = message.Headers.FindHeader("Authorization", "http://schemas.xmlsoap.org/ws/2005/05/identity/claims");
                if (headerIndex >= 0)
                {
                    var authHeader = message.Headers.GetHeader<string>(headerIndex);
                    if (!string.IsNullOrEmpty(authHeader) && authHeader.StartsWith("Bearer "))
                    {
                        return authHeader.Substring("Bearer ".Length);
                    }
                }

                // Method 4: Try to extract from custom message header
                var tokenHeaderIndex = message.Headers.FindHeader("JWTToken", "http://schemas.microsoft.com/ws/2005/05/identity/claims");
                if (tokenHeaderIndex >= 0)
                {
                    return message.Headers.GetHeader<string>(tokenHeaderIndex);
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Debug.WriteLine($"Error extracting token: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// Roles for specific volumes are encoded as scope claims with the format: <VolumeName>.<RoleName> 
        /// </summary>
        /// <param name="claimsPrincipal"></param>
        /// <returns></returns>
        private System.Security.Principal.GenericPrincipal ConvertToGenericPrincipal(ClaimsPrincipal claimsPrincipal)
        {
            // Debug: Log ALL claims in the token
            System.Diagnostics.Debug.WriteLine($"===== JWT Token Claims =====");
            System.Diagnostics.Debug.WriteLine($"Volume Name: '{_volumeName}'");
            System.Diagnostics.Debug.WriteLine($"All claims in token:");
            foreach (var claim in claimsPrincipal.Claims)
            {
                System.Diagnostics.Debug.WriteLine($"  Type: '{claim.Type}' = Value: '{claim.Value}'");
            }
            System.Diagnostics.Debug.WriteLine($"===========================");

            // Extract role claims from the JWT token
            // Common role claim types used by Identity Server / OpenID Connect:
            // - "role" (standard claim)
            // - "http://schemas.microsoft.com/ws/2008/06/identity/claims/role" (Windows claim)
            var roleClaims = claimsPrincipal.FindAll(c =>
                c.Type == "role" ||
                c.Type == ClaimTypes.Role ||
                c.Type == "http://schemas.microsoft.com/ws/2008/06/identity/claims/role");

            List<Claim> scopeClaims = [.. claimsPrincipal.FindAll(c => c.Type == "scope").Where(c => c.Value.StartsWith(this._volumeName?.Replace(' ', '-') ?? string.Empty))];

            // Debug: Log all scope claims
            System.Diagnostics.Debug.WriteLine($"Found {scopeClaims.Count} scope claims for volume '{_volumeName}':");
            foreach (var claim in scopeClaims)
            {
                System.Diagnostics.Debug.WriteLine($"  - {claim.Value}");
            }

            //Remove the name of the volume from the scope and save the name of the role
            int volumeNameLength = (_volumeName?.Replace(' ', '-') ?? string.Empty).Length;
            var volumeRoleClaims = scopeClaims.Select(c => c.Value.Substring(volumeNameLength + 1));

            List<string> roles = [.. roleClaims.Select(c => c.Value)];
            roles.AddRange(volumeRoleClaims);

            // Map JWT role names to service role names
            // "admin" (volume-specific role) → "Review" (service role name)
            for (int i = 0; i < roles.Count; i++)
            {
                if (roles[i].Equals("admin", StringComparison.OrdinalIgnoreCase))
                {
                    var originalRole = roles[i];
                    roles[i] = "Review";
                    System.Diagnostics.Debug.WriteLine($"Mapped role '{originalRole}' -> 'Review'");
                }
            }

            // Debug: Log all extracted roles
            System.Diagnostics.Debug.WriteLine($"Total roles extracted: {roles.Count}");
            foreach (var role in roles)
            {
                System.Diagnostics.Debug.WriteLine($"  - Role: '{role}'");
            }

            // Preserve the original ClaimsIdentity from the JWT token
            // Create a new ClaimsIdentity with proper NameClaimType so Identity.Name works correctly
            ClaimsIdentity originalIdentity = claimsPrincipal.Identity as ClaimsIdentity;

            // Create new ClaimsIdentity with the name claim type specified
            // This ensures Identity.Name property gets populated from the "name" claim
            ClaimsIdentity identity = new(
                originalIdentity.Claims,
                originalIdentity.AuthenticationType,
                nameType: "name",  // Tell it to use "name" claim for Identity.Name
                roleType: ClaimTypes.Role
            );

            // Add role claims for volume-specific roles (these aren't in the original claims)
            foreach (var role in roles)
            {
                // Only add if not already present to avoid duplicates
                if (!identity.HasClaim(ClaimTypes.Role, role) && !identity.HasClaim("role", role))
                {
                    identity.AddClaim(new Claim(ClaimTypes.Role, role));
                }
            }

            var userName = identity.Name ?? "Unknown";
            System.Diagnostics.Debug.WriteLine($"Extracted username from identity: '{userName}'");

            // Create a ClaimsPrincipal (preserves all claims from the token)
            ClaimsPrincipal claimsPrincipalWithRoles = new(identity);

            // For WCF compatibility, we also create a GenericPrincipal wrapper
            GenericPrincipal genericPrincipal = new(identity, [.. roles]);

            System.Diagnostics.Debug.WriteLine($"JWT Principal created for user '{userName}' with roles: {string.Join(", ", roles)} [Volume: {_volumeName}]");

            return genericPrincipal;
        }

        private ClaimsPrincipal ValidateToken(string token)
        {
            try
            {
                // Retrieve the OpenID Connect configuration (includes signing keys)
                var discoveryDocument = _configurationManager.GetConfigurationAsync(CancellationToken.None).Result;

                // Create token validation parameters with the signing keys from Identity Server
                TokenValidationParameters tokenValidationParameters = new()
                {
                    ValidateIssuerSigningKey = this._validateIssuerSigningKey,
                    IssuerSigningKeys = SigningKeysFor(token, discoveryDocument),
                    ValidateIssuer = this._validateIssuer,
                    ValidIssuer = discoveryDocument.Issuer, // Use issuer from discovery document (includes correct trailing slash)
                    ValidateAudience = this._validateAudience,
                    ValidAudiences = ValidAudiencesFor(_audience),
                    ValidateLifetime = this._validateLifetime,
                    ClockSkew = TimeSpan.FromMinutes(5)
                };

                JwtSecurityTokenHandler tokenHandler = new();

                // Validate the token
                var principal = tokenHandler.ValidateToken(token, tokenValidationParameters, out MicrosoftSecurityToken validatedToken);

                if (validatedToken != null)
                {
                    // Additional validation if needed
                    if (validatedToken is JwtSecurityToken jwtToken)
                    {
                        // You can add additional validation here
                        // For example, check specific claims, roles, etc.

                        // Example: Check if token has required role
                        var roleClaim = principal.FindFirst("role") ?? principal.FindFirst("http://schemas.microsoft.com/ws/2008/06/identity/claims/role");
                        if (roleClaim is null)
                        {
                            // Log warning or handle as needed
                            System.Diagnostics.Debug.WriteLine("Token does not contain role claim");
                        }
                    }

                    return principal;
                }
            }
            catch (MicrosoftSecurityTokenExpiredException)
            {
                // Routine: clients refresh their token. Not worth an event log entry.
                System.Diagnostics.Debug.WriteLine("JWT token has expired");
            }
            catch (MicrosoftSecurityTokenInvalidAudienceException ex)
            {
                IdentityLog.Write(_volumeName, "audience", $"token refused, invalid audience (expected '{_audience}'): {ex.Message}");
            }
            catch (MicrosoftSecurityTokenInvalidIssuerException ex)
            {
                IdentityLog.Write(_volumeName, "issuer", $"token refused, invalid issuer: {ex.Message}");
            }
            catch (MicrosoftSecurityTokenSignatureKeyNotFoundException ex)
            {
                IdentityLog.Write(_volumeName, "key", $"token refused, signing key not found at {_discoveryAddress}: {ex.Message}");
            }
            catch (Exception ex)
            {
                IdentityLog.Write(_volumeName, "other", $"token refused: {ex.GetType().Name}: {ex.Message}");
            }

            return null;
        }

        /// <summary>
        /// The signing keys to validate <paramref name="token"/> with. When its key id is in neither the cached discovery
        /// document nor the last forced fetch, Identity's keys are fetched again (at most once per
        /// <see cref="KeyRefetchInterval"/>) and the cache is told to refresh. Without this a renewed Identity signing
        /// certificate was refused for up to the cache lifetime (12 h) until the app pool was recycled.
        /// </summary>
        private IEnumerable<SecurityKey> SigningKeysFor(string token, OpenIdConnectConfiguration current)
        {
            string kid;
            try
            {
                kid = new JwtSecurityTokenHandler().ReadJwtToken(token).Header.Kid;
            }
            catch (Exception)
            {
                return current.SigningKeys; // malformed: ValidateToken reports it
            }

            lock (_refetchLock)
            {
                IEnumerable<string> known = current.SigningKeys.Select(k => k.KeyId)
                    .Concat(_refetchedConfiguration?.SigningKeys.Select(k => k.KeyId) ?? Enumerable.Empty<string>());

                if (ShouldRefetchKeys(kid, known, DateTime.UtcNow, _lastKeyRefetchUtc, KeyRefetchInterval))
                {
                    _lastKeyRefetchUtc = DateTime.UtcNow;
                    try
                    {
                        _refetchedConfiguration = OpenIdConnectConfigurationRetriever
                            .GetAsync(_discoveryAddress, new HttpDocumentRetriever(), CancellationToken.None).Result;
                        _configurationManager.RequestRefresh();
                        bool found = _refetchedConfiguration.SigningKeys.Any(k => k.KeyId == kid);
                        IdentityLog.Write(_volumeName, "refetch",
                            $"signing key '{kid}' was not cached; fetched Identity's keys again ({_refetchedConfiguration.SigningKeys.Count} keys, key {(found ? "found" : "still missing")})",
                            found ? System.Diagnostics.EventLogEntryType.Information : System.Diagnostics.EventLogEntryType.Warning);
                    }
                    catch (Exception ex)
                    {
                        IdentityLog.Write(_volumeName, "refetch", $"signing key '{kid}' was not cached and fetching {_discoveryAddress} failed: {ex.GetBaseException().Message}");
                    }
                }

                if (_refetchedConfiguration is null)
                    return current.SigningKeys;

                HashSet<string> currentIds = new(current.SigningKeys.Select(k => k.KeyId).Where(id => id != null), StringComparer.Ordinal);
                return [.. current.SigningKeys, .. _refetchedConfiguration.SigningKeys.Where(k => k.KeyId is null || !currentIds.Contains(k.KeyId))];
            }
        }

        /// <summary>
        /// True when a token's key id is set, matches none of the known keys, and the last forced fetch is at least
        /// <paramref name="minInterval"/> old. Public for tests.
        /// </summary>
        public static bool ShouldRefetchKeys(string kid, IEnumerable<string> knownKeyIds, DateTime nowUtc, DateTime lastRefetchUtc, TimeSpan minInterval)
        {
            if (string.IsNullOrEmpty(kid))
                return false;

            if (knownKeyIds != null && knownKeyIds.Contains(kid, StringComparer.Ordinal))
                return false;

            return nowUtc - lastRefetchUtc >= minInterval;
        }
    }
}