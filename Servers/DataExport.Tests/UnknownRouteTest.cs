using Microsoft.AspNetCore.Mvc.Testing;
using System.Net;

namespace DataExport.Tests;

/// <summary>
/// Pins that an unknown path shows the instruction page with status 404, while "/" and real routes keep their status,
/// also when the app is hosted under a PathBase (IIS /RC1/Export/).
/// </summary>
[TestClass]
public class UnknownRouteTest
{
    private static WebApplicationFactory<Program> CreateFactory()
    {
        return new WebApplicationFactory<Program>().WithWebHostBuilder(builder =>
        {
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["AppSettings:ODataURL"] = "http://127.0.0.1:1/OData",
                ["Corrections:ServiceUrl"] = "",
                ["Corrections:RootDirectory"] = "",
            }));
        });
    }

    /// <summary>A mistyped route answers 404 and still carries the instruction page.</summary>
    [TestMethod]
    public async Task UnknownRoute_Is404WithInstructionPage()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/Network/csv");
        string body = await response.Content.ReadAsStringAsync();

        Assert.AreEqual(HttpStatusCode.NotFound, response.StatusCode);
        Assert.AreEqual("text/html", response.Content.Headers.ContentType?.MediaType);
        StringAssert.Contains(body.ToLowerInvariant(), "<html");
    }

    /// <summary>The root still answers 200 with the page.</summary>
    [TestMethod]
    public async Task Root_Is200WithInstructionPage()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
        StringAssert.Contains((await response.Content.ReadAsStringAsync()).ToLowerInvariant(), "<html");
    }

    /// <summary>A static file is served as before.</summary>
    [TestMethod]
    public async Task StaticFile_Is200()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/Site.css");

        Assert.AreEqual(HttpStatusCode.OK, response.StatusCode);
    }

    /// <summary>A real controller route is not swallowed by the fallback: a bad id list is 4xx from the controller, not the page.</summary>
    [TestMethod]
    public async Task KnownRoute_IsNotTheFallback()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        using HttpClient client = factory.CreateClient();

        HttpResponseMessage response = await client.GetAsync("/Network/dot");
        string body = await response.Content.ReadAsStringAsync();

        Assert.IsFalse(body.Contains("<html", StringComparison.OrdinalIgnoreCase), "controller route answered the instruction page");
    }

    /// <summary>Under a PathBase (IIS /RC1/Export/) the app root is "/" and an unknown path is still 404.</summary>
    [TestMethod]
    public async Task UnderPathBase_RootIs200AndUnknownIs404()
    {
        using WebApplicationFactory<Program> factory = CreateFactory();
        factory.Server.BaseAddress = new Uri("http://localhost/RC1/Export/");
        using HttpClient client = factory.CreateClient();

        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("")).StatusCode);
        Assert.AreEqual(HttpStatusCode.NotFound, (await client.GetAsync("Network/csv")).StatusCode);
        Assert.AreEqual(HttpStatusCode.OK, (await client.GetAsync("Site.css")).StatusCode);
    }
}
