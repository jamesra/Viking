namespace Viking.Identity.Server
{
    /// <summary>OAuth client ids issued by Identity Server.</summary>
    public static class VikingOAuthClients
    {
        /// <summary>Confidential backend for sbfsem-tools.com. With the SAM2 gallery clients, one of the only clients allowed to mint desktop launch codes from a bearer token.</summary>
        public const string SbfsemTools = "sbfsem-tools";

        /// <summary>SAM2 annotation gallery for TEM (tem.gallery.codepharm.net). May mint desktop launch codes.</summary>
        public const string GalleryTem = "sam2-gallery-tem";

        /// <summary>SAM2 annotation gallery for SEM (sem.gallery.codepharm.net). May mint desktop launch codes.</summary>
        public const string GallerySem = "sam2-gallery-sem";

        /// <summary>Review site browser client (authorization code + PKCE, openid profile). May not mint desktop launch codes.</summary>
        public const string ReviewKit = "review-kit";

        /// <summary>Review site agent on the workstation (client credentials, scope review.api only). May not mint desktop launch codes.</summary>
        public const string ReviewKitAgentWorkstation = "review-kit-agent-workstation";

        /// <summary>Review site agent on build2 (client credentials, scope review.api only). May not mint desktop launch codes.</summary>
        public const string ReviewKitAgentBuild2 = "review-kit-agent-build2";

        /// <summary>Review site agent for Pyre (client credentials, scope review.api only). May not mint desktop launch codes.</summary>
        public const string PyreReview = "pyre-review";

        /// <summary>NAS capture watcher (client credentials, scopes identity.volumes.create and identity.organizations.create only): registers volumes and lab units.</summary>
        public const string CaptureWatcher = "capture-watcher";
    }
}
