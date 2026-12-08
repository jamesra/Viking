using System;
using System.IO;
using System.Runtime.Serialization;
using System.Xml.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.UI;
using Viking.UI.Controls;
using Viking.VolumeModel;

namespace VikingCoreTests
{
    /// <summary>The per-section contrast windows kept on this computer, and how they replace a crushed channel's display range.</summary>
    [TestClass]
    public class CrushContrastStoreTests
    {
        private string _path = "";

        // The section as quantized when the windows in these tests were chosen.
        private static readonly CrushInfo Crush = new(10, 0, 8, null, null);

        [TestInitialize]
        public void MakePath() => _path = Path.Combine(Path.GetTempPath(), "CrushContrastStoreTests-" + Guid.NewGuid().ToString("N"), "CrushContrast.xml");

        [TestCleanup]
        public void DeleteFolder()
        {
            string? folder = Path.GetDirectoryName(_path);
            if (folder is not null && Directory.Exists(folder))
                Directory.Delete(folder, true);
        }

        [TestMethod]
        public void ASavedWindowSurvivesANewStore()
        {
            new CrushContrastStore(_path).Set("RC2", 139, "TEM.Raw8", Crush, 5, 40.5);

            CrushContrastSetting? loaded = new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush);
            Assert.AreEqual(new CrushContrastSetting(5.0, 40.5, 1.0), loaded);
        }

