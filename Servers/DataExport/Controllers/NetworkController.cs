using AnnotationVizLib;
using AnnotationVizLib.OData;

namespace DataExport.Controllers;

/// <summary>
/// Controller for exporting network graph data in various formats (DOT, TLP, GML, JSON).
/// </summary>
/// <remarks>
/// Initializes a new instance of the <see cref="NetworkController"/> class.
/// </remarks>
/// <param name="env">The web host environment.</param>
/// <param name="configuration">The configuration service.</param>
/*
 * The route prefix deliberately omits [action]. With it, the controller prefix already
 * resolved to "Network/GetTLP" and the action template "tlp" appended to it, so the
 * only reachable URL was Network/GetTLP/tlp with the format named twice. Actions now
 * carry explicit templates: the short form, and the longer form kept for compatibility.
 */
[ApiController]
[Route("[controller]")]
public class NetworkController(IWebHostEnvironment env, IConfiguration configuration) : Controller
{
    private readonly IWebHostEnvironment _env = env ?? throw new ArgumentNullException(nameof(env));
    private readonly IConfiguration _configuration = configuration ?? throw new ArgumentNullException(nameof(configuration));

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
    /// Host used for StructureURL links in exported graphs. Prefer the annotation
    /// endpoint so OData is derived by replacing Annotation with OData; fall back to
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

    private string GetOutputFilename(ICollection<long> requestIDs, string ext)
    {
        string idList = OutputNameGenerator.GetFileFriendlyIDList(requestIDs);
        string date = OutputNameGenerator.GetFileFriendlyDateString();
        return $"nw-{idList}_hops_{GetNumHops()} {date}.{ext}";
    }

    /// <summary>
    /// Exports network data in DOT format via POST request.
    /// </summary>
    /// <remarks>
    /// POST accepts the structure ID list in the request body, which avoids the URL length limit that
    /// constrains the equivalent GET.
    /// </remarks>
    /// <returns>The generated DOT file for download.</returns>
    [HttpPost("dot")]
    [HttpPost("PostDot")]
    [RequestSizeLimit(RequestBodyIds.MaxBodyBytes)]
    public async Task<IActionResult> PostDot()
    {
        ICollection<long> requestIDs = await RequestVariables.GetIDsFromRequestAsync(Request, GetODataUrl(), HttpContext.RequestAborted);
        string outputFilename = GetOutputFilename(requestIDs, "dot");

        NeuronGraph neuronGraph = await GetGraphAsync(requestIDs);
        NeuronDOTView DotGraph = NeuronDOTView.ToDOT(neuronGraph, false);
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", DotGraph.SaveDOT);
    }

    /// <summary>
    /// Exports network data in TLP (Tulip) format via POST request.
    /// </summary>
    /// <remarks>
    /// POST accepts the structure ID list in the request body, which avoids the URL length limit that
    /// constrains the equivalent GET.
    /// </remarks>
    /// <returns>The generated TLP file for download.</returns>
    [HttpPost("tlp")]
    [HttpPost("PostTLP")]
    [RequestSizeLimit(RequestBodyIds.MaxBodyBytes)]
    public async Task<IActionResult> PostTLP()
    {
        ICollection<long> requestIDs = await RequestVariables.GetIDsFromRequestAsync(Request, GetODataUrl(), HttpContext.RequestAborted);
        string outputFilename = GetOutputFilename(requestIDs, "tlp");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronTLPView TlpGraph = NeuronTLPView.ToTLP(neuronGraph, GetAnnotationUrlForLinks());
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", TlpGraph.SaveTLP);
    }

    /// <summary>
    /// Exports network data in GraphML format via POST request.
    /// </summary>
    /// <remarks>
    /// POST accepts the structure ID list in the request body, which avoids the URL length limit that
    /// constrains the equivalent GET.
    /// </remarks>
    /// <returns>The generated GraphML file for download.</returns>
    [HttpPost("gml")]
    [HttpPost("PostGML")]
    [RequestSizeLimit(RequestBodyIds.MaxBodyBytes)]
    public async Task<IActionResult> PostGML()
    {
        ICollection<long> requestIDs = await RequestVariables.GetIDsFromRequestAsync(Request, GetODataUrl(), HttpContext.RequestAborted);
        string outputFilename = GetOutputFilename(requestIDs, "graphml");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronGMLView GmlGraph = NeuronGMLView.ToGML(neuronGraph, GetAnnotationUrlForLinks());
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", GmlGraph.SaveGML);
    }

