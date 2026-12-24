using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Forms;
using VikingXNAGraphics;

namespace VikingCoreTests
{
    /// <summary>
    /// A buffer that is only garbage collected keeps its graphics memory, so each dropped polygon or mesh view would make Viking
    /// larger.  Needs a graphics adapter; the window is never shown.
    /// </summary>
    [TestClass]
    public class MeshModelMemoryTests
    {
        [TestMethod]
        public void ADroppedModelDisposesItsBuffers()
        {
            Exception? error = null;
            bool disposed = false;
            Thread ui = new(() =>
            {
                try
                {
                    using Control window = new();
                    using GraphicsDevice device = new(GraphicsAdapter.DefaultAdapter, GraphicsProfile.HiDef, new PresentationParameters
                    {
                        BackBufferWidth = 1,
                        BackBufferHeight = 1,
                        DeviceWindowHandle = window.Handle,
                        IsFullScreen = false
                    });

                    (VertexBuffer vertices, IndexBuffer indices) = BuffersOfADroppedModel(device);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    Assert.IsFalse(vertices.IsDisposed || indices.IsDisposed, "Only the draw thread may dispose the buffers.");

                    _ = BuffersOfADroppedModel(device); //The next model to be drawn releases them, on this thread.
                    disposed = vertices.IsDisposed && indices.IsDisposed;
                }
                catch (Exception ex)
                {
                    error = ex;
                }
            });
            ui.SetApartmentState(ApartmentState.STA);
            ui.Start();
            ui.Join();

            //With a disconnected remote session Windows has no display, and MonoGame's list of adapters is empty.
            if (error is NoSuitableGraphicsDeviceException
                || (error is TypeInitializationException init && init.TypeName == typeof(GraphicsAdapter).FullName))
                Assert.Inconclusive($"No graphics adapter: {error.Message}");
            Assert.IsNull(error, error?.ToString());
            Assert.IsTrue(disposed, "The buffers outlived their model.");
        }

        /// <summary>Not inlined, so that no register of the caller still holds the model.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        private static (VertexBuffer, IndexBuffer) BuffersOfADroppedModel(GraphicsDevice device)
        {
            MeshModel<VertexPositionColor> model = new() { Verticies = new VertexPositionColor[3], Edges = [0, 1, 2] };
            Assert.IsTrue(model.EnsureBuffers(device));
            return (model.VertexBuffer, model.IndexBuffer);
        }
    }
}
