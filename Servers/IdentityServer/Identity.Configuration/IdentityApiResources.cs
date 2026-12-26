namespace Viking.Identity.Server
{
    /// <summary>
    /// Shared OAuth resource names used by the issuer and the Permissions Web API.
    /// </summary>
    public static class IdentityApiResources
    {
        /// <summary>
        /// ApiResource name for Permissions API introspection (HTTP basic client_id at /connect/introspect).
        /// Must match the issuer ApiResource that lists scope Viking.Annotation; must not be OAuth client id "api".
        /// </summary>
        public const string PermissionsApiResourceName = "Viking.Annotation";

        /// <summary>
        /// ApiResource of the review site's API. Access tokens for <see cref="ReviewApiScope"/> carry it as their
        /// audience (aud).
        /// </summary>
        public const string ReviewKitApiResourceName = "review-kit-api";

        /// <summary>The only scope of <see cref="ReviewKitApiResourceName"/>; granted only to the review-kit agent clients.</summary>
        public const string ReviewApiScope = "review.api";

        /// <summary>
        /// Scope of the WebApi's volume registration endpoints (POST/GET /api/volumes, GET /api/organizationalUnits).
        /// Part of <see cref="PermissionsApiResourceName"/>, so its tokens carry that audience; granted only to the
        /// capture-watcher client.
        /// </summary>
        public const string VolumeCreateScope = "identity.volumes.create";

        /// <summary>Scope of POST /api/organizationalUnits; like <see cref="VolumeCreateScope"/>, capture-watcher only.</summary>
        public const string OrganizationCreateScope = "identity.organizations.create";

        /// <summary>
        /// Scope of the WebApi's GET /api/review-scope. Part of <see cref="PermissionsApiResourceName"/> like
        /// <see cref="VolumeCreateScope"/>; granted only to the review-kit client, not to the review agents.
        /// </summary>
        public const string ReviewScopeScope = "review.scope";
    }
}
