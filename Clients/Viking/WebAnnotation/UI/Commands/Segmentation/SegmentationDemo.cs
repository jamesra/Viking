using System;
using System.Threading;
using System.Threading.Tasks;
using Viking;
using Viking.Demo;
using Viking.DependencyInjection;
using Viking.UI.Controls;
using GVector2 = Geometry.Vector2;

namespace WebAnnotation.UI.Commands.Segmentation
{
    /// <summary>
    /// The clip recorder's <c>segment</c> step (<see cref="Viking.UI.State.SegmentForRecording"/>): the real paint-brush
    /// segmentation, started with a disc painted at a point, shown until the recorder has its frames and then cancelled.
    /// The command gets no success callback, so nothing can be saved.
    /// </summary>
    internal static class SegmentationDemo
    {
        /// <summary>How long the server may take to answer before the step fails (a cold GPU encodes the view first).</summary>
        public static readonly TimeSpan AnswerTimeout = TimeSpan.FromMinutes(3);

        /// <summary>Points on the painted disc's ring.</summary>
        private const int RingPoints = 64;

        /// <summary>
        /// Points the run at <see cref="SegmentationDemoRequest.Endpoint"/> (in memory only, as a mid-session pick would,
        /// but not saved), starts the command and waits for its first outcome. Throws <see cref="InvalidOperationException"/>
        /// with the reason when the server fails, times out, or serves another model than the clip asked for. UI thread.
        /// </summary>
        public static async Task<IDisposable> StartAsync(SectionViewerControl parent, SegmentationDemoRequest request, CancellationToken token)
        {
            UseEndpoint(request.Endpoint, request.TlsName);

            GVector2[] ring = new GVector2[RingPoints + 1];
            for (int i = 0; i < RingPoints; i++)
            {
                double angle = 2 * Math.PI * i / RingPoints;
                ring[i] = new GVector2(request.X + request.Radius * Math.Cos(angle), request.Y + request.Radius * Math.Sin(angle));
            }
            ring[RingPoints] = ring[0];

            SegmentationPaintCommand command = new(parent, success_callback: null, seedRings: [ring])
            {
                ShowControls = false,
                ShowPenButtons = false,
            };
            TaskCompletionSource<bool> settled = new(TaskCreationOptions.RunContinuationsAsynchronously);
            command.RequestSettled += answered => settled.TrySetResult(answered);

            parent.CurrentCommand = command;
            Handle handle = new(parent, command);
            try
            {
                Task finished = await Task.WhenAny(settled.Task, Task.Delay(AnswerTimeout, token));
                token.ThrowIfCancellationRequested();
                if (finished != settled.Task)
                    throw new InvalidOperationException($"the segmentation service at {request.Endpoint} did not answer within {AnswerTimeout.TotalMinutes:0} minutes");
                if (!settled.Task.Result)
                    throw new InvalidOperationException($"the segmentation service at {request.Endpoint} returned no outline at {request.X:0},{request.Y:0} (the Viking log and status bar give the reason)");

                string? served = SegmentationViewportSession.ServerModelId;
                if (request.Model is not null && !string.Equals(served, request.Model, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException($"the service serves model \"{served ?? "(unknown)"}\", not \"{request.Model}\"");

                return handle;
            }
            catch
            {
                handle.Dispose();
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

        /// <summary>Cancels the command (if it is still the active one) when disposed.</summary>
        private sealed class Handle(SectionViewerControl parent, SegmentationPaintCommand command) : IDisposable
        {
            private bool disposed;

            public void Dispose()
            {
                if (disposed)
                    return;
                disposed = true;
                if (ReferenceEquals(parent.CurrentCommand, command))
                    command.CancelCommand();
            }
        }
    }
}
