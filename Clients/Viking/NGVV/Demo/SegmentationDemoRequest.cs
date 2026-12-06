using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace Viking.Demo
{
    /// <summary>A clip's <c>segment</c> step as passed to <see cref="UI.State.SegmentForRecording"/>.</summary>
    /// <param name="Endpoint">The segmentation service address, used for this run only.</param>
    /// <param name="Model">The model id the service must report, or null for any.</param>
    /// <param name="Strokes">The paint, in order; at least one stroke is foreground.</param>
    /// <param name="TlsName">The certificate name to expect instead of the endpoint's host, or null.</param>
    public sealed class SegmentationDemoRequest(string Endpoint, string? Model, IReadOnlyList<SegmentationDemoStroke> Strokes, string? TlsName = null)
    {
        public string? TlsName { get; } = TlsName;
        public string Endpoint { get; } = Endpoint;
        public string? Model { get; } = Model;
        public IReadOnlyList<SegmentationDemoStroke> Strokes { get; } = Strokes;
    }

    /// <summary>One brush stroke of a <c>segment</c> step, volume pixels on the viewer's section.</summary>
    /// <param name="Points">The path; one point paints a disc.</param>
    /// <param name="Radius">The brush radius in volume pixels.</param>
    /// <param name="Background">True paints background (red, not the object); false paints foreground (blue).</param>
    public sealed record SegmentationDemoStroke(IReadOnlyList<Geometry.Vector2> Points, double Radius, bool Background);

    /// <summary>
    /// The paint-brush segmentation started by <see cref="UI.State.SegmentForRecording"/>: painted, not yet sent. The
    /// recorder renders frames between the calls; disposing cancels whatever is shown. Nothing is ever saved. UI thread.
    /// </summary>
    public interface ISegmentationDemo : System.IDisposable
    {
        /// <summary>Sends the paint and waits for the outline; throws <see cref="System.InvalidOperationException"/> with the reason.</summary>
        Task SendAsync(CancellationToken token);

        /// <summary>Ends the command and shows the outline Enter would accept, filled as a new annotation is, without saving it.</summary>
        void ShowAccepted();
    }

    /// <summary>
    /// Auto Polygonize started by <see cref="UI.State.AutoPolygonizeForRecording"/> on the circles in view, with the
    /// request's segmentation service for this run only. Disposing restores the user's Auto Polygonize state. Nothing is
    /// saved. UI thread.
    /// </summary>
    public interface IAutoPolygonizeDemo : System.IDisposable
    {
        /// <summary>Runs one batch on the view and waits for it; returns the circles that got a proposal (throws when none did).</summary>
        Task<IReadOnlyList<long>> RunAsync(CancellationToken token);

        /// <summary>Shows the outline the proposal's check would save for <paramref name="locationId"/>, without saving it.</summary>
        void ShowAccepted(long locationId);
    }

    /// <summary>
    /// Resegment started by <see cref="UI.State.ResegmentForRecording"/>: the real mask edit on a location's polygon, then
    /// (after <see cref="AcceptEdit"/>) the paint command seeded with the edited mask, shown dimmed until
    /// <see cref="ISegmentationDemo.SendAsync"/>. Nothing is saved. UI thread.
    /// </summary>
    public interface IResegmentDemo : ISegmentationDemo
    {
        /// <summary>Sets the mask edit to <paramref name="nanometers"/> (positive grows, negative shrinks), as the wheel does.</summary>
        void Grow(double nanometers);

        /// <summary>Accepts the edit as Enter does; the edited mask is then shown dimmed over the old outline, not yet sent.</summary>
        void AcceptEdit();
    }
}
