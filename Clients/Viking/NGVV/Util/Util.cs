using System;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;

namespace Viking.Common
{
    public class Util
    {
        /// <summary>
        /// Builds the <c>viking://open?volumeName=…&amp;location=X,Y,Z,DS</c> link for a position in the open volume (the
        /// old ClickOnce <c>viking.application</c> address is gone). The volume is the Identity name the user signed in to,
        /// else the volume's own name. Called by <c>BookmarkUIObj.URI</c> (bookmark HTML export) on the UI thread.
        /// </summary>
        /// <remarks>Numbers use <see cref="CultureInfo.InvariantCulture"/> because the URL is machine-read; a comma decimal separator would corrupt <c>location=</c>.</remarks>
        public static string CoordinatesToURI(double X, double Y, int Z, double Downsample)
        {
            string volumeName = Viking.UI.State.IdentityVolumeName ?? Viking.UI.State.volume?.Name ?? string.Empty;
            return VikingDeepLinkParser.ProtocolScheme + "://open?" +
                   "volumeName=" + Uri.EscapeDataString(volumeName) + "&" +
                   "location=" + string.Join(",",
                       X.ToString("F1", CultureInfo.InvariantCulture),
                       Y.ToString("F1", CultureInfo.InvariantCulture),
                       Z.ToString(CultureInfo.InvariantCulture),
                       Downsample.ToString("F2", CultureInfo.InvariantCulture));
        }

        /// <summary>
        /// The position text Ctrl+C and the bookmark copy put on the clipboard. Invariant numbers, so the values can go
        /// straight into a <c>location=X,Y,Z,DS</c> link whatever the user's locale.
        /// </summary>
        public static string CoordinatesToCopyPaste(double X, double Y, int Z, double Downsample)
        {
            string clip = "X: " + X.ToString("F1", CultureInfo.InvariantCulture) + "\t" +
                          "Y: " + Y.ToString("F1", CultureInfo.InvariantCulture) + "\t" +
                          "Z: " + Z.ToString(CultureInfo.InvariantCulture) + "\t" +
                          "DS: " + Downsample.ToString("F2", CultureInfo.InvariantCulture);
            return clip;
        }

        /// <summary>
        /// Returns a single attribute of type from an object
        /// </summary>
        public static Attribute? GetAttribute(System.Type ObjType, System.Type AttribType)
        {
            MemberInfo info = ObjType;
            Attribute[] aAttributes = (Attribute[])info.GetCustomAttributes(AttribType, true);
            Debug.Assert(aAttributes.Length < 2);
            if (aAttributes.Length == 1)
                return aAttributes[0];

            return null;
        }

        /// <summary>
        /// Called by Program start-up and deep-link normalisation; see
        /// <see cref="VolumeUrls.AppendDefaultVolumeFilenameIfMissing"/> for the rule.
        /// </summary>
        /// <returns>null for null input.</returns>
        /// <exception cref="UriFormatException"><paramref name="url"/> is not an absolute URI.</exception>
        public static string AppendDefaultVolumeFilenameIfMissing(string url) =>
            VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url);
    }
}
