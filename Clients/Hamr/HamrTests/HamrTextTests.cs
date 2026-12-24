using System.Linq;
using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace HamrTests
{
    /// <summary>What a new user is told: the first step, failed slices with and without a report, and the version.</summary>
    [TestClass]
    public class HamrTextTests
    {
        [TestMethod]
        public void FirstStepNamesAnExampleVolumeAndStructure()
        {
            StringAssert.Contains(HamrText.FirstStep, "RC1");
            StringAssert.Contains(HamrText.FirstStep, "180");
            StringAssert.Contains(HamrText.FirstStep, "structure ID");
            StringAssert.Contains(HamrText.FirstStep, "Mesh");
        }

        [TestMethod]
        public void FirstStepShowsUntilAMeshStartsAndReturnsWhenTheLoadFails()
        {
            Assert.IsTrue(HamrText.FirstStepShown(hasView: false));
            Assert.IsFalse(HamrText.FirstStepShown(hasView: true));
            //A failed load sets the view back to null, which is the first case again.
            Assert.IsTrue(HamrText.FirstStepShown(hasView: false));
        }

        [TestMethod]
        public void NoFailedSlicesSaysSo() => Assert.AreEqual("No failed slices", HamrText.FailedSlices(0, @"C:\r\report.txt"));

        [TestMethod]
        public void FailedSlicesNameTheReportFileInFull()
        {
            string text = HamrText.FailedSlices(3, @"C:\out\bajajmultitest_failed_slices_x.txt");
            StringAssert.Contains(text, "3 slice(s)");
            StringAssert.Contains(text, @"C:\out\bajajmultitest_failed_slices_x.txt");
            StringAssert.Contains(text, "gap between two neighbouring sections");
        }

        [TestMethod]
        public void FailedSlicesWithoutAReportNameNoFile()
        {
            string text = HamrText.FailedSlices(3, null);
            StringAssert.Contains(text, "3 slice(s)");
            Assert.IsFalse(text.Contains("saved in"));
        }

        [TestMethod]
        public void FailedSlicesWithoutAReportSayWhy() =>
            StringAssert.EndsWith(HamrText.FailedSlices(3, null, "The list could not be saved in C:\\out."), "neighbouring sections). The list could not be saved in C:\\out.");

        [TestMethod]
        public void AboutNamesTheProgramAndVersion()
        {
            string text = HamrText.About("1.2.3");
            StringAssert.Contains(text, "Hamr");
            StringAssert.Contains(text, "1.2.3");
        }

        [TestMethod]
        public void VersionHasNoBuildMetadata()
        {
            Assert.IsFalse(HamrText.Version.Contains('+'));
            Assert.IsTrue(HamrText.Version.Length > 0);
        }

        [TestMethod]
        public void GettingStartedPointsAtTheHowToPage() =>
            Assert.AreEqual("https://connectomes.pitt.edu/how-to/make-a-3d-mesh-of-a-cell-with-hamr.html", HamrText.GettingStartedUrl);

        [TestMethod]
        public void EveryRegistrationCorrectionIsListed() =>
            CollectionAssert.AreEquivalent(System.Enum.GetValues<AnnotationVizLib.CorrectionMode>().Distinct().ToArray(), HamrText.Corrections.Keys.ToArray());

        [TestMethod]
        public void TheTriangleUnderTheCursorNamesBothSections() =>
            Assert.AreEqual("Location 12 (section 101) - 15 (section 102), structure 180", HamrText.LocationUnderCursor([(12, 101), (15, 102)], 180));
    }
}
