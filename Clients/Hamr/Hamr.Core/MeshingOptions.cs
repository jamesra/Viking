using AnnotationVizLib;
using CommandLine;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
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
        [Option('i', "LIDs", Required = false, HelpText = "Location IDs (Hamr meshes whole structures and refuses these; use -s)", Separator = ' ')]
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
        /// OData endpoint for <see cref="EndpointParam"/>: a named <see cref="Endpoint"/>, in upper or lower case, or a URL.
        /// Null when no endpoint was given.
        /// </summary>
        /// <exception cref="ArgumentException">What was given is neither.</exception>
        public Uri EndpointUri
        {
            get
            {
                if (_endpointUriResolved)
                    return _endpointUri;

                if (!string.IsNullOrWhiteSpace(EndpointParam))
                {
                    string given = EndpointParam.Trim();
                    _endpointUri = DataSource.EndpointMap.FirstOrDefault(e => e.Key.ToString().Equals(given, StringComparison.OrdinalIgnoreCase)).Value;
                    if (_endpointUri is null && !(Uri.TryCreate(given, UriKind.Absolute, out _endpointUri) && _endpointUri.Scheme is "http" or "https"))
                        throw new ArgumentException($"'{given}' is not a volume Hamr knows by name, or an OData URL.");
                }

                _endpointUriResolved = true;
                return _endpointUri;
            }
        }

        /// <summary>
        /// Refuse a run that does not say what to mesh.  Nothing may stand in for it: another cell's mesh would pass for the
        /// one that was asked for.
        /// </summary>
        /// <exception cref="ArgumentException">No structure or no volume was given; the message says which.</exception>
        public void RequireCell()
        {
            if (LocationIDs.Count > 0)
                throw new ArgumentException("Hamr meshes whole structures, not single locations. Leave out -i and give the structure's ID (-s 180).");
            if (StructureIDs.Count == 0)
                throw new ArgumentException("No structure was given. Enter at least one structure ID or label (-s 180 on the command line).");
            if (EndpointUri is null)
                throw new ArgumentException("No volume was given. Choose a volume first (-e RC1 on the command line).");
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
        /// Defaults to the public host; pass an empty value to fall back to <c>--corrections-dir</c>.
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

        [Option("stos-group", HelpText = "StosGroup under --correction-url or --corrections-dir : the group the positions are in. When omitted, Hamr takes the volume's own group from the correction service; --corrections-dir needs it.")]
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
        private static bool IsInteger(string input) => IntegerRegex.IsMatch(input);

        private static readonly Regex IntegerRangeRegex = new(@"^(\d+)\-(\d+)$");

        /// <summary>What an ID looks like, said after every complaint about an entry.</summary>
        const string IdExample = "Enter whole numbers such as 180, or a range such as 180-185.";

        /// <summary>
        /// Longest range the window expands.  Hamr sends at least two requests per ID, whether the volume has it or not (its
        /// locations are counted, then it is loaded), which took 0.09 s and 0.15 s each on RC1 (curl, IDs 200-249,
        /// 2026-12-23).  At the default four at a time, 1000 IDs are 2000 requests and at least a minute before the first
        /// slice.  Ten times that would keep the shared service busy for ten minutes; ten times less is a normal selection.
        /// The command line has no such limit, because scripts may ask for more.
        /// </summary>
        internal const int MaxWindowRangeLength = 1000;

        /// <summary>
        /// Expand ID arguments: integers, ranges (<c>10-12</c>), comma/semicolon lists and names of files holding more.
        /// </summary>
        /// <param name="input">The arguments.</param>
        /// <param name="idKind">What the IDs are called in a message ("structure ID", "location ID").</param>
        /// <param name="maxRangeLength">Longest range to expand; null for as many as a list can hold.</param>
        /// <exception cref="ArgumentException">An entry is not a number, a range that fits or an existing file; the message says which.</exception>
        public static List<ulong> InputParameterListToIDs(IEnumerable<string> input, string idKind = "ID", int? maxRangeLength = null) =>
            [.. (input ?? []).SelectMany(s => InputParameterListToIDs(s, idKind, maxRangeLength))];

        /// <inheritdoc cref="InputParameterListToIDs(IEnumerable{string}, string, int?)"/>
        public static List<ulong> InputParameterListToIDs(string input, string idKind = "ID", int? maxRangeLength = null)
        {
            int longest = maxRangeLength ?? Array.MaxLength;
            List<ulong> listNumbers = [];

            foreach (string chunk in (input ?? "").Split([',', ';']).Select(s => s.Trim())
                         .Where(s => !string.IsNullOrWhiteSpace(s)))
            {
                Match range = IntegerRangeRegex.Match(chunk);
                if (IsInteger(chunk))
                {
                    listNumbers.Add(ParseID(chunk, idKind));
                }
                else if (range.Success)
                {
                    ulong start = ParseID(range.Groups[1].Value, idKind, chunk);
                    ulong end = ParseID(range.Groups[2].Value, idKind, chunk);
                    if (start > end)
                        (start, end) = (end, start);

                    ulong last = end - start;
                    if (last >= (ulong)longest)
                        throw new ArgumentException(string.Create(CultureInfo.InvariantCulture,
                            $"'{chunk}' holds {last + 1m:N0} {idKind}s, and a range can hold at most {longest:N0}. Hamr asks the volume for each one, so enter only those you need."));

                    for (ulong i = 0; i <= last; i++)
                        listNumbers.Add(start + i);
                }
                else if (File.Exists(chunk))
                {
                    listNumbers.AddRange(ParseFile(chunk, idKind, maxRangeLength));
                }
                else
                {
                    throw new ArgumentException($"'{chunk}' is not a {idKind}. {IdExample}");
                }
            }

            return listNumbers;
        }

        private static ulong ParseID(string digits, string idKind, string entry = null)
        {
            if (ulong.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out ulong id))
                return id;

            throw new ArgumentException($"'{entry ?? digits}' is too large to be a {idKind}. {IdExample}");
        }

        private static List<ulong> ParseFile(string filename, string idKind, int? maxRangeLength)
        {
            List<ulong> results = [];
            try
            {
                foreach (string line in File.ReadLines(filename))
                {
                    results.AddRange(InputParameterListToIDs(line, idKind, maxRangeLength));
                }
            }
            catch (Exception e) when (e is not ArgumentException)
            {
                Trace.WriteLine($"Failed to parse ID file {filename}: {e}");
                throw new ArgumentException($"The ID file '{filename}' could not be read: {e.Message}", e);
            }

            return results;
        }

        /// <summary>
        /// A length typed in the window.  A decimal comma is refused: the invariant culture reads it as a thousands
        /// separator, which would turn 12,5 into 125.
        /// </summary>
        /// <param name="text">What was typed.</param>
        /// <param name="field">The box's name, for the message.</param>
        public static double ParseNanometres(string text, string field)
        {
            const NumberStyles plain = NumberStyles.Float & ~NumberStyles.AllowExponent;
            if (double.TryParse(text, plain, CultureInfo.InvariantCulture, out double nm) && double.IsFinite(nm))
                return nm;

            throw new ArgumentException(string.IsNullOrWhiteSpace(text)
                ? $"{field} (under Advanced) is empty. Enter a number of nanometres, for example 12.5."
                : $"{field} (under Advanced): '{text.Trim()}' is not a number. Enter nanometres with a point for decimals, for example 12.5.");
        }

        /// <summary>
        /// Turn the raw arguments into usable values: ID lists, the correction flags, timing switches and the
        /// OData request cap.  Throws <see cref="ArgumentException"/> for a value that cannot be used.
        /// </summary>
        public virtual void ProcessStrings()
        {
            this.LocationIDs = InputParameterListToIDs(LocationIDParams ?? [], "location ID");
            this.StructureIDs = InputParameterListToIDs(StructureIDParams ?? [], "structure ID");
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
