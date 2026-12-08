using System;
using System.Linq;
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
            Assert.IsNull(clip.PosterFrame);
        }

        [TestMethod]
        public void PosterFrameIsRead()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"poster_frame\": 12, \"steps\": [{\"op\": \"hold\", \"frames\": 20}]}");

            Assert.AreEqual(12, clip.PosterFrame);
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

        [TestMethod]
        public void SegmentReadsEndpointPointModelRadiusAndHold()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"segment\", \"endpoint\": \"https://seg.example:5001\", \"x\": 1200.5, \"y\": 3400, \"hold\": 48}," +
                "{\"op\": \"segment\", \"endpoint\": \"seg:5001\", \"model\": \"v5\", \"tls_name\": \"segmentation.codepharm.net\", \"x\": 1, \"y\": 2, \"radius\": 60, \"hold\": 1}]}");

            ClipStep first = clip.Steps[0];
            Assert.AreEqual(ClipOp.Segment, first.Op);
            Assert.AreEqual(("https://seg.example:5001", 1200.5, 3400.0, 48), (first.Endpoint, first.X, first.Y, first.Frames));
            Assert.IsNull(first.Model);
            Assert.IsNull(first.Radius, "no radius means 20 screen pixels, worked out when the step runs");
            Assert.IsNull(first.TlsName);
            Assert.AreEqual(("v5", 60.0, "segmentation.codepharm.net"), (clip.Steps[1].Model, clip.Steps[1].Radius!.Value, clip.Steps[1].TlsName));
        }

        [TestMethod]
        public void SegmentReadsStrokesPaintFramesAndAcceptHold()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"segment\", \"endpoint\": \"seg:1\", \"hold\": 24, \"paint_frames\": 12, \"accept_hold\": 36, \"radius\": 30, \"strokes\": [" +
                "{\"points\": [[10, 20], [30, 40.5]]}," +
                "{\"points\": [[50, 60]], \"background\": true, \"radius\": 80}]}]}");

            ClipStep step = clip.Steps[0];
            Assert.IsFalse(step.HasDisc);
            Assert.AreEqual((24, 12, 36), (step.Frames, step.PaintFrames!.Value, step.AcceptFrames!.Value));
            Assert.AreEqual(2, step.Strokes.Count);
            CollectionAssert.AreEqual(new[] { (10.0, 20.0), (30.0, 40.5) }, step.Strokes[0].Points.ToArray());
            Assert.AreEqual((false, (double?)null), (step.Strokes[0].Background, step.Strokes[0].Radius));
            Assert.AreEqual((true, (double?)80), (step.Strokes[1].Background, step.Strokes[1].Radius));
        }

        [TestMethod]
        public void UiReadsDialogTextHoldAndTypeFrames()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"ui\", \"dialog\": \"GOTO_STRUCTURE\", \"text\": \"180\", \"hold\": 24, \"type_frames\": 6}," +
                "{\"op\": \"ui\", \"dialog\": \"goto_location\", \"text\": \"58204, 58122, 181, 4\", \"hold\": 1}]}");

            Assert.AreEqual((ClipOp.Ui, "goto_structure", "180", 24, (int?)6),
                (clip.Steps[0].Op, clip.Steps[0].Dialog, clip.Steps[0].Text, clip.Steps[0].Frames, clip.Steps[0].TypeFrames));
            Assert.IsNull(clip.Steps[1].TypeFrames);
        }

        [TestMethod]
        public void TransformReadsANameOrNone()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"transform\", \"name\": \" SliceToVolumeLinear1 \"}, {\"op\": \"transform\", \"name\": null}]}");

            Assert.AreEqual((ClipOp.Transform, "SliceToVolumeLinear1"), (clip.Steps[0].Op, clip.Steps[0].TransformName));
            Assert.IsNull(clip.Steps[1].TransformName);
        }

        [TestMethod]
        public void AutopolyReadsHoldAndOptionalAccept()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"autopoly\", \"endpoint\": \"https://seg\", \"model\": \"m\", \"hold\": 24, \"accept\": 99, \"accept_hold\": 12}," +
                "{\"op\": \"autopoly\", \"endpoint\": \"https://seg\", \"hold\": 1}]}");

            ClipStep full = clip.Steps[0];
            Assert.AreEqual((ClipOp.Autopoly, 24, (long?)99, (int?)12, "m"), (full.Op, full.Frames, full.LocationId, full.AcceptFrames, full.Model));
            Assert.AreEqual(((long?)null, (int?)null), (clip.Steps[1].LocationId, clip.Steps[1].AcceptFrames));
        }

        [TestMethod]
        public void ResegmentReadsLocationGrowthAndHolds()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"resegment\", \"endpoint\": \"https://seg\", \"tls_name\": \"seg.test\", \"location_id\": 42, \"grow_nm\": -40.5, \"grow_frames\": 12, \"edit_hold\": 6, \"pending_hold\": 3, \"hold\": 24, \"accept_hold\": 8}," +
                "{\"op\": \"resegment\", \"endpoint\": \"https://seg\", \"location_id\": 7, \"edit_hold\": 1, \"hold\": 1}]}");

            ClipStep full = clip.Steps[0];
            Assert.AreEqual((ClipOp.Resegment, 42L, -40.5, 12, 6, (int?)3, 24, (int?)8, "seg.test"),
                (full.Op, full.LocationId, full.GrowNanometers, full.StrokeFrames, full.EditFrames, full.PaintFrames, full.Frames, full.AcceptFrames, full.TlsName));
            ClipStep bare = clip.Steps[1];
            Assert.AreEqual((0.0, 1, (int?)null, (int?)null), (bare.GrowNanometers, bare.StrokeFrames, bare.PaintFrames, bare.AcceptFrames));
        }

        [TestMethod]
        public void PenReadsPointsFramesHoldAndChoice()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"pen\", \"points\": [[1, 2], [3, 4], [5, 6.5]], \"frames\": 30, \"hold\": 24, \"choose\": \" Cut hole \", \"choose_hold\": 12}," +
                "{\"op\": \"pen\", \"points\": [[1, 2], [3, 4]], \"frames\": 1, \"hold\": 1}]}");

            ClipStep pen = clip.Steps[0];
            Assert.AreEqual((ClipOp.Pen, 30, 24, "Cut hole", 12), (pen.Op, pen.StrokeFrames, pen.Frames, pen.Choose, pen.ChooseFrames));
            CollectionAssert.AreEqual(new[] { (1.0, 2.0), (3.0, 4.0), (5.0, 6.5) }, pen.PenPoints.ToArray());
            Assert.IsNull(clip.Steps[1].Choose);
            Assert.IsFalse(pen.Keep);
        }

        [TestMethod]
        public void PenKeepNeedsAChoiceAndAHold()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"pen\", \"points\": [[1, 2], [3, 4]], \"frames\": 1, \"hold\": 1, \"choose\": \"Replace boundary\", \"choose_hold\": 2, \"keep\": true, \"keep_hold\": 5}]}");
            Assert.AreEqual((true, 5), (clip.Steps[0].Keep, clip.Steps[0].KeepFrames));
        }

        [TestMethod]
        public void MouseStepsReadPointsButtonsModifiersAndHolds()
        {
            ClipSpec clip = ClipSpec.Parse("{" + Volume + ", \"steps\": [" +
                "{\"op\": \"drag\", \"from\": [1, 2], \"to\": [3.5, 4], \"frames\": 20, \"hold\": 10, \"modifiers\": [\"shift\"]}," +
                "{\"op\": \"click\", \"at\": [5, 6], \"button\": \"right\", \"double\": true, \"hold\": 3}," +
                "{\"op\": \"click\", \"at\": [5, 6], \"modifiers\": [\"ctrl\", \"alt\"], \"hold\": 1}," +
                "{\"op\": \"wheel\", \"at\": [7, 8], \"delta\": -3, \"frames\": 6, \"hold\": 2, \"modifiers\": [\"shift\"]}," +
                "{\"op\": \"menu\", \"choose\": \" Change Shape > Circle \", \"hold\": 12, \"keep\": true, \"keep_hold\": 24}]}");

            ClipStep drag = clip.Steps[0];
            Assert.AreEqual((ClipOp.Drag, 1.0, 2.0, 3.5, 4.0, 20, 10, ClipButton.Left, ClipModifiers.Shift),
                (drag.Op, drag.X, drag.Y, drag.ToX, drag.ToY, drag.Frames, drag.HoldFrames, drag.Button, drag.Modifiers));
            ClipStep menuClick = clip.Steps[1];
            Assert.AreEqual((ClipOp.Click, 5.0, 6.0, ClipButton.Right, true, 3, ClipModifiers.None),
                (menuClick.Op, menuClick.X, menuClick.Y, menuClick.Button, menuClick.Double, menuClick.HoldFrames, menuClick.Modifiers));
            Assert.AreEqual((ClipModifiers.Ctrl | ClipModifiers.Alt, false), (clip.Steps[2].Modifiers, clip.Steps[2].Double));
            ClipStep wheel = clip.Steps[3];
            Assert.AreEqual((ClipOp.Wheel, 7.0, 8.0, -3, 6, 2, ClipModifiers.Shift), (wheel.Op, wheel.X, wheel.Y, wheel.Delta, wheel.Frames, wheel.HoldFrames, wheel.Modifiers));
            ClipStep menu = clip.Steps[4];
            Assert.AreEqual((ClipOp.Menu, "Change Shape > Circle", 12, true, 24), (menu.Op, menu.Choose, menu.HoldFrames, menu.Keep, menu.KeepFrames));
        }

        [TestMethod]
        [DataRow("{\"op\": \"drag\", \"from\": [1, 2], \"frames\": 1, \"hold\": 1}", "\"to\"")]
        [DataRow("{\"op\": \"drag\", \"from\": [1, 2], \"to\": [3, 4], \"frames\": 1, \"hold\": 1, \"button\": \"x1\"}", "\"button\"")]
        [DataRow("{\"op\": \"click\", \"at\": [1, 2], \"hold\": 1, \"modifiers\": [\"win\"]}", "\"modifiers\"")]
        [DataRow("{\"op\": \"wheel\", \"at\": [1, 2], \"delta\": 0, \"frames\": 1, \"hold\": 1}", "\"delta\"")]
        [DataRow("{\"op\": \"menu\", \"hold\": 1}", "\"choose\"")]
        [DataRow("{\"op\": \"menu\", \"choose\": \"Delete\", \"hold\": 1, \"keep\": true}", "\"keep_hold\"")]
        public void ABadMouseStepNamesTheProblem(string step, string expected)
        {
            FormatException ex = Assert.ThrowsException<FormatException>(() => ClipSpec.Parse("{" + Volume + ", \"steps\": [" + step + "]}"));

            StringAssert.Contains(ex.Message, expected);
        }

        [TestMethod]
        public void SegmentWithOnlyAPointIsADiscWithNoExtras()
        {
            ClipStep step = ClipSpec.Parse("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"x\": 0, \"y\": 0, \"hold\": 1}]}").Steps[0];

            Assert.IsTrue(step.HasDisc);
            Assert.AreEqual(0, step.Strokes.Count);
            Assert.IsNull(step.PaintFrames);
            Assert.IsNull(step.AcceptFrames);
        }

        [DataTestMethod]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"autopoly\", \"endpoint\": \"https://seg\", \"hold\": 1, \"accept\": 5}]}", "\"accept_hold\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"autopoly\", \"hold\": 1}]}", "\"endpoint\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"pen\", \"points\": [[1, 2], [3, 4]], \"frames\": 1, \"hold\": 1, \"keep\": true}]}", "needs \"choose\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"pen\", \"points\": [[1, 2], [3, 4]], \"frames\": 1, \"hold\": 1, \"choose\": \"x\", \"choose_hold\": 1, \"keep\": true}]}", "\"keep_hold\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"transform\"}]}", "\"name\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"transform\", \"name\": 3}]}", "\"name\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"resegment\", \"location_id\": 1, \"edit_hold\": 1, \"hold\": 1}]}", "\"endpoint\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"resegment\", \"endpoint\": \"https://seg\", \"edit_hold\": 1, \"hold\": 1}]}", "\"location_id\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"resegment\", \"endpoint\": \"https://seg\", \"location_id\": 1, \"hold\": 1}]}", "\"edit_hold\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"pen\", \"points\": [[1, 2]], \"frames\": 1, \"hold\": 1}]}", "at least two points")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"pen\", \"points\": [[1, 2], [3, 4]], \"frames\": 1, \"hold\": 1, \"choose\": \"Cut hole\"}]}", "\"choose_hold\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"ui\", \"dialog\": \"find\", \"text\": \"1\", \"hold\": 1}]}", "\"dialog\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"ui\", \"dialog\": \"goto_structure\", \"hold\": 1}]}", "\"text\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"hold\": 1}]}", "foreground stroke")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"hold\": 1, \"strokes\": [{\"points\": [[1, 2]], \"background\": true}]}]}", "foreground stroke")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"hold\": 1, \"strokes\": [{\"points\": [[1]]}]}]}", "[x, y]")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"x\": 1, \"y\": 2, \"hold\": 1, \"accept_hold\": 0}]}", "\"accept_hold\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"x\": 1, \"y\": 2, \"hold\": 1}]}", "\"endpoint\"")]
        [DataRow("{" + Volume + ", \"steps\": [{\"op\": \"segment\", \"endpoint\": \"s:1\", \"x\": 1, \"y\": 2}]}", "\"hold\"")]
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
        [DataRow("{" + Volume + ", \"poster_frame\": 0, \"steps\": [{\"op\": \"hold\", \"frames\": 1}]}", "\"poster_frame\"")]
        [DataRow("not json", "not valid JSON")]
        public void ABadClipNamesTheProblem(string json, string expected)
        {
            FormatException ex = Assert.ThrowsException<FormatException>(() => ClipSpec.Parse(json));

            StringAssert.Contains(ex.Message, expected);
        }
    }
}
