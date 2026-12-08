using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Viking.Demo
{
    /// <summary>
    /// A documentation clip for <c>Viking.exe --demo --record clip.json --out dir</c>. The format is owned by the docs
    /// site: connectomes-docs <c>media/scripts/viking_clips/SPEC.md</c>.
    /// </summary>
    public sealed class ClipSpec
    {
        public string Name { get; private set; } = "";

        /// <summary>The volume's VikingXML address. Record mode does not sign in, so a volume name cannot be looked up.</summary>
        public string VolumeUrl { get; private set; } = "";

        public int Fps { get; private set; } = 30;
        public int Width { get; private set; } = 1280;
        public int Height { get; private set; } = 720;

        /// <summary>The frame (1 = the first) copied to <c>poster.png</c> next to <c>frames</c>, or null for none.</summary>
        public int? PosterFrame { get; private set; }

        public IReadOnlyList<ClipStep> Steps { get; private set; } = [];

        /// <summary>Reads a clip; throws <see cref="FormatException"/> naming the field that is wrong.</summary>
        public static ClipSpec Parse(string json)
        {
            JObject root;
            try
            {
                root = JObject.Parse(json);
            }
            catch (JsonException ex)
            {
                throw new FormatException("The clip is not valid JSON: " + ex.Message, ex);
            }

            ClipSpec clip = new()
            {
                Name = (string?)root["name"] ?? "",
                VolumeUrl = ((string?)root["volume"] ?? "").Trim(),
                Fps = PositiveInt(root, "fps", 30),
                Width = PositiveInt(root, "width", 1280),
                Height = PositiveInt(root, "height", 720),
                PosterFrame = root["poster_frame"] is JToken poster && poster.Type != JTokenType.Null ? PositiveInt(root, "poster_frame", 1) : null,
            };

            if (!Uri.TryCreate(clip.VolumeUrl, UriKind.Absolute, out Uri? volume)
                || (volume.Scheme != Uri.UriSchemeHttp && volume.Scheme != Uri.UriSchemeHttps))
            {
                throw new FormatException(
                    $"\"volume\" must be the volume's VikingXML address (http or https), not \"{clip.VolumeUrl}\": record mode does not sign in, so it cannot look up a volume by name.");
            }

            if (root["steps"] is not JArray steps || steps.Count == 0)
                throw new FormatException("\"steps\" must be a list with at least one step.");

            List<ClipStep> parsed = [];
            for (int i = 0; i < steps.Count; i++)
            {
                if (steps[i] is not JObject step)
                    throw new FormatException($"Step {i} is not an object.");
                parsed.Add(ClipStep.Parse(step, i));
            }

            clip.Steps = parsed;
            return clip;
        }

        private static int PositiveInt(JObject o, string name, int fallback)
        {
            JToken? token = o[name];
            if (token is null || token.Type == JTokenType.Null)
                return fallback;
            if (token.Type != JTokenType.Integer || (int)token <= 0)
                throw new FormatException($"\"{name}\" must be a positive whole number.");
            return (int)token;
        }
    }

    public enum ClipOp { Open, Section, Pan, Zoom, Hold, Caption, Overlays, Channel, Contrast, Segment, Ui, Pen, Resegment, Autopoly, Transform, Drag, Click, Wheel, Menu }

    /// <summary>The mouse button of a <c>drag</c> or <c>click</c> step.</summary>
    public enum ClipButton { Left, Right, Middle }

    /// <summary>Modifier keys a mouse step holds.</summary>
    [Flags]
    public enum ClipModifiers { None = 0, Shift = 1, Ctrl = 2, Alt = 4 }

    /// <summary>The dialogs a <c>ui</c> step can show.</summary>
    public static class ClipDialogs
    {
        /// <summary>Ctrl+G: go to X, Y, Z and downsample.</summary>
        public const string GotoLocation = "goto_location";

        /// <summary>F11: go to a structure ID.</summary>
        public const string GotoStructure = "goto_structure";

        /// <summary>F12: go to a location ID.</summary>
        public const string GotoLocationId = "goto_location_id";

        public static readonly string[] All = [GotoLocation, GotoStructure, GotoLocationId];
    }

    /// <summary>One step of a <see cref="ClipSpec"/>; which fields are set depends on <see cref="Op"/>.</summary>
    public sealed class ClipStep
    {
        public int Index { get; private set; }
        public ClipOp Op { get; private set; }
        public string OpName { get; private set; } = "";

        /// <summary>open: the location to go to, or null for <see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>; resegment: the
        /// polygon; autopoly: the circle whose proposal is accepted ("accept"), or null.</summary>
        public long? LocationId { get; private set; }

        /// <summary>open: volume pixels and section number; segment: the point painted, in volume pixels on the current section.</summary>
        public double X { get; private set; }
        public double Y { get; private set; }
        public int Z { get; private set; }

        /// <summary>open (optional with a location, required with x,y,z) and zoom: downsample, volume pixels per screen pixel.</summary>
        public double? Downsample { get; private set; }

        /// <summary>
        /// section: sections to move, signed. Counts the sections the volume has, as the up and down keys do, so a step
        /// skips missing section numbers: +29 from section 1 lands on 32 when two numbers in between are missing.
        /// wheel: notches turned, signed (positive is away from the user), spread over <see cref="Frames"/>.
        /// </summary>
        public int Delta { get; private set; }

        /// <summary>pan: volume pixels to move the view centre.</summary>
        public double Dx { get; private set; }
        public double Dy { get; private set; }

        /// <summary>pan, zoom, hold: frames to write; segment: frames the proposal is held (its "hold").</summary>
        public int Frames { get; private set; }

        /// <summary>caption: text in force from this step on; empty clears it. ui: the text typed into the dialog.</summary>
        public string? Text { get; private set; }

        /// <summary>overlays: true draws annotations and the other overlays (the default), false hides them.</summary>
        public bool Show { get; private set; } = true;

        /// <summary>channel: the one channel every section draws, in greyscale; null returns to each section's own channels.</summary>
        public string? Channel { get; private set; }

        /// <summary>
        /// contrast: the crushed-channel codes (0 to 255, <c>CrushInfo.StorageMaximum</c>) drawn black and white and the gamma (null: Auto gamma for that window).
        /// <see cref="Black"/> null returns to the Auto window. Channels that are not crushed are drawn unchanged.
        /// </summary>
        public double? Black { get; private set; }
        public double? White { get; private set; }
        public double? Gamma { get; private set; }

        /// <summary>segment: the segmentation service address the clip uses (only in this run; nothing is saved).</summary>
        public string? Endpoint { get; private set; }

        /// <summary>segment: the certificate name to expect when <see cref="Endpoint"/> names the local container (<c>https://localhost:40449</c>), or null.</summary>
        public string? TlsName { get; private set; }

        /// <summary>segment: the model id the service must report, or null for whatever it serves.</summary>
        public string? Model { get; private set; }

        /// <summary>segment: radius in volume pixels of the disc painted at <see cref="X"/>, <see cref="Y"/>; null is 20 screen pixels.</summary>
        public double? Radius { get; private set; }

        /// <summary>segment: true when the step paints a disc at <see cref="X"/>, <see cref="Y"/> (before its <see cref="Strokes"/>).</summary>
        public bool HasDisc { get; private set; }

        /// <summary>segment: brush strokes painted after the disc, in order.</summary>
        public IReadOnlyList<ClipStroke> Strokes { get; private set; } = [];

        /// <summary>pen: the stroke, volume pixels on the current section; at least two points.</summary>
        public IReadOnlyList<(double X, double Y)> PenPoints { get; private set; } = [];

        /// <summary>pen: the caption of the choice to highlight after the buttons' <see cref="Frames"/>, or null.</summary>
        public string? Choose { get; private set; }

        /// <summary>pen: frames the highlighted <see cref="Choose"/> is shown.</summary>
        public int ChooseFrames { get; private set; }

        /// <summary>pen: run <see cref="Choose"/> and keep the edited outline in memory for later steps (never saved); menu: run
        /// the chosen item the same way.</summary>
        public bool Keep { get; private set; }

        /// <summary>pen: frames showing the kept outline once the choice has run.</summary>
        public int KeepFrames { get; private set; }

        /// <summary>pen: frames over which the stroke is drawn (<see cref="Frames"/> is the buttons' hold).</summary>
        public int StrokeFrames { get; private set; }

        /// <summary>transform: the volume transform (a StosGroup name), or null for none.</summary>
        public string? TransformName { get; private set; }

        /// <summary>ui: one of <see cref="ClipDialogs"/>.</summary>
        public string? Dialog { get; private set; }

        /// <summary>ui: frames over which <see cref="Text"/> is typed, one more character group per frame, or null to show it whole.</summary>
        public int? TypeFrames { get; private set; }

        /// <summary>resegment: the mask edit in nanometres, positive grows; 0 keeps the polygon's own mask.</summary>
        public double GrowNanometers { get; private set; }

        /// <summary>resegment: frames the edited mask is held after it reaches <see cref="GrowNanometers"/>.</summary>
        public int EditFrames { get; private set; }

        /// <summary>segment: frames showing the paint alone before it is sent, or null to send at once; resegment: frames
        /// showing the accepted mask dimmed before it is sent.</summary>
        public int? PaintFrames { get; private set; }

        /// <summary>segment: frames showing the accepted outline after the proposal's <see cref="Frames"/>, or null to stop at the proposal.</summary>
        public int? AcceptFrames { get; private set; }

        /// <summary>drag: where the drag ends, volume pixels on the current section (it starts at <see cref="X"/>, <see cref="Y"/>).
        /// click and wheel use <see cref="X"/>, <see cref="Y"/> ("at").</summary>
        public double ToX { get; private set; }
        public double ToY { get; private set; }

        /// <summary>drag, click: the button; left by default.</summary>
        public ClipButton Button { get; private set; }

        /// <summary>drag, click, wheel: the modifier keys held for the whole step.</summary>
        public ClipModifiers Modifiers { get; private set; }

        /// <summary>click: a double-click.</summary>
        public bool Double { get; private set; }

        /// <summary>drag, click, wheel, menu: frames held at the end of the step (drag and wheel: after their <see cref="Frames"/>).</summary>
        public int HoldFrames { get; private set; }

        internal static ClipStep Parse(JObject o, int index)
        {
            string op = ((string?)o["op"] ?? "").Trim().ToLowerInvariant();
            ClipStep step = new() { Index = index, OpName = op };
            switch (op)
            {
                case "open":
                    step.Op = ClipOp.Open;
                    if (o["location_id"] is JToken loc && loc.Type != JTokenType.Null)
                    {
                        step.LocationId = Long(o, "location_id", index);
                        step.Downsample = OptionalPositive(o, "ds", index);
                    }
                    else
                    {
                        step.X = Number(o, "x", index);
                        step.Y = Number(o, "y", index);
                        step.Z = (int)Long(o, "z", index);
                        step.Downsample = OptionalPositive(o, "ds", index)
                            ?? throw new FormatException($"Step {index} (open): \"ds\" is required with x, y, z.");
                    }
                    break;
                case "section":
                    step.Op = ClipOp.Section;
                    step.Delta = (int)Long(o, "delta", index);
                    if (step.Delta == 0)
                        throw new FormatException($"Step {index} (section): \"delta\" must not be 0.");
                    break;
                case "pan":
                    step.Op = ClipOp.Pan;
                    step.Dx = Number(o, "dx", index);
                    step.Dy = Number(o, "dy", index);
                    step.Frames = FrameCount(o, index);
                    break;
                case "zoom":
                    step.Op = ClipOp.Zoom;
                    step.Downsample = OptionalPositive(o, "ds", index)
                        ?? throw new FormatException($"Step {index} (zoom): \"ds\" is required.");
                    step.Frames = FrameCount(o, index);
                    break;
                case "hold":
                    step.Op = ClipOp.Hold;
                    step.Frames = FrameCount(o, index);
                    break;
                case "caption":
                    step.Op = ClipOp.Caption;
                    step.Text = (string?)o["text"] ?? "";
                    break;
                case "overlays":
                    step.Op = ClipOp.Overlays;
                    if (o["show"] is not JToken show || show.Type != JTokenType.Boolean)
                        throw new FormatException($"Step {index} (overlays): \"show\" must be true or false.");
                    step.Show = (bool)show;
                    break;
                case "channel":
                    step.Op = ClipOp.Channel;
                    JToken? name = o["name"];
                    if (name is null || (name.Type != JTokenType.String && name.Type != JTokenType.Null))
                        throw new FormatException($"Step {index} (channel): \"name\" must be a channel name, or null for each section's own channels.");
                    string? channel = ((string?)name)?.Trim();
                    step.Channel = string.IsNullOrEmpty(channel) ? null : channel;
                    break;
                case "transform":
                    step.Op = ClipOp.Transform;
                    JToken? transformName = o["name"];
                    if (transformName is null || (transformName.Type != JTokenType.String && transformName.Type != JTokenType.Null))
                        throw new FormatException($"Step {index} (transform): \"name\" must be a volume transform name, or null for none (each section in its own mosaic coordinates).");
                    string? transform = ((string?)transformName)?.Trim();
                    step.TransformName = string.IsNullOrEmpty(transform) ? null : transform;
                    break;
                case "contrast":
                    step.Op = ClipOp.Contrast;
                    if (o["auto"] is JToken auto && auto.Type == JTokenType.Boolean && (bool)auto)
                        break;
                    step.Black = Number(o, "black", index);
                    step.White = Number(o, "white", index);
                    if (step.Black < 0 || step.White > 255 || step.White <= step.Black)
                        throw new FormatException($"Step {index} (contrast): \"black\" and \"white\" are stored codes, 0 to 255, and \"white\" must be above \"black\".");
                    step.Gamma = OptionalPositive(o, "gamma", index);
                    break;
                case "segment":
                    step.Op = ClipOp.Segment;
                    step.ParseService(o, index);
                    step.HasDisc = o["x"] is not null || o["y"] is not null;
                    if (step.HasDisc)
                    {
                        step.X = Number(o, "x", index);
                        step.Y = Number(o, "y", index);
                    }

                    step.Radius = OptionalPositive(o, "radius", index);
                    step.Strokes = ClipStroke.ParseList(o["strokes"], index);
                    if (!step.HasDisc && !step.Strokes.Any(s => !s.Background))
                        throw new FormatException($"Step {index} (segment): give \"x\" and \"y\" for a disc, or a foreground stroke in \"strokes\".");
                    step.Frames = FrameCount(o, index, "hold");
                    step.PaintFrames = o["paint_frames"] is JToken pf && pf.Type != JTokenType.Null ? FrameCount(o, index, "paint_frames") : null;
                    step.AcceptFrames = o["accept_hold"] is JToken ah && ah.Type != JTokenType.Null ? FrameCount(o, index, "accept_hold") : null;
                    break;
                case "resegment":
                    step.Op = ClipOp.Resegment;
                    step.ParseService(o, index);
                    step.LocationId = Long(o, "location_id", index);
                    step.GrowNanometers = o["grow_nm"] is JToken g && g.Type != JTokenType.Null ? Number(o, "grow_nm", index) : 0;
                    if (double.IsNaN(step.GrowNanometers) || double.IsInfinity(step.GrowNanometers))
                        throw new FormatException($"Step {index} (resegment): \"grow_nm\" must be a finite number.");
                    step.StrokeFrames = o["grow_frames"] is JToken gf && gf.Type != JTokenType.Null ? FrameCount(o, index, "grow_frames") : 1;
                    step.EditFrames = FrameCount(o, index, "edit_hold");
                    step.PaintFrames = o["pending_hold"] is JToken ph && ph.Type != JTokenType.Null ? FrameCount(o, index, "pending_hold") : null;
                    step.Frames = FrameCount(o, index, "hold");
                    step.AcceptFrames = o["accept_hold"] is JToken rah && rah.Type != JTokenType.Null ? FrameCount(o, index, "accept_hold") : null;
                    break;
                case "autopoly":
                    step.Op = ClipOp.Autopoly;
                    step.ParseService(o, index);
                    step.Frames = FrameCount(o, index, "hold");
                    if (o["accept"] is JToken accept && accept.Type != JTokenType.Null)
                    {
                        step.LocationId = Long(o, "accept", index);
                        step.AcceptFrames = FrameCount(o, index, "accept_hold");
                    }
                    break;
                case "pen":
                    step.Op = ClipOp.Pen;
                    step.PenPoints = ClipStroke.ParsePoints(o["points"], $"Step {index} (pen)");
                    if (step.PenPoints.Count < 2)
                        throw new FormatException($"Step {index} (pen): \"points\" needs at least two points.");
                    step.StrokeFrames = FrameCount(o, index, "frames");
                    step.Frames = FrameCount(o, index, "hold");
                    string? choose = ((string?)o["choose"])?.Trim();
                    step.Choose = string.IsNullOrEmpty(choose) ? null : choose;
                    if (step.Choose is not null)
                        step.ChooseFrames = FrameCount(o, index, "choose_hold");
                    if (o["keep"] is JToken keep && keep.Type != JTokenType.Null)
                    {
                        if (keep.Type != JTokenType.Boolean)
                            throw new FormatException($"Step {index} (pen): \"keep\" must be true or false.");
                        step.Keep = (bool)keep;
                        if (step.Keep && step.Choose is null)
                            throw new FormatException($"Step {index} (pen): \"keep\" needs \"choose\" (the choice to run).");
                        if (step.Keep)
                            step.KeepFrames = FrameCount(o, index, "keep_hold");
                    }
                    break;
                case "ui":
                    step.Op = ClipOp.Ui;
                    step.Dialog = ((string?)o["dialog"])?.Trim().ToLowerInvariant();
                    if (step.Dialog is null || Array.IndexOf(ClipDialogs.All, step.Dialog) < 0)
                        throw new FormatException($"Step {index} (ui): \"dialog\" must be one of {string.Join(", ", ClipDialogs.All)}.");
                    if (o["text"] is not JToken text || text.Type != JTokenType.String)
                        throw new FormatException($"Step {index} (ui): \"text\" must be the text typed into the dialog.");
                    step.Text = (string)text!;
                    step.Frames = FrameCount(o, index, "hold");
                    step.TypeFrames = o["type_frames"] is JToken tf && tf.Type != JTokenType.Null ? FrameCount(o, index, "type_frames") : null;
                    break;
                case "drag":
                    step.Op = ClipOp.Drag;
                    (step.X, step.Y) = Point(o, "from", index);
                    (step.ToX, step.ToY) = Point(o, "to", index);
                    step.Frames = FrameCount(o, index, "frames");
                    step.HoldFrames = FrameCount(o, index, "hold");
                    step.Button = ParseButton(o, index);
                    step.Modifiers = ParseModifiers(o, index);
                    break;
                case "click":
                    step.Op = ClipOp.Click;
                    (step.X, step.Y) = Point(o, "at", index);
                    step.HoldFrames = FrameCount(o, index, "hold");
                    step.Button = ParseButton(o, index);
                    step.Modifiers = ParseModifiers(o, index);
                    step.Double = OptionalBool(o, "double", index);
                    break;
                case "wheel":
                    step.Op = ClipOp.Wheel;
                    (step.X, step.Y) = Point(o, "at", index);
                    step.Delta = (int)Long(o, "delta", index);
                    if (step.Delta == 0)
                        throw new FormatException($"Step {index} (wheel): \"delta\" (wheel notches, signed) must not be 0.");
                    step.Frames = FrameCount(o, index, "frames");
                    step.HoldFrames = FrameCount(o, index, "hold");
                    step.Modifiers = ParseModifiers(o, index);
                    break;
                case "menu":
                    step.Op = ClipOp.Menu;
                    string? item = ((string?)o["choose"])?.Trim();
                    if (string.IsNullOrEmpty(item))
                        throw new FormatException($"Step {index} (menu): \"choose\" must be the item's caption (\"Change Shape > Circle\" for a submenu item).");
                    step.Choose = item;
                    step.HoldFrames = FrameCount(o, index, "hold");
                    step.Keep = OptionalBool(o, "keep", index);
                    if (step.Keep)
                        step.KeepFrames = FrameCount(o, index, "keep_hold");
                    break;
                default:
                    throw new FormatException($"Step {index}: unknown op \"{op}\" (open, section, pan, zoom, hold, caption, overlays, channel, contrast, segment, ui, pen, resegment, autopoly, transform, drag, click, wheel, menu).");
            }

            return step;
        }

        /// <summary>segment, resegment: "endpoint" (required), "model" and "tls_name".</summary>
        private void ParseService(JObject o, int index)
        {
            Endpoint = ((string?)o["endpoint"])?.Trim();
            if (string.IsNullOrEmpty(Endpoint))
                throw new FormatException($"Step {index} ({OpName}): \"endpoint\" must be the segmentation service address.");
            string? model = ((string?)o["model"])?.Trim();
            Model = string.IsNullOrEmpty(model) ? null : model;
            string? tlsName = ((string?)o["tls_name"])?.Trim();
            TlsName = string.IsNullOrEmpty(tlsName) ? null : tlsName;
        }

        private static double Number(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
                throw new FormatException($"Step {index}: \"{name}\" must be a number.");
            return (double)t;
        }

        /// <summary>An [x, y] field, volume pixels.</summary>
        private static (double X, double Y) Point(JObject o, string name, int index)
        {
            if (o[name] is not JArray xy || xy.Count != 2 || !xy.All(v => v.Type is JTokenType.Integer or JTokenType.Float))
                throw new FormatException($"Step {index}: \"{name}\" must be [x, y] in volume pixels.");
            return ((double)xy[0], (double)xy[1]);
        }

        private static bool OptionalBool(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || t.Type == JTokenType.Null)
                return false;
            if (t.Type != JTokenType.Boolean)
                throw new FormatException($"Step {index}: \"{name}\" must be true or false.");
            return (bool)t;
        }

        private static ClipButton ParseButton(JObject o, int index)
        {
            string? button = ((string?)o["button"])?.Trim().ToLowerInvariant();
            return button switch
            {
                null or "" or "left" => ClipButton.Left,
                "right" => ClipButton.Right,
                "middle" => ClipButton.Middle,
                _ => throw new FormatException($"Step {index}: \"button\" must be left, right or middle."),
            };
        }

        private static ClipModifiers ParseModifiers(JObject o, int index)
        {
            JToken? t = o["modifiers"];
            if (t is null || t.Type == JTokenType.Null)
                return ClipModifiers.None;
            if (t is not JArray names)
                throw new FormatException($"Step {index}: \"modifiers\" must be a list of shift, ctrl, alt.");
            ClipModifiers held = ClipModifiers.None;
            foreach (JToken name in names)
            {
                held |= ((string?)name)?.Trim().ToLowerInvariant() switch
                {
                    "shift" => ClipModifiers.Shift,
                    "ctrl" or "control" => ClipModifiers.Ctrl,
                    "alt" => ClipModifiers.Alt,
                    _ => throw new FormatException($"Step {index}: \"modifiers\" must be a list of shift, ctrl, alt, not \"{name}\"."),
                };
            }
            return held;
        }

        private static long Long(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || t.Type != JTokenType.Integer)
                throw new FormatException($"Step {index}: \"{name}\" must be a whole number.");
            return (long)t;
        }

        internal static double? OptionalPositiveIn(JObject o, string name, int index) => OptionalPositive(o, name, index);

        private static double? OptionalPositive(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || t.Type == JTokenType.Null)
                return null;
            double value = Number(o, name, index);
            if (value <= 0 || double.IsNaN(value) || double.IsInfinity(value))
                throw new FormatException($"Step {index}: \"{name}\" must be above 0.");
            return value;
        }

        private static int FrameCount(JObject o, int index, string name = "frames")
        {
            long frames = Long(o, name, index);
            if (frames < 1 || frames > 100_000)
                throw new FormatException($"Step {index}: \"{name}\" must be 1 to 100000.");
            return (int)frames;
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "step {0} ({1})", Index, OpName);
    }

    /// <summary>One brush stroke of a <c>segment</c> step: <c>{"points": [[x, y], ...], "background": false, "radius": 40}</c>.</summary>
    public sealed class ClipStroke
    {
        /// <summary>Volume pixels on the current section; one point paints a disc.</summary>
        public IReadOnlyList<(double X, double Y)> Points { get; private set; } = [];

        /// <summary>True paints background (red); false, the default, paints foreground (blue).</summary>
        public bool Background { get; private set; }

        /// <summary>Brush radius in volume pixels; null uses the step's radius.</summary>
        public double? Radius { get; private set; }

        /// <summary>A list of [x, y]; <paramref name="where"/> starts the error message.</summary>
        internal static IReadOnlyList<(double X, double Y)> ParsePoints(JToken? token, string where)
        {
            if (token is not JArray points || points.Count == 0)
                throw new FormatException($"{where}: \"points\" must be a list of [x, y].");

            List<(double, double)> path = [];
            foreach (JToken point in points)
            {
                if (point is not JArray xy || xy.Count != 2 || !xy.All(v => v.Type is JTokenType.Integer or JTokenType.Float))
                    throw new FormatException($"{where}: each point must be [x, y].");
                path.Add(((double)xy[0], (double)xy[1]));
            }

            return path;
        }

        internal static IReadOnlyList<ClipStroke> ParseList(JToken? token, int index)
        {
            if (token is null || token.Type == JTokenType.Null)
                return [];
            if (token is not JArray strokes)
                throw new FormatException($"Step {index} (segment): \"strokes\" must be a list of strokes.");

            List<ClipStroke> parsed = [];
            foreach (JToken item in strokes)
            {
                string where = $"Step {index} (segment): stroke {parsed.Count}";
                if (item is not JObject o || o["points"] is not JArray points || points.Count == 0)
                    throw new FormatException($"{where} needs \"points\", a list of [x, y].");

                ClipStroke stroke = new() { Points = ParsePoints(points, where) };
                if (o["background"] is JToken background && background.Type != JTokenType.Null)
                {
                    if (background.Type != JTokenType.Boolean)
                        throw new FormatException($"{where}: \"background\" must be true or false.");
                    stroke.Background = (bool)background;
                }

                stroke.Radius = ClipStep.OptionalPositiveIn(o, "radius", index);
                parsed.Add(stroke);
            }

            return parsed;
        }
    }
}
