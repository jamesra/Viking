using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Newtonsoft.Json;
using Viking.Common;
using Viking.UI;
using Viking.UI.Controls;

namespace Viking.Demo
{
    /// <summary>
    /// Plays a <see cref="ClipSpec"/> on the open viewer and writes one PNG per frame, <c>frames\frame_000001.png</c> on,
    /// plus <c>steps.json</c>. Before each frame it waits until the view's annotations have loaded
    /// (<see cref="ViewReadiness"/>); the render itself preloads the tiles. Runs on the UI thread.
    /// </summary>
    public sealed class ClipRecorder
    {
        /// <summary>How long one frame may wait for its data before the run fails.</summary>
        public static readonly TimeSpan FrameTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// What the recorder is doing now, in words ("frame 1, section 3: drawing"). Record mode's UI watchdog names it
        /// when the UI thread stops answering, so the failure says which wait or call never finished (Docs RC).
        /// </summary>
        public static volatile string Activity = "starting";

        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

        private readonly ClipSpec _clip;
        private readonly SectionViewerControl _viewer;
        private readonly string _framesDir;
        private readonly string _outDir;
        private readonly List<StepRecord> _steps = [];
        private int _frameCount;
        private string? _caption;
        private bool _showOverlays = true;

        public ClipRecorder(ClipSpec clip, SectionViewerControl viewer, string outDir)
        {
            _clip = clip ?? throw new ArgumentNullException(nameof(clip));
            _viewer = viewer ?? throw new ArgumentNullException(nameof(viewer));
            _outDir = outDir ?? throw new ArgumentNullException(nameof(outDir));
            _framesDir = Path.Combine(outDir, "frames");
        }

        /// <summary>Plays every step; throws <see cref="ClipStepException"/> naming the step that failed.</summary>
        public async Task RunAsync(CancellationToken token)
        {
            Directory.CreateDirectory(_framesDir);
            VikingXNAGraphics.AnimationClock.SnapTransitions = true; // the section strip showed a number half way after a jump
            RecordingOverrides.Active = true; // the user's saved contrast must not reach a clip
            foreach (ClipStep step in _clip.Steps)
            {
                token.ThrowIfCancellationRequested();
                int firstFrame = _frameCount + 1;
                try
                {
                    await RunStepAsync(step, token);
                }
                catch (ClipStepException)
                {
                    throw;
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    throw new ClipStepException(step, ex.Message, ex);
                }

                _steps.Add(new StepRecord(step.Index, step.OpName, firstFrame, _caption));
                Trace.WriteLine($"[ClipRecorder] {step} done, {_frameCount} frames so far");
            }

            File.WriteAllText(Path.Combine(_outDir, "steps.json"), JsonConvert.SerializeObject(_steps, Formatting.Indented));

            if (_clip.PosterFrame is int poster)
            {
                if (poster > _frameCount)
                    throw new FormatException($"\"poster_frame\" is {poster}, but the clip has only {_frameCount} frames.");
                File.Copy(FramePath(poster), Path.Combine(_outDir, "poster.png"), overwrite: true);
            }
        }

