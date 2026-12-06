using System;
using System.Collections.Generic;
using System.Globalization;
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

    public enum ClipOp { Open, Section, Pan, Zoom, Hold, Caption }

    /// <summary>One step of a <see cref="ClipSpec"/>; which fields are set depends on <see cref="Op"/>.</summary>
    public sealed class ClipStep
    {
        public int Index { get; private set; }
        public ClipOp Op { get; private set; }
        public string OpName { get; private set; } = "";

        /// <summary>open: the location to go to, or null for <see cref="X"/>, <see cref="Y"/>, <see cref="Z"/>.</summary>
        public long? LocationId { get; private set; }

        /// <summary>open: volume pixels and section number.</summary>
        public double X { get; private set; }
        public double Y { get; private set; }
        public int Z { get; private set; }

        /// <summary>open (optional with a location, required with x,y,z) and zoom: downsample, volume pixels per screen pixel.</summary>
        public double? Downsample { get; private set; }

        /// <summary>section: sections to move, signed.</summary>
        public int Delta { get; private set; }

        /// <summary>pan: volume pixels to move the view centre.</summary>
        public double Dx { get; private set; }
        public double Dy { get; private set; }

        /// <summary>pan, zoom, hold: frames to write.</summary>
        public int Frames { get; private set; }

        /// <summary>caption: text in force from this step on; empty clears it.</summary>
        public string? Text { get; private set; }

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
                default:
                    throw new FormatException($"Step {index}: unknown op \"{op}\" (open, section, pan, zoom, hold, caption).");
            }

            return step;
        }

        private static double Number(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || (t.Type != JTokenType.Integer && t.Type != JTokenType.Float))
                throw new FormatException($"Step {index}: \"{name}\" must be a number.");
            return (double)t;
        }

        private static long Long(JObject o, string name, int index)
        {
            JToken? t = o[name];
            if (t is null || t.Type != JTokenType.Integer)
                throw new FormatException($"Step {index}: \"{name}\" must be a whole number.");
            return (long)t;
        }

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

        private static int FrameCount(JObject o, int index)
        {
            long frames = Long(o, "frames", index);
            if (frames < 1 || frames > 100_000)
                throw new FormatException($"Step {index}: \"frames\" must be 1 to 100000.");
            return (int)frames;
        }

        public override string ToString() => string.Format(CultureInfo.InvariantCulture, "step {0} ({1})", Index, OpName);
    }
}
