using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using Viking.Common;

namespace CommonTests
{
    /// <summary>
    /// Pins <see cref="VolumeUrls.AppendDefaultVolumeFilenameIfMissing"/>, the one rule Program start-up, deep-link
    /// normalisation and the WPF volume picker use to turn a directory URL into the volume file Viking opens:
    /// null stays null, a path whose last segment has a dot is left alone, any other path gains <c>volume.vikingxml</c>
    /// with exactly one '/', and text that is not an absolute URI throws <see cref="UriFormatException"/>.
    /// </summary>
    [TestClass]
    public class VolumeUrlsTests
    {
        private static readonly char[] SegmentChars = "abcdefghijklmnopqrstuvwxyzABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789-_".ToCharArray();

        private static Gen<string> Segment() =>
            from length in Gen.Choose(1, 16)
            from chars in Gen.ArrayOf(length, Gen.Elements(SegmentChars))
            select new string(chars);

        private static Gen<string> Origin() =>
            Gen.Elements("http://127.0.0.1:8080", "https://connectomes.utah.edu", "https://example.com", "http://data.local");

        private static readonly Arbitrary<string> DotFreeUrls =
            (from origin in Origin()
             from folders in Gen.ListOf(Segment()).Select(l => string.Join("/", l))
             from trailingSlash in Gen.Elements(false, true)
             select origin + (folders.Length == 0 ? string.Empty : "/" + folders) + (trailingSlash ? "/" : string.Empty))
            .ToArbitrary();

        private static readonly Arbitrary<string> UrlsWithDotInPath =
            (from origin in Origin()
             from before in Segment()
             from after in Segment()
             from extension in Gen.Elements(".vikingxml", ".VikingXML", ".xml", ".1")
             select $"{origin}/{before}/{after}{extension}")
            .ToArbitrary();

        /// <summary>Folder URLs whose folders have dots, ending in a folder: they still gain the file name.</summary>
        private static readonly Arbitrary<string> UrlsWithDottedFolders =
            (from origin in Origin()
             from folder in Segment()
             from extension in Gen.Elements(".v2", ".1")
             from tail in Gen.Elements("/", "/sub", "/sub/")
             select $"{origin}/{folder}{extension}{tail}")
            .ToArbitrary();

        [TestMethod]
        public void DottedFolder_Property_GainsTheDefaultFileName()
        {
            Prop.ForAll(UrlsWithDottedFolders, url =>
                VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url) == url + (url.EndsWith("/", StringComparison.Ordinal) ? "" : "/") + VolumeUrls.DefaultVolumeFileName)
                .QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void DefaultVolumeFileName_IsTheFileVikingOpensForADirectory()
        {
            Assert.AreEqual("volume.vikingxml", VolumeUrls.DefaultVolumeFileName);
        }

        [TestMethod]
        public void Null_ReturnsNull()
        {
            Assert.IsNull(VolumeUrls.AppendDefaultVolumeFilenameIfMissing(null));
        }

        [TestMethod]
        [DataRow("https://connectomes.utah.edu/kasthuri11", "https://connectomes.utah.edu/kasthuri11/volume.vikingxml", DisplayName = "no trailing slash")]
        [DataRow("https://connectomes.utah.edu/kasthuri11/", "https://connectomes.utah.edu/kasthuri11/volume.vikingxml", DisplayName = "trailing slash")]
        [DataRow("https://example.com", "https://example.com/volume.vikingxml", DisplayName = "host only")]
        [DataRow("https://example.com/", "https://example.com/volume.vikingxml", DisplayName = "root")]
        [DataRow("file:///C:/volumes/RC1", "file:///C:/volumes/RC1/volume.vikingxml", DisplayName = "local file URL")]
        [DataRow("https://example.com/RC1.v2/", "https://example.com/RC1.v2/volume.vikingxml", DisplayName = "dot in the folder, trailing slash")]
        [DataRow("https://example.com/vol.1/subdir", "https://example.com/vol.1/subdir/volume.vikingxml", DisplayName = "dot in a parent folder")]
        public void DotFreePath_GainsTheDefaultFileName(string url, string expected)
        {
            Assert.AreEqual(expected, VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url));
        }

        [TestMethod]
        [DataRow("https://example.com/data/volume.vikingxml", DisplayName = "default file")]
        [DataRow("http://rogue1.codepharm.net/RPC1/SliceToVolume.VikingXML", DisplayName = "other file, any case")]
        [DataRow("https://example.com/.hidden", DisplayName = "dot as the first character of the path")]
        public void PathWithADot_IsUnchanged(string url)
        {
            Assert.AreEqual(url, VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url));
        }

        [TestMethod]
        [DataRow("", DisplayName = "empty")]
        [DataRow("   ", DisplayName = "whitespace")]
        [DataRow("not a url", DisplayName = "free text")]
        [DataRow("data/RC1", DisplayName = "relative path")]
        public void NotAnAbsoluteUri_Throws(string url)
        {
            Assert.ThrowsException<UriFormatException>(() => VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url));
        }

        [TestMethod]
        public void DotFreePath_Property_AppendsExactlyOneSlashAndTheDefaultFileName()
        {
            Prop.ForAll(DotFreeUrls, url =>
            {
                string expected = url.EndsWith("/", StringComparison.Ordinal)
                    ? url + VolumeUrls.DefaultVolumeFileName
                    : url + "/" + VolumeUrls.DefaultVolumeFileName;
                return VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url) == expected;
            }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void Property_ResultIsAFixedPoint()
        {
            Prop.ForAll(DotFreeUrls, url =>
            {
                string once = VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url);
                return VolumeUrls.AppendDefaultVolumeFilenameIfMissing(once) == once;
            }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void PathWithADot_Property_IsUnchanged()
        {
            Prop.ForAll(UrlsWithDotInPath, url => VolumeUrls.AppendDefaultVolumeFilenameIfMissing(url) == url)
                .QuickCheckThrowOnFailure();
        }
    }
}
