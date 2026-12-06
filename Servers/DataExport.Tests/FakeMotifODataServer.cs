using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DataExport.Tests;

/// <summary>
/// A local OData endpoint that serves the three entity sets a motif export reads (StructureTypes,
/// StructureLinks, Structures) and records how the Structures set is queried: how many requests, and how
/// many were in flight at once.
/// </summary>
/// <remarks>
/// The volume has <paramref name="linkCount"/> ribbon links, each from a child of one of ten "BC" cells to a
/// child of one of ten "GC" cells, so every correct export holds exactly the nodes BC and GC and one BC to GC
/// edge with <paramref name="linkCount"/> connections. Structures answers any $filter by returning every
/// structure whose ID appears in it, so it serves "ID eq n" and "ID in (...)" alike.
/// </remarks>
internal sealed class FakeMotifODataServer : IAsyncDisposable
{
    public const long RibbonTypeId = 5;
    private const int CellsPerLabel = 10;
    private const long FirstChildId = 1000;

    private readonly WebApplication _app;
    private readonly Dictionary<long, string> _structureJson = [];
    private readonly int _linkCount;
    private int _inFlight;
    private int _maxInFlight;
    private int _structureRequests;

    /// <summary>Delay before each Structures answer; <see cref="Timeout.InfiniteTimeSpan"/> never answers.</summary>
    public TimeSpan StructuresDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Delay before each Structures answer to a nextLink; <see cref="Timeout.InfiniteTimeSpan"/> never answers.</summary>
    public TimeSpan StructuresNextPageDelay { get; set; } = TimeSpan.Zero;

    /// <summary>Most structures per Structures answer; a longer answer ends with an @odata.nextLink.</summary>
    public int StructuresPageSize { get; set; } = int.MaxValue;

    /// <summary>Most links per StructureLinks answer; a longer answer ends with an @odata.nextLink (16,384 on RC1).</summary>
    public int StructureLinksPageSize { get; set; } = int.MaxValue;

    /// <summary>Delay before each StructureLinks answer to a nextLink; <see cref="Timeout.InfiniteTimeSpan"/> never answers.</summary>
    public TimeSpan StructureLinksNextPageDelay { get; set; } = TimeSpan.Zero;

    /// <summary>
    /// Most types per StructureTypes answer; a longer answer ends with an @odata.nextLink. The ribbon type is the
    /// last of two types, so a page size of 1 puts it on the second page.
    /// </summary>
    public int StructureTypesPageSize { get; set; } = int.MaxValue;

    /// <summary>The service root to hand to the OData client.</summary>
    public Uri ServiceRoot { get; private set; } = null!;

    public int StructureRequests => Volatile.Read(ref _structureRequests);
    public int MaxStructureRequestsInFlight => Volatile.Read(ref _maxInFlight);

    private FakeMotifODataServer(WebApplication app, int linkCount)
    {
        _app = app;
        _linkCount = linkCount;
        for (long parent = 1; parent <= 2 * CellsPerLabel; parent++)
            _structureJson[parent] = $$"""{"ID":{{parent}},"TypeID":1,"ParentID":null,"Label":"{{(parent <= CellsPerLabel ? "BC" : "GC")}} {{parent}}"}""";
        for (int k = 0; k < linkCount; k++)
        {
            AddChild(SourceId(k), 1 + k % CellsPerLabel);
            AddChild(TargetId(k), 1 + CellsPerLabel + k % CellsPerLabel);
        }
    }

    private static long SourceId(int k) => FirstChildId + 2L * k;
    private static long TargetId(int k) => FirstChildId + 2L * k + 1;

    private void AddChild(long id, long parent) =>
        _structureJson[id] = $$"""{"ID":{{id}},"TypeID":{{RibbonTypeId}},"ParentID":{{parent}},"Label":null}""";