        private async Task RunStepAsync(ClipStep step, CancellationToken token)
        {
            switch (step.Op)
            {
                case ClipOp.Open:
                    Open(step);
                    break;

                case ClipOp.Caption:
                    _caption = string.IsNullOrEmpty(step.Text) ? null : step.Text;
                    break;

                case ClipOp.Hold:
                    await HoldFramesAsync(step, step.Frames, token);
                    break;

                case ClipOp.Section:
                    int direction = Math.Sign(step.Delta);
                    for (int i = 0; i < Math.Abs(step.Delta); i++)
                    {
                        int before = _viewer.Section.Number;
                        if (direction > 0)
                            _viewer.StepUpNSections(1);
                        else
                            _viewer.StepDownNSections(1);
                        if (_viewer.Section.Number == before)
                            throw new ClipStepException(step, $"there is no section {(direction > 0 ? "above" : "below")} {before}");
                        await RenderFrameAsync(step, token);
                    }
                    break;

                case ClipOp.Pan:
                    Vector2 start = _viewer.Camera.LookAt;
                    Vector2 delta = new((float)step.Dx, (float)step.Dy);
                    for (int i = 1; i <= step.Frames; i++)
                    {
                        _viewer.Camera.LookAt = start + delta * (i / (float)step.Frames);
                        await RenderFrameAsync(step, token);
                    }
                    break;

                case ClipOp.Overlays:
                    _showOverlays = step.Show;
                    break;

                case ClipOp.Channel:
                    if (step.Channel is null)
                    {
                        RecordingOverrides.Channels = null;
                        break;
                    }

                    string[] names = State.volume.ChannelNames ?? [];
                    if (Array.IndexOf(names, step.Channel) < 0)
                        throw new ClipStepException(step, $"the volume has no channel \"{step.Channel}\" (it has {string.Join(", ", names)})");
                    RecordingOverrides.Channels = [new VolumeModel.ChannelInfo { ChannelName = step.Channel, SectionSource = VolumeModel.ChannelInfo.SectionInfo.SELECTED }];
                    break;

                case ClipOp.Transform:
                    // As the viewer's volume-transform menu does; the camera keeps its coordinates, so follow with an open.
                    string[] transforms = State.volume.TransformNames;
                    if (step.TransformName is string transformName && Array.IndexOf(transforms, transformName) < 0)
                        throw new ClipStepException(step, $"the volume has no transform \"{transformName}\" (it has {string.Join(", ", transforms)}; null is none)");
                    State.volume.ActiveVolumeTransform = step.TransformName;
                    break;

                case ClipOp.Contrast:
                    // Codes span only the export's crush range (a few bits on RC1), so the log names it for the clip's author.
                    foreach (var crushed in _viewer.Section.section.CrushedChannels)
                    {
                        (double autoMin, double autoMax) = crushed.Value.AutoRange();
                        Trace.WriteLine(FormattableString.Invariant(
                            $"[ClipRecorder] {step}: section {_viewer.Section.Number} channel {crushed.Key} is crushed to {crushed.Value.Bits} bits, Auto window {autoMin:0}-{autoMax:0}"));
                    }

                    RecordingOverrides.Contrast = step.Black is double black
                        ? new CrushContrastSetting(black, step.White!.Value, step.Gamma ?? 1.0, AutoGamma: step.Gamma is null)
                        : null;
                    break;

                case ClipOp.Segment:
                    await SegmentAsync(step, token);
                    break;

                case ClipOp.Ui:
                    await DialogAsync(step, token);
                    break;

                case ClipOp.Pen:
                    await PenAsync(step, token);
                    break;

                case ClipOp.Resegment:
                    await ResegmentAsync(step, token);
                    break;

                case ClipOp.Autopoly:
                    await AutoPolygonizeAsync(step, token);
                    break;

                case ClipOp.Drag:
                    await MouseStepAsync(step, () => DragAsync(step, token));
                    break;

                case ClipOp.Click:
                    await MouseStepAsync(step, () => ClickAsync(step, token));
                    break;

                case ClipOp.Wheel:
                    await MouseStepAsync(step, () => WheelAsync(step, token));
                    break;

                case ClipOp.Menu:
                    await MouseStepAsync(step, () => MenuAsync(step, token));
                    break;

                case ClipOp.Zoom:
                    double from = Math.Log(_viewer.Downsample);
                    double to = Math.Log(step.Downsample!.Value);
                    for (int i = 1; i <= step.Frames; i++)
                    {
                        _viewer.Downsample = Math.Exp(from + (to - from) * i / step.Frames);
                        await RenderFrameAsync(step, token);
                    }
                    break;
            }
        }

        /// <summary>
        /// Starts Viking's paint-brush segmentation with the step's disc and strokes painted, shows the paint alone for
        /// <see cref="ClipStep.PaintFrames"/>, sends it and shows the server's outline for <see cref="ClipStep.Frames"/>, then
        /// the accepted outline for <see cref="ClipStep.AcceptFrames"/>, and cancels. Nothing is saved, so no sign-in or write
        /// access is needed.
        /// </summary>
        private async Task SegmentAsync(ClipStep step, CancellationToken token)
        {
            var segment = State.SegmentForRecording
                ?? throw new ClipStepException(step, "segmentation is not available (the annotation extension did not load)");
            double radius = step.Radius ?? 20 * _viewer.Downsample;

            List<SegmentationDemoStroke> strokes = [];
            if (step.HasDisc)
                strokes.Add(new SegmentationDemoStroke([new Geometry.Vector2(step.X, step.Y)], radius, Background: false));
            foreach (ClipStroke stroke in step.Strokes)
                strokes.Add(new SegmentationDemoStroke([.. stroke.Points.Select(p => new Geometry.Vector2(p.X, p.Y))], stroke.Radius ?? radius, stroke.Background));

            using ISegmentationDemo demo = segment(new SegmentationDemoRequest(step.Endpoint!, step.Model, strokes, step.TlsName));
            RecordingOverrides.DrawActiveCommand = true;
            try
            {
                if (step.PaintFrames is int paintFrames)
                    await HoldFramesAsync(step, paintFrames, token);
                await demo.SendAsync(token);
                await HoldFramesAsync(step, step.Frames, token);
                if (step.AcceptFrames is int acceptFrames)
                {
                    demo.ShowAccepted();
                    await HoldFramesAsync(step, acceptFrames, token);
                }
            }
            finally
            {
                RecordingOverrides.DrawActiveCommand = false;
            }
        }

