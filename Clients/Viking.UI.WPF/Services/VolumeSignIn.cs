using System;
using System.Diagnostics;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Duende.IdentityModel.Client;
using Viking.Common;
using Viking.Tokens;
using Viking.UI.WPF.ViewModels;

#nullable enable

namespace Viking.UI.WPF.Services
{
    /// <summary>
    /// The steps of signing in to one volume that the login window and the headless clip recorder share: reading the
    /// volume's name and Identity API address from its VikingXML, and recording the Identity context (annotation server,
    /// export and OData addresses) for the session.
    /// </summary>
    public static class VolumeSignIn
    {
        /// <summary>The anonymous account's password, the login window's Anonymous button's default.</summary>
        public static string AnonymousPassword => Properties.Settings.Default.AnonymousPassword ?? "connectome";

        /// <summary>The Identity server the login window starts with (the user's last one, else identity.codepharm.net).</summary>
        public static string DefaultIdentityServerUrl =>
            string.IsNullOrWhiteSpace(Properties.Settings.Default.IdentityServerURL)
                ? "https://identity.codepharm.net:5001/"
                : Properties.Settings.Default.IdentityServerURL;

        /// <summary>
        /// Reads the volume name and the Identity API address (VolumeToEndpoint IdentityApi, else Authentication, resolved
        /// against <paramref name="identityServerUrl"/>) from the VikingXML at <paramref name="volumeUrl"/>.
        /// </summary>
        public static async Task<(string volumeName, Uri? identityApiUrl)> ReadVolumeXmlAsync(string volumeUrl, NetworkCredential? credentials, Uri? identityServerUrl)
        {
            var xmlDoc = await Viking.VolumeModel.Volume.LoadXDocumentAsync(volumeUrl, CancellationToken.None, credentials);

            var volumeElement = Viking.VolumeModel.Volume.GetVolumeElement(xmlDoc)
                ?? throw new Exception("Volume element not found in XML");

            var volumeName = volumeElement.Attributes()
                .FirstOrDefault(a => string.Compare(a.Name.LocalName, "name", StringComparison.OrdinalIgnoreCase) == 0)
                ?.Value;
            if (string.IsNullOrEmpty(volumeName))
                throw new Exception("Volume name not found in XML");

            var endpointElement = volumeElement.Elements().FirstOrDefault(d => d.Name == "VolumeToEndpoint");

            Uri? identityApiUrl = null;
            if (endpointElement != null)
            {
                var identityApiAttr = endpointElement.Attributes().FirstOrDefault(a => a.Name.LocalName == "IdentityApi")?.Value;
                if (!string.IsNullOrEmpty(identityApiAttr))
                    Uri.TryCreate(identityApiAttr, UriKind.Absolute, out identityApiUrl);

                if (identityApiUrl is null)
                {
                    var authAttr = endpointElement.Attributes().FirstOrDefault(a => a.Name.LocalName == "Authentication")?.Value;
                    if (!string.IsNullOrEmpty(authAttr))
                        Uri.TryCreate(authAttr, UriKind.Absolute, out identityApiUrl);
                }
            }

            identityApiUrl = IdentityEndpoints.ResolvePermissionsApiUrl(identityApiUrl, identityServerUrl);
            Trace.WriteLine($"[VolumeSignIn] Identity API URL: {identityApiUrl}");
            return (volumeName!, identityApiUrl);
        }

        /// <summary>
        /// Records the volume's Identity context for the session: its default annotation server, or <paramref name="choice"/>
        /// when the user picked another.
        /// </summary>
        public static void ApplyAccessibleVolumeSession(UserResourcePermissions? accessibleVolume, AnnotationServerChoice? choice = null)
        {
            if (accessibleVolume is null)
                return;

            AccessibleVolumeSession.AnnotationContextId = accessibleVolume.Id;
            AccessibleVolumeSession.SetAnnotationEndpointFromIdentity(choice?.AnnotationEndpoint ?? accessibleVolume.AnnotationEndpoint);
            AccessibleVolumeSession.SetAnnotationServerNameFromIdentity(choice?.Name ?? accessibleVolume.AnnotationServerName);
            AccessibleVolumeSession.SetServiceUrlsFromIdentity(
                choice?.ExportEndpoint ?? accessibleVolume.ExportEndpoint,
                choice?.ODataEndpoint ?? accessibleVolume.ODataEndpoint);
            if (AccessibleVolumeSession.AnnotationServiceEndpoint != null)
                Trace.WriteLine($"[VolumeSignIn] Using Identity AnnotationEndpoint: {AccessibleVolumeSession.AnnotationServiceEndpoint}");

            if (!string.IsNullOrWhiteSpace(AccessibleVolumeSession.AnnotationServerName))
                Trace.WriteLine($"[VolumeSignIn] Identity AnnotationServerName (scope resource): {AccessibleVolumeSession.AnnotationServerName}");
        }

        /// <summary>
        /// Signs in to the volume at <paramref name="volumeUrl"/> as the anonymous account, with no window: gets the
        /// volume-scoped token, records the Identity context and installs the token for the annotation service
        /// (<see cref="TokenInjector"/>). Returns the volume's name and token. Throws with the reason when it fails.
        /// </summary>
        public static async Task<(string volumeName, TokenResponse volumeToken)> SignInAnonymouslyAsync(string volumeUrl, Uri identityServerUrl)
        {
            AccessibleVolumeSession.Clear();
            NetworkCredential credentials = new("anonymous", AnonymousPassword);
            var (volumeName, identityApiUrl) = await ReadVolumeXmlAsync(volumeUrl, credentials, identityServerUrl);

            var (_, volumeToken, accessibleVolume) = await VolumeAuthHelper.RequestVolumeBearerTokenWithApiTokenAsync(
                credentials.UserName,
                credentials.Password,
                volumeName,
                identityApiUrl,
                identityServerUrl,
                requireReviewRights: false,
                clientSecret: IdentityAppSettings.ClientSecret);

            if (volumeToken is null || string.IsNullOrEmpty(volumeToken.AccessToken))
                throw new Exception($"Identity returned no token for volume {volumeName}.");

            ApplyAccessibleVolumeSession(accessibleVolume);
            // A long recording outlives the token, so it renews itself with the same account.
            string annotationServerName = AccessibleVolumeSession.AnnotationServerName;
            TokenRenewal.Install(volumeToken, _ => VolumeAuthHelper.RequestVolumeBearerTokenAsync(
                credentials.UserName,
                credentials.Password,
                volumeName,
                identityApiUrl,
                identityServerUrl,
                requireReviewRights: false,
                clientSecret: IdentityAppSettings.ClientSecret,
                annotationServerName: annotationServerName));
            TokenInjector.BearerTokenAuthority = identityServerUrl.ToString();
            return (volumeName, volumeToken);
        }
    }
}
