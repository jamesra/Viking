using AnnotationVizLib;
using AnnotationVizLib.OData;

namespace DataExport.Controllers;

/// <summary>
/// Controller for exporting motif graph data in various formats (DOT, TLP, JSON).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="MotifController"/> class.
/// </remarks>
/// <param name="env">The web host environment.</param>
/// <param name="configuration">The configuration service.</param>
/*
 * The route prefix deliberately omits [action]. With it, the controller prefix already
 * resolved to "Motif/GetTLP" and the action template "tlp" appended to it, so the
 * only reachable URL was Motif/GetTLP/tlp with the format named twice. Actions now
 * carry explicit templates: the short form, and the longer form kept for compatibility.
 */
[ApiController]
[Route("[controller]")]
public class MotifController(IWebHostEnvironment env, IConfiguration configuration) : Controller
{
    private readonly IWebHostEnvironment _env = env ?? throw new ArgumentNullException(nameof(env));
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));
    private const string DefaultOutputFile = "motifs";
    private static long _nextId;

    /// <summary>
    /// Gets the next unique filename ID for motif exports.
    /// </summary>
    private static long NextFilenameID => Interlocked.Increment(ref _nextId);

    private Uri GetODataUrl()
    {
        string url = _configuration["AppSettings:ODataURL"]
            ?? throw new InvalidOperationException("AppSettings:ODataURL not configured");
        return new Uri(url);
    }

    private string GetVolumeUrl()
    {
        return _configuration["AppSettings:VolumeURL"]
            ?? throw new InvalidOperationException("AppSettings:VolumeURL not configured");
    }

    /// <summary>
    /// Host used for StructureURL and Export MorphologyURL links. Prefer the annotation
    /// endpoint so OData/Export are derived by replacing Annotation; fall back to
    /// the configured OData URL, then the volume service root.
    /// </summary>
    private string GetAnnotationUrlForLinks()
    {
        string annotation = _configuration["AppSettings:AnnotationURL"];
        if (!string.IsNullOrWhiteSpace(annotation))
            return annotation;

        string odata = _configuration["AppSettings:ODataURL"];
        if (!string.IsNullOrWhiteSpace(odata))
            return odata;

        return GetVolumeUrl();
    }

    private static string GetOutputFilename(string ext) => $"{DefaultOutputFile}{NextFilenameID}{OutputNameGenerator.GetFileFriendlyDateString()}.{ext}";

    /// <summary>
    /// How long one export may take before it is stopped and answered with 503. The limit only keeps a
    /// stuck OData source from holding a request open; it is generous (30 minutes, James 2026-12-07)
    /// because getting the data out matters more than a quick answer on a large volume.
    /// </summary>
    internal TimeSpan TimeLimit { get; set; } = TimeSpan.FromMinutes(30);

    /// <summary>
    /// Exports motif graph data in DOT format.
    /// </summary>
    /// <returns>The generated DOT file for download, or 503 when the export passes <see cref="TimeLimit"/>.</returns>
    [HttpGet("dot")]
    [HttpGet("GetDot")]
    [HttpGet("GetDot/dot")]
    public Task<IActionResult> GetDot() => ExportAsync("dot", graph => MotifDOTView.ToDOT(graph).SaveDOT);

    /// <summary>
    /// Exports motif graph data in TLP (Tulip) format.
    /// </summary>
    /// <returns>The generated TLP file for download, or 503 when the export passes <see cref="TimeLimit"/>.</returns>
    [HttpGet("tlp")]
    [HttpGet("GetTLP")]
    [HttpGet("GetTLP/tlp")]
    public Task<IActionResult> GetTLP() =>
        ExportAsync("tlp", graph => MotifTLPView.ToTLP(graph, GetAnnotationUrlForLinks()).SaveTLP);

    /// <summary>
    /// Exports motif graph data in JSON format.
    /// </summary>
    /// <returns>The generated JSON file for download, or 503 when the export passes <see cref="TimeLimit"/>.</returns>
    [HttpGet("json")]
    [HttpGet("GetJSON")]
    [HttpGet("GetJSON/json")]
    public Task<IActionResult> GetJSON() => ExportAsync("json", graph => MotifJSONView.ToJSON(graph).SaveJSON);

    /// <summary>
    /// Builds the whole-volume motif graph and sends it in one format. The build stops when the caller
    /// disconnects or <see cref="TimeLimit"/> passes, so an abandoned or stuck export frees its resources.
    /// </summary>
    /// <param name="extension">The download's file extension.</param>
    /// <param name="toSave">Converts the graph to a view and returns the view's save-to-path method.</param>
    private async Task<IActionResult> ExportAsync(string extension, Func<MotifGraph, Action<string>> toSave)
    {
        CancellationToken aborted = HttpContext.RequestAborted;
        using CancellationTokenSource limit = CancellationTokenSource.CreateLinkedTokenSource(aborted);
        limit.CancelAfter(TimeLimit);

        MotifGraph motifGraph;
        try
        {
            motifGraph = await ODataMotifFactory.FromODataAsync(GetODataUrl(), limit.Token);
        }
        catch (OperationCanceledException) when (!aborted.IsCancellationRequested)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                $"The motif export passed its time limit of {TimeLimit.TotalMinutes:0.#} minutes and was stopped. Try again later.");
        }

        motifGraph.AddEdgeStatistics();
        return ExportFile.Send(HttpContext, _env.ContentRootPath, GetOutputFilename(extension), toSave(motifGraph));
    }
}