    /// <summary>
    /// Exports network data in JSON format via POST request.
    /// </summary>
    /// <remarks>
    /// POST accepts the structure ID list in the request body, which avoids the URL length limit that
    /// constrains the equivalent GET.
    /// </remarks>
    /// <returns>The generated JSON file for download.</returns>
    [HttpPost("json")]
    [HttpPost("PostJSON")]
    [RequestSizeLimit(RequestBodyIds.MaxBodyBytes)]
    public async Task<IActionResult> PostJSON()
    {
        ICollection<long> requestIDs = await RequestVariables.GetIDsFromRequestAsync(Request, GetODataUrl(), HttpContext.RequestAborted);
        string outputFilename = GetOutputFilename(requestIDs, "json");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronJSONView JsonGraph = NeuronJSONView.ToJSON(neuronGraph);
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "application/json", JsonGraph.SaveJSON);
    }

    /// <summary>
    /// Exports network data in DOT format via GET request.
    /// </summary>
    /// <returns>The generated DOT file for download.</returns>
    [HttpGet("dot")]
    [HttpGet("GetDot")]
    [HttpGet("GetDot/dot")]
    public async Task<IActionResult> GetDot()
    {
        ICollection<long> requestIDs = RequestVariables.GetIDsFromQueryData(Request.Query, GetODataUrl());
        string outputFilename = GetOutputFilename(requestIDs, "dot");

        NeuronGraph neuronGraph = await GetGraphAsync(requestIDs);
        NeuronDOTView DotGraph = NeuronDOTView.ToDOT(neuronGraph, false);
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", DotGraph.SaveDOT);
    }

    /// <summary>
    /// Exports network data in TLP (Tulip) format via GET request.
    /// </summary>
    /// <returns>The generated TLP file for download.</returns>
    [HttpGet("tlp")]
    [HttpGet("GetTLP")]
    [HttpGet("GetTLP/tlp")]
    public async Task<IActionResult> GetTLP()
    {
        ICollection<long> requestIDs = RequestVariables.GetIDsFromQueryData(Request.Query, GetODataUrl());
        string outputFilename = GetOutputFilename(requestIDs, "tlp");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronTLPView TlpGraph = NeuronTLPView.ToTLP(neuronGraph, GetAnnotationUrlForLinks());
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", TlpGraph.SaveTLP);
    }

    /// <summary>
    /// Exports network data in GraphML format via GET request.
    /// </summary>
    /// <returns>The generated GraphML file for download.</returns>
    [HttpGet("gml")]
    [HttpGet("GetGML")]
    [HttpGet("GetGML/gml")]
    public async Task<IActionResult> GetGML()
    {
        ICollection<long> requestIDs = RequestVariables.GetIDsFromQueryData(Request.Query, GetODataUrl());
        string outputFilename = GetOutputFilename(requestIDs, "graphml");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronGMLView GmlGraph = NeuronGMLView.ToGML(neuronGraph, GetAnnotationUrlForLinks());
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", GmlGraph.SaveGML);
    }

    /// <summary>
    /// Exports network data in JSON format via GET request.
    /// </summary>
    /// <returns>The generated JSON file for download.</returns>
    [HttpGet("json")]
    [HttpGet("GetJSON")]
    [HttpGet("GetJSON/json")]
    public async Task<IActionResult> GetJSON()
    {
        ICollection<long> requestIDs = RequestVariables.GetIDsFromQueryData(Request.Query, GetODataUrl());
        string outputFilename = GetOutputFilename(requestIDs, "json");

        NeuronGraph neuronGraph = await GetGraphWithSpatialDataAsync(requestIDs);
        NeuronJSONView JsonGraph = NeuronJSONView.ToJSON(neuronGraph);
        return ExportFile.Send(HttpContext, _env.ContentRootPath, outputFilename, "text/plain", JsonGraph.SaveJSON);
    }

    private async Task<NeuronGraph> GetGraphAsync(ICollection<long> requestIDs)
    {
        return await ODataNeuronFactory.FromODataAsync(
            requestIDs,
            GetNumHops(),
            GetODataUrl(),
            HttpContext.RequestAborted);
    }

    /// <summary>
    /// Builds the graph and adds the cached spatial measurements the TLP, GraphML and JSON formats print (node
    /// Area, Volume, MaxDimension, MinZ, MaxZ; edge TotalSourceArea, TotalTargetArea, MinZ, MaxZ). DOT prints none of
    /// them, so it skips the two extra OData requests.
    /// </summary>
    private async Task<NeuronGraph> GetGraphWithSpatialDataAsync(ICollection<long> requestIDs)
    {
        NeuronGraph graph = await GetGraphAsync(requestIDs);
        await ODataSpatialDataFactory.AppendSpatialDataFromODataAsync(
            graph, GetODataUrl(), requestIDs, GetNumHops(), HttpContext.RequestAborted);
        return graph;
    }

    private uint GetNumHops() => RequestVariables.GetNumHops(Request.Query);
}
