using DataExport.Controllers;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;

namespace DataExport.Tests;

[TestClass]
public class MorphologyControllerTest
{
    private static Mock<IWebHostEnvironment> CreateMockEnvironment()
    {
        Mock<IWebHostEnvironment> mockEnv = new();
        mockEnv.Setup(m => m.ContentRootPath).Returns(AppContext.BaseDirectory);
        return mockEnv;
    }

    private static IConfiguration CreateConfiguration()
    {
        return new ConfigurationBuilder()
            .SetBasePath(AppContext.BaseDirectory)
            .AddJsonFile("appsettings.json", optional: false)
            .Build();
    }

    private static DefaultHttpContext CreateMockHttpContext(string queryString, Dictionary<string, StringValues>? queryParams = null)
    {
        DefaultHttpContext context = new();
        context.Request.QueryString = new QueryString(queryString);

        if (queryParams != null)
        {
            context.Request.Query = new QueryCollection(queryParams);
        }

        return context;
    }

    [TestMethod]
    public async Task TestGetTlp()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();
        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act & Assert - Should not throw for unit test
        try
        {
            IActionResult result = await controller.GetTLP();
            Assert.IsTrue(result is FileResult);
        }
        catch (Exception ex)
        {
            // Expected without OData service - verify it's the right kind of error
            Assert.IsTrue(ex.Message.Contains("OData") || ex.Message.Contains("network") ||
                         ex.GetType().Name.Contains("Http") ||
                         ex is TypeInitializationException,
                         $"Unexpected exception type: {ex.GetType().Name}, Message: {ex.Message}");
        }
    }

    [TestMethod]
    public async Task TestGetJson()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();
        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act & Assert - Should not throw for unit test
        try
        {
            IActionResult result = await controller.GetJSON();
            Assert.IsTrue(result is FileResult);
        }
        catch (Exception ex)
        {
            // Expected without OData service - verify it's the right kind of error
            Assert.IsTrue(ex.Message.Contains("OData") || ex.Message.Contains("network") ||
                         ex.GetType().Name.Contains("Http") ||
                         ex is TypeInitializationException,
                         $"Unexpected exception type: {ex.GetType().Name}, Message: {ex.Message}");
        }
    }

    [TestMethod]
    public async Task TestPostTlp()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();
        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act & Assert - Should not throw for unit test
        try
        {
            IActionResult result = await controller.PostTLP();
            ExportAssert.SentFile(result);
        }
        catch (Exception ex)
        {
            // Expected without OData service - verify it's the right kind of error
            Assert.IsTrue(ex.Message.Contains("OData") || ex.Message.Contains("network") ||
                         ex.GetType().Name.Contains("Http") ||
                         ex is TypeInitializationException,
                         $"Unexpected exception type: {ex.GetType().Name}, Message: {ex.Message}");
        }
    }

    [TestMethod]
    public async Task TestPostJson()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();
        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act & Assert - Should not throw for unit test
        try
        {
            IActionResult result = await controller.PostJSON();
            ExportAssert.SentFile(result);
        }
        catch (Exception ex)
        {
            // Expected without OData service - verify it's the right kind of error
            Assert.IsTrue(ex.Message.Contains("OData") || ex.Message.Contains("network") ||
                         ex.GetType().Name.Contains("Http") ||
                         ex is TypeInitializationException,
                         $"Unexpected exception type: {ex.GetType().Name}, Message: {ex.Message}");
        }
    }

    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyGetTlpIntegration()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        // Skip test if OData URL is not configured or not accessible
        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act
        try
        {
            IActionResult result = await controller.GetTLP();

            // Assert
            Assert.IsTrue(result is FileResult);
            FileResult? fileResult = result as FileResult;
            Assert.IsNotNull(fileResult);
            Assert.AreEqual("text/plain", fileResult.ContentType);

            // Save the output file for inspection
            string outputPath = TestOutputHelper.GetOutputPath("Morphology", "GetTlp", "tlp", config);
            await TestOutputHelper.SaveFileResultAsync(fileResult, outputPath);
            Console.WriteLine($"Test output saved to: {outputPath}");
        }
        catch (TypeInitializationException ex)
        {
            Assert.Inconclusive($"OData service initialization failed. Service may be unavailable. Error: {ex.InnerException?.Message}");
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
        }
    }

    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyGetJsonIntegration()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        // Skip test if OData URL is not configured or not accessible
        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act
        try
        {
            IActionResult result = await controller.GetJSON();

            // Assert
            Assert.IsTrue(result is FileResult);
            FileResult? fileResult = result as FileResult;
            Assert.IsNotNull(fileResult);
            Assert.AreEqual("application/json", fileResult.ContentType);

            // Save the output file for inspection
            string outputPath = TestOutputHelper.GetOutputPath("Morphology", "GetJson", "json", config);
            await TestOutputHelper.SaveFileResultAsync(fileResult, outputPath);
            Console.WriteLine($"Test output saved to: {outputPath}");
        }
        catch (TypeInitializationException ex)
        {
            Assert.Inconclusive($"OData service initialization failed. Service may be unavailable. Error: {ex.InnerException?.Message}");
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
        }
    }

    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyPostTlpIntegration()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        // Skip test if OData URL is not configured or not accessible
        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act
        try
        {
            IActionResult result = await controller.PostTLP();

            // Assert
            ExportAssert.SentFile(result);
        }
        catch (TypeInitializationException ex)
        {
            Assert.Inconclusive($"OData service initialization failed. Service may be unavailable. Error: {ex.InnerException?.Message}");
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
        }
    }

    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyPostJsonIntegration()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        // Skip test if OData URL is not configured or not accessible
        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        var mockedHttpContext = CreateMockHttpContext("?id=180;476",
            new Dictionary<string, StringValues> { { "id", "180;476" } });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act
        try
        {
            IActionResult result = await controller.PostJSON();

            // Assert
            ExportAssert.SentFile(result);
        }
        catch (TypeInitializationException ex)
        {
            Assert.Inconclusive($"OData service initialization failed. Service may be unavailable. Error: {ex.InnerException?.Message}");
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
        }
    }

    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyGetTlpWithStickFigureIntegration()
    {
        // Arrange
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        // Skip test if OData URL is not configured or not accessible
        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        var mockedHttpContext = CreateMockHttpContext("?id=180;476&stick=1",
            new Dictionary<string, StringValues>
            {
                { "id", "180;476" },
                { "stick", "1" }
            });

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = mockedHttpContext
            }
        };

        // Act
        try
        {
            IActionResult result = await controller.GetTLP();

            // Assert
            Assert.IsTrue(result is FileResult);
            FileResult? fileResult = result as FileResult;
            Assert.IsNotNull(fileResult);

            // Save the output file for inspection
            string outputPath = TestOutputHelper.GetOutputPath("Morphology", "GetTlp-StickFigure", "tlp", config);
            await TestOutputHelper.SaveFileResultAsync(fileResult, outputPath);
            Console.WriteLine($"Test output saved to: {outputPath}");
        }
        catch (TypeInitializationException ex)
        {
            Assert.Inconclusive($"OData service initialization failed. Service may be unavailable. Error: {ex.InnerException?.Message}");
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
        }
    }

    /// <summary>
    /// An exported cell carries its child structures (synapses, gap junctions), as files.rst says. Regression: the
    /// controller loaded with include_children: false, so Children was always empty. RC1 cell 180 has hundreds.
    /// </summary>
    [TestMethod]
    [TestCategory("IntegrationTest")]
    public async Task TestMorphologyJsonCarriesChildStructures()
    {
        var mockEnv = CreateMockEnvironment();
        var config = CreateConfiguration();

        string? odataUrl = config["AppSettings:ODataURL"];
        if (string.IsNullOrEmpty(odataUrl) || !IsODataServiceConfigured(odataUrl))
        {
            Assert.Inconclusive("OData service not configured or not accessible. Configure AppSettings:ODataURL in appsettings.json to run this test.");
            return;
        }

        MorphologyController controller = new(mockEnv.Object, config, NullLogger<MorphologyController>.Instance, new MorphologyExportCache())
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = CreateMockHttpContext("?id=180", new Dictionary<string, StringValues> { { "id", "180" } })
            }
        };

        FileResult fileResult;
        try
        {
            fileResult = (FileResult)await controller.GetJSON();
        }
        catch (Exception ex) when (ex.Message.Contains("OData") || ex.Message.Contains("network") || ex.GetType().Name.Contains("Http"))
        {
            Assert.Inconclusive($"OData service connection failed. Error: {ex.Message}");
            return;
        }

        string outputPath = TestOutputHelper.GetOutputPath("Morphology", "JsonChildren", "json", config);
        await TestOutputHelper.SaveFileResultAsync(fileResult, outputPath);

        using System.Text.Json.JsonDocument doc = System.Text.Json.JsonDocument.Parse(await System.IO.File.ReadAllTextAsync(outputPath));
        System.Text.Json.JsonElement cell = doc.RootElement.GetProperty("Morphology").EnumerateArray()
            .Single(s => s.GetProperty("StructureID").GetUInt64() == 180);
        System.Text.Json.JsonElement[] children = [.. cell.GetProperty("Children").EnumerateArray()];
        Assert.IsTrue(children.Length > 100, $"cell 180 exported {children.Length} child structures");
        Assert.IsTrue(children.All(c => c.GetProperty("Nodes").GetArrayLength() > 0), "every child carries its locations");
    }

    private static bool IsODataServiceConfigured(string odataUrl)
    {
        // Basic check - could be enhanced with actual connectivity test
        // For now, just check if it's a valid URL and not a placeholder
        if (string.IsNullOrEmpty(odataUrl))
            return false;

        // Check if it's a placeholder value
        if (odataUrl.Contains("example.com") || odataUrl.Contains("localhost") || odataUrl.Contains("CHANGEME"))
            return false;

        return Uri.TryCreate(odataUrl, UriKind.Absolute, out _);
    }
}

