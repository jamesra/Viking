using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.ViewModels;

namespace VikingCoreTests
{
    /// <summary>
    /// The triangulation view's point numbers name their set ("C" control, "M" mapped), so the two read apart without
    /// their position or the green and yellow mesh colours (Docs RC accessibility, 2026-12-08).
    /// </summary>
    [TestClass]
    public class TriangulationLabelTests
    {
        [TestMethod]
        public void ControlAndMappedLabelsNameTheirSet()
        {
            Assert.AreEqual("C0", TriangulationViewModel.ControlLabel(0));
            Assert.AreEqual("M12", TriangulationViewModel.MappedLabel(12));
        }
    }
}
