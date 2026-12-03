using Geometry;
using Geometry.Transforms;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.IO;

namespace GeometryTests
{
    /// <summary>
    /// Pins the JSON continuous-transform cache used by <see cref="Serialization.LoadOrCreateContinuousTransform"/>:
    /// round-trip, legacy BinaryFormatter deletion, and stale-info rebuild.
    /// </summary>
    [TestClass]
    public class ContinuousTransformCacheTests
    {
        private string _tempDir;

        [TestInitialize]
        public void Init()
        {
            _tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ContinuousTransformCacheTests-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);
        }

        [TestCleanup]
        public void Cleanup()
        {
            try
            {
                if (_tempDir != null && Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
            catch (IOException)
            {
            }
        }

        private static MappingVector2[] SamplePoints() =>
        [
            new MappingVector2(new Vector2(0, 0), new Vector2(10, 10)),
            new MappingVector2(new Vector2(100, 0), new Vector2(110, 12)),
            new MappingVector2(new Vector2(0, 100), new Vector2(8, 108)),
            new MappingVector2(new Vector2(100, 100), new Vector2(112, 115)),
        ];

        private static (MeshTransform discrete, StosTransformInfo info) MakeDiscrete(DateTime modified)
        {
            var info = new StosTransformInfo(10, 11, modified);
            var discrete = new MeshTransform(SamplePoints(), info);
            return (discrete, info);
        }

        [TestMethod]
        public void LoadOrCreate_WritesJsonAndReloadsSameRbfMapping()
        {
            string path = System.IO.Path.Combine(_tempDir, "11-10.stos_bin");
            var (discrete, info) = MakeDiscrete(DateTime.UtcNow);
            var point = new Vector2(-50, -50);

            IContinuousTransform first = Serialization.LoadOrCreateContinuousTransform(path, discrete);
            Assert.IsTrue(File.Exists(path));
            string json = File.ReadAllText(path);
            Assert.IsTrue(json.StartsWith("{"), "cache must be JSON");
            Assert.IsTrue(json.Contains("viking-continuous-transform-cache"));

            Vector2 mappedFirst = first.Transform(point);

            IContinuousTransform second = Serialization.LoadOrCreateContinuousTransform(path, discrete);
            Vector2 mappedSecond = second.Transform(point);
            Assert.AreEqual(mappedFirst.X, mappedSecond.X, 1e-9);
            Assert.AreEqual(mappedFirst.Y, mappedSecond.Y, 1e-9);
        }

        [TestMethod]
        public void TryLoadRbfFromCache_DeletesLegacyBinaryFormatterFile()
        {
            string path = System.IO.Path.Combine(_tempDir, "legacy.stos_bin");
            // BinaryFormatter streams start with a null byte, not '{'.
            File.WriteAllBytes(path, [0x00, 0x01, 0x02, 0x03, 0xFF]);
            var info = new StosTransformInfo(1, 2, DateTime.UtcNow);

            Assert.IsNull(Serialization.TryLoadRbfFromCache(path, info));
            Assert.IsFalse(File.Exists(path), "legacy BinaryFormatter cache must be deleted");
        }

        [TestMethod]
        public void LoadOrCreate_RebuildsWhenStosInfoIsNewerThanCache()
        {
            string path = System.IO.Path.Combine(_tempDir, "stale.stos_bin");
            DateTime older = new DateTime(2020, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            DateTime newer = older.AddDays(1);
            var (discreteOld, infoOld) = MakeDiscrete(older);
            Serialization.LoadOrCreateContinuousTransform(path, discreteOld);
            Assert.IsTrue(File.Exists(path));

            var (discreteNew, _) = MakeDiscrete(newer);
            IContinuousTransform rebuilt = Serialization.LoadOrCreateContinuousTransform(path, discreteNew);
            Assert.IsNotNull(rebuilt);
            // Cache file should reflect the newer LastModified.
            string json = File.ReadAllText(path);
            Assert.IsTrue(json.Contains(newer.ToBinary().ToString()));
        }

        [TestMethod]
        public void SaveRbfToCache_RoundTripsPoints()
        {
            string path = System.IO.Path.Combine(_tempDir, "rbf.json");
            var info = new StosTransformInfo(3, 4, DateTime.UtcNow);
            var rbf = new RBFTransform(SamplePoints(), info);
            Serialization.SaveRbfToCache(path, rbf, info);

            RBFTransform loaded = Serialization.TryLoadRbfFromCache(path, info);
            Assert.IsNotNull(loaded);
            Assert.AreEqual(rbf.MapPoints.Length, loaded.MapPoints.Length);
            for (int i = 0; i < rbf.MapPoints.Length; i++)
            {
                Assert.AreEqual(rbf.MapPoints[i].ControlPoint.X, loaded.MapPoints[i].ControlPoint.X, 1e-12);
                Assert.AreEqual(rbf.MapPoints[i].MappedPoint.Y, loaded.MapPoints[i].MappedPoint.Y, 1e-12);
            }
        }
    }
}
