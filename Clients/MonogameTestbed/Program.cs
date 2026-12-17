using AnnotationVizLib;
using CommandLine;
using CommandLine.Text;
using Microsoft.Extensions.Logging;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using MathNet.Numerics;
using MorphologyMesh;
using VikingXNAGraphics;

namespace MonogameTestbed
{
    /// <summary>
    /// The main class.
    /// </summary>
    public static partial class Program
    {
        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool AllocConsole();

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        internal static partial bool FreeConsole();

        private static readonly IntPtr DpiAwarenessContextPerMonitorAwareV2 = new(-4);

        [LibraryImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool SetProcessDpiAwarenessContext(IntPtr value);

        /// <summary>
        /// Opts the process into true pixel coordinates.  Without this Windows virtualizes every size and position
        /// we ask about, so a 3840x2160 monitor at 150% scaling reports itself as 2560x1440 and fullscreen captures
        /// come out at that reduced size.  Must run before any window exists for the choice to take effect.
        /// </summary>
        private static void EnablePerMonitorDpiAwareness()
        {
            try
            {
                SetProcessDpiAwarenessContext(DpiAwarenessContextPerMonitorAwareV2);
            }
            catch (EntryPointNotFoundException)
            {
                //Present since Windows 10 1703; older builds simply stay scaled.
            }
        }


        static System.IO.StreamWriter DebugLogFile = null;

        public partial class CommandLineOptions : MeshingOptions
        {
            [Option("show-correction-field", Default = false, HelpText = "Draw the published/service residual quiver on BajajTest 2D views.")]
            public bool ShowCorrectionField { get; set; }

            /// <summary>
            /// The output file or path name
            /// </summary>
            [Option('o', "output", Required = false, HelpText = "Output folder name", Separator = ' ', Default = null)]
            public string OutputPath { get; set; }

            /// <summary>
            /// Quit the program upon completion
            /// </summary>
            [Option('q', "quiet", Required = false,
                HelpText = "Quit program as soon as renders are generated and saved", Separator = ' ', Default = false)]
            public bool Quiet { get; set; }

            /// <summary>
            /// Prints additional information to the console
            /// </summary>
            [Option('v', "verbose", Required = false,
                HelpText = "Print additional information to the console", Separator = ' ', Default = false)]
            public bool Verbose { get; set; }

            /// <summary>
            /// Save a log file
            /// </summary>
            [Option('l', "log", Required = false,
                HelpText = "Write a log file", Separator = ' ', Default = false)]
            public bool Log { get; set; }

            /// <summary>
            /// Display help
            /// </summary>
            [Option('h', "help", Required = false, HelpText = "Show help", Separator = ' ', Default = false)]
            public bool ShowHelp { get; set; }

            [Option("mode", Required = false, HelpText = "Startup test mode, e.g. BajajTest or BajajMultiTest")]
            public string ModeParam { get; set; }

            internal TestMode? StartupTestMode { get; private set; }

            [Option("screenshots", Required = false, HelpText = "Dump view PNGs under the output folder (BAJAJTEST stage views, or a single frame for other modes)", Default = false)]
            public bool Screenshots { get; set; }

            [Option("repro", Required = false, HelpText = "BAJAJTEST ReproSet index, range, comma list, or 'all'")]
            public string ReproParam { get; set; }

            public bool ReproAll { get; private set; }

            public List<int> ReproIndices { get; private set; }

            [Option("repro-locations", Required = false, HelpText = "BAJAJTEST: mesh the slice spanning these LocationIDs instead of a ReproSet index")]
            public string ReproLocationsParam { get; set; }

            public List<ulong> ReproLocations { get; private set; }

            /// <summary>
            /// Text file with one failed slice per line (LocationIDs), typically written by BajajMultiTest as
            /// <c>bajajmultitest_failed_slices.txt</c>. Each non-comment line becomes an ad-hoc BajajTest case.
            /// </summary>
            [Option("repro-locations-file", Required = false,
                HelpText = "BAJAJTEST: text file with one slice per line of LocationIDs (from BajajMultiTest failed-slice report)")]
            public string ReproLocationsFile { get; set; }

            /// <summary>Parsed slices from <see cref="ReproLocationsFile"/>; a one-ID entry is an isolated annotation.</summary>
            public List<ulong[]> ReproLocationSlicesFromFile { get; private set; }

            /// <summary>
            /// Null (the default) builds ad-hoc repro slices with the same density-gated <see cref="ContourSimplify"/>
            /// BajajMultiTest uses, so a slice from its failed-slice list reproduces with the same vertices.  A value
            /// forces the legacy always-simplify path at that tolerance.
            /// </summary>
            [Option("repro-tolerance", Required = false, HelpText = "Always simplify --repro-locations polygons at this tolerance (nm). Default: the density-gated --contour-simplify-* settings BajajMultiTest uses.")]
            public double? ReproTolerance { get; set; }

            [Option("capture-request", Required = false, HelpText = "JSON file listing extra or replacement screenshot shots")]
            public string CaptureRequestPath { get; set; }

            /// <summary>
            /// Diagnosis runs on the 2D line/chord/index views; the shaded 3D renders cost the most capture time and
            /// only matter for final verification, so they are opt-in.
            /// </summary>
            [Option("3d", Required = false, HelpText = "BAJAJTEST screenshots: also capture the shaded 3D mesh renders (final verification). Default captures only the 2D chord, index, and region views", Default = false)]
            public bool Capture3D { get; set; }

            [Option("cameras", Required = false, HelpText = "Comma-separated 3D camera presets for every 3D screenshot (top, oblique, oblique-back, side, front, below). One PNG per camera. A capture request's cameras3D takes precedence.")]
            public string CamerasParam { get; set; }

            [Option("display", Required = false, HelpText = "Monitor to capture on: an index from --list-displays, or 'primary'. Defaults to a secondary monitor when capturing so the primary display is left alone.")]
            public string DisplayParam { get; set; }

            [Option("list-displays", Required = false, HelpText = "Print the attached monitors with their indices and exit", Default = false)]
            public bool ListDisplays { get; set; }

            public CaptureRequestFile CaptureRequest { get; private set; }

            private static readonly Regex ReproRangeRegex = new(@"^(\d+)\-(\d+)$");

            /// <summary>
            /// Convert links to files and number ranges into sets of numbers that programs can more easily access
            /// </summary>
            public override void ProcessStrings()
            {
                base.ProcessStrings();
                ParseStartupMode();
                ParseReproParam();
                ParseReproLocations();
                ParseReproLocationsFile();
                LoadCaptureRequest();
                ApplyCameraPresets();
            }

            private void ParseStartupMode()
            {
                if (string.IsNullOrWhiteSpace(ModeParam))
                    return;

                if (Enum.TryParse(ModeParam, ignoreCase: true, out TestMode parsed))
                {
                    StartupTestMode = parsed;
                    return;
                }

                throw new ArgumentException($"Unknown test mode '{ModeParam}'. Use a TestMode name such as BajajTest or BajajMultiTest.");
            }

            private void ParseReproParam()
            {
                if (string.IsNullOrWhiteSpace(ReproParam))
                    return;

                if (ReproParam.Equals("all", StringComparison.OrdinalIgnoreCase))
                {
                    ReproAll = true;
                    return;
                }

                ReproIndices = [];
                foreach (string chunk in ReproParam.Split([',', ';']).Select(s => s.Trim()).Where(s => s.Length > 0))
                {
                    if (int.TryParse(chunk, out int index))
                    {
                        ReproIndices.Add(index);
                        continue;
                    }

                    Match range = ReproRangeRegex.Match(chunk);
                    if (!range.Success)
                        throw new ArgumentException($"'{chunk}' is not a ReproSet index, range, or 'all'");

                    int start = int.Parse(range.Groups[1].Value);
                    int end = int.Parse(range.Groups[2].Value);
                    if (start > end)
                        (start, end) = (end, start);
                    for (int i = start; i <= end; i++)
                        ReproIndices.Add(i);
                }
            }

            private void ParseReproLocations()
            {
                if (string.IsNullOrWhiteSpace(ReproLocationsParam))
                    return;

                ReproLocations = [];
                foreach (string chunk in ReproLocationsParam.Split([',', ';', ' ', '/'], StringSplitOptions.RemoveEmptyEntries))
                {
                    if (ulong.TryParse(chunk.Trim(), out ulong id) == false)
                        throw new ArgumentException($"'{chunk}' in --repro-locations is not a LocationID");

                    ReproLocations.Add(id);
                }

                //A single LocationID is an isolated annotation (its slice holds that one contour and a cap).
                if (ReproLocations.Count < 1)
                    throw new ArgumentException("--repro-locations needs at least one LocationID");
            }

            private void ParseReproLocationsFile()
            {
                if (string.IsNullOrWhiteSpace(ReproLocationsFile))
                    return;

                if (!File.Exists(ReproLocationsFile))
                    throw new FileNotFoundException($"Repro locations file was not found: {ReproLocationsFile}");

                ReproLocationSlicesFromFile = [];
                int lineNumber = 0;
                foreach (string rawLine in File.ReadLines(ReproLocationsFile))
                {
                    lineNumber++;
                    string line = rawLine;
                    int comment = line.IndexOf('#');
                    if (comment >= 0)
                        line = line[..comment];
                    line = line.Trim();
                    if (line.Length == 0)
                        continue;

                    List<ulong> ids = [];
                    foreach (string chunk in line.Split([',', ';', ' ', '/'], StringSplitOptions.RemoveEmptyEntries))
                    {
                        if (ulong.TryParse(chunk.Trim(), out ulong id) == false)
                            throw new ArgumentException($"'{chunk}' on line {lineNumber} of --repro-locations-file is not a LocationID");
                        ids.Add(id);
                    }

                    if (ids.Count < 1)
                        throw new ArgumentException($"Line {lineNumber} of --repro-locations-file needs at least one LocationID");

                    ReproLocationSlicesFromFile.Add([.. ids]);
                }

                if (ReproLocationSlicesFromFile.Count == 0)
                    throw new ArgumentException($"--repro-locations-file '{ReproLocationsFile}' contained no LocationID slices");
            }

            private void LoadCaptureRequest()
            {
                if (string.IsNullOrWhiteSpace(CaptureRequestPath))
                    return;

                if (!File.Exists(CaptureRequestPath))
                    throw new FileNotFoundException($"Capture request file was not found: {CaptureRequestPath}");

                string json = File.ReadAllText(CaptureRequestPath);
                CaptureRequest = System.Text.Json.JsonSerializer.Deserialize<CaptureRequestFile>(json, CaptureRequestFile.JsonOptions)
                    ?? throw new ArgumentException($"Failed to parse capture request JSON: {CaptureRequestPath}");
            }

            private void ApplyCameraPresets()
            {
                List<CaptureCameraRequest> cameras = ScreenshotCapture.ParseCameraPresets(CamerasParam);
                if (cameras is null)
                    return;

                CaptureRequest ??= new CaptureRequestFile();
                if (CaptureRequest.Cameras3D is { Count: > 0 })
                    return;

                CaptureRequest.Cameras3D = cameras;
            }

        }

        public static CommandLineOptions options;

        static MorphologyRegistration _registration;

        /// <summary>
        /// Registration correction for this run's <see cref="options"/>.  Shared so every BajajTest case reuses the
        /// field downloaded or loaded for the first one.
        /// </summary>
        public static MorphologyRegistration Registration =>
            options is null ? null : (_registration ??= new MorphologyRegistration(options));

        static string LogPath;

        /// <summary>
        /// Process start time.  The trace log and the BajajMultiTest failed-slice report both name their files
        /// with this stamp so the two can be matched up afterwards.
        /// </summary>
        public static readonly DateTime RunStarted = DateTime.Now;

        /// <summary>Timestamp shared by every per-run output file name.</summary>
        public static string RunStamp => RunStarted.ToString("MM.dd.yyyy HH.mm.ss");

        static readonly string LogFile = RunStamp + ".log";

        static string LogFullPath => System.IO.Path.Combine(LogPath, LogFile);

        static TextWriter SynchronizedLogWriter = null;
        static TextWriterTraceListener LogListener = null;
        static ConsoleTraceListener ConsoleListener = null;
        static ILoggerFactory LoggerFactory = null;
        static ILogger Logger = null;

        /// <summary>
        /// The main entry point for the application.
        /// </summary>
        [STAThread]
        static void Main(string[] args)
        {

            EnablePerMonitorDpiAwareness();

            bool HaveConsole = false;
            try
            {
                HaveConsole = AllocConsole();

#if DEBUG
                Console.WriteLine($"App Domain Base Directory: {AppDomain.CurrentDomain.BaseDirectory}");
#endif

                var result = CommandLine.Parser.Default.ParseArguments<CommandLineOptions>(MeshingOptions.NormalizeChildStructureFlags(args));
                result
                    .WithParsed<CommandLineOptions>(o =>
                    {
                        try
                        {
                            o.ProcessStrings();
                            Program.options = o;
                        }
                        catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or FormatException or JsonException)
                        {
                            //Same outcome as an unknown flag: print the error, the full option list, and quit.
                            AbortWithHelp(result, args, ex.Message);
                        }
                    })
                    .WithNotParsed(errors =>
                    {
                        AbortWithHelp(result, args, "Unable to parse command line arguments");
                    });

                if (result.Tag == CommandLine.ParserResultType.NotParsed || Program.options is null)
                {
                    //AbortWithHelp already exited; this covers the case where WithParsed never ran.
                    return;
                }

                // Build help text - we know parsing succeeded at this point
                HelpText helpText = HelpText.AutoBuild<CommandLineOptions>(result, null, null);


                //If no parameters were supplied or help was requested then print help
                if (Program.options.ShowHelp)
                {
                    helpText = HelpText.AutoBuild<CommandLineOptions>(result, null, null);
                    Console.WriteLine(helpText);
                    while (Console.Read() == 0)
                    {
                        Task.Delay(250);
                    }

                    //If help was requested, then quit afterword.
                    return;
                }

                if (Program.options.ListDisplays)
                {
                    MonoTestbed.PrintDisplays();
                    return;
                }

                ConfigureDiagnostics();


                if (args.Length == 0)
                    Console.WriteLine(helpText);


                InitializeMathnet();

                using MonoTestbed game = new();
                game.Run();
            }
            finally
            {
                if (HaveConsole)
                    FreeConsole();

                StopDiagnostics();
            }
        }

