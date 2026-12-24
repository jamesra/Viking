using CommandLine;
using CommandLine.Text;
using ColladaIO;
using Hamr.Core;
using Microsoft.Xna.Framework.Graphics;
using MorphologyMesh;
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;

namespace Hamr
{
    /// <summary>
    /// Hamr — Viking Mesh.  With <c>-q</c> it meshes the structures on the command line, saves them and exits
    /// without a window; otherwise it opens the window on them.
    /// </summary>
    public static partial class Program
    {
        public const string AppTitle = "Hamr — Viking Mesh";

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool AttachConsole(int processId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool AllocConsole();

        const int AttachParentProcess = -1;

        /// <summary>This run's command line, after <see cref="MeshingOptions.ProcessStrings"/>.</summary>
        public static HamrOptions options;

        static MorphologyRegistration _registration;

        /// <summary>Registration correction for this run's <see cref="options"/>.</summary>
        public static MorphologyRegistration Registration =>
            options is null ? null : (_registration ??= new MorphologyRegistration(options));

        /// <summary>Process start time; names the log and the failed-slice report so the two can be matched.</summary>
        public static readonly DateTime RunStarted = DateTime.Now;

        /// <summary>Timestamp shared by every per-run output file name.</summary>
        public static string RunStamp => Stamp(RunStarted);

        internal static string Stamp(DateTime time) => time.ToString("MM.dd.yyyy HH.mm.ss");

        /// <summary>The command line Hamr started with, after <see cref="MeshingOptions.NormalizeChildStructureFlags"/>.</summary>
        static string[] StartupArgs = [];

        /// <summary>
        /// The command-line parser.  Numbers take a decimal point and no thousands separator: the invariant culture's comma
        /// would turn 12,5 into 125.  <see cref="MeshingOptions.ParseNanometres"/> is the same rule for the window.
        /// </summary>
        internal static Parser NewParser()
        {
            CultureInfo numbers = (CultureInfo)CultureInfo.InvariantCulture.Clone();
            numbers.NumberFormat.NumberGroupSeparator = "";
            return new Parser(s =>
            {
                s.HelpWriter = null;
                s.ParsingCulture = numbers;
            });
        }

        /// <summary>
        /// A fresh copy of the start-up options, before <see cref="MeshingOptions.ProcessStrings"/>: the window
        /// overrides what its panel shows and keeps the rest of the command line.
        /// </summary>
        internal static HamrOptions ParseStartupOptions() =>
            NewParser().ParseArguments<HamrOptions>(StartupArgs) is Parsed<HamrOptions> parsed
                ? parsed.Value
                : new HamrOptions();

        /// <summary>Make <paramref name="o"/> the options every view and the registration read.</summary>
        internal static void UseOptions(HamrOptions o)
        {
            options = o;
            _registration = null;
        }

        static TextWriterTraceListener LogListener;
        static ConsoleTraceListener ConsoleListener;

        [STAThread]
        static int Main(string[] args)
        {
            //Velopack's install/update hooks run here and exit; it must come first.
            Velopack.VelopackApp.Build().Run();

            //A WinExe has no console of its own: write to the terminal that started it, if any.  Output redirected
            //to a file needs neither.
            if (!AttachConsole(AttachParentProcess) && args.Length > 0 && Array.Exists(args, a => a is "-v" or "--verbose"))
                AllocConsole();

            try
            {
                SqlServerTypesLoader.Loader.LoadNativeAssemblies(AppDomain.CurrentDomain.BaseDirectory);

                StartupArgs = MeshingOptions.NormalizeChildStructureFlags(args);
                ParserResult<HamrOptions> result = NewParser().ParseArguments<HamrOptions>(StartupArgs);

                if (result is NotParsed<HamrOptions>)
                    return AbortWithHelp(result, args, "Unable to parse command line arguments");

                HamrOptions parsed = ((Parsed<HamrOptions>)result).Value;
                try
                {
                    parsed.ProcessStrings();
                    if (parsed.Quiet || parsed.LocationIDs.Count > 0)
                        parsed.RequireCell();
                    if (parsed.Quiet && parsed.OutputPath is null && !parsed.Timings) //A timing run needs no files.
                        throw new ArgumentException("With -q there is no window to save from. Say where the files go, for example -o C:\\out.");
                }
                catch (Exception ex) when (ex is ArgumentException or FileNotFoundException or FormatException or JsonException)
                {
                    return AbortWithHelp(result, args, ex.Message);
                }

                options = parsed;
                ConfigureDiagnostics(parsed);
                MeshRuntime.InitializeNumerics();

                if (parsed.Quiet)
                    return RunHeadlessAsync(parsed).GetAwaiter().GetResult();

                if (GraphicsProblem() is { } problem)
                {
                    Console.Error.WriteLine(problem);
                    System.Windows.MessageBox.Show(problem, AppTitle, System.Windows.MessageBoxButton.OK, System.Windows.MessageBoxImage.Error);
                    return 1;
                }

                System.Windows.Application app = new() { ShutdownMode = System.Windows.ShutdownMode.OnMainWindowClose };
                return app.Run(new MainWindow(parsed));
            }
            finally
            {
                StopDiagnostics();
            }
        }

        /// <summary>
        /// Why the 3D view cannot be drawn on this computer now; null when it can.  Asked before the window opens, because a
        /// failure while WPF builds the view ends the program without a word.
        /// </summary>
        static string GraphicsProblem()
        {
            try
            {
                GraphicsAdapter adapter = GraphicsAdapter.DefaultAdapter;
                return adapter.IsProfileSupported(GraphicsProfile.HiDef) || adapter.IsProfileSupported(GraphicsProfile.Reach) ? null : HamrText.NoGraphics;
            }
            catch (Exception ex) //MonoGame's list of adapters is empty without a display, and its type initializer throws.
            {
                Trace.WriteLine($"No graphics adapter: {ex}");
                return HamrText.NoGraphics;
            }
        }

        /// <summary>
        /// Mesh, save and exit: no window and no graphics device.  Materials take the same colours the window
        /// draws with.  A cell or volume that cannot be read ends the run with exit code 1 and the sentence the window
        /// would show; the trace (-v, -l) keeps the full error.  A run that leaves out something it was asked for saves the
        /// rest, says what is missing and ends with exit code 1 too.
        /// </summary>
        internal static async Task<int> RunHeadlessAsync(HamrOptions o)
        {
            try
            {
                MeshRunResult result = await MeshRun.RunAsync(o, Registration, o.OutputPath, RunStamp, ColladaColorForGraph, o.Verbose);
                foreach (string problem in result.Problems)
                    Console.Error.WriteLine($"{Environment.NewLine}{problem}");
                return result.Problems.Count == 0 ? 0 : 1;
            }
            catch (Exception ex) when (ReadFailure(ex, o) is { } message)
            {
                Trace.WriteLine($"Meshing failed: {ex}");
                Console.Error.WriteLine($"{Environment.NewLine}{message}");
                return 1;
            }
        }

        /// <summary>Why the cell or its volume could not be read, for the person who asked; null for any other error.</summary>
        internal static string ReadFailure(Exception ex, HamrOptions o) =>
            ex is StructuresNotFoundException ? ex.Message : VolumeReadFailure.Message(ex, MeshFileNames.Volume(o, o.VolumeName));

        /// <summary>COLLADA diffuse colour matching the 3D view (<see cref="BajajMultiOTVAssignmentView.ColorForGraph"/>).</summary>
        internal static RgbaColor ColladaColorForGraph(AnnotationVizLib.MorphologyGraph structureGraph)
        {
            Microsoft.Xna.Framework.Color c = BajajMultiOTVAssignmentView.ColorForGraph(structureGraph);
            return RgbaColor.FromArgb(c.A, c.R, c.G, c.B);
        }

        /// <summary>Print the error and the option list, then fail.</summary>
        static int AbortWithHelp<T>(ParserResult<T> result, string[] args, string reason)
        {
            HelpText help = HelpText.AutoBuild(result, h => HelpText.DefaultParsingErrorsHandler(result, h), e => e);
            help.Heading = AppTitle;
            if (result is not NotParsed<T> notParsed || !notParsed.Errors.IsHelp())
            {
                help.AddPreOptionsLine($"Aborting: {reason}");
                help.AddPreOptionsLine($"Arguments: {string.Join(' ', args)}");
            }
            Console.WriteLine(help);
            return result is NotParsed<T> np && np.Errors.IsHelp() ? 0 : 1;
        }

        /// <summary>
        /// Failed Debug.Asserts on mesh workers become failed slices instead of ending the process; -v sends trace
        /// to the console and -l to a log file, as in MonogameTestbed.
        /// </summary>
        static void ConfigureDiagnostics(HamrOptions o)
        {
            AssertionExceptionTraceListener.Install();
            BajajMeshGenerator.VerboseLogging = o.Verbose;

            if (o.Log)
            {
                string logDir = o.OutputPath is null ? Directory.GetCurrentDirectory() : Path.Combine(o.OutputPath, "Logs");
                Directory.CreateDirectory(logDir);
                StreamWriter file = File.CreateText(Path.Combine(logDir, RunStamp + ".log"));
                file.AutoFlush = false;
                LogListener = new TextWriterTraceListener(TextWriter.Synchronized(file), "HamrLog");
                Trace.Listeners.Add(LogListener);
            }

            if (o.Verbose)
            {
                Trace.AutoFlush = true;
                ConsoleListener = new ConsoleTraceListener(false) { Name = "HamrConsole" };
                Trace.Listeners.Add(ConsoleListener);
            }
        }

        static void StopDiagnostics()
        {
            foreach (TraceListener listener in new TraceListener[] { ConsoleListener, LogListener })
            {
                if (listener is null)
                    continue;
                Trace.Listeners.Remove(listener);
                listener.Flush();
                listener.Dispose();
            }

            ConsoleListener = null;
            LogListener = null;
        }
    }
}