        /// <summary>
        /// Auto Polygonize on the circles in view: one batch, then its proposals with their buttons for
        /// <see cref="ClipStep.Frames"/>; with <c>accept</c>, that circle's proposal is replaced by the outline its check would
        /// save for <see cref="ClipStep.AcceptFrames"/>. Nothing is saved; Auto Polygonize is left as the user had it.
        /// </summary>
        private async Task AutoPolygonizeAsync(ClipStep step, CancellationToken token)
        {
            var start = State.AutoPolygonizeForRecording
                ?? throw new ClipStepException(step, "Auto Polygonize is not available (the annotation extension did not load)");
            if (!_showOverlays)
                throw new ClipStepException(step, "Auto Polygonize needs the annotations: turn overlays on before an autopoly step");

            using IAutoPolygonizeDemo demo = start(new SegmentationDemoRequest(step.Endpoint!, step.Model, [], step.TlsName));
            RecordingOverrides.DrawActiveCommand = true;
            try
            {
                IReadOnlyList<long> proposed = await demo.RunAsync(token);
                Trace.WriteLine($"[ClipRecorder] {step}: proposals for {string.Join(", ", proposed)}");
                await HoldFramesAsync(step, step.Frames, token);
                if (step.LocationId is long accept)
                {
                    demo.ShowAccepted(accept);
                    await HoldFramesAsync(step, step.AcceptFrames!.Value, token);
                }
            }
            finally
            {
                RecordingOverrides.DrawActiveCommand = false;
            }
        }

        /// <summary>
        /// Resegment on the step's location as its context menu starts it: the mask edit grows (or shrinks) from the polygon
        /// to <see cref="ClipStep.GrowNanometers"/> over <see cref="ClipStep.StrokeFrames"/> frames and is held for
        /// <see cref="ClipStep.EditFrames"/>; accepting it shows the mask dimmed over the old outline for
        /// <see cref="ClipStep.PaintFrames"/>; then it is sent and the server's outline held for <see cref="ClipStep.Frames"/>,
        /// and the accepted outline for <see cref="ClipStep.AcceptFrames"/>. Nothing is saved.
        /// </summary>
        private async Task ResegmentAsync(ClipStep step, CancellationToken token)
        {
            var start = State.ResegmentForRecording
                ?? throw new ClipStepException(step, "Resegment is not available (the annotation extension did not load)");

            using IResegmentDemo demo = start(step.LocationId!.Value, new SegmentationDemoRequest(step.Endpoint!, step.Model, [], step.TlsName));
            RecordingOverrides.DrawActiveCommand = true;
            try
            {
                for (int frame = 1; frame <= step.StrokeFrames; frame++)
                {
                    demo.Grow(step.GrowNanometers * frame / step.StrokeFrames);
                    await RenderFrameAsync(step, token);
                }

                await HoldFramesAsync(step, step.EditFrames, token);
                demo.AcceptEdit();
                if (step.PaintFrames is int pendingFrames)
                    await HoldFramesAsync(step, pendingFrames, token);
                await demo.SendAsync(token);
                await HoldFramesAsync(step, step.Frames, token);
                if (step.AcceptFrames is int acceptFrames)
                {
                    demo.ShowAccepted();
                    await HoldFramesAsync(step, acceptFrames, token);
                }
            }
            finally
            {
                RecordingOverrides.DrawActiveCommand = false;
            }
        }

