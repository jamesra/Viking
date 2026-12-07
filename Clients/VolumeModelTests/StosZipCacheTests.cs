using System;
using System.IO;
using System.IO.Compression;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// The stos zip cache decides by content, not by zip entry times (Nornir: General via the Dispatcher, 2026-12-06): a
    /// restored registration is older than the cached rebuild, and zip times have no zone.
    /// </summary>
    [TestClass]
    public class StosZipCacheTests
    {
        private string folder = string.Empty;

        [TestInitialize]
        public void Init()
        {
            folder = Path.Combine(Path.GetTempPath(), "StosZipCacheTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }

        private static ZipArchiveEntry Entry(string text, DateTimeOffset time, out ZipArchive archive)
        {
            var memory = new MemoryStream();
            using (var write = new ZipArchive(memory, ZipArchiveMode.Create, leaveOpen: true))
            {
                ZipArchiveEntry e = write.CreateEntry("0003-0002_grid_16.stos");
                e.LastWriteTime = time;
                using var s = e.Open();
                byte[] bytes = Encoding.ASCII.GetBytes(text);
                s.Write(bytes, 0, bytes.Length);
            }

            memory.Position = 0;
            archive = new ZipArchive(memory, ZipArchiveMode.Read);
            return archive.GetEntry("0003-0002_grid_16.stos")!;
        }

        [TestMethod]
        public void RestoredOlderRegistrationReplacesTheCachedRebuild()
        {
            string path = Path.Combine(folder, "0003-0002_grid_16.stos");
            File.WriteAllText(path, "rebuilt registration");
            File.SetLastWriteTimeUtc(path, DateTime.UtcNow);

            ZipArchiveEntry restored = Entry("restored older one!!", DateTimeOffset.UtcNow.AddDays(-30), out ZipArchive archive);
            using (archive)
                Assert.IsTrue(Volume.UpdateCachedStosEntry(restored, path));

            Assert.AreEqual("restored older one!!", File.ReadAllText(path));
        }

        [TestMethod]
        public void UnchangedContentIsNotRewrittenWhateverTheEntryTime()
        {
            string path = Path.Combine(folder, "0003-0002_grid_16.stos");
            File.WriteAllText(path, "same registration");
            DateTime cachedTime = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            File.SetLastWriteTimeUtc(path, cachedTime);

            ZipArchiveEntry same = Entry("same registration", DateTimeOffset.UtcNow, out ZipArchive archive);
            using (archive)
                Assert.IsFalse(Volume.UpdateCachedStosEntry(same, path));

            Assert.AreEqual(cachedTime, File.GetLastWriteTimeUtc(path));
        }

        [TestMethod]
        public void AWrittenFileIsStampedNowSoDerivedCachesAreRebuilt()
        {
            string path = Path.Combine(folder, "sub", "0003-0002_grid_16.stos");
            DateTime before = DateTime.UtcNow.AddSeconds(-2);

            ZipArchiveEntry old = Entry("new registration", DateTimeOffset.UtcNow.AddYears(-3), out ZipArchive archive);
            using (archive)
                Assert.IsTrue(Volume.UpdateCachedStosEntry(old, path));

            Assert.IsTrue(File.GetLastWriteTimeUtc(path) >= before, "stamped with the extraction time, not the entry time");
        }
    }
}
