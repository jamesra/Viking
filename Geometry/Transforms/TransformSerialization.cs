using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using Geometry;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Geometry.Transforms
{
    /// <summary>
    /// Loads or builds a continuous fallback around a discrete section-to-volume transform, caching the RBF points as
    /// JSON next to the volume's stos cache. Legacy BinaryFormatter <c>.stos_bin</c> files are deleted and rebuilt.
    /// </summary>
    public static class Serialization
    {
        private const string CacheFormatName = "viking-continuous-transform-cache";
        private const int CacheFormatVersion = 1;

        /// <summary>
        /// Returns <paramref name="discreteTransform"/> when it is already continuous; otherwise wraps it in a
        /// <see cref="DiscreteTransformWithContinuousFallback"/> whose RBF is loaded from
        /// <paramref name="SerializerCacheFullPath"/> or built and saved there.
        /// </summary>
        public static IContinuousTransform LoadOrCreateContinuousTransform(string SerializerCacheFullPath, IDiscreteTransform discreteTransform)
        {
            if (discreteTransform is IContinuousTransform ct)
                return ct;

            ITransformInfo? IInfo = discreteTransform as ITransformInfo;
            StosTransformInfo? info = IInfo?.Info as StosTransformInfo;
            ITransformControlPoints? IcPoints = discreteTransform as ITransformControlPoints;
            IContinuousTransform? continuousTransform = null;

            if (info is null || IcPoints is null)
                throw new ArgumentException("Discrete transform must expose StosTransformInfo and control points.", nameof(discreteTransform));

            if (Global.IsCacheFileValid(SerializerCacheFullPath, info.LastModified))
            {
                RBFTransform? cachedRbf = TryLoadRbfFromCache(SerializerCacheFullPath, info);
                if (cachedRbf is not null)
                    continuousTransform = new DiscreteTransformWithContinuousFallback(discreteTransform, cachedRbf, info);
            }

            if (continuousTransform is null)
            {
                var rbf = new RBFTransform(IcPoints.MapPoints, info);
                continuousTransform = new DiscreteTransformWithContinuousFallback(discreteTransform, rbf, info);
                SaveRbfToCache(SerializerCacheFullPath, rbf, info);
            }

            return continuousTransform;
        }

        /// <summary>
        /// Reads an RBF from a JSON continuous-transform cache. Deletes a missing, corrupt, or legacy BinaryFormatter
        /// file and returns null so the caller rebuilds.
        /// </summary>
        public static RBFTransform? TryLoadRbfFromCache(string cachePath, StosTransformInfo expectedInfo)
        {
            if (string.IsNullOrEmpty(cachePath) || !File.Exists(cachePath))
                return null;

            if (!IsLikelyJsonCache(cachePath))
            {
                Trace.WriteLine($"Remove legacy BinaryFormatter continuous-transform cache {cachePath}");
                TryDelete(cachePath);
                return null;
            }

            try
            {
                string text = File.ReadAllText(cachePath);
                JObject root = JObject.Parse(text);
                if (!string.Equals((string?)root["format"], CacheFormatName, StringComparison.Ordinal)
                    || (int?)root["version"] != CacheFormatVersion)
                {
                    Trace.WriteLine($"Remove unsupported continuous-transform cache {cachePath}");
                    TryDelete(cachePath);
                    return null;
                }

                JObject? infoObj = root["info"] as JObject;
                JArray? pointsArr = root["points"] as JArray;
                if (infoObj is null || pointsArr is null)
                {
                    TryDelete(cachePath);
                    return null;
                }

                StosTransformInfo loadedInfo = ReadStosInfo(infoObj);
                if (loadedInfo.LastModified < expectedInfo.LastModified
                    || loadedInfo.ControlSection != expectedInfo.ControlSection
                    || loadedInfo.MappedSection != expectedInfo.MappedSection)
                {
                    TryDelete(cachePath);
                    return null;
                }

                MappingVector2[] points = ReadPoints(pointsArr);
                return new RBFTransform(points, expectedInfo);
            }
            catch (Exception e) when (e is JsonException or IOException or InvalidDataException or FormatException)
            {
                Trace.WriteLine($"Remove unreadable continuous-transform cache {e.Message}\n{cachePath}");
                TryDelete(cachePath);
                return null;
            }
        }

        /// <summary>
        /// Writes the RBF control points as JSON, replacing any previous cache file at <paramref name="cachePath"/>.
        /// </summary>
        public static void SaveRbfToCache(string cachePath, RBFTransform rbf, StosTransformInfo info)
        {
            if (string.IsNullOrEmpty(cachePath))
                throw new ArgumentNullException(nameof(cachePath));
            if (rbf is null)
                throw new ArgumentNullException(nameof(rbf));
            if (info is null)
                throw new ArgumentNullException(nameof(info));

            string? dir = System.IO.Path.GetDirectoryName(cachePath);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            var root = new JObject
            {
                ["format"] = CacheFormatName,
                ["version"] = CacheFormatVersion,
                ["info"] = WriteStosInfo(info),
                ["points"] = WritePoints(rbf.MapPoints),
            };

            string tempPath = cachePath + ".part";
            File.WriteAllText(tempPath, root.ToString(Formatting.None));
            try
            {
                if (File.Exists(cachePath))
                    File.Replace(tempPath, cachePath, null);
                else
                    File.Move(tempPath, cachePath);
            }
            catch (IOException)
            {
                TryDelete(tempPath);
                throw;
            }
        }

        private static JObject WriteStosInfo(StosTransformInfo info) => new()
        {
            ["kind"] = "stos",
            ["controlSection"] = info.ControlSection,
            ["mappedSection"] = info.MappedSection,
            ["lastModified"] = info.LastModified.ToBinary(),
        };

        private static StosTransformInfo ReadStosInfo(JObject infoObj)
        {
            int control = (int)(infoObj["controlSection"] ?? 0);
            int mapped = (int)(infoObj["mappedSection"] ?? 0);
            long lastModified = (long)(infoObj["lastModified"] ?? DateTime.MinValue.ToBinary());
            return new StosTransformInfo(control, mapped, DateTime.FromBinary(lastModified));
        }

        private static JArray WritePoints(MappingVector2[] points)
        {
            var arr = new JArray();
            foreach (MappingVector2 p in points)
            {
                arr.Add(p.ControlPoint.X);
                arr.Add(p.ControlPoint.Y);
                arr.Add(p.MappedPoint.X);
                arr.Add(p.MappedPoint.Y);
            }
            return arr;
        }

        private static MappingVector2[] ReadPoints(JArray pointsArr)
        {
            double[] values = pointsArr.Select(t => (double)t).ToArray();
            if (values.Length % 4 != 0)
                throw new InvalidDataException("points must hold groups of four values");

            var points = new MappingVector2[values.Length / 4];
            for (int i = 0; i < points.Length; i++)
            {
                int v = i * 4;
                points[i] = new MappingVector2(
                    new Vector2(values[v], values[v + 1]),
                    new Vector2(values[v + 2], values[v + 3]));
            }
            return points;
        }

        /// <summary>
        /// JSON caches start with '{' after optional whitespace. Legacy BinaryFormatter streams do not.
        /// </summary>
        private static bool IsLikelyJsonCache(string path)
        {
            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                int b;
                while ((b = fs.ReadByte()) >= 0)
                {
                    if (char.IsWhiteSpace((char)b))
                        continue;
                    return b == (byte)'{';
                }
            }
            catch (IOException)
            {
            }

            return false;
        }

        private static void TryDelete(string path)
        {
            try
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
            catch (IOException)
            {
            }
        }
    }
}