        /// <summary>
        /// Draws a Pen Mode stroke through the step's points over <see cref="ClipStep.StrokeFrames"/> frames, lifts the pen
        /// so Viking shows its choice buttons for <see cref="ClipStep.Frames"/>, then shows <see cref="ClipStep.Choose"/>
        /// as hovering its button does for <see cref="ClipStep.ChooseFrames"/>, and cancels. No choice runs; nothing is saved.
        /// </summary>
        private async Task PenAsync(ClipStep step, CancellationToken token)
        {
            var startPen = State.PenForRecording
                ?? throw new ClipStepException(step, "Pen Mode is not available (the annotation extension did not load)");
            if (!_showOverlays)
                throw new ClipStepException(step, "Pen Mode needs the annotations: turn overlays on before a pen step");

            Geometry.Vector2[] points = [.. step.PenPoints.Select(p => new Geometry.Vector2(p.X, p.Y))];
            using IPenDemo pen = startPen(points[0]);
            RecordingOverrides.DrawActiveCommand = true;
            try
            {
                int added = 1;
                for (int frame = 1; frame <= step.StrokeFrames; frame++)
                {
                    int upTo = (int)Math.Ceiling(points.Length * (double)frame / step.StrokeFrames);
                    for (; added < upTo; added++)
                        pen.AddPoint(points[added]);
                    await RenderFrameAsync(step, token);
                }

                IReadOnlyList<string> choices = pen.Finish();
                Trace.WriteLine($"[ClipRecorder] {step}: choices {string.Join("; ", choices)}");
                await HoldFramesAsync(step, step.Frames, token);
                if (step.Choose is string label)
                {
                    pen.Highlight(label);
                    await HoldFramesAsync(step, step.ChooseFrames, token);
                    if (step.Keep)
                    {
                        pen.Keep();
                        await HoldFramesAsync(step, step.KeepFrames, token);
                    }
                }
            }
            finally
            {
                RecordingOverrides.DrawActiveCommand = false;
            }
        }

        /// <summary>
        /// Runs a mouse or menu step with its modifiers held (<see cref="InputModifiers.Override"/>) and the active command
        /// drawn. A warning or failed save that would open a message box fails the step with its text instead
        /// (<see cref="State.RecordingNotices"/>); record mode keeps edits in memory and refuses creating or deleting.
        /// </summary>
        private static async Task MouseStepAsync(ClipStep step, Func<Task> body)
        {
            List<string> notices = [];
            State.RecordingNotices = notices;
            InputModifiers.Override =
                (step.Modifiers.HasFlag(ClipModifiers.Shift) ? System.Windows.Forms.Keys.Shift : System.Windows.Forms.Keys.None)
                | (step.Modifiers.HasFlag(ClipModifiers.Ctrl) ? System.Windows.Forms.Keys.Control : System.Windows.Forms.Keys.None)
                | (step.Modifiers.HasFlag(ClipModifiers.Alt) ? System.Windows.Forms.Keys.Alt : System.Windows.Forms.Keys.None);
            RecordingOverrides.DrawActiveCommand = true;
            try
            {
                await body();
            }
            finally
            {
                InputModifiers.Override = null;
                State.RecordingNotices = null;
                RecordingOverrides.DrawActiveCommand = false;
            }

            if (notices.Count > 0)
                throw new ClipStepException(step, string.Join(" ", notices));
        }

        /// <summary>Sends one mouse event at a volume point on the current section, in the viewer's own screen pixels.</summary>
        private System.Drawing.Point SendMouse(SectionViewerControl.RecordedMouseEvent kind, ClipButton? button, double x, double y, int clicks = 0, int delta = 0)
        {
            Geometry.Vector2 screen = _viewer.WorldToScreen(x, y);
            System.Drawing.Point at = new((int)Math.Round(screen.X), (int)Math.Round(screen.Y));
            System.Windows.Forms.MouseButtons pressed = button switch
            {
                ClipButton.Left => System.Windows.Forms.MouseButtons.Left,
                ClipButton.Right => System.Windows.Forms.MouseButtons.Right,
                ClipButton.Middle => System.Windows.Forms.MouseButtons.Middle,
                _ => System.Windows.Forms.MouseButtons.None,
            };
            _viewer.SendMouseForRecording(kind, new System.Windows.Forms.MouseEventArgs(pressed, clicks, at.X, at.Y, delta));
            return at;
        }

