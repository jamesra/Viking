using System;
using System.Collections.Generic;
using System.Diagnostics;

namespace Annotation.Identity
{
    /// <summary>
    /// Token validation messages that reach a production log. <c>Debug.WriteLine</c> and <c>TraceSource</c> are compiled out
    /// of Release (no TRACE constant), and the deployed web.config is never replaced, so this writes to the Windows
    /// Application event log under the existing "Application" source, which needs no registration (the app pool cannot
    /// create a source). Each kind of message is written at most once a minute per volume, with the number skipped, so a
    /// client retrying a bad token cannot flood the log. Never pass the token itself.
    /// </summary>
    public static class IdentityLog
    {
        public static readonly TimeSpan MinInterval = TimeSpan.FromMinutes(1);

        private static readonly object Gate = new();
        private static readonly Dictionary<string, (DateTime LastUtc, int Skipped)> LastWritten = new();

        /// <summary>Writes <paramref name="message"/> unless a message of <paramref name="kind"/> was written in the last minute.</summary>
        public static void Write(string volume, string kind, string message, EventLogEntryType type = EventLogEntryType.Warning)
        {
            Debug.WriteLine(message);

            int skipped;
            lock (Gate)
            {
                if (!ShouldWrite(LastWritten, volume + "|" + kind, DateTime.UtcNow, MinInterval, out skipped))
                    return;
            }

            try
            {
                string text = $"AnnotationService [{volume}] identity: {message}";
                if (skipped > 0)
                    text += $" ({skipped} more of this kind in the last {MinInterval.TotalMinutes:0} min not logged)";
                EventLog.WriteEntry("Application", text, type);
            }
            catch (Exception)
            {
                // Logging must never fail a request.
            }
        }

        /// <summary>
        /// Rate limit: true when <paramref name="key"/> has not been written within <paramref name="minInterval"/>;
        /// <paramref name="skipped"/> is how many were held back since the last write. Public for tests.
        /// </summary>
        public static bool ShouldWrite(Dictionary<string, (DateTime LastUtc, int Skipped)> state, string key, DateTime nowUtc,
                                       TimeSpan minInterval, out int skipped)
        {
            if (state.TryGetValue(key, out var last) && nowUtc - last.LastUtc < minInterval)
            {
                state[key] = (last.LastUtc, last.Skipped + 1);
                skipped = 0;
                return false;
            }

            skipped = last.Skipped;
            state[key] = (nowUtc, 0);
            return true;
        }
    }
}