        /// <summary>
        /// Print the error, the same option list -h would show, and exit.  Used for unknown flags and for
        /// recognised options whose values fail validation in <see cref="CommandLineOptions.ProcessStrings"/>.
        /// </summary>
        private static void AbortWithHelp<T>(ParserResult<T> result, string[] args, string reason)
        {
            //The single-arg AutoBuild only accepts NotParsed; validation failures after a successful parse need
            //the configuring overload so the option list still prints.
            HelpText errorHelpText = HelpText.AutoBuild(result, h => HelpText.DefaultParsingErrorsHandler(result, h), e => e);
            errorHelpText.AddPreOptionsLine($"Aborting: {reason}");
            errorHelpText.AddPreOptionsLine($"Arguments: {string.Join(' ', args)}");
            errorHelpText.AddPreOptionsLine("");
            Console.WriteLine(errorHelpText);
#if DEBUG
            System.Diagnostics.Debugger.Break();
#endif
            Environment.Exit(1);
        }

        /// <summary>
        /// Initialize the Mathnet Numerics lib
        /// </summary>
        private static void InitializeMathnet()
        {
            int numMathProcs = Environment.ProcessorCount - 1;
            if (numMathProcs < 1)
                numMathProcs = 1;

            MathNet.Numerics.Control.MaxDegreeOfParallelism = numMathProcs;
            Geometry.Global.TryUseNativeMKL();
        }

