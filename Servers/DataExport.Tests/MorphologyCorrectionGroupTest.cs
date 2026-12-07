using AnnotationVizLib;
using DataExport.Controllers;
using Microsoft.Extensions.Logging;

namespace DataExport.Tests;

/// <summary>
/// A correction set belongs to one StosGroup. Before 2026-12-06 a blank Corrections:StosGroup took the volume's first
/// set by name (grid16 on RC1), whose correction does not belong to the default transform the positions are cached
/// under. A blank group must now leave positions uncorrected, say so in the log, and not contact the service.
/// </summary>
[TestClass]
public class MorphologyCorrectionGroupTest
{
    [TestMethod]
    public async Task BlankStosGroup_AppliesNoCorrection_AndLogsWhy()
    {
        string publishedDir = Directory.CreateTempSubdirectory("dataexport-corrections-").FullName;
        try
        {
            CapturingLogger log = new();
            IConfiguration config = new ConfigurationBuilder()
                .AddInMemoryCollection(new Dictionary<string, string?>
                {
                    ["AppSettings:ODataURL"] = "https://127.0.0.1:1/RC1/OData/",
                    ["Corrections:ServiceUrl"] = "https://127.0.0.1:1/",
                    ["Corrections:RootDirectory"] = publishedDir,
                    ["Corrections:StosGroup"] = "  ",
                })
                .Build();
            Mock<IWebHostEnvironment> env = new();
            env.Setup(e => e.ContentRootPath).Returns(AppContext.BaseDirectory);
            MorphologyController controller = new(env.Object, config, log, new MorphologyExportCache());

            NeighborResidualField? field = await controller.GetOrLoadResidualFieldAsync(CancellationToken.None);

            Assert.IsNull(field, "a blank StosGroup must not produce a correction");
            Assert.AreEqual(1, log.Messages.Count, "only the uncorrected warning: " + string.Join(" | ", log.Messages));
            Assert.AreEqual(LogLevel.Warning, log.Messages[0].Level);
            StringAssert.Contains(log.Messages[0].Text, "Corrections:StosGroup");
        }
        finally
        {
            Directory.Delete(publishedDir, recursive: true);
        }
    }

    private sealed class CapturingLogger : ILogger<MorphologyController>
    {
        public List<(LogLevel Level, string Text)> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Messages.Add((logLevel, formatter(state, exception)));
    }
}