        [TestMethod]
        public void WindowsAreKeyedByVolumeSectionAndChannelIgnoringCase()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 5, 40);

            Assert.IsNotNull(store.Get("rc2", 139, "tem.raw8", Crush));
            Assert.IsNull(store.Get("RC2", 943, "TEM.Raw8", Crush), "other section");
            Assert.IsNull(store.Get("RC1", 139, "TEM.Raw8", Crush), "other volume");
            Assert.IsNull(store.Get("RC2", 139, "TEM", Crush), "other channel");
        }

        [TestMethod]
        public void ClearReturnsTheSectionToTheVolumeRangeAndIsSaved()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 5, 40);
            store.Clear("RC2", 139, "TEM.Raw8");

            Assert.IsNull(store.Get("RC2", 139, "TEM.Raw8", Crush));
            Assert.IsNull(new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush));
        }

        [TestMethod]
        public void AWindowWithNoWidthIsIgnored()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 40, 40);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 40, 10);

            Assert.IsNull(store.Get("RC2", 139, "TEM.Raw8", Crush));
            Assert.IsFalse(File.Exists(_path));
        }

        [TestMethod]
        public void AnUnreadableFileMeansNoSavedWindowsAndIsReplacedOnTheNextSet()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path, "<not xml");

            CrushContrastStore store = new(_path);
            Assert.IsNull(store.Get("RC2", 139, "TEM.Raw8", Crush));

            store.Set("RC2", 139, "TEM.Raw8", Crush, 1, 9);
            Assert.AreEqual(new CrushContrastSetting(1.0, 9.0, 1.0), new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush));
        }

        [TestMethod]
        public void GammaIsSavedAndClamped()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 5, 40, 2.0);
            store.Set("RC2", 943, "TEM.Raw8", Crush, 5, 40, 100.0);
            Assert.AreEqual(2.0, new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush)!.Value.Gamma);
            Assert.AreEqual(CrushContrastSetting.MaxGamma, new CrushContrastStore(_path).Get("RC2", 943, "TEM.Raw8", Crush)!.Value.Gamma);
        }

        [TestMethod]
        public void AWindowIsKeptWhenTheSectionHasTheSameStepAndOffset()
        {
            new CrushContrastStore(_path).Set("RC2", 139, "TEM.Raw8", Crush, 5, 40.5, 1.5);

            // A rebuild with the same quanta but another histogram: the codes still mean the same counts.
            CrushInfo rebuilt = new(10, 0, 8, (3.0, 200.0), [0, 5, 5, 5]);
            Assert.AreEqual(new CrushContrastSetting(5, 40.5, 1.5), new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", rebuilt));
        }

        [TestMethod]
        public void AWindowSavedUnderAnotherStepAndOffsetIsConvertedThroughCountsAndSavedAgain()
        {
            new CrushContrastStore(_path).Set("RC2", 139, "TEM.Raw8", Crush, 5, 40.5, 1.5, autoGamma: true);

            // Code 5 of step 10, offset 0 is 55 counts, which is code (55 - 20) / 5 - 0.5 = 6.5 of step 5, offset 20;
            // code 40.5 is 410 counts, code 77.5.
            CrushInfo rebuilt = new(5, 20, 8, null, null);
            Assert.AreEqual(new CrushContrastSetting(6.5, 77.5, 1.5, AutoGamma: true), new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", rebuilt));

            string saved = File.ReadAllText(_path);
            StringAssert.Contains(saved, "crushStep=\"5\"");
            StringAssert.Contains(saved, "crushOffset=\"20\"");
            Assert.AreEqual(new CrushContrastSetting(6.5, 77.5, 1.5, AutoGamma: true), new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", rebuilt),
                "the converted window is the saved one now");
            Assert.AreEqual(new CrushContrastSetting(5, 40.5, 1.5, AutoGamma: true), new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush)!.Value,
                "converting back gives the window the user chose");
        }

        [TestMethod]
        public void AWindowThatDoesNotFitTheNewCodesIsForgottenSoTheSectionShowsAuto()
        {
            new CrushContrastStore(_path).Set("RC2", 139, "TEM.Raw8", Crush, 5, 40.5);

            // Step 1 would put the white point at code 409.5, past 255: clipping it would show other intensities.
            CrushInfo rebuilt = new(1, 0, 8, null, null);
            Assert.IsNull(new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", rebuilt));
            Assert.IsNull(new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush), "forgotten in the file too");

            Assert.IsNull(CrushContrastStore.ConvertWindow(new CrushContrastSetting(1, 9), 10, 0, new CrushInfo(10, 100, 8, null, null)),
                "a black point below code 0");
        }

        [TestMethod]
        public void AWindowWithoutAStepAndOffsetIsDroppedWhenTheFileIsRead()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllText(_path,
                "<CrushContrast>" +
                "<Window volume=\"RC2\" section=\"7\" channel=\"X\" min=\"1\" max=\"9\" gamma=\"2\" autoGamma=\"false\"/>" +
                "<Window volume=\"RC2\" section=\"8\" channel=\"X\" min=\"1\" max=\"9\" gamma=\"2\" autoGamma=\"false\" crushStep=\"10\" crushOffset=\"0\"/>" +
                "</CrushContrast>");

            CrushContrastStore store = new(_path);
            Assert.IsNull(store.Get("RC2", 7, "X", Crush));
            Assert.AreEqual(new CrushContrastSetting(1, 9, 2), store.Get("RC2", 8, "X", Crush));
            Assert.IsFalse(File.ReadAllText(_path).Contains("section=\"7\""), "the file is rewritten without it");
        }

        [TestMethod]
        public void NoWindowForAChannelThatIsNotCrushed()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 5, 40);

            Assert.IsNull(store.Get("RC2", 139, "TEM.Raw8", null));
            Assert.IsNotNull(store.Get("RC2", 139, "TEM.Raw8", Crush), "and the saved window is kept");
        }

        [TestMethod]
        public void AutoGammaIsSavedAndReadBack()
        {
            CrushContrastStore store = new(_path);
            store.Set("RC2", 139, "TEM.Raw8", Crush, 5, 40, 1.7, autoGamma: true);
            store.Set("RC2", 140, "TEM.Raw8", Crush, 5, 40, 1.7);

            Assert.IsTrue(new CrushContrastStore(_path).Get("RC2", 139, "TEM.Raw8", Crush)!.Value.AutoGamma);
            Assert.IsFalse(new CrushContrastStore(_path).Get("RC2", 140, "TEM.Raw8", Crush)!.Value.AutoGamma);
        }

        [TestMethod]
        public void GammaAppliesOnlyToASupportedCrushedChannel()
        {
            Volume volume = (Volume)FormatterServices.GetUninitializedObject(typeof(Volume));
            Section section = new(volume, "0007", XElement.Parse("<Section number=\"7\" />"));
            section.CrushedChannels["Crushed"] = new CrushInfo(10, 0, 8, null, null);
            section.CrushedChannels["Wide"] = new CrushInfo(10, 0, 12, null, null);
            CrushContrastSetting chosen = new(0, 100, 2.0);

            Assert.AreEqual(2f, SectionViewerControl.CrushDisplayGammaFor(section, "Crushed", chosen));
            Assert.AreEqual(1f, SectionViewerControl.CrushDisplayGammaFor(section, "Crushed", null), "nothing chosen, no histogram");
            CrushInfo dark = new(10, 0, 8, null, [1000000, 100, 100, 100, 100, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1]);
            section.CrushedChannels["Dark"] = dark;
            Assert.AreEqual((float)dark.DefaultGamma(), SectionViewerControl.CrushDisplayGammaFor(section, "Dark", null), "nothing chosen: Auto gamma");
            Assert.AreEqual(2f, SectionViewerControl.CrushDisplayGammaFor(section, "Dark", chosen), "the user's gamma wins");

            // Auto gamma follows the user's window, whatever gamma was stored with it.
            CrushContrastSetting autoGamma = new(1, 16, 0.5, AutoGamma: true);
            Assert.AreEqual((float)dark.AutoGamma(1, 16), SectionViewerControl.CrushDisplayGammaFor(section, "Dark", autoGamma), "auto, wide window");
            Assert.AreEqual((float)dark.AutoGamma(1, 4), SectionViewerControl.CrushDisplayGammaFor(section, "Dark", autoGamma with { Max = 4 }), "auto, narrow window");
            Assert.AreNotEqual(dark.AutoGamma(1, 16), dark.AutoGamma(1, 4), "the two windows need different gammas for this test to mean anything");
            Assert.AreEqual(1f, SectionViewerControl.CrushDisplayGammaFor(section, "Raw", chosen), "not crushed");
            Assert.AreEqual(1f, SectionViewerControl.CrushDisplayGammaFor(section, "Wide", chosen), "storage Viking cannot decode");
        }

        [TestMethod]
        public void AUserWindowReplacesTheDisplayRangeAndStillScalesWithContrast()
        {
            double saved = State.CrushContrast;
            try
            {
                Volume volume = (Volume)FormatterServices.GetUninitializedObject(typeof(Volume));
                Section section = new(volume, "0007", XElement.Parse("<Section number=\"7\" />"));
                section.CrushedChannels["Crushed"] = new CrushInfo(10, 0, 8, (51.0, 102.0), null);

                State.CrushContrast = 1.0;
                (float min, float max) = SectionViewerControl.CrushDisplayWindowFor(section, "Crushed", new CrushContrastSetting(25.5, 127.5));
                Assert.AreEqual(0.1, min, 1e-6);
                Assert.AreEqual(0.5, max, 1e-6);

                State.CrushContrast = 2.0;
                (_, max) = SectionViewerControl.CrushDisplayWindowFor(section, "Crushed", new CrushContrastSetting(25.5, 127.5));
                Assert.AreEqual(0.3, max, 1e-6);

                (min, _) = SectionViewerControl.CrushDisplayWindowFor(section, "Raw", new CrushContrastSetting(25.5, 127.5));
                Assert.AreEqual(0, min, "a channel that is not crushed ignores the user's window");
            }
            finally
            {
                State.CrushContrast = saved;
            }
        }
    }
}
