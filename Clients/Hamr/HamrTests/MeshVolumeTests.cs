using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Viking.UI.WPF.Models;
using Viking.UI.WPF.ViewModels;

namespace HamrTests
{
    /// <summary>How Identity's organization tree becomes Hamr's volume list, and what picking a volume sets.</summary>
    [TestClass]
    public class MeshVolumeTests
    {
        static VolumeTreeNode Volume(string name, string odata) => new()
        {
            Name = name,
            Volume = new VolumeInfo { Name = name, ODataEndpoint = odata, AnnotationDatabaseName = "Db" + name }
        };

        static VolumeTreeNode Organization(string name, params VolumeTreeNode[] children) => new()
        {
            Name = name,
            IsOrganization = true,
            Children = new ObservableCollection<VolumeTreeNode>(children)
        };

        static List<MeshVolume> Sample() => MeshVolume.FromTree(
        [
            Organization("Lab", Volume("First", "https://host/First/OData/"),
                Organization("Sub lab", Volume("Second", "https://host/Second/OData/"))),
            Organization("Images only", Volume("Mosaics", null))
        ]);

        [TestMethod]
        public void TreeBecomesOneListUnderEachVolumesOwnOrganization()
        {
            CollectionAssert.AreEqual(new[] { "Lab/First", "Sub lab/Second" },
                Sample().Select(v => $"{v.Organization}/{v.Name}").ToArray(),
                "tree order is kept and a context without OData is left out");
        }

        [TestMethod]
        public void PickedVolumeSetsEndpointCorrectionSetAndName()
        {
            HamrOptions options = new();
            MeshVolume.Find(Sample(), " second ").ApplyTo(options);

            Assert.AreEqual("https://host/Second/OData/", options.EndpointUri.AbsoluteUri);
            Assert.AreEqual("DbSecond", options.CorrectionVolume);
            Assert.AreEqual("Second", options.VolumeName);
        }

        [TestMethod]
        public void CorrectionVolumeFromTheCommandLineWins()
        {
            HamrOptions options = new() { CorrectionVolume = "Chosen" };
            MeshVolume.Find(Sample(), "First").ApplyTo(options);
            Assert.AreEqual("Chosen", options.CorrectionVolume);
        }

        [TestMethod]
        public void UnlistedNameIsNotFound() => Assert.IsNull(MeshVolume.Find(Sample(), "Mosaics"));
    }
}
