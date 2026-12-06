#nullable enable

using System;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Viking;
using Viking.Demo;
using Viking.DependencyInjection;
using Viking.UI.Controls;
using VikingXNAGraphics;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// The clip recorder's <c>segment</c> step (<see cref="Viking.UI.State.SegmentForRecording"/>): the real paint-brush
    /// segmentation, painted with the clip's strokes, sent when the recorder asks, and cancelled when it is done. The
    /// command gets no success callback, so nothing can be saved.
    /// </summary>
    internal static class SegmentationDemo
    {
        /// <summary>How long the server may take to answer before the step fails (a cold GPU encodes the view first).</summary>
        public static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(3);

        /// <summary>
        /// Points the run at <see cref="SegmentationDemoRequest.Endpoint"/> (in memory only, as a mid-session pick would,
        /// but not saved), starts the command and paints the strokes without sending them. UI thread.
        /// </summary>
        public static ISegmentationDemo Start(SectionViewerControl parent, SegmentationDemoRequest request)
        {
            UseEndpoint(request.Endpoint, request.TlsName);

            SegmentationPaintCommand command = new(parent, success_callback: null)
            {
                ShowControls = false,
                ShowPenButtons = false,
                HoldsPaintForDemo = true,
            };
            parent.CurrentCommand = command;

            Session session = new(parent, command, request);
            try
            {
                foreach (SegmentationDemoStroke stroke in request.Strokes)
                {
                    if (command.PaintForDemo([.. stroke.Points], stroke.Radius, stroke.Background) == 0)
                        throw new InvalidOperationException($"a stroke at {stroke.Points[0].X:0},{stroke.Points[0].Y:0} painted nothing (is it in view?)");
                }

                return session;
            }
            catch
            {
                session.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Makes <paramref name="endpoint"/> this run's segmentation service without saving it to the user's settings;
        /// <paramref name="tlsName"/> is the certificate name to expect, for a local container address.
        /// </summary>
        private static void UseEndpoint(string endpoint, string? tlsName)
        {
            bool tlsChanged = !string.Equals(Viking.Services.Grpc.GrpcChannelManager.TlsTargetNameOverride, tlsName, StringComparison.Ordinal);
            Viking.Services.Grpc.GrpcChannelManager.TlsTargetNameOverride = tlsName;
            ApplicationSettings? settings = ServiceLocator.IsInitialized ? ServiceLocator.GetService<ApplicationSettings>() : null;
            if (settings is null)
                throw new InvalidOperationException("the application settings are not available, so the segmentation service cannot be set");
            if (!tlsChanged && string.Equals(settings.SegmentationURL?.Trim(), endpoint, StringComparison.OrdinalIgnoreCase))
                return;

            settings.SegmentationURL = endpoint;
            SegmentationViewportSession.ResetServerModel();
            SegmentationServiceHealth.Reset();
            ServiceLocator.GrpcChannelManager?.ResetChannel();
            Global.InvalidateSegmentationServiceAvailability();
        }

        /// <summary>The painted command, then the accepted outline; disposing cancels whichever is current.</summary>
        private sealed class Session(SectionViewerControl parent, SegmentationPaintCommand command, SegmentationDemoRequest request) : ISegmentationDemo
        {
            private AcceptedOutline? accepted;
            private bool disposed;

            public async Task SendAsync(CancellationToken token)
            {
                TaskCompletionSource<bool> settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
                void OnSettled(bool answered) => settled.TrySetResult(answered);
                command.RequestSettled += OnSettled;
                try
                {
                    command.SubmitForDemo();
                    Task finished = await Task.WhenAny(settled.Task, Task.Delay(AnswerTimeout, token));
                    token.ThrowIfCancellationRequested();
                    if (finished != settled.Task)
                        throw new InvalidOperationException($"the segmentation service at {request.Endpoint} did not answer within {AnswerTimeout.TotalMinutes:0} minutes");
                    if (!settled.Task.Result)
                        throw new InvalidOperationException($"the segmentation service at {request.Endpoint} returned no outline (the Viking log and status bar give the reason)");
                }
                finally
                {
                    command.RequestSettled -= OnSettled;
                }

                string? served = SegmentationViewportSession.ServerModelId;
                if (request.Model is not null && !string.Equals(served, request.Model, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"the service serves model \"{served ?? "(unknown)"}\", not \"{request.Model}\"");
            }

            public void ShowAccepted()
            {
                if (command.AcceptedForDemo() is not (Geometry.Polygon polygon, var view))
                    throw new InvalidOperationException("there is no outline to accept");

                Color color = view?.Color ?? Color.Orange.SetAlpha(0.25f);
                CancelIfCurrent(command);
                accepted = new AcceptedOutline(parent, polygon, color);
                parent.CurrentCommand = accepted;
            }

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                CancelIfCurrent(command);
                if (accepted is not null)
                    CancelIfCurrent(accepted);
            }

            private void CancelIfCurrent(Viking.UI.Commands.Command shown)
            {
                if (ReferenceEquals(parent.CurrentCommand, shown))
                    shown.CancelCommand();
            }
        }

        /// <summary>
        /// Draws an accepted outline as a new polygon annotation looks (filled, outlined), without saving anything and with
        /// no label, since no structure exists. Handles no input; only a clip shows it.
        /// </summary>
        private sealed class AcceptedOutline : Viking.UI.Commands.Command
        {
            private readonly SolidPolygonView fill;
            private readonly CurveView[] rings;

            public AcceptedOutline(SectionViewerControl parent, Geometry.Polygon polygon, Color color) : base(parent)
            {
                fill = new SolidPolygonView(polygon, color);
                double width = Math.Max(1.0, 2.0 * parent.Downsample);
                var holes = polygon.InteriorRings;
                rings = new CurveView[1 + holes.Count];
                rings[0] = Ring(polygon.ExteriorRing, color, width);
                for (int i = 0; i < holes.Count; i++)
                    rings[i + 1] = Ring(holes[i], color, width);
            }

            private static CurveView Ring(Geometry.Vector2[] points, Color color, double width) =>
                new([.. points], color.SetAlpha(0.9f), TryToClose: true, numInterpolations: 0, lineWidth: width,
                    lineStyle: LineStyle.Tubular, ShowControlPoints: false);

            public override void OnDraw(GraphicsDevice graphicsDevice, VikingXNA.Scene scene, BasicEffect basicEffect)
            {
                fill.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
                foreach (CurveView ring in rings)
                    ring.Draw(graphicsDevice, scene, OverlayStyle.Alpha);
            }
        }
    }
}
