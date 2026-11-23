using System;

namespace Viking.Common
{
    /// <summary>
    /// Rules for the volume URLs users type, save as recent volumes, or pass on the command line and in deep links.
    /// Shared by <c>Viking.Common.Util</c> (Program start-up and deep-link normalisation) and the WPF volume picker,
    /// so a bare directory URL resolves to the same volume file everywhere.
    /// </summary>
    public static class VolumeUrls
    {
        /// <summary>
        /// File name Viking opens when a volume URL names a directory rather than a file.
        /// </summary>
        public const string DefaultVolumeFileName = "volume.vikingxml";

        /// <summary>
        /// Appends <see cref="DefaultVolumeFileName"/> to <paramref name="url"/> when its URI path has no dot, adding a
        /// '/' first if the string does not already end in one. A path with a dot anywhere (including a directory
        /// such as <c>/vol.1/sub</c>) is taken to name a file and returned unchanged.
        /// </summary>
        /// <param name="url">Absolute volume URL, or null.</param>
        /// <returns>null for null input; otherwise the URL, with the default file name appended when needed.</returns>
        /// <exception cref="UriFormatException"><paramref name="url"/> is not an absolute URI (including empty or
        /// whitespace). Callers that accept free text catch it.</exception>
        public static string AppendDefaultVolumeFilenameIfMissing(string url)
        {
            if (url is null)
                return null;

            Uri websiteUri = new Uri(url);
            string path = websiteUri.GetComponents(UriComponents.Path, UriFormat.SafeUnescaped);
            if (path.IndexOf('.') < 0)
            {
                if (!url.EndsWith("/"))
                    url += "/";

                url += DefaultVolumeFileName;
            }

            return url;
        }
    }
}