        /// <summary>
        /// Presses the button at the step's <c>from</c>, moves to <c>to</c> over <see cref="ClipStep.Frames"/> frames, releases
        /// and holds <see cref="ClipStep.HoldFrames"/>: a control-point drag, a whole-shape move, Shift+drag on a line.
        /// </summary>
        private async Task DragAsync(ClipStep step, CancellationToken token)
        {
            SendMouse(SectionViewerControl.RecordedMouseEvent.Move, null, step.X, step.Y);
            SendMouse(SectionViewerControl.RecordedMouseEvent.Down, step.Button, step.X, step.Y, clicks: 1);
            for (int i = 1; i <= step.Frames; i++)
            {
                double t = i / (double)step.Frames;
                SendMouse(SectionViewerControl.RecordedMouseEvent.Move, step.Button, step.X + (step.ToX - step.X) * t, step.Y + (step.ToY - step.Y) * t);
                await RenderFrameAsync(step, token);
            }

            SendMouse(SectionViewerControl.RecordedMouseEvent.Up, step.Button, step.ToX, step.ToY, clicks: 1);
            await HoldFramesAsync(step, step.HoldFrames, token);
        }

        /// <summary>Where the last click step clicked, for the menu a right double-click opens there.</summary>
        private (double X, double Y, System.Drawing.Point Viewer)? _lastClick;

        /// <summary>A click or double-click at <c>at</c> as Windows sends it, then <see cref="ClipStep.HoldFrames"/>.</summary>
        private async Task ClickAsync(ClipStep step, CancellationToken token)
        {
            SendMouse(SectionViewerControl.RecordedMouseEvent.Move, null, step.X, step.Y);
            SendMouse(SectionViewerControl.RecordedMouseEvent.Down, step.Button, step.X, step.Y, clicks: 1);
            SendMouse(SectionViewerControl.RecordedMouseEvent.Click, step.Button, step.X, step.Y, clicks: 1);
            System.Drawing.Point at = SendMouse(SectionViewerControl.RecordedMouseEvent.Up, step.Button, step.X, step.Y, clicks: 1);
            if (step.Double)
            {
                SendMouse(SectionViewerControl.RecordedMouseEvent.Down, step.Button, step.X, step.Y, clicks: 2);
                SendMouse(SectionViewerControl.RecordedMouseEvent.DoubleClick, step.Button, step.X, step.Y, clicks: 2);
                SendMouse(SectionViewerControl.RecordedMouseEvent.Up, step.Button, step.X, step.Y, clicks: 2);
            }

            _lastClick = (step.X, step.Y, at);
            await HoldFramesAsync(step, step.HoldFrames, token);
        }

        /// <summary>Turns the wheel <see cref="ClipStep.Delta"/> notches at <c>at</c>, spread over <see cref="ClipStep.Frames"/>, then holds.</summary>
        private async Task WheelAsync(ClipStep step, CancellationToken token)
        {
            const int Notch = 120; // WHEEL_DELTA
            SendMouse(SectionViewerControl.RecordedMouseEvent.Move, null, step.X, step.Y);
            int sent = 0;
            for (int i = 1; i <= step.Frames; i++)
            {
                int upTo = (int)Math.Round(step.Delta * (double)i / step.Frames, MidpointRounding.AwayFromZero);
                if (upTo != sent)
                    SendMouse(SectionViewerControl.RecordedMouseEvent.Wheel, null, step.X, step.Y, delta: (upTo - sent) * Notch);
                sent = upTo;
                await RenderFrameAsync(step, token);
            }

            await HoldFramesAsync(step, step.HoldFrames, token);
        }

