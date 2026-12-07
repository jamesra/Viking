using System.IO;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.ViewModels;

namespace VikingCoreTests
{
    /// <summary>
    /// The section General and Channels property pages find the volume's settings folder by reading members of
    /// <see cref="VolumeViewModel"/> through <c>dynamic</c>. A member that does not exist throws, the pages swallow it, and the
    /// adjacent sections and channels chosen there were silently never saved (James, review q000962). These tests pin the
    /// member the pages read.
    /// </summary>
    [TestClass]
    public class SectionPropertyPagesVolumeFolderTests
    {
        [TestMethod]
        public void VolumeViewModelExposesTheNameThePagesRead()
        {
            PropertyInfo name = typeof(VolumeViewModel).GetProperty("Name", BindingFlags.Public | BindingFlags.Instance);
            Assert.IsNotNull(name);
            Assert.AreEqual(typeof(string), name.PropertyType);
        }

        [TestMethod]
        [DataRow("SectionGeneralPageView.xaml.cs")]
        [DataRow("SectionChannelsPageView.xaml.cs")]
        public void PagesReadNameFromTheViewModel(string file)
        {
            string source = File.ReadAllText(Path.Combine(ChangelogTests.FindRepositoryRoot(), "Clients", "Viking.UI.WPF", "PropertyPages", file));

            StringAssert.Contains(source, "volume.Name as string");
            Assert.IsFalse(source.Contains("volume.Volume"), "VolumeViewModel has no Volume member");
        }
    }
}
