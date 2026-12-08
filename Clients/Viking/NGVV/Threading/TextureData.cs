namespace Viking
{
    /// <summary>
    /// Holder for texture data created on threads so that textures are created only on the main thread
    /// XNA's behavior for multi-threaded GPU use is ambiguous
    /// </summary>
    internal readonly struct TextureData(byte[] data, int width, int height, Viking.VolumeModel.TileCrushChunk? crushChunk = null)
    {
        public readonly byte[] pixelBytes = data;
        public readonly int width = width;
        public readonly int height = height;

        /// <summary>The tile's <c>nornir_crush</c> PNG chunk (gain and quanta), or null when it has none.</summary>
        public readonly Viking.VolumeModel.TileCrushChunk? crushChunk = crushChunk;

        public bool IsEmpty => pixelBytes is null;
    }
}
