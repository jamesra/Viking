using AnnotationVizLib;
using CommandLine;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using Viking.Common;

namespace Hamr.Core
{
    /// <summary>
    /// What to mesh and how: the source, the structures, registration correction and contour simplification.
    /// Hamr and the MonogameTestbed both parse their command lines into a subclass of this (the options carry
    /// CommandLineParser attributes), and Hamr's side panel edits the same object.  Backend classes take it
    /// explicitly instead of reading a global.
    /// </summary>
    public partial class MeshingOptions
    {
        /// <summary>
        /// The raw StructureID arguments
        /// </summary>
        [Option('s', "SIDs", Required = false, HelpText = "Structure IDs", Separator = ' ')]
        public IEnumerable<string> StructureIDParams { get; set; }

        public List<ulong> StructureIDs { get; set; } = [];

        /// <summary>
        /// The raw LocationID arguments
        /// </summary>
        [Option('i', "LIDs", Required = false, HelpText = "Location IDs", Separator = ' ')]
        public IEnumerable<string> LocationIDParams { get; set; }

        public List<ulong> LocationIDs { get; set; } = [];

        [Option('e', "Endpoint", Required = false,
            HelpText =
                "Endpoint, either URL or one of [TEST, RC1, RC2, RC3, TEMPORALMONKEY, INFERIORMONKEY, CPED, RPC1, RPC2, RPC3]",
            Separator = ' ')]
        public string EndpointParam
        {
            get => _endpointParam;
            set
            {
                _endpointParam = value;
                _endpointUriResolved = false;
                _endpointUri = null;
            }
        }

        string _endpointParam;
        Uri _endpointUri;
        bool _endpointUriResolved;

        /// <summary>
        /// OData endpoint for <see cref="EndpointParam"/>: a named <see cref="Endpoint"/> or a URL.  Null when no
        /// endpoint was given.
        /// </summary>
        public Uri EndpointUri
        {
            get
            {
                if (_endpointUriResolved)
                    return _endpointUri;

                _endpointUriResolved = true;
                if (string.IsNullOrWhiteSpace(EndpointParam))
                    return null;

                try
                {
                    var endpoint = EndpointParam.ToEnum<Endpoint>();
                    if (DataSource.EndpointMap.TryGetValue(endpoint, out Uri mapped))
                    {
                        _endpointUri = mapped;
                        return _endpointUri;
                    }
                }
                catch
                {
                }

                Console.WriteLine($"Could not convert {EndpointParam} to predefined Endpoint.  Trying as URI");
                _endpointUri = new Uri(EndpointParam);
                return _endpointUri;
            }
        }

        [Option('b', "boundaries", Required = false, HelpText = "TypeID's defining surfaces boundaries to include in output", Separator = ' ', Default = null)]
        public IEnumerable<ulong> BoundaryIDs { get; set; } = [];

        /// <summary>
        /// When set, child structures of each -s ID are not loaded. Synapses, gap junctions, and rafts are included by default.
        /// </summary>
        [Option("exclude-children", Default = false, HelpText = "Do not load child structures of the IDs given with -s (alias: -xc / --xc). Children are included by default.")]
        public bool ExcludeChildren { get; set; }

        [Option("xc", Default = false, Hidden = true)]
        public bool ExcludeChildrenAlias { get; set; }

        /// <summary>
        /// True unless <see cref="ExcludeChildren"/> (or --xc) was passed. Passed to OData as include_children.
        /// </summary>
        public bool IncludeChildren => !ExcludeChildren;

        /// <summary>
        /// Reflect volume Z through the XY plane in the 3D view. Camera3D uses +Z as up, so unflipped
        /// section numbers appear inverted relative to a typical stack. Exported meshes keep volume Z.
        /// Toggle at runtime in Hamr with I.
        /// </summary>
        [Option("invert-z", Default = false, HelpText = "Negate Z in the 3D view (Camera3D is Z-up). Does not change exported meshes.")]
        public bool InvertZ { get; set; }

