#nullable enable

using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Geometry;
using Microsoft.Xna.Framework;
using Viking.Demo;
using Viking.UI.Controls;
using VikingXNAGraphics;
using WebAnnotation.UI.Commands.Segmentation;

namespace WebAnnotation.UI.AutoPolygonize
{
    /// <summary>
    /// The clip recorder's <c>autopoly</c> step (<see cref="Viking.UI.State.AutoPolygonizeForRecording"/>): the real Auto
    /// Polygonize controller runs one batch on the circles in view and draws its proposals with their buttons. Accepting
    /// only draws the outline the check would save; nothing is saved. Disposing puts the controller back as it was.
    /// </summary>
    internal sealed class AutoPolygonizeDemo : IAutoPolygonizeDemo
    {
        /// <summary>How long the batch may take before the step fails (a cold GPU encodes the view first).</summary>
        private static readonly TimeSpan BatchTimeout = TimeSpan.FromMinutes(3);

        /// <summary>How long proposals published after the batch returns are waited for.</summary>
        private static readonly TimeSpan SettleTime = TimeSpan.FromMilliseconds(500);

        private readonly SectionViewerControl parent;
        private readonly AutoCirclePolygonizeController controller;
        private readonly SegmentationDemoRequest request;
        private readonly bool wasEnabled;
        private SegmentationDemo.AcceptedOutline? accepted;
        private bool disposed;

        public AutoPolygonizeDemo(SectionViewerControl parent, AutoCirclePolygonizeController controller, SegmentationDemoRequest request)
        {
            this.parent = parent;
            this.controller = controller;
            this.request = request;
            SegmentationDemo.UseEndpoint(request.Endpoint, request.TlsName);
            wasEnabled = controller.IsEnabled;
            controller.IgnoreMaxDownsampleForDemo = true;
            controller.SetEnabled(true);
        }

        public async Task<IReadOnlyList<long>> RunAsync(CancellationToken token)
        {
            DateTime deadline = DateTime.UtcNow + BatchTimeout;

            // A batch the idle timer started may hold the controller; it would turn this one away.
            await WaitUntilIdleAsync(deadline, token);
            Task batch = controller.RunBatchForDemoAsync();
            Task finished = await Task.WhenAny(batch, Task.Delay(deadline - DateTime.UtcNow, token));
            token.ThrowIfCancellationRequested();
            if (finished != batch)
                throw new InvalidOperationException($"Auto Polygonize did not finish within {BatchTimeout.TotalMinutes:0} minutes on {request.Endpoint}");
            await batch;
            await WaitUntilIdleAsync(deadline, token);
            await Task.Delay(SettleTime, token);

            IReadOnlyList<long> ids = [.. controller.ProposalsForDemo().Select(p => p.LocationId).OrderBy(id => id)];
            if (ids.Count == 0)
                throw new InvalidOperationException($"Auto Polygonize made no proposal (are there unpolygonized circles in view, and does {request.Endpoint} answer? The Viking segmentation log gives the reason)");

            string? served = SegmentationViewportSession.ServerModelId;
            if (request.Model is not null && !string.Equals(served, request.Model, StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException($"the service serves model \"{served ?? "(unknown)"}\", not \"{request.Model}\"");
            return ids;
        }

        public void ShowAccepted(long locationId)
        {
            if (!controller.TryGetVisibleProposal(locationId, out AutoPolygonizeProposal proposal))
            {
                string shown = string.Join(", ", controller.ProposalsForDemo().Select(p => p.LocationId).OrderBy(id => id));
                throw new InvalidOperationException($"location {locationId} has no proposal; proposals are for {(shown.Length > 0 ? shown : "none")}");
            }

            Color color = proposal.RingViews.Count > 0 ? proposal.RingViews[0].Color : Color.Orange;
            Polygon polygon = controller.AcceptedPolygonForDemo(locationId)
                ?? throw new InvalidOperationException($"location {locationId}: nothing is left of the proposal once the other cells are carved out");
            accepted = new SegmentationDemo.AcceptedOutline(parent, polygon, color.SetAlpha(0.25f));
            parent.CurrentCommand = accepted;
        }

        public void Dispose()
        {
            if (disposed)
                return;
            disposed = true;
            if (accepted is not null && ReferenceEquals(parent.CurrentCommand, accepted))
                accepted.CancelCommand();
            controller.IgnoreMaxDownsampleForDemo = false;
            if (!wasEnabled)
                controller.SetEnabled(false);
        }

        private async Task WaitUntilIdleAsync(DateTime deadline, CancellationToken token)
        {
            while (controller.IsBusy)
            {
                if (DateTime.UtcNow > deadline)
                    throw new InvalidOperationException($"Auto Polygonize did not finish within {BatchTimeout.TotalMinutes:0} minutes on {request.Endpoint}");
                await Task.Delay(100, token);
            }
        }
    }
}
