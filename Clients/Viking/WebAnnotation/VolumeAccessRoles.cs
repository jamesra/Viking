using System;
using System.Collections.Generic;
using System.Text;
using Newtonsoft.Json.Linq;
using Viking.Common;
using Viking.UI;

namespace WebAnnotation
{
    /// <summary>
    /// Volume JWT roles used for first-run Auto Polygonize defaults and Review UI.
    /// Review and admin default on; annotate (and everyone else) default off.
    /// Login scopes use <see cref="IdentityEndpoints.ResolveScopeResourceName"/> — often
    /// Identity <c>AnnotationServerName</c>, which can differ from the volume display name.
    /// </summary>
    internal static class VolumeAccessRoles
    {
        /// <summary>
        /// True when the current session token (or legacy Admin access level) is review-class.
        /// Called by <see cref="Global.AnnotationSettings.AutoPolygonizeCircles"/> before the user has chosen,
        /// and by the Review Changes tab before it keeps itself visible.
        /// </summary>
        public static bool HasReviewAccess()
        {
            string? token = State.UserBearerToken?.AccessToken;
            string? volumeName = State.IdentityVolumeName ?? State.volume?.Name;
            string scopeResource = IdentityEndpoints.ResolveScopeResourceName(
                volumeName ?? string.Empty,
                AccessibleVolumeSession.AnnotationServerName);

            if (TokenGrantsReviewAccess(token, scopeResource))
                return true;

            // Display name can differ from AnnotationServerName; try both prefixes.
            if (!string.IsNullOrWhiteSpace(volumeName)
                && !string.Equals(volumeName, scopeResource, StringComparison.OrdinalIgnoreCase)
                && TokenGrantsReviewAccess(token, volumeName))
            {
                return true;
            }

            return string.Equals(State.userAccessLevel, "Admin", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        /// False only when the session token can be read and grants no role that may write annotations on this
        /// volume (annotate, write, modify, review, admin). An unreadable or missing token returns true: the client
        /// cannot tell, so it leaves the decision to the server, which still refuses a save without the right.
        /// Used to make the F7 Structure Type Manager read-only (review q001272).
        /// </summary>
        public static bool MayWriteAnnotations()
        {
            string? token = State.UserBearerToken?.AccessToken;
            if (!TryReadJwtPayload(token, out _))
                return true;

            string? volumeName = State.IdentityVolumeName ?? State.volume?.Name;
            string scopeResource = IdentityEndpoints.ResolveScopeResourceName(
                volumeName ?? string.Empty,
                AccessibleVolumeSession.AnnotationServerName);

            foreach (string role in EnumerateTokenRoles(token, scopeResource))
            {
                if (IsWriteClassRole(role))
                    return true;
            }

            if (!string.IsNullOrWhiteSpace(volumeName))
            {
                foreach (string role in EnumerateTokenRoles(token, volumeName))
                {
                    if (IsWriteClassRole(role))
                        return true;
                }
            }

            return HasReviewAccess();
        }

        private static readonly string[] WriteClassRoles = ["annotate", "write", "modify", "review", "admin"];

        /// <summary>
        /// A role that may save annotations and structure types: bare, or still prefixed by a resource name as in
        /// <see cref="IsReviewClassRole"/>.
        /// </summary>
        internal static bool IsWriteClassRole(string role)
        {
            if (string.IsNullOrWhiteSpace(role))
                return false;

            int sep = Math.Max(role.LastIndexOf('.'), role.LastIndexOf('/'));
            string suffix = sep >= 0 && sep < role.Length - 1 ? role.Substring(sep + 1) : role;
            return Array.Exists(WriteClassRoles, r => r.Equals(suffix, StringComparison.OrdinalIgnoreCase));
        }

        /// <summary>
        /// Review or admin on the volume token. Login requests scopes as <c>{resource}.{permission}</c>
        /// where resource is AnnotationServerName when Identity provides one.
        /// </summary>
        public static bool TokenGrantsReviewAccess(string? accessToken, string? volumeName)
        {
            foreach (string role in EnumerateTokenRoles(accessToken, volumeName))
            {
                if (IsReviewClassRole(role))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Roles from JWT <c>scope</c> and <c>role</c> claims. Volume scopes keep the suffix after <c>{volume}.</c>.
        /// </summary>
        public static IEnumerable<string> EnumerateTokenRoles(string? accessToken, string? volumeName)
        {
            if (!TryReadJwtPayload(accessToken, out JObject? payload) || payload is null)
                yield break;

            foreach (string raw in ReadClaimValues(payload, "scope"))
            {
                foreach (string part in raw.Split([' ', ','], StringSplitOptions.RemoveEmptyEntries))
                    yield return NormalizeVolumeRole(part, volumeName);
            }

            foreach (string role in ReadClaimValues(payload, "role"))
                yield return NormalizeVolumeRole(role, volumeName);
        }

        /// <summary>
        /// Bare <c>review</c>/<c>admin</c>, or a still-prefixed <c>Resource.review</c> when the strip
        /// name did not match the scope resource used at login.
        /// </summary>
        internal static bool IsReviewClassRole(string role)
        {
            if (string.IsNullOrWhiteSpace(role))
                return false;

            if (role.Equals("review", StringComparison.OrdinalIgnoreCase)
                || role.Equals("admin", StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }

            int sep = role.LastIndexOf('.');
            if (sep < 0)
                sep = role.LastIndexOf('/');
            if (sep < 0 || sep >= role.Length - 1)
                return false;

            string suffix = role.Substring(sep + 1);
            return suffix.Equals("review", StringComparison.OrdinalIgnoreCase)
                || suffix.Equals("admin", StringComparison.OrdinalIgnoreCase);
        }

        private static string NormalizeVolumeRole(string value, string? volumeName)
        {
            string role = value.Trim();
            if (string.IsNullOrEmpty(volumeName))
                return role;

            string prefixDot = volumeName + ".";
            if (role.StartsWith(prefixDot, StringComparison.OrdinalIgnoreCase))
                return role.Substring(prefixDot.Length);

            string prefixSlash = volumeName + "/";
            if (role.StartsWith(prefixSlash, StringComparison.OrdinalIgnoreCase))
                return role.Substring(prefixSlash.Length);

            return role;
        }

        private static IEnumerable<string> ReadClaimValues(JObject payload, string claimName)
        {
            JToken? token = payload[claimName];
            if (token is null)
                yield break;

            if (token.Type == JTokenType.Array)
            {
                foreach (JToken item in token)
                {
                    string text = item.ToString();
                    if (!string.IsNullOrWhiteSpace(text))
                        yield return text;
                }

                yield break;
            }

            string value = token.ToString();
            if (!string.IsNullOrWhiteSpace(value))
                yield return value;
        }

        private static bool TryReadJwtPayload(string? accessToken, out JObject? payload)
        {
            payload = null;
            if (string.IsNullOrWhiteSpace(accessToken))
                return false;

            string[] parts = accessToken.Split('.');
            if (parts.Length < 2)
                return false;

            try
            {
                string json = Encoding.UTF8.GetString(FromBase64Url(parts[1]));
                payload = JObject.Parse(json);
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        private static byte[] FromBase64Url(string value)
        {
            string padded = value.Replace('-', '+').Replace('_', '/');
            switch (padded.Length % 4)
            {
                case 2:
                    padded += "==";
                    break;
                case 3:
                    padded += "=";
                    break;
            }

            return Convert.FromBase64String(padded);
        }
    }
}
