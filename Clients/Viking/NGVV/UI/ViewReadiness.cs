using System;
using System.Collections.Generic;

namespace Viking.UI
{
    /// <summary>
    /// Whether everything the viewer draws for the current view has arrived. Extensions that load data per view (the
    /// annotation overlay) register a check here; the clip recorder (<see cref="Demo.ClipRecorder"/>) waits until every
    /// check is true before it saves a frame, so a frame never shows a view half loaded. Tiles are not registered: the
    /// recorder's render preloads them itself. Checks run on the UI thread.
    /// </summary>
    public static class ViewReadiness
    {
        private static readonly object Gate = new();
        private static readonly List<Func<bool>> Checks = [];

        /// <summary>Adds a check that returns true once the current view's data has loaded and no load is queued.</summary>
        public static void Register(Func<bool> isLoaded)
        {
            if (isLoaded is null)
                throw new ArgumentNullException(nameof(isLoaded));
            lock (Gate)
                Checks.Add(isLoaded);
        }

        /// <summary>Removes a check added with <see cref="Register"/>.</summary>
        public static void Unregister(Func<bool> isLoaded)
        {
            lock (Gate)
                Checks.Remove(isLoaded);
        }

        /// <summary>True when every registered check is true (also when none is registered). Call on the UI thread.</summary>
        public static bool IsViewLoaded()
        {
            Func<bool>[] checks;
            lock (Gate)
                checks = [.. Checks];

            foreach (Func<bool> check in checks)
            {
                if (!check())
                    return false;
            }

            return true;
        }
    }
}
