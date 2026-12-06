using System.Text.Json;
using System.Xml.Linq;
using DataExport.Controllers;
using Microsoft.Extensions.Primitives;

namespace DataExport.Tests;

/// <summary>
/// Network exports print each cell's cached Area, Volume, MaxDimension, MinZ and MaxZ, and each edge's summed child
/// areas and Z range, read from the OData spatial cache. Nothing called the spatial cache before 2026-12-05: JSON
/// edges printed 0 areas and ±1.797E308 Z, and nodes had none of the measurements files.rst promises.
/// </summary>
[TestClass]
public class NetworkSpatialExportTest
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    [TestMethod]
    public async Task GetJSON_PrintsCachedMeasurementsAndNullWhereTheCacheHasNone()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        using JsonDocument json = JsonDocument.Parse(await ReadExportAsync(CreateController(server).GetJSON()));

        JsonElement bc = Node(json, 1);
        Assert.AreEqual(100.5, bc.GetProperty("Area").GetDouble());
        Assert.AreEqual(1000.25, bc.GetProperty("Volume").GetDouble());
        Assert.AreEqual(2, bc.GetProperty("MaxDimension").GetInt32());
        Assert.AreEqual(1, bc.GetProperty("MinZ").GetDouble());
        Assert.AreEqual(9, bc.GetProperty("MaxZ").GetDouble());
        JsonElement ac = Node(json, 3);
        foreach (string field in new[] { "Area", "Volume", "MaxDimension", "MinZ", "MaxZ" })
            Assert.AreEqual(JsonValueKind.Null, ac.GetProperty(field).ValueKind, $"AC {field}");

        // Source child 101 takes part in two links of the edge; its area counts once (10 + 20, not 10 + 10 + 20).
        JsonElement bcToGc = Edge(json, 1, 2);
        Assert.AreEqual(30, bcToGc.GetProperty("TotalSourceArea").GetDouble());
        Assert.AreEqual(3, bcToGc.GetProperty("TotalTargetArea").GetDouble());
        Assert.AreEqual(3, bcToGc.GetProperty("MinZ").GetDouble());
        Assert.AreEqual(7, bcToGc.GetProperty("MaxZ").GetDouble());

        // Source child 301 has no cache row: the source side is unknown, not 0 and not ±MaxValue.
        JsonElement acToBc = Edge(json, 3, 1);
        Assert.AreEqual(JsonValueKind.Null, acToBc.GetProperty("TotalSourceArea").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, acToBc.GetProperty("MinZ").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, acToBc.GetProperty("MaxZ").ValueKind);
        Assert.AreEqual(4, acToBc.GetProperty("TotalTargetArea").GetDouble());

        // Source child 204 has no cache row but 203 has: still unknown, not the partial sum 7.
        JsonElement gcToBc = Edge(json, 2, 1);
        Assert.AreEqual(JsonValueKind.Null, gcToBc.GetProperty("TotalSourceArea").ValueKind);
        Assert.AreEqual(JsonValueKind.Null, gcToBc.GetProperty("MinZ").ValueKind);
        Assert.AreEqual(3, gcToBc.GetProperty("TotalTargetArea").GetDouble());

        // Target child 204 has no cache row: the target side is printed as null too, not left out.
        Assert.AreEqual(JsonValueKind.Null, Edge(json, 3, 2).GetProperty("TotalTargetArea").ValueKind);
    }

    [TestMethod]
    public async Task GetJSON_NonDirectionalEdgeTotalsAreaPerCellNotPerLinkDirection()
    {
        // D-NetworkEdgeAreaDirection (decision 0005): the gap junction 1-3 holds 106->302 drawn from cell 1 and
        // 303->107 drawn from cell 3. Link-direction totals gave 21 (106 + 303) and 12 (302 + 107).
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        using JsonDocument json = JsonDocument.Parse(await ReadExportAsync(CreateController(server).GetJSON()));

        JsonElement gapJunction = Edge(json, 1, 3);
        Assert.IsFalse(gapJunction.GetProperty("Directional").GetBoolean());
        Assert.AreEqual(3, gapJunction.GetProperty("TotalSourceArea").GetDouble(), "106 + 107, the children on cell 1");
        Assert.AreEqual(30, gapJunction.GetProperty("TotalTargetArea").GetDouble(), "302 + 303, the children on cell 3");
        Assert.AreEqual(11, gapJunction.GetProperty("MinZ").GetDouble(), "Z range of cell 1's children (106, 107); link direction gave 11 to 16, cell 3 spans 9 to 16");
        Assert.AreEqual(14, gapJunction.GetProperty("MaxZ").GetDouble());

        // A loop has one cell on both sides, so its sides keep the link direction: source 101, target 103.
        JsonElement loop = Edge(json, 1, 1);
        Assert.AreEqual(10, loop.GetProperty("TotalSourceArea").GetDouble());
        Assert.AreEqual(4, loop.GetProperty("TotalTargetArea").GetDouble());
    }

    [TestMethod]
    public async Task PostExports_PrintCachedMeasurementsLikeGet()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        using JsonDocument json = JsonDocument.Parse(await ReadExportAsync(CreateController(server).PostJSON()));
        Assert.AreEqual(100.5, Node(json, 1).GetProperty("Area").GetDouble());
        Assert.AreEqual(30, Edge(json, 1, 2).GetProperty("TotalSourceArea").GetDouble());

        XDocument gml = XDocument.Parse(await ReadExportAsync(CreateController(server).PostGML()));
        Assert.IsTrue(gml.Descendants().Any(e => e.Name.LocalName == "edge" && Data(e, "TotalSourceArea") == "30"));

        string tlp = await ReadExportAsync(CreateController(server).PostTLP());
        StringAssert.Contains(tlp, "\"TotalSourceArea\"");
        StringAssert.Contains(tlp, "\"100.5\"");
    }

    [TestMethod]
    public async Task GetJSON_ReadsSpatialDataInOneRequestPerFunctionWithoutGeometryColumns()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        await ReadExportAsync(CreateController(server).GetJSON());

        Assert.AreEqual(2, server.SpatialRequests, "one NetworkSpatialData and one NetworkEdgeSpatialData request");
        // Every column the export prints, and no geometry column: a column left out of $select would arrive as 0.
        Assert.AreEqual("ID,Area,Volume,MaxDimension,MinZ,MaxZ", server.LastSpatialSelect);
    }

    [TestMethod]
    public async Task GetJSON_ReadsEveryPageOfEdgeSpatialData()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();
        server.EdgeSpatialPageSize = 2;

        using JsonDocument json = JsonDocument.Parse(await ReadExportAsync(CreateController(server).GetJSON()));

        JsonElement bcToGc = Edge(json, 1, 2);
        Assert.AreEqual(30, bcToGc.GetProperty("TotalSourceArea").GetDouble());
        Assert.AreEqual(3, bcToGc.GetProperty("TotalTargetArea").GetDouble());
        Assert.AreEqual(4, Edge(json, 3, 1).GetProperty("TotalTargetArea").GetDouble());
    }

    [TestMethod]
    public async Task GetGML_PrintsMeasurementsAsTypedKeysDeclaredOnce()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        XDocument gml = XDocument.Parse(await ReadExportAsync(CreateController(server).GetGML()));

        XNamespace ns = "http://graphml.graphdrawing.org/xmlns";
        List<XElement> keys = [.. gml.Descendants(ns + "key")];
        Assert.AreEqual(keys.Count, keys.Select(k => (string)k.Attribute("id")!).Distinct().Count(), "GraphML key ids must be unique");
        XElement minZ = keys.Single(k => (string)k.Attribute("id")! == "MinZ");
        Assert.AreEqual("all", (string)minZ.Attribute("for")!);
        Assert.AreEqual("double", (string)minZ.Attribute("attr.type")!);
        foreach (string name in new[] { "Area", "Volume", "MaxZ", "TotalSourceArea", "TotalTargetArea" })
            Assert.AreEqual("double", (string)keys.Single(k => (string)k.Attribute("id")! == name).Attribute("attr.type")!, name);
        Assert.AreEqual("int", (string)keys.Single(k => (string)k.Attribute("id")! == "MaxDimension").Attribute("attr.type")!);

        XElement bc = gml.Descendants(ns + "node").Single(n => Data(n, "Label")!.StartsWith("BC"));
        Assert.AreEqual("100.5", Data(bc, "Area"));
        Assert.AreEqual("1000.25", Data(bc, "Volume"));
        XElement ac = gml.Descendants(ns + "node").Single(n => Data(n, "Label")!.StartsWith("AC"));
        Assert.IsNull(Data(ac, "Area"), "no cache row: no data element");

        List<XElement> edges = [.. gml.Descendants(ns + "edge")];
        Assert.IsTrue(edges.Any(e => Data(e, "TotalSourceArea") == "30" && Data(e, "MinZ") == "3" && Data(e, "MaxZ") == "7"));
        Assert.IsTrue(edges.Any(e => Data(e, "TotalTargetArea") == "4" && Data(e, "TotalSourceArea") is null));
    }

    [TestMethod]
    public async Task GetTLP_PrintsNodeAndEdgeMeasurements()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        string tlp = await ReadExportAsync(CreateController(server).GetTLP());

        StringAssert.Contains(tlp, "\"Area\"");
        StringAssert.Contains(tlp, "\"100.5\"");
        StringAssert.Contains(tlp, "\"TotalSourceArea\"");
        StringAssert.Contains(tlp, "\"30\"");
    }

    [TestMethod]
    public async Task GetDot_ReadsNoSpatialData()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        await ReadExportAsync(CreateController(server).GetDot());

        Assert.AreEqual(0, server.SpatialRequests);
    }

    [TestMethod]
    public async Task GetJSON_StopsWhenTheCallerDisconnectsDuringTheSpatialRead()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();
        server.EdgeSpatialDelay = Timeout.InfiniteTimeSpan;
        NetworkController controller = CreateController(server);
        using CancellationTokenSource disconnect = new(TimeSpan.FromMilliseconds(300));
        controller.HttpContext.RequestAborted = disconnect.Token;

        Task<IActionResult> export = controller.GetJSON();

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export outlived its caller");
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => export);
    }

    private static JsonElement Node(JsonDocument json, long id) =>
        json.RootElement.GetProperty("nodes").EnumerateArray().Single(n => n.GetProperty("StructureID").GetInt64() == id);

    private static JsonElement Edge(JsonDocument json, long source, long target) =>
        json.RootElement.GetProperty("edges").EnumerateArray().Single(e =>
            e.GetProperty("SourceStructureID").GetInt64() == source && e.GetProperty("TargetStructureID").GetInt64() == target);

    /// <summary>
    /// JSON downloads are application/json whether the IDs came by GET or POST; GET json answered text/plain while
    /// POST json answered application/json, so a client reading the header saw two types for one format.
    /// </summary>
    [TestMethod]
    public async Task EveryFormat_AnswersTheSameMediaTypeForGetAndPost()
    {
        await using FakeNetworkODataServer server = await FakeNetworkODataServer.StartAsync();

        (string Format, Func<NetworkController, Task<IActionResult>> Export, string ContentType)[] cases =
        [
            ("GET dot", c => c.GetDot(), "text/plain"),
            ("GET tlp", c => c.GetTLP(), "text/plain"),
            ("GET gml", c => c.GetGML(), "text/plain"),
            ("GET json", c => c.GetJSON(), "application/json"),
            ("POST dot", c => c.PostDot(), "text/plain"),
            ("POST tlp", c => c.PostTLP(), "text/plain"),
            ("POST gml", c => c.PostGML(), "text/plain"),
            ("POST json", c => c.PostJSON(), "application/json"),
        ];

        foreach ((string format, Func<NetworkController, Task<IActionResult>> export, string contentType) in cases)
        {
            FileStreamResult file = (FileStreamResult)await export(CreateController(server));
            using Stream _ = file.FileStream;
            Assert.AreEqual(contentType, file.ContentType, format);
        }
    }

    private static string? Data(XElement element, string key) =>
        element.Elements().FirstOrDefault(d => d.Name.LocalName == "data" && (string)d.Attribute("key")! == key)?.Value;

    private static async Task<string> ReadExportAsync(Task<IActionResult> export)
    {
        FileStreamResult file = (FileStreamResult)await export;
        using StreamReader reader = new(file.FileStream);
        return await reader.ReadToEndAsync();
    }

    private static NetworkController CreateController(FakeNetworkODataServer server)
    {
        Mock<IWebHostEnvironment> env = new();
        env.Setup(e => e.ContentRootPath).Returns(AppContext.BaseDirectory);
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AppSettings:ODataURL"] = server.ServiceRoot.ToString() })
            .Build();
        DefaultHttpContext context = new();
        context.Request.Query = new QueryCollection(new Dictionary<string, StringValues> { ["id"] = "1;2;3", ["hops"] = "0" });
        return new NetworkController(env.Object, config)
        {
            ControllerContext = new ControllerContext { HttpContext = context }
        };
    }
}
