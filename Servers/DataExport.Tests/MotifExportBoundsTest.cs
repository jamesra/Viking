using AnnotationVizLib;
using AnnotationVizLib.OData;
using DataExport.Controllers;

namespace DataExport.Tests;

/// <summary>
/// A whole-volume motif export must not starve the process: on RC1 one Motif/dot request queued one blocking
/// OData call per linked structure on the thread pool and hung every other Export request for about 15 minutes.
/// </summary>
[TestClass]
public class MotifExportBoundsTest
{
    private const int LinkCount = 1000;
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(15);

    [TestMethod]
    public async Task FromODataAsync_LoadsStructuresInFewBoundedBatches()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);

        MotifGraph graph = await ODataMotifFactory.FromODataAsync(server.ServiceRoot);

        CollectionAssert.AreEquivalent(new[] { "BC", "GC" }, graph.Nodes.Keys.ToArray());
        MotifEdge edge = graph.Edges.Keys.Single();
        Assert.AreEqual("BC -> GC via Ribbon Synapse", edge.ToString());
        Assert.AreEqual(LinkCount, edge.SourceConnectionCount);
        Assert.AreEqual(10, edge.SourceCellCount);
        Assert.AreEqual(10, edge.TargetCellCount);

        // 2,000 linked children plus 20 parents: one request per batch, not one per structure.
        int batches = (2 * LinkCount + ODataMotifFactory.StructureIdBatchSize - 1) / ODataMotifFactory.StructureIdBatchSize + 1;
        Assert.AreEqual(batches, server.StructureRequests);
        Assert.IsTrue(server.MaxStructureRequestsInFlight <= ODataMotifFactory.MaxConcurrentStructureRequests,
            $"{server.MaxStructureRequestsInFlight} Structures requests were in flight at once");
    }

    [TestMethod]
    public async Task FromODataAsync_FollowsNextLinksWhenTheServicePagesABatch()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructuresPageSize = 30;

        MotifGraph graph = await ODataMotifFactory.FromODataAsync(server.ServiceRoot);

        MotifEdge edge = graph.Edges.Keys.Single();
        Assert.AreEqual(LinkCount, edge.SourceConnectionCount);
        Assert.AreEqual(10, graph.Nodes["BC"].StructureCount);
    }

    /// <summary>
    /// StructureLinks pages at 16,384 and RC1 has about 33,000 links: reading only the first page dropped about half
    /// the connections of a whole-volume export without an error. Links and types are read to their last page.
    /// </summary>
    [TestMethod]
    public async Task FromODataAsync_ReadsEveryPageOfLinksAndTypes()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructureLinksPageSize = 300;
        server.StructureTypesPageSize = 1;

        MotifGraph graph = await ODataMotifFactory.FromODataAsync(server.ServiceRoot);

        MotifEdge edge = graph.Edges.Keys.Single();
        Assert.AreEqual("BC -> GC via Ribbon Synapse", edge.ToString());
        Assert.AreEqual(LinkCount, edge.SourceConnectionCount);
        Assert.AreEqual(10, edge.SourceCellCount);
        Assert.AreEqual(10, edge.TargetCellCount);
    }

    [TestMethod]
    public async Task FromODataAsync_StopsPromptlyWhenCancelledWhileFollowingALinksNextLink()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructureLinksPageSize = 300;
        server.StructureLinksNextPageDelay = Timeout.InfiniteTimeSpan;
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(500));

        Task<MotifGraph> export = ODataMotifFactory.FromODataAsync(server.ServiceRoot, cancel.Token);

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export ignored cancellation");
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => export);
    }

    [TestMethod]
    public async Task FromODataAsync_StopsPromptlyWhenCancelled()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructuresDelay = Timeout.InfiniteTimeSpan;
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(500));

        Task<MotifGraph> export = ODataMotifFactory.FromODataAsync(server.ServiceRoot, cancel.Token);

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export ignored cancellation");
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => export);
    }

    [TestMethod]
    public async Task FromODataAsync_StopsPromptlyWhenCancelledWhileFollowingANextLink()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructuresPageSize = 30;
        server.StructuresNextPageDelay = Timeout.InfiniteTimeSpan;
        using CancellationTokenSource cancel = new(TimeSpan.FromMilliseconds(500));

        Task<MotifGraph> export = ODataMotifFactory.FromODataAsync(server.ServiceRoot, cancel.Token);

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export ignored cancellation");
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => export);
    }

    /// <summary>
    /// Every format answers its own file with the BC to GC edge; TLP and JSON also carry the edge statistics
    /// (the DOT view does not write them). JSON is application/json like the Network and Morphology JSON (it was
    /// text/plain).
    /// </summary>
    [TestMethod]
    [DataRow("dot", "\"BC\"->\"GC\"", "text/plain")]
    [DataRow("tlp", "%OccurenceInSourceCells", "text/plain")]
    [DataRow("json", "%OccurenceInSourceCells", "application/json")]
    public async Task EveryFormat_AnswersItsFile(string format, string expected, string contentType)
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        MotifController controller = CreateController(server);

        IActionResult result = await (format switch
        {
            "dot" => controller.GetDot(),
            "tlp" => controller.GetTLP(),
            _ => controller.GetJSON(),
        });

        FileStreamResult file = (FileStreamResult)result;
        Assert.AreEqual(contentType, file.ContentType);
        StringAssert.StartsWith(file.FileDownloadName, "motifs");
        StringAssert.EndsWith(file.FileDownloadName, "." + format);
        using StreamReader reader = new(file.FileStream);
        StringAssert.Contains(await reader.ReadToEndAsync(), expected);
    }

    [TestMethod]
    public async Task GetDot_AnswersTheDotFile()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        MotifController controller = CreateController(server);

        IActionResult result = await controller.GetDot();

        FileStreamResult file = (FileStreamResult)result;
        Assert.AreEqual("text/plain", file.ContentType);
        StringAssert.EndsWith(file.FileDownloadName, ".dot");
        using StreamReader reader = new(file.FileStream);
        StringAssert.Contains(await reader.ReadToEndAsync(), "BC");
    }

    [TestMethod]
    public async Task GetDot_PastTheTimeLimit_Answers503()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructuresDelay = Timeout.InfiniteTimeSpan;
        MotifController controller = CreateController(server);
        controller.TimeLimit = TimeSpan.FromMilliseconds(300);

        Task<IActionResult> export = controller.GetDot();

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export ignored its time limit");
        ObjectResult result = (ObjectResult)await export;
        Assert.AreEqual(StatusCodes.Status503ServiceUnavailable, result.StatusCode);
        StringAssert.Contains((string)result.Value!, "time limit");
    }

    [TestMethod]
    public async Task GetDot_StopsWhenTheCallerDisconnects()
    {
        await using FakeMotifODataServer server = await FakeMotifODataServer.StartAsync(LinkCount);
        server.StructuresDelay = Timeout.InfiniteTimeSpan;
        MotifController controller = CreateController(server);
        using CancellationTokenSource disconnect = new(TimeSpan.FromMilliseconds(300));
        controller.HttpContext.RequestAborted = disconnect.Token;

        Task<IActionResult> export = controller.GetDot();

        Assert.AreSame(export, await Task.WhenAny(export, Task.Delay(Patience)), "the export outlived its caller");
        await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => export);
    }

    private static MotifController CreateController(FakeMotifODataServer server)
    {
        Mock<IWebHostEnvironment> env = new();
        env.Setup(e => e.ContentRootPath).Returns(AppContext.BaseDirectory);
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["AppSettings:ODataURL"] = server.ServiceRoot.ToString() })
            .Build();
        return new MotifController(env.Object, config)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }
}
