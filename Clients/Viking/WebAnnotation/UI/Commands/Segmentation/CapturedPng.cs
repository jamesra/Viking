namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// Header-only checks on the PNG bytes the capture encoder produced. Never decodes pixels.
    /// </summary>
    internal static class CapturedPng
    {
        // PNG layout (PNG specification, sections 5.2-5.3 and 11.2.2): the 8-byte signature, then the IHDR chunk as a
        // 4-byte length, the 4-byte type "IHDR", and the width and height as big-endian 4-byte integers.
        private const int IhdrTypeOffset = Viking.Common.PngSignature.Length + 4;
        private const int IhdrWidthOffset = IhdrTypeOffset + 4;
        private const int IhdrHeightOffset = IhdrWidthOffset + 4;
        private const int HeaderLength = IhdrHeightOffset + 4;

        /// <summary>Leading signature bytes ("\x89PNG") enough to call data a PNG in a diagnostic line.</summary>
        private const int DiagnosticSignatureBytes = 4;

        /// <summary>
        /// Checks the PNG signature and that the header dimensions equal what the render target held.
        /// The bytes come from our own encoder, so the header is the only thing that can disagree with the render
        /// target; decoding every pixel again to read the same two numbers cost tens of milliseconds and a
        /// megabyte-scale allocation per tile.
        /// </summary>
        public static (bool isValid, string errorMessage) Validate(byte[] pngData, int expectedWidth, int expectedHeight)
        {
            if (pngData is null || pngData.Length == 0)
                return (false, "Image validation failed: null or empty data");

            if (!Viking.Common.PngSignature.IsPrefixOf(pngData))
            {
                return (false, "Image validation failed: invalid PNG signature");
            }

            if (expectedWidth <= 0 || expectedHeight <= 0)
                return (false, $"Image validation failed: invalid dimensions {expectedWidth}x{expectedHeight}");

            if (!TryReadDimensions(pngData, out int width, out int height))
                return (false, "Image validation failed: PNG header is truncated or has no IHDR chunk");

            if (width != expectedWidth || height != expectedHeight)
            {
                return (false, $"Image validation failed: dimension mismatch. Expected {expectedWidth}x{expectedHeight}, got {width}x{height}");
            }

            return (true, string.Empty);
        }

        /// <summary>
        /// Reads width and height from the IHDR chunk, which must directly follow the 8-byte signature.
        /// False when the data is too short or the first chunk is not IHDR.
        /// </summary>
        public static bool TryReadDimensions(byte[] pngData, out int width, out int height)
        {
            width = 0;
            height = 0;
            if (pngData is null || pngData.Length < HeaderLength)
                return false;

            // The first chunk's type must be "IHDR".
            if (pngData[IhdrTypeOffset] != 0x49 || pngData[IhdrTypeOffset + 1] != 0x48 ||
                pngData[IhdrTypeOffset + 2] != 0x44 || pngData[IhdrTypeOffset + 3] != 0x52)
                return false;

            width = ReadInt32BigEndian(pngData, IhdrWidthOffset);
            height = ReadInt32BigEndian(pngData, IhdrHeightOffset);
            return true;
        }

        private static int ReadInt32BigEndian(byte[] data, int offset) =>
            (data[offset] << 24) | (data[offset + 1] << 16) | (data[offset + 2] << 8) | data[offset + 3];

        /// <summary>
        /// "WxH" from the IHDR for diagnostics, or "invalid" when the data is not a PNG with a readable header.
        /// </summary>
        public static string DescribeDimensions(byte[] pngData)
        {
            if (pngData is null || pngData.Length < HeaderLength ||
                !Viking.Common.PngSignature.IsPrefixOf(pngData, DiagnosticSignatureBytes))
            {
                return "invalid";
            }

            return TryReadDimensions(pngData, out int width, out int height) ? $"{width}x{height}" : "invalid";
        }
    }
}
