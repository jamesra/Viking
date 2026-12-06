using System;

namespace WebAnnotationModel
{
    /// <summary>
    /// Record mode (<c>Viking.exe --demo --record</c>) only: while <see cref="KeepInMemory"/> is set, a store save applies
    /// updates to the objects in memory, marks them clean and raises the usual change events, but never calls the server.
    /// An insert or delete throws <see cref="InvalidOperationException"/>, so a clip step that would create or remove an
    /// object fails instead. Record mode never signs in either, so the server would refuse a write anyway; this is the
    /// second guard, and the one that lets a clip show an edited shape in later steps.
    /// </summary>
    public static class RecordingWrites
    {
        /// <summary>Set for the whole run when Viking starts in record mode (AnnotationOverlay); never set otherwise.</summary>
        public static bool KeepInMemory { get; set; }
    }
}
