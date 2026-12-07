using System;
using System.Configuration;
using System.IO;
using System.Linq;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.Common;

namespace VikingCoreTests
{
    /// <summary>User data leaves the install folder once at startup (q000965) without losing a newer file.</summary>
    [TestClass]
    public class UserDataMigrationTests
    {
        private string folder = string.Empty;
        private string Local => Path.Combine(folder, "Local");
        private string Roaming => Path.Combine(folder, "Roaming");

        [TestInitialize]
        public void Init()
        {
            folder = Path.Combine(Path.GetTempPath(), "UserDataMigrationTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }

        private static string Write(string path, string text, DateTime? time = null)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, text);
            if (time.HasValue)
                File.SetLastWriteTimeUtc(path, time.Value);
            return path;
        }

        [TestMethod]
        public void BookmarksReferencesAndContrastMoveAndTheImageCacheStays()
        {
            string volume = Path.Combine(Local, "Cache", "RC1");
            Write(Path.Combine(volume, "Bookmarks", "Bookmarks.xml"), "marks");
            Write(Path.Combine(volume, "Bookmarks", "BookmarksUndo01.xml"), "undo");
            Write(Path.Combine(volume, "section-references.json"), "{}");
            Write(Path.Combine(volume, "Textures", "a.png"), "tile");
            Write(Path.Combine(volume, "WebAnnotation", "UserSettings.xml"), "hotkeys");
            Write(Path.Combine(Local, "CrushContrast.xml"), "crush");

            var steps = UserDataMigration.Run(Local, Roaming);

            Assert.AreEqual(4, steps.Count(s => s.Outcome == UserDataMigration.Outcome.Moved));
            Assert.AreEqual("marks", File.ReadAllText(Path.Combine(UserDataPaths.BookmarksFolder("RC1", Roaming), "Bookmarks.xml")));
            Assert.AreEqual("undo", File.ReadAllText(Path.Combine(UserDataPaths.BookmarksFolder("RC1", Roaming), "BookmarksUndo01.xml")));
            Assert.AreEqual("{}", File.ReadAllText(Path.Combine(UserDataPaths.VolumeFolder("RC1", Roaming), "section-references.json")));
            Assert.AreEqual("crush", File.ReadAllText(UserDataPaths.CrushContrastFile(Roaming)));
            Assert.IsFalse(Directory.Exists(Path.Combine(volume, "Bookmarks")), "the emptied old folder is removed");
            Assert.IsTrue(File.Exists(Path.Combine(volume, "Textures", "a.png")), "images stay in the cache");
            Assert.IsTrue(File.Exists(Path.Combine(volume, "WebAnnotation", "UserSettings.xml")), "the downloaded hotkeys file stays");
            Assert.AreEqual(0, UserDataMigration.Run(Local, Roaming).Count, "a second start has nothing to move");
        }

        [TestMethod]
        public void ANewerDestinationIsNeverOverwritten()
        {
            DateTime old = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            string source = Write(Path.Combine(Local, "CrushContrast.xml"), "old", old);
            Write(UserDataPaths.CrushContrastFile(Roaming), "new", old.AddDays(1));

            var steps = UserDataMigration.Run(Local, Roaming);

            Assert.AreEqual(UserDataMigration.Outcome.KeptBoth, steps.Single().Outcome);
            Assert.AreEqual("new", File.ReadAllText(UserDataPaths.CrushContrastFile(Roaming)));
            Assert.IsTrue(File.Exists(source), "the differing older file is left, not deleted");
        }

        [TestMethod]
        public void ANewerSourceReplacesAndAnIdenticalOneIsRemoved()
        {
            DateTime old = new(2025, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            Write(Path.Combine(Local, "CrushContrast.xml"), "newer", old.AddDays(1));
            Write(UserDataPaths.CrushContrastFile(Roaming), "older", old);
            string refs = Write(Path.Combine(Local, "Cache", "RC2", "section-references.json"), "same", old);
            Write(Path.Combine(UserDataPaths.VolumeFolder("RC2", Roaming), "section-references.json"), "same", old.AddDays(1));

            var steps = UserDataMigration.Run(Local, Roaming);

            Assert.AreEqual("newer", File.ReadAllText(UserDataPaths.CrushContrastFile(Roaming)));
            Assert.IsTrue(steps.Any(s => s.Outcome == UserDataMigration.Outcome.Replaced));
            Assert.IsTrue(steps.Any(s => s.Outcome == UserDataMigration.Outcome.DuplicateRemoved));
            Assert.IsFalse(File.Exists(refs));
        }
    }

    /// <summary>Export settings / Import settings round trip (q000966).</summary>
    [TestClass]
    public class SettingsArchiveTests
    {
        private sealed class TestSettings : ApplicationSettingsBase
        {
            public TestSettings() : base("SettingsArchiveTests") { }

            [UserScopedSetting, DefaultSettingValue("8")]
            public int LabelSize { get => (int)this[nameof(LabelSize)]; set => this[nameof(LabelSize)] = value; }

            [UserScopedSetting, DefaultSettingValue("")]
            public string Folder { get => (string)this[nameof(Folder)]; set => this[nameof(Folder)] = value; }

            [ApplicationScopedSetting, DefaultSettingValue("app")]
            public string AppOnly => (string)this[nameof(AppOnly)];

            public override void Save() { } // keeps the test out of the real user.config
        }

        private string folder = string.Empty;

        [TestInitialize]
        public void Init()
        {
            folder = Path.Combine(Path.GetTempPath(), "SettingsArchiveTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(folder);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try { Directory.Delete(folder, recursive: true); }
            catch (IOException) { }
        }

        [TestMethod]
        public void SettingsAndUserFilesRoundTrip()
        {
            string from = Path.Combine(folder, "from");
            Directory.CreateDirectory(Path.Combine(from, "Volumes", "RC1", "Bookmarks"));
            File.WriteAllText(Path.Combine(from, "Volumes", "RC1", "Bookmarks", "Bookmarks.xml"), "marks");
            File.WriteAllText(Path.Combine(from, "CrushContrast.xml"), "crush");

            TestSettings source = new() { LabelSize = 12, Folder = @"C:\figs" };
            string zip = Path.Combine(folder, "settings.zip");
            SettingsArchive.Export(zip, [source], from, "1.2.157");

            Assert.AreEqual("1.2.157", SettingsArchive.ReadManifest(zip).Viking);

            string to = Path.Combine(folder, "to");
            TestSettings target = new();
            SettingsArchive.ImportResult result = SettingsArchive.Import(zip, [target], to);

            Assert.AreEqual(12, target.LabelSize);
            Assert.AreEqual(@"C:\figs", target.Folder);
            Assert.AreEqual(2, result.SettingsApplied, "application-scoped settings are not exported");
            Assert.AreEqual(2, result.UserFiles);
            Assert.AreEqual("marks", File.ReadAllText(Path.Combine(to, "Volumes", "RC1", "Bookmarks", "Bookmarks.xml")));
            Assert.AreEqual("crush", File.ReadAllText(Path.Combine(to, "CrushContrast.xml")));
        }

        [TestMethod]
        public void AZipWithoutAManifestIsRefused()
        {
            string zip = Path.Combine(folder, "other.zip");
            using (var archive = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
                archive.CreateEntry("readme.txt");

            Assert.ThrowsException<InvalidDataException>(() => SettingsArchive.ReadManifest(zip));
        }
    }
}