        /// <summary>
        /// Chooses an item of the context menu the last right double-click opened (<c>"Change Shape &gt; Circle"</c> walks a
        /// submenu): the menu is drawn into <see cref="ClipStep.HoldFrames"/> frames with the item highlighted, where it
        /// opened; with <c>keep</c> the item runs (edits stay in memory) and the result is held for <see cref="ClipStep.KeepFrames"/>.
        /// </summary>
        private async Task MenuAsync(ClipStep step, CancellationToken token)
        {
            System.Windows.Forms.ContextMenuStrip menu = RecordingOverrides.OpenMenu
                ?? throw new ClipStepException(step, "no context menu is open: a click step with \"button\": \"right\" and \"double\": true opens one");
            RecordingOverrides.OpenMenu = null;
            if (_lastClick is not (double clickX, double clickY, System.Drawing.Point clickViewer))
                throw new ClipStepException(step, "the menu was not opened by a click step");

            try
            {
                string[] path = [.. step.Choose!.Split('>').Select(p => p.Trim())];
                System.Windows.Forms.ToolStrip strip = menu;
                List<System.Windows.Forms.ToolStrip> shown = [menu];
                System.Windows.Forms.ToolStripMenuItem? item = null;
                for (int level = 0; level < path.Length; level++)
                {
                    System.Windows.Forms.ToolStripMenuItem[] offered = [.. strip.Items.OfType<System.Windows.Forms.ToolStripMenuItem>().Where(i => i.Available)];
                    item = offered.FirstOrDefault(i => string.Equals(MenuCaption(i), path[level], StringComparison.OrdinalIgnoreCase))
                        ?? throw new ClipStepException(step, $"no menu item \"{path[level]}\"; the menu offers: {string.Join("; ", offered.Select(MenuCaption))}");
                    item.Select();
                    if (level < path.Length - 1)
                    {
                        if (!item.HasDropDownItems)
                            throw new ClipStepException(step, $"\"{path[level]}\" has no submenu");
                        item.ShowDropDown();
                        strip = item.DropDown;
                        shown.Add(item.DropDown);
                    }
                }

                await Task.Delay(100, token); // let the menus paint the highlight before they are captured
                string viewPath = await RenderFrameAsync(step, token);
                WriteWithMenus(viewPath, shown, clickX, clickY, _viewer.PointToScreen(clickViewer));
                for (int i = 1; i < step.HoldFrames; i++)
                    File.Copy(viewPath, NextFramePath(), overwrite: true);

                menu.Close();
                if (step.Keep)
                {
                    item!.PerformClick();
                    Trace.WriteLine($"[ClipRecorder] {step}: ran \"{step.Choose}\"");
                    await HoldFramesAsync(step, step.KeepFrames, token);
                }
            }
            finally
            {
                menu.Close();
            }
        }

        private static string MenuCaption(System.Windows.Forms.ToolStripItem item) =>
            item.Text.Replace("&&", "\u0001").Replace("&", "").Replace("\u0001", "&");

        /// <summary>
        /// Draws the shown menus into the frame at <paramref name="framePath"/>, placed relative to the clicked point as they
        /// are on screen (<paramref name="clickOnScreen"/>), moved left or up as needed to stay inside the frame.
        /// </summary>
        private void WriteWithMenus(string framePath, IReadOnlyList<System.Windows.Forms.ToolStrip> menus, double clickX, double clickY, System.Drawing.Point clickOnScreen)
        {
            Geometry.Vector2 anchor;
            using (VikingXNA.Scene scene = ClipScene())
                anchor = scene.WorldToScreen(clickX, clickY);
            List<(System.Drawing.Bitmap Image, System.Drawing.Rectangle Where)> parts = [];
            try
            {
                foreach (System.Windows.Forms.ToolStrip menu in menus)
                {
                    System.Drawing.Rectangle bounds = menu.Bounds;
                    parts.Add((WindowCapture.Capture(menu.Handle),
                        new System.Drawing.Rectangle((int)Math.Round(anchor.X) + bounds.X - clickOnScreen.X, (int)Math.Round(anchor.Y) + bounds.Y - clickOnScreen.Y, bounds.Width, bounds.Height)));
                }

                byte[] view = File.ReadAllBytes(framePath);
                using MemoryStream stream = new(view);
                using System.Drawing.Bitmap frame = new(stream);
                int right = parts.Max(p => p.Where.Right), bottom = parts.Max(p => p.Where.Bottom);
                int left = parts.Min(p => p.Where.Left), top = parts.Min(p => p.Where.Top);
                int dx = right > frame.Width ? Math.Max(frame.Width - right, -left) : Math.Max(0, -left);
                int dy = bottom > frame.Height ? Math.Max(frame.Height - bottom, -top) : Math.Max(0, -top);
                using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(frame))
                {
                    foreach ((System.Drawing.Bitmap image, System.Drawing.Rectangle where) in parts)
                        g.DrawImage(image, where.X + dx, where.Y + dy, where.Width, where.Height);
                }

                frame.Save(framePath, System.Drawing.Imaging.ImageFormat.Png);
            }
            finally
            {
                foreach ((System.Drawing.Bitmap image, _) in parts)
                    image.Dispose();
            }
        }