        /// <summary>
        /// Registration correction flags before SliceGraph.Create.
        /// Values: none, neighbor (default), curvefit, all/everything. Combine as "neighbor,curvefit".
        /// The default matches the correction service, which applies the published field only. CurveFit stays here
        /// as an opt-in for experiments: the service dropped it on 2026-10-27 (docs/publication_notes.md).
        /// </summary>
        [Option("correction", Default = "neighbor",
            HelpText = "Registration fixes (flags): none | neighbor (residual displacement field, the default and what the correction service applies) | curvefit (leave-one-out Catmull-Rom pass, opt-in) | all/everything (neighbor then curvefit).")]
        public string CorrectionParam { get; set; }

        /// <summary>
        /// Parsed <see cref="CorrectionParam"/>. Omitted / blank is <see cref="CorrectionMode.Neighbor"/>.
        /// </summary>
        public CorrectionMode Correction { get; set; } = CorrectionMode.Neighbor;

        /// <summary>
        /// XY search radius in nanometres when neighbor correction runs. Pads the loaded cells' AABB
        /// to discover neighboring structures on each occupied section.
        /// </summary>
        [Option("correction-radius", Default = 2000.0,
            HelpText = "Neighbor search radius in nm for --correction neighbor|all (default 2000). Used only without a published field (no --correction-url or --corrections-dir).")]
        public double CorrectionRadiusNm { get; set; } = 2000.0;

        /// <summary>
        /// Optional cap on each registration translation magnitude in nm. Omitted = no ClampProcessOffset.
        /// </summary>
        [Option("correction-max-offset-nm", Required = false,
            HelpText = "Optional max XY translation in nm for neighbor/curvefit. When omitted, translations are not magnitude-clamped.")]
        public double? CorrectionMaxOffsetNm { get; set; }

        /// <summary>
        /// Leave-one-out Catmull-Rom half-window (neighbors below and above the peeled node).
        /// </summary>
        [Option("correction-curvefit-window", Default = 7,
            HelpText = "Curvefit leave-one-out half-window size (default 7).")]
        public int CorrectionCurveFitWindow { get; set; } = 7;

        [Option("corrections-dir", HelpText = "Published correction root ({StosGroup}/manifest.json). When set (and --correction-url is not), --correction neighbor loads this field instead of OData neighbors.")]
        public string CorrectionsDirectory { get; set; }

        /// <summary>
        /// Live AnnotateSectionCorrections gRPC base URL (Identity CorrectionServiceUrl). Preferred over
        /// <see cref="CorrectionsDirectory"/> so mesh runs use the same published maps as Viking/Jotunn.
        /// Defaults to the public host; pass an empty value to fall back to <c>--corrections-dir</c> or OData neighbors.
        /// </summary>
        [Option("correction-url", Default = "https://corrections.codepharm.net/",
            HelpText = "Correction service URL (gRPC). Downloads the published residual field for --correction neighbor|all. Preferred over --corrections-dir. Default https://corrections.codepharm.net/.")]
        public string CorrectionServiceUrl { get; set; } = "https://corrections.codepharm.net/";

        /// <summary>
        /// Annotation database / volume key the correction service catalogs under. When omitted, resolved via the
        /// service's ListVolumes against -e (Endpoint name and/or OData URI).
        /// </summary>
        [Option("correction-volume", HelpText = "Correction-set volume key (annotation database name). When omitted, auto-resolved from the correction service ListVolumes using -e.")]
        public string CorrectionVolume { get; set; }

        [Option("stos-group", HelpText = "StosGroup under --correction-url or --corrections-dir : the group the positions are in. Required to use either; no set is guessed.")]
        public string CorrectionStosGroup { get; set; }

        /// <summary>
        /// 0 = use env <c>VIKING_ODATA_MAX_CONCURRENT</c> or factory default (4).
        /// </summary>
        [Option("odata-concurrent", Default = 0,
            HelpText = "Max concurrent OData requests (default 4, or env VIKING_ODATA_MAX_CONCURRENT). Raise only when the host can take it.")]
        public int ODataConcurrent { get; set; }

