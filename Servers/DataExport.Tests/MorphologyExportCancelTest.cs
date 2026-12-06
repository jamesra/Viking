using DataExport.Controllers;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace DataExport.Tests;

/// <summary>
/// A morphology export loads each requested structure with its own OData query. When the caller disconnects, the
/// queries not yet sent must not be sent: before 2026-12-06 the controller passed no token, so an abandoned export of
/// many cells ran every query to the end.
/// </summary>
[TestClass]
public class MorphologyExportCancelTest
{
    private const int StructureCount = 20;
    private static readonly TimeSpan AnswerDelay = TimeSpan.FromMilliseconds(200);

    [TestMethod]
    public async Task GetJSON_StopsSendingStructureQueriesWhenTheCallerDisconnects()
    {
        using CancellationTokenSource disconnect = new();
        // The caller leaves as soon as the first structure query reaches the server.
        await using SlowEmptyODataServer server = await SlowEmptyODataServer.StartAsync(AnswerDelay, disconnect.Cancel);
        MorphologyController controller = await CreateControllerAsync(server.ServiceRoot);
        controller.HttpContext.RequestAborted = disconnect.Token;
        controller.HttpContext.Request.QueryString = new QueryString("?ids=" + string.Join(",", Enumerable.Range(1, StructureCount)));

        Exception? thrown = null;
        try
        {
            await controller.GetJSON();
        }
        catch (Exception ex)
        {
            thrown = ex;
        }

        Assert.IsInstanceOfType<OperationCanceledException>(thrown, $"the export did not stop on disconnect: {thrown}");
        Assert.IsTrue(server.Requests < StructureCount,
            $"{server.Requests} of {StructureCount} structure queries were sent after the caller left");
    }

    private static async Task<MorphologyController> CreateControllerAsync(Uri odata)
    {
        MorphologyExportCache cache = new();
        await cache.GetOrLoadScaleAsync(() => Task.FromResult(new UnitsAndScale.Scale(
            new UnitsAndScale.AxisUnits(2.18, "nm"), new UnitsAndScale.AxisUnits(2.18, "nm"), new UnitsAndScale.AxisUnits(90, "nm"))));
        Mock<IWebHostEnvironment> env = new();
        env.Setup(e => e.ContentRootPath).Returns(AppContext.BaseDirectory);
        IConfiguration config = new ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppSettings:ODataURL"] = odata.ToString(),
                ["Corrections:ServiceUrl"] = "",
                ["Corrections:RootDirectory"] = "",
            })
            .Build();
        return new MorphologyController(env.Object, config, NullLogger<MorphologyController>.Instance, cache)
        {
            ControllerContext = new ControllerContext { HttpContext = new DefaultHttpContext() }
        };
    }

    /// <summary>A local OData endpoint that answers every query with no rows after a delay, counting the queries.</summary>
    private sealed class SlowEmptyODataServer : IAsyncDisposable
    {
        private readonly WebApplication _app;
        private int _requests;

        private SlowEmptyODataServer(WebApplication app) => _app = app;

        public int Requests => Volatile.Read(ref _requests);

        public Uri ServiceRoot { get; private set; } = null!;

        /// <param name="delay">How long each query waits before its empty answer.</param>
        /// <param name="onFirstRequest">Called when the first query arrives, before it is answered.</param>
        public static async Task<SlowEmptyODataServer> StartAsync(TimeSpan delay, Action onFirstRequest)
        {
            WebApplicationBuilder builder = WebApplication.CreateSlimBuilder();
            builder.WebHost.UseUrls("http://127.0.0.1:0");
            builder.Logging.ClearProviders();
            WebApplication app = builder.Build();
            SlowEmptyODataServer server = new(app);
            app.MapGet("/OData/{**path}", async (HttpContext ctx, string path) =>
            {
                if (Interlocked.Increment(ref server._requests) == 1)
                    onFirstRequest();
                await Task.Delay(delay);
                ctx.Response.ContentType = "application/json;odata.metadata=minimal";
                ctx.Response.Headers["OData-Version"] = "4.0";
                string set = path.Split('(', '?')[0];
                await ctx.Response.WriteAsync($$"""{"@odata.context":"{{server.ServiceRoot}}$metadata#{{set}}","value":[]}""");
            });
            await app.StartAsync();
            string address = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.First();
            server.ServiceRoot = new Uri(address + "/OData/");
            return server;
        }

        public async ValueTask DisposeAsync()
        {
            using CancellationTokenSource quick = new(TimeSpan.FromSeconds(1));
            await _app.StopAsync(quick.Token);
            await _app.DisposeAsync();
        }
    }
}
