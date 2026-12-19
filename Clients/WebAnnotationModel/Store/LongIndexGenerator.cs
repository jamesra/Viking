namespace WebAnnotationModel
{
    /// <summary>
    /// The one counter for temporary IDs, shared by every store so no two pending objects get the same negative ID
    /// </summary>
    internal static class LongIndexGenerator
    {
        static long nextID = -1;

        internal static long NextKey() => nextID--;
    }
}