        /// <summary>
        /// Max density-gate spacing (nm/vert) for closed polygons; with hull-adaptive mode this is the
        /// nearly-convex end (ratio ≥ 0.95). Convoluted rings lerp down to 20 nm. Default 50. Set &lt;= 0 to disable.
        /// </summary>
        [Option("contour-simplify-spacing-nm", Default = 50.0,
            HelpText = "Max density-gate spacing in nm/vert for closed polygons (hull-adaptive: 50 at ratio≥0.95, 20 at ratio≤0.70). Polylines never simplified. Default 50. Set <= 0 to disable.")]
        public double ContourSimplifySpacingNm { get; set; } = 50.0;

        /// <summary>
        /// Max distance (nm) from the simplified closed contour to the original when density simplify runs. Default 10.
        /// </summary>
        [Option("contour-simplify-tol-nm", Default = 10.0,
            HelpText = "Max distance in nm from simplified closed contour to original when density simplify runs. Polylines are never simplified. Default 10.")]
        public double ContourSimplifyTolNm { get; set; } = 10.0;

        /// <summary>
        /// Density-gated closed-contour simplify for SliceGraph.Create. Geometry is already in nm.
        /// Uses hull-area–adaptive spacing (convex → spacing-nm, convoluted → 20 nm).
        /// </summary>
        public ContourSimplifyOptions ContourSimplify =>
            ContourSimplifySpacingNm <= 0 || ContourSimplifyTolNm <= 0
                ? ContourSimplifyOptions.Disabled
                : new ContourSimplifyOptions(ContourSimplifySpacingNm, ContourSimplifyTolNm, adaptiveHullSpacing: true);

        /// <summary>
        /// Off by default so the timing hooks cost nothing in a normal run.
        /// Requires Server GC (the apps set ServerGarbageCollection=true); aborts otherwise.
        /// </summary>
        [Option("timings", Required = false,
            HelpText = "Accumulate and print mesh generation phase timings when the run finishes (requires Server GC)", Default = false)]
        public bool Timings { get; set; }

        private static readonly Regex IntegerRegex = IntegerPattern();
        private static readonly Regex IntegerRangeRegex = new(@"^(\d+)\-(\d+)$");
        private static readonly Regex IntegerOrIntegerRangeRegex = new(@"^(\d+-\d+|\d+)$");

        /// <summary>
        /// Convert a number string, or a string of two integers separated by a hyphen, to a list of integers.
        /// </summary>
        private static List<ulong> NumberRangeToList(string input)
        {
            if (IsInteger(input))
                return [Convert.ToUInt64(input)];

            Match m = IntegerRangeRegex.Match(input);
            if (!m.Success)
                throw new ArgumentException($"'{input}' is not an integer or integer range");

            ulong start = Convert.ToUInt64(m.Groups[1].Value);
            ulong end = Convert.ToUInt64(m.Groups[2].Value);
            if (start > end)
                (start, end) = (end, start);

            var listNumbers = new List<ulong>((int)(end - start) + 1);
            for (ulong val = start; val <= end; val++)
                listNumbers.Add(val);

            return listNumbers;
        }

        private static bool IsIntegerRange(string input) => IntegerRangeRegex.IsMatch(input);

        private static bool IsInteger(string input) => IntegerRegex.IsMatch(input);

        private static bool IsIntegerOrIntegerRange(string input) => IntegerOrIntegerRangeRegex.IsMatch(input);

        /// <summary>
        /// Expand ID arguments: integers, ranges (<c>10-12</c>), comma/semicolon lists and names of files holding more.
        /// </summary>
        public static List<ulong> InputParameterListToIDs(IEnumerable<string> input) =>
            [.. (input ?? []).SelectMany(InputParameterListToIDs)];

