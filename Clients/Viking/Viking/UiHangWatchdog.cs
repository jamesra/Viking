#if DEBUG
using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Diagnostics.Runtime;

namespace Viking
{
    /// <summary>
    /// Debug builds only (user, 2026-12-04: standard on Debug builds on the dev machine, never in test or signed releases):
    /// when the UI thread does not run a posted heartbeat for <see cref="Threshold"/>, writes every managed thread's stack to
    /// <c>%LOCALAPPDATA%\Viking\Logs\hang-*.txt</c>, UI thread first, and how long the freeze lasted.
    /// </summary>
    /// <remarks>
    /// The stacks are read from outside: Viking.exe is started again with <see cref="HelperArgument"/> and reads this
    /// process with ClrMD, as <see cref="ExitStallDump"/> does for dumps, so nothing in the frozen process has to run. One
    /// capture per freeze; skipped under a debugger, where breakpoints stop the UI. The newest <see cref="KeepFiles"/> are kept.
    /// </remarks>
    internal static class UiHangWatchdog
    {
        /// <summary>First command-line argument that makes Viking.exe write the stacks and exit; see <see cref="TryRunHelper"/>.</summary>
        public const string HelperArgument = "--write-hang-stacks";

        private static readonly TimeSpan Threshold = TimeSpan.FromSeconds(1);
        private static readonly TimeSpan Poll = TimeSpan.FromMilliseconds(100);
        private const int KeepFiles = 50;
        private const string FilePrefix = "hang-";

        private static string LogDirectory =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Viking", "Logs");

        /// <summary>Starts watching the calling thread, which must be the UI thread. Call once, before Application.Run.</summary>
        public static void Start()
        {
            Control pump = new();
            pump.CreateControl();
            _ = pump.Handle;
            int uiThreadId = Thread.CurrentThread.ManagedThreadId;

            Thread watcher = new(() => Watch(pump, uiThreadId)) { IsBackground = true, Name = "VikingUiHangWatchdog" };
            watcher.Start();
        }

        private static void Watch(Control pump, int uiThreadId)
        {
            long answeredTicks = 0;
            while (!pump.IsDisposed)
            {
                Interlocked.Exchange(ref answeredTicks, 0);
                Stopwatch posted = Stopwatch.StartNew();
                try
                {
                    pump.BeginInvoke((Action)(() => Interlocked.Exchange(ref answeredTicks, posted.ElapsedTicks + 1)));
                }
                catch (Exception)
                {
                    return; // The window is gone: Viking is exiting.
                }

                string? file = null;
                while (Interlocked.Read(ref answeredTicks) == 0)
                {
                    Thread.Sleep(Poll);
                    if (file is null && posted.Elapsed >= Threshold && !Debugger.IsAttached)
                        file = Capture(uiThreadId) ?? string.Empty;
                }

                if (!string.IsNullOrEmpty(file))
                {
                    double ms = Interlocked.Read(ref answeredTicks) * 1000.0 / Stopwatch.Frequency;
                    try
                    {
                        File.AppendAllText(file, string.Format(CultureInfo.InvariantCulture, "{0}UI answered again after {1:F0} ms.{0}", Environment.NewLine, ms));
                    }
                    catch (IOException)
                    {
                    }

                    Trace.WriteLine(string.Format(CultureInfo.InvariantCulture, "UI hang watchdog: UI froze for {0:F0} ms; stacks in {1}", ms, file));
                }

                Thread.Sleep(Poll);
            }
        }

        /// <summary>Starts the helper on this process and waits for it. Returns the file, or null when none was written.</summary>
        private static string? Capture(int uiThreadId)
        {
            try
            {
                Directory.CreateDirectory(LogDirectory);
                foreach (string old in Directory.GetFiles(LogDirectory, FilePrefix + "*.txt").OrderByDescending(f => f).Skip(KeepFiles - 1))
                {
                    try
                    {
                        File.Delete(old);
                    }
                    catch (IOException)
                    {
                    }
                }

                using Process self = Process.GetCurrentProcess();
                string path = Path.Combine(LogDirectory, $"{FilePrefix}{DateTime.Now:yyyy.MM.dd HH.mm.ss.fff}-{self.Id}.txt");
                ProcessStartInfo startInfo = new(self.MainModule!.FileName,
                    string.Format(CultureInfo.InvariantCulture, "{0} {1} {2} \"{3}\"", HelperArgument, self.Id, uiThreadId, path))
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                };

                using Process? helper = Process.Start(startInfo);
                if (helper is null || !helper.WaitForExit(30000))
                    return null;

                return File.Exists(path) ? path : null;
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"UI hang watchdog: capture failed: {ex.Message}");
                return null;
            }
        }

        /// <summary>
        /// Runs the helper side when <paramref name="args"/> is <c>--write-hang-stacks &lt;pid&gt; &lt;ui thread id&gt; &lt;path&gt;</c>.
        /// Called first thing in <c>Program.Main</c>; Main returns when this returns true.
        /// </summary>
        public static bool TryRunHelper(string[] args)
        {
            if (args is null || args.Length != 4 || !string.Equals(args[0], HelperArgument, StringComparison.Ordinal))
                return false;

            if (!int.TryParse(args[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out int pid) ||
                !int.TryParse(args[2], NumberStyles.Integer, CultureInfo.InvariantCulture, out int uiThreadId))
                return true;

            try
            {
                using StreamWriter writer = new(args[3]);
                writer.WriteLine($"UI did not run a posted message for {Threshold.TotalMilliseconds:F0} ms; stacks at {DateTime.Now:O}");
                using DataTarget target = DataTarget.AttachToProcess(pid, suspend: true);
                ClrRuntime runtime = target.ClrVersions[0].CreateRuntime();
                foreach (ClrThread thread in runtime.Threads.Where(t => t.IsAlive).OrderBy(t => t.ManagedThreadId == uiThreadId ? 0 : 1))
                {
                    ClrStackFrame[] frames = [.. thread.EnumerateStackTrace().Take(100)];
                    if (frames.Length == 0)
                        continue;

                    writer.WriteLine();
                    writer.WriteLine($"--- managed thread {thread.ManagedThreadId}{(thread.ManagedThreadId == uiThreadId ? " (UI)" : string.Empty)}{(thread.IsFinalizer ? " (finalizer)" : string.Empty)}, OS {thread.OSThreadId:x}");
                    foreach (ClrStackFrame frame in frames)
                        writer.WriteLine("    " + (frame.Method?.Signature ?? $"[{frame.Kind}]"));
                }
            }
            catch (Exception ex)
            {
                try
                {
                    File.AppendAllText(args[3], $"{Environment.NewLine}Stack capture failed: {ex}{Environment.NewLine}");
                }
                catch (Exception)
                {
                }
            }

            return true;
        }
    }
}
#endif
