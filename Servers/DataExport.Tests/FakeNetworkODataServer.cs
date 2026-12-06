using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataExport.Tests;

/// <summary>
/// A local OData endpoint serving the functions a Network export reads (Network, NetworkChildStructures,
/// NetworkLinks, StructureTypes, NetworkSpatialData, NetworkEdgeSpatialData) for a three-cell volume, and counting
/// the spatial requests. Every function answers the same rows whatever IDs and hops it is given.
/// </summary>
/// <remarks>
/// Cells: 1 "BC" and 2 "GC" have spatial cache rows; 3 "AC" has none. Edge 1 to 2 has three ribbon links,
/// 101-&gt;201, 101-&gt;202 and 102-&gt;201, so source child 101 takes part twice. Edge 3 to 1 has one link,
/// 301-&gt;103, and source child 301 has no cache row. Edge 2 to 1 has links 203-&gt;105 and 204-&gt;105; of its
/// source children only 203 has a cache row. Edge 3 to 2 has one link, 301-&gt;204; neither child has a cache row.
/// Edge 1 to 3 is a gap junction (non-directional) drawn both ways: 106-&gt;302 from cell 1, then 303-&gt;107 from
/// cell 3, so its link sources lie on both cells. Edge 1 to 1 is a ribbon loop, 101-&gt;103.
/// </remarks>
internal sealed class FakeNetworkODataServer : IAsyncDisposable
{
    public const long RibbonTypeId = 5;
    public const long GapJunctionTypeId = 6;

    private static readonly string[] Cells =
    [
        """{"ID":1,"TypeID":1,"ParentID":null,"Label":"BC"}""",
        """{"ID":2,"TypeID":1,"ParentID":null,"Label":"GC"}""",
        """{"ID":3,"TypeID":1,"ParentID":null,"Label":"AC"}""",
    ];

    private static readonly string[] Children =
    [.. new (long Id, long Parent)[] { (101, 1), (102, 1), (103, 1), (105, 1), (201, 2), (202, 2), (203, 2), (204, 2), (301, 3) }
        .Select(c => $$"""{"ID":{{c.Id}},"TypeID":{{RibbonTypeId}},"ParentID":{{c.Parent}},"Label":null}"""),
     .. new (long Id, long Parent)[] { (106, 1), (107, 1), (302, 3), (303, 3) }
        .Select(c => $$"""{"ID":{{c.Id}},"TypeID":{{GapJunctionTypeId}},"ParentID":{{c.Parent}},"Label":null}""")];

    private static readonly string[] Links =
    [.. new (long Source, long Target)[] { (101, 201), (101, 202), (102, 201), (301, 103), (203, 105), (204, 105), (301, 204), (101, 103) }
        .Select(l => $$"""{"SourceID":{{l.Source}},"TargetID":{{l.Target}},"Bidirectional":false}"""),
     .. new (long Source, long Target)[] { (106, 302), (303, 107) }
        .Select(l => $$"""{"SourceID":{{l.Source}},"TargetID":{{l.Target}},"Bidirectional":true}""")];

    private static readonly string[] CellCaches =
    [
        Cache(1, 100.5, 1000.25, 2, 1, 9),
        Cache(2, 200, 2000, 2, 2, 8),
    ];

    private static readonly string[] ChildCaches =
    [
        Cache(101, 10, 0, 2, 5, 7),
        Cache(102, 20, 0, 2, 3, 4),
        Cache(103, 4, 0, 2, 6, 6),
        Cache(105, 3, 0, 2, 2, 2),
        Cache(201, 1, 0, 2, 5, 7),
        Cache(202, 2, 0, 2, 3, 3),
        Cache(203, 7, 0, 2, 4, 4),
        Cache(106, 1, 0, 2, 11, 11),
        Cache(107, 2, 0, 2, 14, 14),
        Cache(302, 10, 0, 2, 11, 11),
        Cache(303, 20, 0, 2, 14, 14),
    ];

    private readonly WebApplication _app;
    private int _spatialRequests;

    /// <summary>Most rows per NetworkEdgeSpatialData answer; a longer answer ends with an @odata.nextLink.</summary>
    public int EdgeSpatialPageSize { get; set; } = int.MaxValue;

    /// <summary>Delay before each NetworkEdgeSpatialData answer; <see cref="Timeout.InfiniteTimeSpan"/> never answers.</summary>
    public TimeSpan EdgeSpatialDelay { get; set; } = TimeSpan.Zero;

