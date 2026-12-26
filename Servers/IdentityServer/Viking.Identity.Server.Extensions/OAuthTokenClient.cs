using System;
using System.Security.Claims;

namespace Viking.Identity.Server
{
    /// <summary>
    /// Reads the OAuth client id from an introspected or JWT principal.
    /// Duende introspection uses <c>client_id</c>; some JWTs use <c>azp</c>.
    /// </summary>
    public static class OAuthTokenClient
    {
        /// <summary>Client id from <c>client_id</c>, <c>clientId</c>, or <c>azp</c>. Null when none are present.</summary>
        public static string GetClientId(ClaimsPrincipal user)
        {
            if (user == null)
                return null;

            return user.FindFirst("client_id")?.Value
                ?? user.FindFirst("clientId")?.Value
                ?? user.FindFirst("azp")?.Value;
        }

        /// <summary>
        /// True when the token carries <paramref name="scope"/>. JWTs list each scope as its own <c>scope</c> claim;
        /// some introspection responses give one space-separated <c>scope</c> claim.
        /// </summary>
        public static bool HasScope(ClaimsPrincipal user, string scope)
        {
            if (user == null || string.IsNullOrEmpty(scope))
                return false;

            foreach (var claim in user.FindAll("scope"))
            {
                foreach (var value in claim.Value.Split(' ', StringSplitOptions.RemoveEmptyEntries))
                {
                    if (string.Equals(value, scope, StringComparison.Ordinal))
                        return true;
                }
            }

            return false;
        }

        /// <summary>True when the token was issued to the sbfsem-tools confidential client.</summary>
        public static bool IsSbfsemTools(ClaimsPrincipal user) =>
            string.Equals(GetClientId(user), VikingOAuthClients.SbfsemTools, StringComparison.Ordinal);

        /// <summary>
        /// True when <paramref name="clientId"/> called with its own client-credentials token, which names no person
        /// (a token from a user's login has a subject).
        /// </summary>
        public static bool IsServiceTokenOf(ClaimsPrincipal user, string clientId) =>
            user != null
            && string.Equals(GetClientId(user), clientId, StringComparison.Ordinal)
            && user.FindFirst("sub") == null
            && user.FindFirst(ClaimTypes.NameIdentifier) == null;

        /// <summary>
        /// True when the token was issued to a confidential web client that may open the desktop client for its user:
        /// sbfsem-tools and the SAM2 annotation galleries. A generic Viking.Annotation token is not enough.
        /// </summary>
        public static bool CanMintLaunchCodes(ClaimsPrincipal user)
        {
            var clientId = GetClientId(user);
            return string.Equals(clientId, VikingOAuthClients.SbfsemTools, StringComparison.Ordinal)
                || string.Equals(clientId, VikingOAuthClients.GalleryTem, StringComparison.Ordinal)
                || string.Equals(clientId, VikingOAuthClients.GallerySem, StringComparison.Ordinal);
        }
    }
}