        /// <summary>
        /// Draws the step's dialog over the view, placed where Viking puts it (F11 at the viewer's top right, F12 at its
        /// bottom right, Ctrl+G centred), with the text typed over <see cref="ClipStep.TypeFrames"/> and then held for
        /// <see cref="ClipStep.Frames"/>. The dialog is the real one, shown off screen and captured; nothing is opened.
        /// </summary>
        private async Task DialogAsync(ClipStep step, CancellationToken token)
        {
            string text = step.Text ?? "";
            List<string> typed = [];
            if (step.TypeFrames is int typeFrames)
            {
                for (int i = 1; i <= typeFrames; i++)
                    typed.Add(text.Substring(0, (int)Math.Ceiling(text.Length * (double)i / typeFrames)));
            }
            typed.Add(text);

            string viewPath = await RenderFrameAsync(step, token);
            byte[] view = File.ReadAllBytes(viewPath);
            string? path = viewPath;
            foreach (string shown in typed)
            {
                using System.Drawing.Bitmap dialog = await CaptureDialogAsync(step, shown);
                path ??= NextFramePath();
                WriteWithDialog(view, dialog, step.Dialog!, path);
                path = null;
            }

            string last = Path.Combine(_framesDir, string.Format(CultureInfo.InvariantCulture, "frame_{0:D6}.png", _frameCount));
            for (int i = 1; i < step.Frames; i++)
                File.Copy(last, NextFramePath(), overwrite: true);
        }

        private static async Task<System.Drawing.Bitmap> CaptureDialogAsync(ClipStep step, string text)
        {
            if (step.Dialog != ClipDialogs.GotoLocation)
            {
                var capture = State.CaptureDialogForRecording
                    ?? throw new ClipStepException(step, "the annotation extension did not load, so its dialogs cannot be shown");
                return await capture(step.Dialog!, text);
            }

            System.Drawing.Point offScreen = WindowCapture.OffScreen;
            using UI.Forms.GoToLocationForm form = new()
            {
                StartPosition = System.Windows.Forms.FormStartPosition.Manual,
                Location = offScreen,
                ShowInTaskbar = false,
            };
            form.FillForRecording(text); // unbinds the fields from the user's settings before Show would bind them
            form.Show();
            form.FillForRecording(text); // again: Show focuses X and selects its text
            form.Refresh();
            await Task.Delay(100);
            try
            {
                return WindowCapture.Capture(form.Handle);
            }
            finally
            {
                form.Close();
            }
        }

        /// <summary>Writes <paramref name="view"/> (a frame's PNG) with <paramref name="dialog"/> drawn where Viking shows it.</summary>
        private static void WriteWithDialog(byte[] view, System.Drawing.Bitmap dialog, string dialogName, string path)
        {
            using MemoryStream stream = new(view);
            using System.Drawing.Bitmap frame = new(stream);
            int x = dialogName == ClipDialogs.GotoLocation ? (frame.Width - dialog.Width) / 2 : frame.Width - dialog.Width;
            int y = dialogName switch
            {
                ClipDialogs.GotoStructure => 0,
                ClipDialogs.GotoLocationId => frame.Height - dialog.Height,
                _ => (frame.Height - dialog.Height) / 2,
            };

            using (System.Drawing.Graphics g = System.Drawing.Graphics.FromImage(frame))
                g.DrawImage(dialog, x, y, dialog.Width, dialog.Height);
            frame.Save(path, System.Drawing.Imaging.ImageFormat.Png);
        }

        /// <summary>Renders one frame of the view as it is and copies it until <paramref name="frames"/> are written.</summary>
        private async Task HoldFramesAsync(ClipStep step, int frames, CancellationToken token)
        {
            string held = await RenderFrameAsync(step, token);
            for (int i = 1; i < frames; i++)
                File.Copy(held, NextFramePath(), overwrite: true);
        }

        private void Open(ClipStep step)
        {
            if (step.LocationId is long locationId)
            {
                Func<long, bool> goTo = State.GoToAnnotationLocation
                    ?? throw new ClipStepException(step, "annotations are not available, so a location ID cannot be opened");
                if (!goTo(locationId))
                    throw new ClipStepException(step, $"location {locationId} could not be loaded (see the Viking log)");
                if (step.Downsample is double ds)
                    _viewer.Downsample = ds;
                return;
            }

            if (!State.volume.SectionViewModels.ContainsKey(step.Z))
                throw new ClipStepException(step, $"the volume has no section {step.Z}");
            _viewer.GoToLocation(new Vector2((float)step.X, (float)step.Y), step.Z, false, step.Downsample!.Value);
        }

