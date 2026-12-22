using System;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32.SafeHandles;
using Viking.Demo;

namespace Viking
{
    /// <summary>
    /// <c>Viking.exe --demo --record clip.json --out dir</c>: records a documentation clip with no sign-in and no window on
    /// screen (<see cref="ClipRecorder"/>). Exit codes: 0 done, 2 bad arguments or clip, 3 the volume or a step failed,
    /// 4 another recording is running; the reason goes to standard error and to <c>dir\error.txt</c>.
    /// </summary>
    internal sealed class RecordMode
    {
        public const int ExitOk = 0;
        public const int ExitBadClip = 2;
        public const int ExitStepFailed = 3;
        public const int ExitBusy = 4;

        /// <summary>
        /// Held for the whole recording. Two record-mode Vikings share the local tile and annotation caches and spoiled each
        /// other's frames (a camera jump, a frame never written), so a second one exits with <see cref="ExitBusy"/>.
        /// </summary>
        private static Mutex? _recordingLock;

        public ClipSpec Clip { get; }
        public string OutDir { get; }

        private RecordMode(ClipSpec clip, string outDir)
        {
            Clip = clip;
            OutDir = outDir;
        }

        /// <summary>True when <paramref name="args"/> ask for record mode (<c>--demo</c> or <c>--record</c>).</summary>
        public static bool IsRequested(string[]? args)
        {
            if (args is null)
                return false;
            foreach (string a in args)
            {
                if (string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(a, "--record", StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Reads the arguments and the clip, or ends the process with <see cref="ExitBadClip"/> and the reason.</summary>
        public static RecordMode ParseOrExit(string[] args)
        {
            string? clipPath = null;
            string? outDir = null;
            for (int i = 0; i < args.Length; i++)
            {
                string a = args[i];
                if (string.Equals(a, "--demo", StringComparison.OrdinalIgnoreCase))
                    continue;
                if (string.Equals(a, "--record", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    clipPath = args[++i];
                else if (string.Equals(a, "--out", StringComparison.OrdinalIgnoreCase) && i + 1 < args.Length)
                    outDir = args[++i];
                else
                    Fail(null, ExitBadClip, $"Unknown or incomplete argument \"{a}\". Usage: Viking.exe --demo --record <clip.json> --out <dir>");
            }

            if (clipPath is null || outDir is null)
                Fail(null, ExitBadClip, "Usage: Viking.exe --demo --record <clip.json> --out <dir>");

            outDir = Path.GetFullPath(outDir!);

            _recordingLock = new Mutex(false, @"Local\Viking.RecordMode");
            bool locked;
            try
            {
                locked = _recordingLock.WaitOne(0);
            }
            catch (AbandonedMutexException)
            {
                locked = true; // the previous recorder ended without releasing it
            }

            if (!locked)
                Fail(outDir, ExitBusy, "Another record-mode Viking is running on this computer; run one recording at a time.");

            ClipSpec clip;
            try
            {
                Directory.CreateDirectory(outDir);
                clip = ClipSpec.Parse(File.ReadAllText(clipPath!));
            }
            catch (Exception ex) when (ex is FormatException || ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
                Fail(outDir, ExitBadClip, $"Clip {clipPath}: {ex.Message}");
                throw; // not reached
            }

            return new RecordMode(clip, outDir);
        }

        /// <summary>
        /// Signs in to the clip's volume as the anonymous account (the annotation service needs an Identity token even for
        /// reading), or ends the process with <see cref="ExitStepFailed"/>.
        /// </summary>
        public void SignInOrExit()
        {
            string identity = Viking.UI.WPF.Services.VolumeSignIn.DefaultIdentityServerUrl;
            try
            {
                var (volumeName, token) = Task.Run(() =>
                    Viking.UI.WPF.Services.VolumeSignIn.SignInAnonymouslyAsync(Clip.VolumeUrl, new Uri(identity))).GetAwaiter().GetResult();
                UI.State.UserCredentials = new System.Net.NetworkCredential("anonymous", Viking.UI.WPF.Services.VolumeSignIn.AnonymousPassword);
                UI.State.UserBearerToken = token;
                Program.WireTokenRenewal(signInAgain: null);
                UI.State.IdentityVolumeName = volumeName;
                Trace.WriteLine($"[RecordMode] Signed in anonymously to {volumeName} at {identity}");
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"[RecordMode] Sign-in failed: {ex}");
                Fail(OutDir, ExitStepFailed, $"Anonymous sign-in to {Clip.VolumeUrl} at {identity} failed: {ex.Message}");
            }
        }

        /// <summary>
        /// Plays the clip once <paramref name="main"/> is shown and ends the process: <see cref="ExitOk"/> or
        /// <see cref="ExitStepFailed"/>. The window stays off screen.
        /// </summary>
        public void StartWhenShown(Form main)
        {
            main.Shown += (_, _) => main.BeginInvoke(new Action(async () =>
            {
                StartUiWatchdog(main);
                try
                {
                    var viewer = UI.State.ViewerControl
                        ?? throw new InvalidOperationException("the viewer did not open");
                    var size = DemoWindows.FitViewer(main, viewer, Clip.Width, Clip.Height);
                    if (size.Width < Clip.Width || size.Height < Clip.Height)
                        Trace.WriteLine($"[RecordMode] Viewer is {size.Width}x{size.Height}, smaller than the clip's {Clip.Width}x{Clip.Height}: annotations near the frame edges may be missing");

                    await new ClipRecorder(Clip, viewer, OutDir).RunAsync(CancellationToken.None);
                    Finish(ExitOk, null);
                }
                catch (Exception ex)
                {
                    Trace.WriteLine($"[RecordMode] {ex}");
                    Finish(ExitStepFailed, ex.Message);
                }
            }));
        }

        /// <summary>
        /// How long the UI thread may stay blocked before the recording gives up. Longer than
        /// <see cref="ClipRecorder.FrameTimeout"/>, which covers waits that do not block it.
        /// </summary>
        internal static readonly TimeSpan UiStallTimeout = TimeSpan.FromSeconds(90);

        /// <summary>
        /// How often the UI watchdog asks the UI thread to answer. Much shorter than <see cref="UiStallTimeout"/>, so a stall
        /// is noticed within this much of the timeout.
        /// </summary>
        private static readonly TimeSpan UiWatchdogPoll = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Ends the recording with <see cref="ExitStepFailed"/> when the UI thread stops answering for
        /// <see cref="UiStallTimeout"/>. A GPU readback that never returns (Texture2D.GetData in a frame save) blocks the UI
        /// thread, so the recorder's own frame timeout never runs and the process would hang until something killed it.
        /// </summary>
        private void StartUiWatchdog(Control ui)
        {
            Thread uiThread = Thread.CurrentThread; // called on the UI thread (StartWhenShown)
            long lastAnswer = Stopwatch.GetTimestamp();
            Thread watchdog = new(() =>
            {
                while (true)
                {
                    Thread.Sleep(UiWatchdogPoll);
                    try
                    {
                        ui.BeginInvoke(new Action(() => Interlocked.Exchange(ref lastAnswer, Stopwatch.GetTimestamp())));
                    }
                    catch (Exception ex) when (ex is InvalidOperationException || ex is ObjectDisposedException)
                    {
                        return; // the window is closing
                    }

                    double silentSeconds = (Stopwatch.GetTimestamp() - Interlocked.Read(ref lastAnswer)) / (double)Stopwatch.Frequency;
                    if (silentSeconds > UiStallTimeout.TotalSeconds)
                    {
                        Trace.WriteLine($"[RecordMode] UI thread stack when the watchdog fired:\n{UiThreadStack(uiThread)}");
                        Fail(OutDir, ExitStepFailed,
                            $"Viking's UI thread was blocked for {silentSeconds:0} s while recording, at: {ClipRecorder.Activity}. " +
                            "The UI thread's stack is in the Viking log.");
                    }
                }
            })
            {
                IsBackground = true,
                Name = "Record mode UI watchdog",
            };
            watchdog.Start();
        }

        /// <summary>
        /// The managed stack of the blocked UI thread, for the log. .NET Framework can read another thread's stack only while
        /// it is suspended (the obsolete API); the process ends right after, so the suspend cannot hurt a later step.
        /// </summary>
        private static string UiThreadStack(Thread uiThread)
        {
#pragma warning disable 618
            try
            {
                uiThread.Suspend();
                try
                {
                    return new StackTrace(uiThread, needFileInfo: true).ToString();
                }
                finally
                {
                    uiThread.Resume();
                }
            }
            catch (Exception e)
            {
                return $"(not available: {e.Message})";
            }
#pragma warning restore 618
        }

        /// <summary>
        /// An unhandled exception during a recording (<see cref="UI.GpuExceptionHandling.RecordModeFailure"/>), such as a
        /// build without its Content\*.xnb files: ends the process with <see cref="ExitStepFailed"/> and the reason in
        /// <c>error.txt</c>, where Viking would otherwise open an error window and wait for a click.
        /// </summary>
        public void FailUnexpected(Exception ex) => Fail(OutDir, ExitStepFailed, $"Unexpected error: {ex.GetType().Name}: {ex.Message}");

        /// <summary>Ends the process: the volume did not load.</summary>
        public void FailLoad(string? reason) =>
            Finish(ExitStepFailed, "The volume did not load: " + (reason ?? "unknown reason (see the Viking log)"));

        private void Finish(int exitCode, string? error)
        {
            if (error != null)
                Fail(OutDir, exitCode, error);

            Trace.WriteLine($"[RecordMode] Done, exit {exitCode}");
            Trace.Flush();
            Program.SynchronizedDebugWriter?.Flush();
            ProcessTermination.Terminate(exitCode);
        }

        /// <summary>Writes <paramref name="message"/> to standard error and <c>error.txt</c>, then ends the process.</summary>
        private static void Fail(string? outDir, int exitCode, string message)
        {
            Trace.WriteLine("[RecordMode] " + message);
            WriteStdErr(message);
            if (outDir != null)
            {
                try
                {
                    File.WriteAllText(Path.Combine(outDir, "error.txt"), message + Environment.NewLine);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }

            Trace.Flush();
            Program.SynchronizedDebugWriter?.Flush();
            ProcessTermination.Terminate(exitCode);
        }

        /// <summary>
        /// Viking is a WinExe, so standard error reaches a caller only through an inherited handle (a runner's pipe) or the
        /// parent's console; neither opens a window.
        /// </summary>
        private static void WriteStdErr(string message)
        {
            try
            {
                byte[] bytes = Encoding.UTF8.GetBytes(message + Environment.NewLine);
                IntPtr handle = GetStdHandle(StdErrorHandle);
                if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                {
                    if (!AttachConsole(AttachParentProcess))
                        return;
                    handle = GetStdHandle(StdErrorHandle);
                    if (handle == IntPtr.Zero || handle == new IntPtr(-1))
                        return;
                }

                using FileStream stream = new(new SafeFileHandle(handle, ownsHandle: false), FileAccess.Write);
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException)
            {
            }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool AttachConsole(int dwProcessId);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern IntPtr GetStdHandle(int nStdHandle);

        private const int AttachParentProcess = -1;
        private const int StdErrorHandle = -12;
    }
}