        /// <summary>
        /// Attaches console and/or file listeners independently so -v and -l can be combined.
        /// Trace.WriteLine follows the same destinations as ILogger.
        /// </summary>
        private static void ConfigureDiagnostics()
        {
            //Installed regardless of the logging switches: it decides whether a failed Debug.Assert on a worker
            //thread ends the run or is recorded as one failed slice.
            AssertionExceptionTraceListener.Install();

            if (Program.options is null)
                return;

            bool logToFile = Program.options.Log;
            bool logToConsole = Program.options.Verbose;
            MorphologyMesh.BajajMeshGenerator.VerboseLogging = logToConsole;

            if (!logToFile && !logToConsole)
                return;

            // Trace.AutoFlush forces a flush after every WriteLine under Trace's global lock. That is only
            // useful for live console debugging (-v); for -l alone it turns every log line into a sync disk write.
            Trace.AutoFlush = logToConsole;

            if (logToFile)
            {
                LogPath = Program.options.OutputPath is null
                    ? Directory.GetCurrentDirectory()
                    : Path.Combine(Program.options.OutputPath, "Logs");

                if (!Directory.Exists(LogPath))
                    Directory.CreateDirectory(LogPath);

                DebugLogFile = File.CreateText(LogFullPath);
                // Buffer to the OS; StopDiagnostics flushes/closes. Much faster than per-line AutoFlush under
                // parallel face generation (and still far cheaper than console I/O).
                DebugLogFile.AutoFlush = false;

                SynchronizedLogWriter = TextWriter.Synchronized(DebugLogFile);
                LogListener = new TextWriterTraceListener(SynchronizedLogWriter, "MonogameTestbedLog");
                Trace.Listeners.Add(LogListener);
            }

            if (logToConsole)
            {
                ConsoleListener = new ConsoleTraceListener(false) { Name = "MonogameTestbedConsole" };
                Trace.Listeners.Add(ConsoleListener);
            }

            LoggerFactory = Microsoft.Extensions.Logging.LoggerFactory.Create(builder =>
            {
                if (logToFile)
                    builder.AddDebug();
                if (logToConsole)
                    builder.AddConsole();
                builder.SetMinimumLevel(LogLevel.Debug);
            });
            Logger = LoggerFactory.CreateLogger("MonogameTestbed");

            if (logToConsole)
            {
                Logger.LogInformation("Displaying trace messages");
                Logger.LogDebug("Displaying debug messages");
            }
        }

        private static void StopDiagnostics()
        {
            if (ConsoleListener != null)
            {
                Trace.Listeners.Remove(ConsoleListener);
                ConsoleListener.Flush();
                ConsoleListener.Dispose();
                ConsoleListener = null;
            }

            if (LogListener != null)
            {
                Trace.Listeners.Remove(LogListener);
                LogListener.Flush();
                // Dispose closes the underlying TextWriter (SynchronizedLogWriter / DebugLogFile).
                LogListener.Dispose();
                LogListener = null;
            }

            SynchronizedLogWriter = null;
            DebugLogFile = null;

            if (LoggerFactory != null)
            {
                LoggerFactory.Dispose();
                LoggerFactory = null;
                Logger = null;
            }
        }


    }
}
