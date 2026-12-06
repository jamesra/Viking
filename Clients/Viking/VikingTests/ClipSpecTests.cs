using System;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Demo;

namespace VikingTests
{
    /// <summary>
    /// Clip files for <c>Viking.exe --demo --record</c> (format: connectomes-docs media/scripts/viking_clips/SPEC.md).
    /// </summary>
    [TestClass]
    public class ClipSpecTests
    {
        private const string Volume = "\"volume\": \"https://example.org/RC1/SliceToVolume.VikingXML\"";

        [TestMethod]
        public void EveryStepTypeIsRead()
        {
            ClipSpec clip = ClipSpec.Parse("{\"name\": \"open-rc1\", " + Volume + ", \"fps\": 24, \"width\": 640, \"height\": 360, \"steps\": [" +
                "{\"op\": \"open\", \"location_id\": 5520}," +
                "{\"op\": \"open\", \"x\": 1.5, \"y\": 2, \"z\": 3, \"ds\": 4}," +
                "{\"op\": \"caption\", \"text\": \"Cell 180\"}," +
                "{\"op\": \"hold\", \"frames\": 30}," +
                "{\"op\": \"section\", \"delta\": -2}," +
                "{\"op\": \"pan\", \"dx\": 100, \"dy\": -50.5, \"frames\": 10}," +
                "{\"op\": \"zoom\", \"ds\": 2, \"frames\": 12}]}");

            Assert.AreEqual("open-rc1", clip.Name);
            Assert.AreEqual(24, clip.Fps);
            Assert.AreEqual(640, clip.Width);
            Assert.AreEqual(360, clip.Height);
            Assert.AreEqual(7, clip.Steps.Count);
            Assert.AreEqual(5520L, clip.Steps[0].LocationId);
            Assert.IsNull(clip.Steps[0].Downsample);
            Assert.AreEqual((1.5, 2.0, 3, 4.0), (clip.Steps[1].X, clip.Steps[1].Y, clip.Steps[1].Z, clip.Steps[1].Downsample!.Value));
            Assert.AreEqual("Cell 180", clip.Steps[2].Text);
            Assert.AreEqual(30, clip.Steps[3].Frames);
            Assert.AreEqual(-2, clip.Steps[4].Delta);
            Assert.AreEqual((100.0, -50.5, 10), (clip.Steps[5].Dx, clip.Steps[5].Dy, clip.Steps[5].Frames));
            Assert.AreEqual((2.0, 12), (clip.Steps[6].Downsample!.Value, clip.Steps[6].Frames));
        }

        [TestMethod]
        public void SizeAndRateDefault()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [{\"op\": \"hold\", \"frames\": 1}]}");

            Assert.AreEqual((30, 1280, 720), (clip.Fps, clip.Width, clip.Height));
        }

        [TestMethod]
        public void OverlaysChannelAndContrastOpsAreRead()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"overlays\", \"show\": false}," +
                "{\"op\": \"channel\", \"name\": \" GABA \"}," +
                "{\"op\": \"channel\", \"name\": null}," +
                "{\"op\": \"contrast\", \"black\": 10, \"white\": 200, \"gamma\": 1.5}," +
                "{\"op\": \"contrast\", \"black\": 10, \"white\": 200}," +
                "{\"op\": \"contrast\", \"auto\": true}]}");

            Assert.AreEqual((ClipOp.Overlays, false), (clip.Steps[0].Op, clip.Steps[0].Show));
            Assert.AreEqual("GABA", clip.Steps[1].Channel);
            Assert.IsNull(clip.Steps[2].Channel);
            Assert.AreEqual((10.0, 200.0, 1.5), (clip.Steps[3].Black!.Value, clip.Steps[3].White!.Value, clip.Steps[3].Gamma!.Value));
            Assert.IsNull(clip.Steps[4].Gamma);
            Assert.IsNull(clip.Steps[5].Black);
        }

        [DataTestMethod]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"overlays\"}]}", "\"show\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"channel\"}]}", "\"name\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"contrast\", \"black\": 900, \"white\": 100}]}", "0 to 255")]
        [DataRow("{\"volume\": \"RC1\", \"steps\": [{\"op\": \"hold\", \"frames\": 1}]}", "VikingXML address")]
        [DataRow("{" + Volume + ", \"steps\": []}", "at least one step")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"spin\"}]}", "unknown op")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"open\", \"x\": 1, \"y\": 2, \"z\": 3}]}", "\"ds\" is required")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"hold\", \"frames\": 0}]}", "\"frames\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"section\", \"delta\": 0}]}", "\"delta\"")]
        [DataRow("{" + Volume + ", \"width\": -5, \"steps\": [{\"op\": \"hold\", \"frames\": 1}]}", "\"width\"")]
        [DataRow("not json", "not valid JSON")]
        public void ABadClipNamesTheProblem(string json, string expected)
        {
            FormatException ex = Assert.ThrowsException<FormatException>(() => ClipSpec.Parse(json));

            StringAssert.Contains(ex.Message, expected);
        }
    }
}
