using System;
using System.Reflection;
using System.Runtime.Serialization;
using FsCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;
using Viking.UI;
using Viking.ViewModels;
using Viking.VolumeModel;

namespace VikingCoreTests
{
    /// <summary>
    /// Pins bookmark and copy-link helpers on <see cref="Util"/>:
    /// <see cref="Util.CoordinatesToURI"/> (deep-link query string with the open volume host),
    /// <see cref="Util.CoordinatesToCopyPaste"/> (tab-separated coordinate clipboard text), and
    /// <see cref="Util.GetAttribute"/> (single custom attribute lookup on a type).
    /// </summary>
    [TestClass]
    public class UtilCoordinatesAndAttributeTests
    {
        private VolumeViewModel? _savedVolume;

        [TestInitialize]
        public void SaveVolume()
        {
            _savedVolume = State.volume;
            _savedIdentityVolumeName = State.IdentityVolumeName;
        }

        [TestCleanup]
        public void RestoreVolume()
        {
            State.volume = _savedVolume;
            State.IdentityVolumeName = _savedIdentityVolumeName;
        }

        private string? _savedIdentityVolumeName;

        private static VolumeViewModel CreateVolumeWithHost(string host)
        {
            Volume volume = (Volume)FormatterServices.GetUninitializedObject(typeof(Volume));
            FieldInfo? hostField = typeof(Volume).GetField("_Host", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(hostField, "Volume._Host field must exist for URI tests.");
            hostField.SetValue(volume, host);

            VolumeViewModel viewModel =
                (VolumeViewModel)FormatterServices.GetUninitializedObject(typeof(VolumeViewModel));
            FieldInfo? volumeField = typeof(VolumeViewModel).GetField(
                "_Volume",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(volumeField, "VolumeViewModel._Volume field must exist for URI tests.");
            volumeField.SetValue(viewModel, volume);
            return viewModel;
        }

        [PropertyPage(typeof(string))]
        private sealed class TypeWithOnePropertyPage
        {
        }

        private sealed class TypeWithNoCustomAttributes
        {
        }

        private sealed class UnrelatedMarkerAttribute : Attribute
        {
        }

        [UnrelatedMarker]
        private sealed class TypeWithUnrelatedAttribute
        {
        }

        [TestMethod]
        public void CoordinatesToCopyPaste_Example_UsesTabSeparatedLabelsAndFormats()
        {
            const string expected = "X: 123456.8\tY: 89012.3\tZ: 42\tDS: 16.00";
            Assert.AreEqual(expected, Util.CoordinatesToCopyPaste(123456.789, 89012.345, 42, 16));
        }

        [TestMethod]
        public void CoordinatesToURI_Example_IsVikingOpenLinkWithVolumeNameAndLocation()
        {
            State.volume = CreateVolumeWithHost("connectomes.utah.edu/kasthuri11");
            State.IdentityVolumeName = "RC 1";

            Assert.AreEqual("viking://open?volumeName=RC%201&location=123456.8,89012.3,42,16.00",
                Util.CoordinatesToURI(123456.789, 89012.345, 42, 16));
        }

        [TestMethod]
        public void CoordinatesToURI_RoundTripsThroughDeepLinkParser()
        {
            State.volume = CreateVolumeWithHost("connectomes.utah.edu/kasthuri11");
            State.IdentityVolumeName = "RC1";

            Assert.IsTrue(Viking.VikingDeepLinkParser.TryParse(Util.CoordinatesToURI(1.5, 2.5, 3, 4), out Viking.VikingDeepLink? link));
            Assert.AreEqual("RC1", link!.VolumeName);
            Assert.AreEqual("1.5", link.Place["X"]);
            Assert.AreEqual("2.5", link.Place["Y"]);
            Assert.AreEqual("3", link.Place["Z"]);
            Assert.AreEqual("4.00", link.Place["DS"]);
        }

        [TestMethod]
        public void CoordinatesToURI_CommaDecimalCulture_StillUsesInvariantNumbers()
        {
            State.volume = CreateVolumeWithHost("connectomes.utah.edu/kasthuri11");
            State.IdentityVolumeName = "RC1";
            System.Globalization.CultureInfo saved = System.Globalization.CultureInfo.CurrentCulture;
            try
            {
                System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
                string uri = Util.CoordinatesToURI(123456.789, 89012.345, 42, 16);
                StringAssert.EndsWith(uri, "location=123456.8,89012.3,42,16.00");
                Assert.AreEqual("X: 123456.8\tY: 89012.3\tZ: 42\tDS: 16.00", Util.CoordinatesToCopyPaste(123456.789, 89012.345, 42, 16));
            }
            finally
            {
                System.Globalization.CultureInfo.CurrentCulture = saved;
            }
        }

        [TestMethod]
        public void GetAttribute_SinglePropertyPage_ReturnsInstance()
        {
            Attribute? attrib = Util.GetAttribute(typeof(TypeWithOnePropertyPage), typeof(PropertyPageAttribute));
            Assert.IsNotNull(attrib);
            Assert.IsInstanceOfType(attrib, typeof(PropertyPageAttribute));
            Assert.AreEqual(typeof(string), ((PropertyPageAttribute)attrib).TargetType);
        }

        [TestMethod]
        public void GetAttribute_NoMatchingAttribute_ReturnsNull()
        {
            Assert.IsNull(Util.GetAttribute(typeof(TypeWithNoCustomAttributes), typeof(PropertyPageAttribute)));
            Assert.IsNull(Util.GetAttribute(typeof(TypeWithUnrelatedAttribute), typeof(PropertyPageAttribute)));
        }

        private static Gen<double> VolumeCoordinateGen() =>
            Gen.Choose(0, 999_999_999).Select(i => i / 10.0);

        private static Gen<double> DownsampleGen() =>
            Gen.Choose(1, 10_000).Select(i => i / 100.0);

        private static Gen<(double X, double Y, int Z, double Downsample)> CoordinateSampleGen() =>
            from x in VolumeCoordinateGen()
            from y in VolumeCoordinateGen()
            from z in Gen.Choose(-1000, 5000)
            from ds in DownsampleGen()
            select (x, y, z, ds);

        [TestMethod]
        public void CoordinatesToCopyPaste_AlwaysUsesExpectedLabelsAndTabSeparators()
        {
            Prop.ForAll(Arb.From(CoordinateSampleGen()), sample =>
                {
                    (double x, double y, int z, double ds) = sample;
                    string clip = Util.CoordinatesToCopyPaste(x, y, z, ds);
                    Assert.IsTrue(clip.StartsWith("X: ", StringComparison.Ordinal));
                    Assert.IsTrue(clip.Contains("\tY: ", StringComparison.Ordinal));
                    Assert.IsTrue(clip.Contains("\tZ: ", StringComparison.Ordinal));
                    Assert.IsTrue(clip.Contains("\tDS: ", StringComparison.Ordinal));
                    Assert.AreEqual(
                        FormattableString.Invariant($"X: {x:F1}\tY: {y:F1}\tZ: {z}\tDS: {ds:F2}"),
                        clip);
                }).QuickCheckThrowOnFailure();
        }

        [TestMethod]
        public void CoordinatesToURI_AnyPosition_LocationHoldsInvariantNumbers()
        {
            State.volume = CreateVolumeWithHost("data.example.org/testvolume");
            State.IdentityVolumeName = "TestVolume";
            var inv = System.Globalization.CultureInfo.InvariantCulture;

            Prop.ForAll(Arb.From(CoordinateSampleGen()), sample =>
                {
                    (double x, double y, int z, double ds) = sample;
                    string uri = Util.CoordinatesToURI(x, y, z, ds);
                    Assert.AreEqual(
                        "viking://open?volumeName=TestVolume&location=" +
                        x.ToString("F1", inv) + "," + y.ToString("F1", inv) + "," + z.ToString(inv) + "," + ds.ToString("F2", inv),
                        uri);
                }).QuickCheckThrowOnFailure();
        }
    }
}
