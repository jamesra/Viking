using System;

namespace Viking.DataModel.Annotation
{
    /// <summary>
    /// Minimal reader of SQL Server's native geometry serialization ([MS-SSCLRT] 2.1), for the shapes NetTopologySuite
    /// cannot read (CurvePolygon). Only the points array is read.
    /// </summary>
    /// <remarks>
    /// Layout: SRID (int32), version (byte, 1 or 2), serialization properties (byte), then either a single point
    /// (property P, 0x08) or a single line segment (property L, 0x10) at offset 6, or the point count (uint32) at offset 6
    /// followed by the points at offset 10. Points are little-endian (x, y) doubles.
    /// </remarks>
    public static class SqlGeometryBytes
    {
        const byte SinglePoint = 0x08;
        const byte SingleLineSegment = 0x10;

        // Header offsets and sizes follow the SQL Server CLR geometry serialization format, [MS-SSCLRT].
        const int VersionOffset = 4;            // After the 4-byte SRID.
        const int PropertiesOffset = 5;         // The byte after the version.
        const int HeaderLength = 6;             // SRID + version + properties; a single point or segment starts here.
        const int PointCountOffset = 6;         // Point count (uint32) follows the header.
        const int PointsAfterCountOffset = 10;  // Points follow the 4-byte point count.
        const int PointSize = 16;               // One (x, y) pair of little-endian doubles.
        const int YOffsetInPoint = 8;           // y follows the 8-byte x.
        const byte VersionOne = 1;
        const byte VersionTwo = 2;

        /// <summary>Reads the first point of a serialized geometry.</summary>
        /// <returns>False when the bytes are too short, an unknown version, or hold no points.</returns>
        public static bool TryReadFirstPoint(byte[] bytes, out double x, out double y)
        {
            x = y = 0;
            if (bytes == null || bytes.Length < HeaderLength)
                return false;

            byte version = bytes[VersionOffset];
            if (version != VersionOne && version != VersionTwo)
                return false;

            byte properties = bytes[PropertiesOffset];
            int offset;
            if ((properties & (SinglePoint | SingleLineSegment)) != 0)
            {
                offset = HeaderLength;
            }
            else
            {
                if (bytes.Length < PointsAfterCountOffset || BitConverter.ToUInt32(bytes, PointCountOffset) == 0)
                    return false;
                offset = PointsAfterCountOffset;
            }

            if (bytes.Length < offset + PointSize)
                return false;

            x = BitConverter.ToDouble(bytes, offset);
            y = BitConverter.ToDouble(bytes, offset + YOffsetInPoint);
            return true;
        }
    }
}
