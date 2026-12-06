namespace Viking.Demo
{
    /// <summary>A clip's <c>segment</c> step as passed to <see cref="UI.State.SegmentForRecording"/>.</summary>
    /// <param name="Endpoint">The segmentation service address, used for this run only.</param>
    /// <param name="Model">The model id the service must report, or null for any.</param>
    /// <param name="X">Volume X of the painted disc's centre, on the viewer's section.</param>
    /// <param name="Y">Volume Y of the painted disc's centre.</param>
    /// <param name="Radius">The disc's radius in volume pixels.</param>
    /// <param name="TlsName">The certificate name to expect instead of the endpoint's host, or null.</param>
    public sealed class SegmentationDemoRequest(string Endpoint, string? Model, double X, double Y, double Radius, string? TlsName = null)
    {
        public string? TlsName { get; } = TlsName;
        public string Endpoint { get; } = Endpoint;
        public string? Model { get; } = Model;
        public double X { get; } = X;
        public double Y { get; } = Y;
        public double Radius { get; } = Radius;
    }
}
