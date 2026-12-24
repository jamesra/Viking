using ColladaIO;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System.IO;
using System.Linq;
using System.Xml.Linq;
using UnitsAndScale;

namespace ColladaIOTest
{
    /// <summary>The unit a .dae file states and the named object above everything in it.</summary>
    [TestClass]
    public class ColladaScaleParentTests
    {
        static readonly XNamespace Ns = "http://www.collada.org/2008/03/COLLADASchema";

        static XDocument Write(IAxisUnits unit, string scaleParentName)
        {
            string path = Path.GetTempFileName();
            try
            {
                DynamicRenderMeshColladaSerializer.SerializeToFile(SceneBuilder.Scene(unit, scaleParentName), path);
                return XDocument.Load(path);
            }
            finally
            {
                File.Delete(path);
            }
        }

        static string[] TopNodes(XDocument doc) => [.. doc.Descendants(Ns + "visual_scene").Elements(Ns + "node").Select(n => (string)n.Attribute("name"))];

        [TestMethod]
        [DataRow(1.0, "meter")]
        [DataRow(1e-6, "micrometer")]
        public void TheUnitIsTheScenes(double meters, string name)
        {
            XElement unit = Write(new AxisUnits(meters, name), "parent").Descendants(Ns + "unit").Single();

            Assert.AreEqual(meters, (double)unit.Attribute("meter"));
            Assert.AreEqual(name, (string)unit.Attribute("name"));
        }

        [TestMethod]
        public void ANamedParentHoldsTheRootsAndHasNoTransform()
        {
            XDocument doc = Write(SceneBuilder.TrueSize, "RC1 10 (note)");

            CollectionAssert.AreEqual(new[] { "RC1 10 (note)" }, TopNodes(doc));
            XElement parent = doc.Descendants(Ns + "visual_scene").Elements(Ns + "node").Single();
            CollectionAssert.AreEquivalent(new[] { "node-10-Cell", "node-999" }, parent.Elements(Ns + "node").Select(n => (string)n.Attribute("name")).ToArray());
            Assert.IsFalse(parent.Elements().Any(e => e.Name != Ns + "node"), "the unit holds the scale; a transform here would apply it twice");
        }

        [TestMethod]
        public void WithoutANameTheRootsStayAtTheTop() =>
            CollectionAssert.AreEquivalent(new[] { "node-10-Cell", "node-999" }, TopNodes(Write(SceneBuilder.TrueSize, null)));
    }
}