        /// <summary>The viewer's view at the clip's frame size: what a frame shows.</summary>
        private VikingXNA.Scene ClipScene()
        {
            VikingXNA.Camera camera = new()
            {
                Downsample = _viewer.Camera.Downsample,
                Rotation = _viewer.Camera.Rotation,
            };
            camera.LookAt = _viewer.Camera.LookAt;
            return new VikingXNA.Scene(new Viewport(0, 0, _clip.Width, _clip.Height), camera);
        }

        /// <summary>Waits for the view's data, renders it at the clip size and saves the next frame; returns its path.</summary>
        private async Task<string> RenderFrameAsync(ClipStep step, CancellationToken token)
        {
            VikingXNA.Scene scene = ClipScene();
            VikingXNA.Camera camera = scene.Camera;
            int z = _viewer.Section.Number;

            // Every visible tile must have its texture (or a 404) before the draw: a downloaded tile becomes a texture
            // later on the UI thread, and a section entered just now drew black without this wait.
            string frame = $"frame {_frameCount + 1}, section {z}";
            Activity = $"{frame}: waiting for the visible tiles' textures";
            bool texturesReady = await _viewer.WaitForVisibleTexturesAsync(scene, z, token);
            if (!texturesReady)
                Trace.WriteLine($"[ClipRecorder] frame {_frameCount + 1}: not every visible tile of section {z} has a texture");
            string textureNote = texturesReady ? "" : " (some visible tiles still had no texture after 10 s)";
            Activity = $"{frame}: waiting for annotations{textureNote}";
            await WaitForViewAsync(step, z, token);

            // Animated lines take their phase from the frame's time in the clip, not the wall clock, so runs match and the
            // animation plays at its on-screen speed. A hold's copies keep the phase of its one rendered frame.
            VikingXNAGraphics.AnimationClock.FixedSeconds = _frameCount / (double)_clip.Fps;

            Vector2 lookAt = camera.LookAt;
            Activity = $"{frame}: drawing the frame{textureNote}";
            RenderTarget2D? target = await _viewer.RenderSceneToTexture(scene, lookAt.X, lookAt.Y, z,
                showOverlays: _showOverlays, asyncTextureLoad: false, token);
            if (target is null)
                throw new OperationCanceledException(token);

            string path = NextFramePath();
            Activity = $"{frame}: reading the frame back from the GPU and saving it";
            try
            {
                await target.SaveAsync(path, System.Drawing.Imaging.ImageFormat.Png);
            }
            finally
            {
                target.Dispose();
            }

            return path;
        }

        /// <summary>
        /// Waits until section <paramref name="z"/> has no tile waiting to download or become a texture and every
        /// <see cref="ViewReadiness"/> check holds, on two polls in a row (a load can be queued just after the first), or
        /// fails after <see cref="FrameTimeout"/>.
        /// </summary>
        private async Task WaitForViewAsync(ClipStep step, int z, CancellationToken token)
        {
            Stopwatch waited = Stopwatch.StartNew();
            int readyPolls = 0;
            while (readyPolls < 2)
            {
                token.ThrowIfCancellationRequested();
                if (waited.Elapsed > FrameTimeout)
                    throw new ClipStepException(step, $"frame {_frameCount + 1}: the view's tiles or annotations did not load within {FrameTimeout.TotalSeconds:0} s");

                readyPolls = SectionTileLoadStatus.IsLoaded(z) && (!_showOverlays || ViewReadiness.IsViewLoaded()) ? readyPolls + 1 : 0;
                await Task.Delay(PollInterval, token);
            }
        }

        private string NextFramePath()
        {
            _frameCount++;
            return FramePath(_frameCount);
        }

        private string FramePath(int frame) =>
            Path.Combine(_framesDir, string.Format(CultureInfo.InvariantCulture, "frame_{0:D6}.png", frame));

        private sealed class StepRecord(int step, string op, int frame, string? caption)
        {
            [JsonProperty("step")] public int Step { get; } = step;
            [JsonProperty("op")] public string Op { get; } = op;
            [JsonProperty("frame")] public int Frame { get; } = frame;
            [JsonProperty("caption")] public string? Caption { get; } = caption;
        }
    }

    /// <summary>A clip step that could not be carried out; the message names the step.</summary>
    public sealed class ClipStepException(ClipStep step, string reason, Exception? inner = null)
        : Exception($"Step {step.Index} ({step.OpName}): {reason}", inner);
}
