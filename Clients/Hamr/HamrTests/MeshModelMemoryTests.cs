using Hamr;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Microsoft.Xna.Framework.Graphics;
using System;
using System.Runtime.CompilerServices;
using System.Threading;
using System.Windows.Controls;
using System.Windows.Interop;
using VikingXNAGraphics;

namespace HamrTests
{
    /// <summary>
    /// A buffer that is only garbage collected keeps its graphics memory, so each new cell made Hamr about 60 MB larger.  Needs a
    /// graphics adapter; the window is never shown.
    /// </summary>
    [TestClass]
    public class MeshModelMemoryTests
    {
        [TestMethod]
        public void ADroppedModelDisposesItsBuffers()
        {
            Exception error = null;
            bool? disposed = null;
            Thread ui = new(() =>
            {
                try
                {
                    using HwndSource window = new(new HwndSourceParameters("never shown") { WindowStyle = 0, Width = 64, Height = 64 });
                    HamrSceneHost host = new();
                    window.RootVisual = new Border { Child = host };
                    (VertexBuffer vertices, IndexBuffer indices) = DrawnAndDropped(host.GraphicsDevice);
                    GC.Collect();
                    GC.WaitForPendingFinalizers();
                    _ = DrawnAndDropped(host.GraphicsDevice); //The next model to be drawn releases them, on this thread.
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
            if (error is NoSuitableGraphicsDeviceException or TypeInitializationException { TypeName: "Microsoft.Xna.Framework.Graphics.GraphicsAdapter" })
                Assert.Inconclusive($"No graphics adapter: {error.Message}");
            Assert.IsNull(error, error?.ToString());
            Assert.IsTrue(disposed, "The buffers outlived their model.");
        }

        /// <summary>Not inlined, so that no register of the caller still holds the model.</summary>
        [MethodImpl(MethodImplOptions.NoInlining)]
        static (VertexBuffer, IndexBuffer) DrawnAndDropped(GraphicsDevice device)
        {
            MeshModel<VertexPositionColor> model = new() { Vertices = new VertexPositionColor[3], Edges = [0, 1, 2] };
            Assert.IsNotNull(device, "The control made no device.");
            Assert.IsTrue(model.EnsureBuffers(device));
            return (model.VertexBuffer, model.IndexBuffer);
        }
    }
}
