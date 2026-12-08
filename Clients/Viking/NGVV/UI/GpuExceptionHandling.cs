using System;
using System.Threading;
using System.Windows.Forms;
using VikingXNAGraphics;
using VikingXNAWinForms;

namespace Viking.UI
{
    /// <summary>
    /// Process-wide DXGI device-removed reporting. OnPaint already catches this HRESULT;
    /// these hooks cover texture/render-target creation that happens outside paint.
    /// Call after EnableVisualStyles and before any form is shown.
    /// </summary>
    public static class GpuExceptionHandling
    {
        /// <summary>
        /// Lead text for an unexpected error: what happened and what to do, before the technical details
        /// (which the Copy button copies with it).
        /// </summary>
        internal const string UnexpectedErrorGuidance =
            "Viking hit an unexpected error. You can keep working, but save your work soon; if Viking misbehaves, restart it.\r\n" +
            "Please press Copy and send the text to the Viking developers with a note of what you were doing.";

        public static void Register()
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnUiThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        }

        /// <summary>
        /// Set by record mode (<c>--demo --record</c>): an unhandled exception ends the recording through it instead of
        /// opening an error window that nobody is there to close. Null otherwise.
        /// </summary>
        public static Action<Exception>? RecordModeFailure { get; set; }

        static void OnUiThreadException(object sender, ThreadExceptionEventArgs e)
        {
            if (e?.Exception != null && RecordModeFailure is Action<Exception> fail)
            {
                System.Diagnostics.Trace.WriteLine($"Unhandled UI exception: {e.Exception}");
                fail(e.Exception);
                return;
            }

            if (e?.Exception != null && GpuDeviceRemovedDiagnostics.IsDeviceRemovedError(e.Exception))
            {
                GpuDeviceRemovedDialog.LogAndShowOnce(e.Exception, GraphicsDeviceService.CurrentDevice);
                return;
            }

            string message = UnexpectedErrorGuidance + "\r\n\r\nDetails:\r\n" +
                (e?.Exception?.ToString() ?? "Unhandled UI exception");

            // The session log is what a bug report carries; the dialog alone left no trace of the error there.
            System.Diagnostics.Trace.WriteLine($"Unhandled UI exception: {e?.Exception}");
            System.Diagnostics.Trace.Flush();
            try
            {
                Viking.UI.Forms.ErrorDialog.Show(null, "Viking error", message);
            }
            catch (Exception)
            {
                MessageBox.Show(message, "Viking error", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            if (e.ExceptionObject is not Exception ex)
                return;
            if (RecordModeFailure is Action<Exception> fail)
            {
                fail(ex);
                return;
            }
            if (!GpuDeviceRemovedDiagnostics.IsDeviceRemovedError(ex))
                return;

            GpuDeviceRemovedDialog.LogAndShowOnce(ex, GraphicsDeviceService.CurrentDevice);
        }
    }
}