        public static List<ulong> InputParameterListToIDs(string input)
        {
            List<ulong> listNumbers = [];

            foreach (string chunk in input.Split([',', ';']).Select(s => s.Trim())
                         .Where(s => !string.IsNullOrWhiteSpace(s)))
            {
                if (IsIntegerOrIntegerRange(chunk))
                {
                    if (IsInteger(chunk))
                    {
                        listNumbers.Add(Convert.ToUInt64(chunk));
                    }
                    else if (IsIntegerRange(chunk))
                    {
                        listNumbers.AddRange(NumberRangeToList(chunk));
                    }
                    else
                    {
                        throw new ArgumentException($"Unexpected argument in ID list {chunk}");
                    }
                }
                else
                {
                    listNumbers.AddRange(ParseFile(chunk));
                }
            }

            return listNumbers;
        }

        private static List<ulong> ParseFile(string filename)
        {
            List<ulong> results = [];
            if (!File.Exists(filename))
                throw new ArgumentException($"File argument {filename} was not found, is it in the path?");

            try
            {
                foreach (string line in File.ReadLines(filename))
                {
                    results.AddRange(InputParameterListToIDs(line));
                }
            }
            catch (Exception e) when (e is not ArgumentException)
            {
                Console.WriteLine($"Failed to parse ID file {filename}: {e.Message}");
                throw;
            }

            return results;
        }

        /// <summary>
        /// Turn the raw arguments into usable values: ID lists, the correction flags, timing switches and the
        /// OData request cap.  Throws <see cref="ArgumentException"/> for a value that cannot be used.
        /// </summary>
        public virtual void ProcessStrings()
        {
            this.LocationIDs = InputParameterListToIDs(LocationIDParams ?? []);
            this.StructureIDs = InputParameterListToIDs(StructureIDParams ?? []);
            BoundaryIDs ??= [];
            ExcludeChildren |= ExcludeChildrenAlias;
            ParseCorrection();
            MorphologyMesh.MeshPhaseTimings.Enabled = Timings;
            MorphologyMesh.ChordGenStats.Enabled = Timings;
            if (Timings)
                MorphologyMesh.ChordGenStats.Reset();
            if (Timings && !System.Runtime.GCSettings.IsServerGC)
            {
                throw new ArgumentException(
                    "--timings requires Server GC. Build with <ServerGarbageCollection>true</ServerGarbageCollection> " +
                    "(Release x64 is the supported benchmark config). Workstation GC pauses dominate wall clock and look like " +
                    "low CPU utilization; those runs are not comparable to Server GC timings.");
            }

            if (ODataConcurrent > 0)
                AnnotationVizLib.OData.ODataMorphologyFactory.MaxConcurrentRequests = ODataConcurrent;
        }

        /// <summary>
        /// Parse <see cref="CorrectionParam"/> into <see cref="Correction"/>.
        /// </summary>
        public void ParseCorrection()
        {
            Correction = ParseCorrectionMode(CorrectionParam);
        }

        /// <summary>
        /// none, neighbor, curvefit, all/everything, or a comma list of flags.  Blank is <see cref="CorrectionMode.Neighbor"/>.
        /// </summary>
        public static CorrectionMode ParseCorrectionMode(string value)
        {
            if (string.IsNullOrWhiteSpace(value))
                return CorrectionMode.Neighbor;

            string raw = value.Trim();
            if (raw.Equals("curvefit", StringComparison.OrdinalIgnoreCase))
                return CorrectionMode.CurveFit;

            if (Enum.TryParse(raw, ignoreCase: true, out CorrectionMode mode))
                return mode;

            string known = "none, neighbor, curvefit, all, everything";
            throw new ArgumentException($"Unknown --correction value '{value}'. Expected one of: {known} (flags may be combined, e.g. neighbor,curvefit).");
        }

        /// <summary>
        /// CommandLineParser only binds long names with a double dash. Map the single-dash forms the CLI help advertises.
        /// </summary>
        public static string[] NormalizeChildStructureFlags(string[] args)
        {
            string[] mapped = new string[args.Length];
            for (int i = 0; i < args.Length; i++)
            {
                mapped[i] = args[i] switch
                {
                    "-xc" => "--xc",
                    "-exclude-children" => "--exclude-children",
                    _ => args[i]
                };
            }
            return mapped;
        }

        [GeneratedRegex(@"^(\d+)$")]
        private static partial Regex IntegerPattern();
    }
}
