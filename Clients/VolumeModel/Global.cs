using System;
using System.IO;

namespace Viking.VolumeModel
{
    public static class Global
    {
        /// <summary>
        /// This is used to force clients to recalculate cached transforms
        /// </summary>
        public static readonly DateTime OldestValidCachedTransform = new(year: 2022, month: 01, day: 01,
            hour: 00, minute: 00, second: 00, DateTimeKind.Utc);

        /// <summary>
        /// Caches derived from .stos transforms (section-to-volume warps, composed transforms) written before this are rebuilt
        /// once. Before it, the stos zip cache compared zone-less zip times (UTC written, read as local), so a viewer east of
        /// UTC could keep a derived cache older than its registration; the zip cache now compares content
        /// (<see cref="Volume.UpdateCachedStosEntry"/>).
        /// </summary>
        public static readonly DateTime OldestValidStosDerivedCache = new(year: 2026, month: 12, day: 7,
            hour: 00, minute: 00, second: 00, DateTimeKind.Utc);

        /// <summary>
        /// Caches tiles, should call ReduceMemoryFootprint occasionally if memory use is a concern
        /// </summary>
        public static TileCache TileCache = new();

        public static Byte[] ReadToBuffer(this Stream stream, long BytesToRead)
        {
            Byte[] streamBuffer = new Byte[BytesToRead];

            DateTime loopStart = DateTime.UtcNow;
            TimeSpan elapsed;
            long BytesRead = 0;
            do
            {
                BytesRead += stream.Read(streamBuffer, (int)BytesRead, (int)BytesToRead - (int)BytesRead);
                elapsed = new TimeSpan(DateTime.UtcNow.Ticks - loopStart.Ticks);
            }
            while (BytesRead < BytesToRead && elapsed.TotalSeconds < 60);

            return streamBuffer;
        }
    }
}