    /// <summary>First-page requests to NetworkSpatialData and NetworkEdgeSpatialData (nextLinks not counted).</summary>
    public int SpatialRequests => Volatile.Read(ref _spatialRequests);

    /// <summary>The $select of the last spatial request.</summary>
    public string? LastSpatialSelect { get; private set; }

    /// <summary>The service root to hand to the OData client.</summary>
    public Uri ServiceRoot { get; private set; } = null!;

    private FakeNetworkODataServer(WebApplication app) => _app = app;

    private static string Cache(long id, double area, double volume, int maxDimension, double minZ, double maxZ) =>
        string.Create(System.Globalization.CultureInfo.InvariantCulture,
            $$"""{"ID":{{id}},"Area":{{area}},"Volume":{{volume}},"MaxDimension":{{maxDimension}},"MinZ":{{minZ}},"MaxZ":{{maxZ}}}""");

    /// <summary>Starts a server on a free loopback port.</summary>
    public static async Task<FakeNetworkODataServer> StartAsync()
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        FakeNetworkODataServer server = new(app);
        app.MapGet("/OData/{**path}", server.AnswerAsync);
        await app.StartAsync();
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server.ServiceRoot = new Uri(address + "/OData/");
        return server;
    }

    private async Task AnswerAsync(HttpContext ctx, string path)
    {
        string function = path.Split('(')[0];
        bool firstPage = !ctx.Request.Query.ContainsKey("$skiptoken");
        if (function is "NetworkSpatialData" or "NetworkEdgeSpatialData")
        {
            LastSpatialSelect = ctx.Request.Query["$select"].ToString();
            if (firstPage)
                Interlocked.Increment(ref _spatialRequests);
        }

        try
        {
            if (function == "NetworkEdgeSpatialData" && EdgeSpatialDelay != TimeSpan.Zero)
                await Task.Delay(EdgeSpatialDelay, ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            return; // The client gave up; nothing to answer.
        }

        (string set, string[] rows, int pageSize) = function switch
        {
            "StructureTypes" => ("StructureTypes", ["""{"ID":1,"Name":"Cell","Code":"C"}""", $$"""{"ID":{{RibbonTypeId}},"Name":"Ribbon Synapse","Code":"R"}""", $$"""{"ID":{{GapJunctionTypeId}},"Name":"Gap Junction","Code":"G"}"""], int.MaxValue),
            "Network" => ("Structures", Cells, int.MaxValue),
            "NetworkChildStructures" => ("Structures", Children, int.MaxValue),
            "NetworkLinks" => ("StructureLinks", Links, int.MaxValue),
            "NetworkSpatialData" => ("StructureSpatialCaches", CellCaches, int.MaxValue),
            "NetworkEdgeSpatialData" => ("StructureSpatialCaches", ChildCaches, EdgeSpatialPageSize),
            _ => (null!, null!, 0),
        };
        if (set is null)
        {
            ctx.Response.StatusCode = StatusCodes.Status404NotFound;
            return;
        }

        int skip = int.TryParse(ctx.Request.Query["$skiptoken"], out int token) ? token : 0;
        string? nextLink = null;
        if (rows.Length - skip > pageSize)
        {
            string query = string.Join("&", ctx.Request.Query.Where(q => q.Key != "$skiptoken").Select(q => $"{q.Key}={Uri.EscapeDataString(q.Value.ToString())}"));
            nextLink = $"{ServiceRoot}{path}?{query}{(query.Length > 0 ? "&" : "")}$skiptoken={skip + pageSize}";
        }

        ctx.Response.ContentType = "application/json;odata.metadata=minimal";
        ctx.Response.Headers["OData-Version"] = "4.0";
        string context = JsonSerializer.Serialize(ServiceRoot + "$metadata#" + set);
        string next = nextLink is null ? "" : $",\"@odata.nextLink\":{JsonSerializer.Serialize(nextLink)}";
        await ctx.Response.WriteAsync($$"""{"@odata.context":{{context}},"value":[{{string.Join(",", rows.Skip(skip).Take(pageSize))}}]{{next}}}""");
    }

    public async ValueTask DisposeAsync()
    {
        // Requests a cancelled client abandoned never end on their own; stop without waiting for them.
        using CancellationTokenSource quick = new(TimeSpan.FromSeconds(1));
        await _app.StopAsync(quick.Token);
        await _app.DisposeAsync();
    }
}
