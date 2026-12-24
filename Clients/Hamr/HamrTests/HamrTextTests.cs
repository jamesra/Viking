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
            StringAssert.Contains(HamrText.FirstStep, "4568");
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
        public void NoFailedSlicesSaysSo()
        {
            HamrText.FailedSlicesText none = HamrText.FailedSlices(0, @"C:\r\report.txt");
            Assert.AreEqual("No failed slices", none.Text);
            Assert.IsNull(none.Link);
        }

        [TestMethod]
        public void FailedSlicesNameTheReportFileOnly()
        {
            HamrText.FailedSlicesText failed = HamrText.FailedSlices(3, @"C:\Users\someone\Documents\Morphology\RC1_180_failed_slices.txt");
            StringAssert.Contains(failed.Text, "3 slice(s)");
            StringAssert.Contains(failed.Text, "gap between two neighbouring sections");
            Assert.AreEqual("RC1_180_failed_slices.txt", failed.Link);
            StringAssert.EndsWith(failed.Text, "The list is saved in RC1_180_failed_slices.txt");
            Assert.IsFalse(failed.Text.Contains("someone"));
            Assert.IsFalse(failed.Text.Contains('\\'));
        }

        [TestMethod]
        public void FailedSlicesWithoutAReportNameNoFile()
        {
            HamrText.FailedSlicesText failed = HamrText.FailedSlices(3, null);
            StringAssert.Contains(failed.Text, "3 slice(s)");
            Assert.IsFalse(failed.Text.Contains("saved in"));
            Assert.IsNull(failed.Link);
        }

        [TestMethod]
        public void FailedSlicesWithoutAReportSayWhy()
        {
            HamrText.FailedSlicesText failed = HamrText.FailedSlices(3, null, "The list could not be saved in C:\\out.");
            StringAssert.EndsWith(failed.Text, "neighbouring sections). The list could not be saved in C:\\out.");
            Assert.IsNull(failed.Link);
        }

        [TestMethod]
        [DataRow(587, 1, true, "Meshed 587 structures: your structure and its child structures (synapses and so on)")]
        [DataRow(587, 3, true, "Meshed 587 structures: your 3 structures and their child structures (synapses and so on)")]
        [DataRow(1, 1, true, "Meshed 1 structure")] //An ID with no children has nothing to add.
        [DataRow(587, 1, false, "Meshed 587 structures")] //Children left out: the count is the IDs' own.
        [DataRow(2, 0, true, "Meshed 2 structures")] //No IDs entered (a location run): nothing to compare with.
        public void TheMeshedCountSaysWhetherItHoldsChildren(int total, int requested, bool childrenIncluded, string text) =>
            Assert.AreEqual(text, HamrText.Progress(total, total, stopped: false, requested, childrenIncluded));

        [TestMethod]
        public void AStoppedRunKeepsItsCount() =>
            Assert.AreEqual("Stopped: 0 of 587 structures are finished", HamrText.Progress(0, 587, stopped: true, requested: 1, childrenIncluded: true));

        [TestMethod]
        public void FailedSlicesAreNotCalledByCodeNames()
        {
            string kinds = HamrText.FailedSliceKinds(1, 2, 3, 4);
            Assert.AreEqual("1 whose outlines Hamr could not arrange, 2 where building the surface failed, 3 with a broken surface, 4 with linked outlines but no surface between them", kinds);
            Assert.AreEqual("", HamrText.FailedSliceKinds(0, 0, 0, 0));
            Assert.AreEqual("10 slice(s) could not be meshed: x", HamrText.FailedSliceWarning(10, "x"));
        }

        [TestMethod]
        public void TheSelectionNamesStructureSectionAndLocations()
        {
            Assert.AreEqual("Structure 180  Locations 5 (section 12), 9 (+2 added by Hamr, with no location)", HamrText.Selection(180, [(5, 12), (9, null)], 2));
            Assert.AreEqual("Structure 180  Locations none", HamrText.Selection(180, [], 0));
        }

        [TestMethod]
        public void TheDetailsHoldNoDeveloperWords()
        {
            string[] all = [HamrText.ZAxis(true), HamrText.ZAxis(false), HamrText.SliceColours, HamrText.NoVolumeForViking,
                            HamrText.Selection(1, [(3, 2)], 1), HamrText.FailedSliceKinds(1, 1, 1, 1)];
            foreach (string text in all)
                foreach (string word in new[] { "--invert-z", "B=master", "R=red", "-e endpoint", "LookAt", "Yaw", "Cam ", "face-gen", "cap/medial", "Slice Z" })
                    Assert.IsFalse(text.Contains(word), $"'{word}' in: {text}");
        }

        [TestMethod]
        public void TheDetailsNameTheKeysTheHelpListsAndThePanelsFlip()
        {
            StringAssert.Contains(HamrText.ZAxis(true), "key I");
            StringAssert.Contains(HamrText.ZAxis(false), "key I");
            StringAssert.Contains(HamrText.SliceColours, "key B");
            StringAssert.Contains(HamrText.SliceColours, "key R");
            foreach (string colour in new[] { "gray", "blue", "yellow", "orange", "red" })
                StringAssert.Contains(HamrText.SliceColours, colour);
        }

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

        [TestMethod]
        public void TheHotkeyListNamesCommandsAsTheMenusDo()
        {
            System.Collections.Generic.Dictionary<string, string> keys = new BajajMultiAssignmentTest().GetHotkeyBindings().ToDictionary(b => b.Keys, b => b.Description);
            Assert.AreEqual("Show progress boxes", keys["B"]);
            Assert.AreEqual("Hide inner faces", keys["K"]);
            Assert.AreEqual("Reset camera", keys["F"]);
            Assert.AreEqual("Invert Z axis", keys["I"]);
            Assert.AreEqual("Save Mesh", keys["Ctrl+S"]);
        }
    }
}
