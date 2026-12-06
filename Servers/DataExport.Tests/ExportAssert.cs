namespace DataExport.Tests;

/// <summary>Assertions on what an export action returns.</summary>
internal static class ExportAssert
{
    /// <summary>
    /// The action sent the export itself (<see cref="DataExport.Controllers.ExportFile.Send"/>): a file stream with a
    /// download name and some content. Exports used to redirect to a file under /Output/; they no longer do.
    /// </summary>
    public static void SentFile(IActionResult result)
    {
        FileStreamResult? file = result as FileStreamResult;
        Assert.IsNotNull(file, $"Expected a FileStreamResult, got {result?.GetType().Name ?? "null"}");
        Assert.IsFalse(string.IsNullOrEmpty(file.FileDownloadName), "The export has no download name");
        Assert.IsTrue(file.FileStream.Length > 0, $"The export {file.FileDownloadName} is empty");
    }
}
