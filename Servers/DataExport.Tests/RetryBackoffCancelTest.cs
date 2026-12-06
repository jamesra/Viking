using System.Diagnostics;
using AnnotationVizLib.OData;

namespace DataExport.Tests;

/// <summary>
/// The OData retry backoff (0.5 to 8 s) must stop as soon as the caller disconnects; before 2026-12-06 it was a
/// Thread.Sleep that ignored the token.
/// </summary>
[TestClass]
public class RetryBackoffCancelTest
{
    [TestMethod]
    public void WaitForRetry_ReturnsAtOnceWhenAlreadyCancelled()
    {
        using CancellationTokenSource cts = new();
        cts.Cancel();
        Stopwatch watch = Stopwatch.StartNew();

        Assert.ThrowsException<OperationCanceledException>(() => ODataMorphologyFactory.WaitForRetry(60_000, cts.Token));

        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(10), $"waited {watch.Elapsed}");
    }

    [TestMethod]
    public void WaitForRetry_WakesWhenCancelledDuringTheWait()
    {
        using CancellationTokenSource cts = new();
        cts.CancelAfter(100);
        Stopwatch watch = Stopwatch.StartNew();

        Assert.ThrowsException<OperationCanceledException>(() => ODataMorphologyFactory.WaitForRetry(60_000, cts.Token));

        Assert.IsTrue(watch.Elapsed < TimeSpan.FromSeconds(10), $"waited {watch.Elapsed}");
    }

    [TestMethod]
    public void WaitForRetry_WaitsTheFullDelayWhenNotCancelled()
    {
        Stopwatch watch = Stopwatch.StartNew();

        ODataMorphologyFactory.WaitForRetry(150, CancellationToken.None);

        Assert.IsTrue(watch.Elapsed >= TimeSpan.FromMilliseconds(100), $"waited only {watch.Elapsed}");
    }
}