    /// <summary>Starts a server on a free loopback port.</summary>
    public static async Task<FakeMotifODataServer> StartAsync(int linkCount)
    {
        WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        WebApplication app = builder.Build();
        FakeMotifODataServer server = new(app, linkCount);
        app.MapGet("/OData/StructureTypes", ctx => server.WritePagedSetAsync(ctx, "StructureTypes", server.StructureTypesPageSize,
            TimeSpan.Zero,
            ["""{"ID":1,"Name":"Cell","Code":"C"}""", $$"""{"ID":{{RibbonTypeId}},"Name":"Ribbon Synapse","Code":"R"}"""]));
        app.MapGet("/OData/StructureLinks", ctx => server.WritePagedSetAsync(ctx, "StructureLinks", server.StructureLinksPageSize,
            server.StructureLinksNextPageDelay,
            [.. Enumerable.Range(0, server._linkCount).Select(k => $$"""{"SourceID":{{SourceId(k)}},"TargetID":{{TargetId(k)}},"Bidirectional":false}""")]));
        app.MapGet("/OData/Structures", server.WriteStructuresAsync);
        await app.StartAsync();
        string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
        server.ServiceRoot = new Uri(address + "/OData/");
        return server;
    }

    private async Task WriteStructuresAsync(HttpContext ctx)
    {
        Interlocked.Increment(ref _structureRequests);
        int now = Interlocked.Increment(ref _inFlight);
        int seen;
        while (now > (seen = Volatile.Read(ref _maxInFlight)) && Interlocked.CompareExchange(ref _maxInFlight, now, seen) != seen) { }
        try
        {
            if (StructuresDelay != TimeSpan.Zero)
                await Task.Delay(StructuresDelay, ctx.RequestAborted);
            if (StructuresNextPageDelay != TimeSpan.Zero && ctx.Request.Query.ContainsKey("$skiptoken"))
                await Task.Delay(StructuresNextPageDelay, ctx.RequestAborted);
            string filter = ctx.Request.Query["$filter"].ToString();
            List<string> found = [.. Regex.Matches(filter, @"\d+").Select(m => long.Parse(m.Value)).Distinct()
                .Where(_structureJson.ContainsKey).Select(id => _structureJson[id])];
            int skip = int.TryParse(ctx.Request.Query["$skiptoken"], out int token) ? token : 0;
            string? nextLink = found.Count - skip > StructuresPageSize
                ? $"{ServiceRoot}Structures?$filter={Uri.EscapeDataString(filter)}&$skiptoken={skip + StructuresPageSize}"
                : null;
            await WriteSetAsync(ctx, "Structures", found.Skip(skip).Take(StructuresPageSize), nextLink);
        }
        catch (OperationCanceledException)
        {
            // The client gave up; nothing to answer.
        }
        finally
        {
            Interlocked.Decrement(ref _inFlight);
        }
    }

    /// <summary>
    /// Answers one page of an unfiltered entity set, <paramref name="pageSize"/> entities from the $skiptoken on,
    /// with an @odata.nextLink while more remain; a request for a later page waits <paramref name="nextPageDelay"/>.
    /// </summary>
    private async Task WritePagedSetAsync(HttpContext ctx, string set, int pageSize, TimeSpan nextPageDelay, List<string> entities)
    {
        int skip = int.TryParse(ctx.Request.Query["$skiptoken"], out int token) ? token : 0;
        try
        {
            if (skip > 0 && nextPageDelay != TimeSpan.Zero)
                await Task.Delay(nextPageDelay, ctx.RequestAborted);
        }
        catch (OperationCanceledException)
        {
            return; // The client gave up; nothing to answer.
        }
        string? nextLink = entities.Count - skip > pageSize ? $"{ServiceRoot}{set}?$skiptoken={skip + pageSize}" : null;
        await WriteSetAsync(ctx, set, entities.Skip(skip).Take(pageSize), nextLink);
    }

    private async Task WriteSetAsync(HttpContext ctx, string set, IEnumerable<string> entities, string? nextLink = null)
    {
        ctx.Response.ContentType = "application/json;odata.metadata=minimal";
        ctx.Response.Headers["OData-Version"] = "4.0";
        string context = JsonSerializer.Serialize(ServiceRoot + "$metadata#" + set);
        string next = nextLink is null ? "" : $",\"@odata.nextLink\":{JsonSerializer.Serialize(nextLink)}";
        await ctx.Response.WriteAsync($$"""{"@odata.context":{{context}},"value":[{{string.Join(",", entities)}}]{{next}}}""");
    }

    public async ValueTask DisposeAsync()
    {
        // Requests a cancelled client abandoned never end on their own; stop without waiting for them.
        using CancellationTokenSource quick = new(TimeSpan.FromSeconds(1));
        await _app.StopAsync(quick.Token);
        await _app.DisposeAsync();
    }
}
