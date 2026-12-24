using Microsoft.Xna.Framework.Graphics;
using System.Collections.Concurrent;

namespace VikingXNAGraphics
{
    /// <summary>
    /// The graphics buffers of every <see cref="MeshModel{VERTEXTYPE}"/>.
    ///
    /// A buffer that is garbage collected never gives its graphics memory back: MonoGame and SharpDX free it in Dispose()
    /// only.  So the buffers stay reachable here until their model is gone.  The model's finalizer only hands them over; the
    /// draw thread disposes them before it next uploads or draws a model, so that no buffer is released while the device
    /// draws or is itself being disposed.
    /// </summary>
    internal static class ModelBuffers
    {
        static readonly ConcurrentDictionary<GraphicsResource, bool> InUse = new();
        static readonly ConcurrentQueue<GraphicsResource> Dropped = new();

        public static T Keep<T>(T buffer) where T : GraphicsResource
        {
            InUse.TryAdd(buffer, true);
            return buffer;
        }

        /// <summary>Dispose a buffer now.  Call on the draw thread.</summary>
        public static void Release(GraphicsResource buffer)
        {
            if (buffer is null)
                return;

            buffer.Dispose();
            InUse.TryRemove(buffer, out _);
        }

        /// <summary>Hand over a buffer whose model is gone.  Safe on any thread.</summary>
        public static void ReleaseLater(GraphicsResource buffer)
        {
            if (buffer is not null)
                Dropped.Enqueue(buffer);
        }

        /// <summary>Dispose the buffers handed over.  Call on the draw thread.</summary>
        public static void ReleaseDropped()
        {
            while (Dropped.TryDequeue(out GraphicsResource buffer))
                Release(buffer);
        }
    }
}
