using FsCheck;
using Geometry;
using Geometry.JSON;
using GeometryTests.FSCheck;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Newtonsoft.Json.Linq;
using System;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Pins the JSON shape and round trip of <see cref="GeometryJSONExtensions"/>: polygons with and without holes at
    /// volume-scale coordinates survive ToJSON / ToJArray followed by the FromJSON parsers bit for bit, the string and
    /// <see cref="JObject"/> parsers agree, null passes through, and the <see cref="IShape2D"/> dispatch picks the
    /// typed writer or rejects an unknown shape.
    /// </summary>
    [TestClass]
    public class GeometryJSONExtensionsTests
    {
        /// <summary>
        /// Offsets up to about ±500,000 px with fractions that are not short decimals, so the round trip is checked at
        /// real volume magnitudes and on doubles that need all 17 significant digits.
        /// </summary>
        static Gen<Vector2> VolumeOffset() =>
            from x in Gen.Choose(-50_000_000, 50_000_000)
            from y in Gen.Choose(-50_000_000, 50_000_000)
            from fx in Gen.Choose(0, 996)
            from fy in Gen.Choose(0, 996)
            select new Vector2((x / 100.0) + (fx / 997.0), (y / 100.0) + (fy / 997.0));

        /// <summary>
        /// Convex polygons without holes and convex polygons with one hole, translated to volume-scale coordinates.
        /// </summary>
        static Arbitrary<Polygon> VolumePolygon() =>
            Arb.From(
                from shape in Gen.OneOf(CoreArbitraries.ConvexPolygon(), CoreArbitraries.HoledPolygon())
                from offset in VolumeOffset()
                select shape.Translate(offset));

        static bool SameRing(Vector2[] expected, Vector2[] actual) =>
            expected.Length == actual.Length &&
            expected.Zip(actual, (e, a) => e.X.Equals(a.X) && e.Y.Equals(a.Y)).All(same => same);

        static bool SamePolygon(Polygon expected, Polygon actual) =>
            actual is not null &&
            SameRing(expected.ExteriorRing, actual.ExteriorRing) &&
            expected.InteriorRings.Count == actual.InteriorRings.Count &&
            expected.InteriorRings.Zip(actual.InteriorRings, SameRing).All(same => same);

        [TestMethod]
        public void PolygonFromJSONString_RoundTripsToJSON() =>
            CoreCheck.Run(
                Prop.ForAll(VolumePolygon(), p =>
                    SamePolygon(p, GeometryJSONExtensions.PolygonFromJSON(p.ToJSON()))
                        .Label(p.ToJSON())),
                nameof(PolygonFromJSONString_RoundTripsToJSON));

        [TestMethod]
        public void PolygonFromJSONObject_RoundTripsToJObject() =>
            CoreCheck.Run(
                Prop.ForAll(VolumePolygon(), p =>
                    SamePolygon(p, GeometryJSONExtensions.PolygonFromJSON(p.ToJObject()))
                        .Label(p.ToJSON())),
                nameof(PolygonFromJSONObject_RoundTripsToJObject));

        [TestMethod]
        public void PolygonsFromJSON_RoundTripsToJArray() =>
            CoreCheck.Run(
                Prop.ForAll(VolumePolygon().Generator.ListOf().ToArbitrary(), polygons =>
                {
                    Polygon[] input = [.. polygons];
                    Polygon[] output = GeometryJSONExtensions.PolygonsFromJSON(input.ToJArray().ToString());
                    return (output.Length == input.Length && input.Zip(output, SamePolygon).All(same => same))
                        .Label(input.ToJArray().ToString());
                }),
                nameof(PolygonsFromJSON_RoundTripsToJArray));

        [TestMethod]
        public void PolygonsFromJSON_EmptyAndRepeatedEntries()
        {
            Assert.AreEqual(0, GeometryJSONExtensions.PolygonsFromJSON("[]").Length);

            Polygon square = new([new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0, 0)]);
            Polygon[] output = GeometryJSONExtensions.PolygonsFromJSON(new[] { square, square }.ToJArray().ToString());
            Assert.AreEqual(2, output.Length);
            Assert.IsTrue(SamePolygon(square, output[0]));
            Assert.IsTrue(SamePolygon(square, output[1]));
            Assert.AreNotSame(output[0], output[1]);
        }

        [TestMethod]
        public void PolygonsFromJSON_OneOpenRingFailsTheWholeBatch()
        {
            Polygon square = new([new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0, 0)]);
            JArray batch = new[] { square }.ToJArray();
            batch.Add(new JObject
            {
                ["ExteriorRing"] = new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1) }.ToJArray(),
                ["InteriorRings"] = new JArray(),
            });

            Assert.ThrowsException<ArgumentException>(() => GeometryJSONExtensions.PolygonsFromJSON(batch.ToString()));
        }

        [TestMethod]
        public void PolygonFromJSON_ParsesHandWrittenJSONWithHole()
        {
            const string json = @"{
                ""ExteriorRing"": [ {""X"":0,""Y"":0}, {""X"":10,""Y"":0}, {""X"":10,""Y"":10}, {""X"":0,""Y"":10}, {""X"":0,""Y"":0} ],
                ""InteriorRings"": [ [ {""X"":2,""Y"":2}, {""X"":4,""Y"":2}, {""X"":4,""Y"":4}, {""X"":2,""Y"":4}, {""X"":2,""Y"":2} ] ]
            }";

            foreach (Polygon p in new[] { GeometryJSONExtensions.PolygonFromJSON(json), GeometryJSONExtensions.PolygonFromJSON(JObject.Parse(json)) })
            {
                Assert.AreEqual(5, p.ExteriorRing.Length);
                Assert.AreEqual(new Vector2(10, 10), p.ExteriorRing[2]);
                Assert.AreEqual(1, p.InteriorRings.Count);
                Assert.AreEqual(96.0, p.Area, 1e-12);
            }
        }

        [TestMethod]
        public void PolygonFromJSON_MissingInteriorRingsThrowsTheSameForStringAndJObject()
        {
            const string json = @"{ ""ExteriorRing"": [ {""X"":0,""Y"":0}, {""X"":1,""Y"":0}, {""X"":1,""Y"":1}, {""X"":0,""Y"":0} ] }";

            Assert.ThrowsException<ArgumentNullException>(() => GeometryJSONExtensions.PolygonFromJSON(json));
            Assert.ThrowsException<ArgumentNullException>(() => GeometryJSONExtensions.PolygonFromJSON(JObject.Parse(json)));
        }

        [TestMethod]
        public void PolygonFromJSONString_RejectsAnArray() =>
            Assert.ThrowsException<Newtonsoft.Json.JsonReaderException>(() => GeometryJSONExtensions.PolygonFromJSON("[]"));

        /// <summary>
        /// Only <c>null</c> passes through as <c>null</c>: empty and truncated text are parse errors, not "no polygon".
        /// </summary>
        [TestMethod]
        public void PolygonFromJSONString_RejectsEmptyAndTruncatedText()
        {
            Assert.ThrowsException<Newtonsoft.Json.JsonReaderException>(() => GeometryJSONExtensions.PolygonFromJSON(""));
            Assert.ThrowsException<Newtonsoft.Json.JsonReaderException>(() => GeometryJSONExtensions.PolygonFromJSON(@"{ ""ExteriorRing"": ["));
        }

        [TestMethod]
        public void PolygonFromJSON_MissingExteriorRingThrowsTheSameForStringAndJObject()
        {
            const string json = @"{ ""InteriorRings"": [] }";

            Assert.ThrowsException<ArgumentNullException>(() => GeometryJSONExtensions.PolygonFromJSON(json));
            Assert.ThrowsException<ArgumentNullException>(() => GeometryJSONExtensions.PolygonFromJSON(JObject.Parse(json)));
        }

        /// <summary>
        /// An exterior ring that is empty, repeats a point back to back, or is not closed is rejected by both parsers,
        /// and so is one open hole next to a valid one: no partly built polygon comes back.
        /// </summary>
        [TestMethod]
        [DataRow(@"{ ""ExteriorRing"": [], ""InteriorRings"": [] }", DisplayName = "empty exterior ring")]
        [DataRow(@"{ ""ExteriorRing"": [ {""X"":0,""Y"":0}, {""X"":1,""Y"":0}, {""X"":1,""Y"":0}, {""X"":1,""Y"":1}, {""X"":0,""Y"":0} ], ""InteriorRings"": [] }",
            DisplayName = "exterior ring repeats a point")]
        [DataRow(@"{ ""ExteriorRing"": [ {""X"":0,""Y"":0}, {""X"":1,""Y"":0}, {""X"":1,""Y"":1} ], ""InteriorRings"": [] }",
            DisplayName = "open exterior ring")]
        [DataRow(@"{
                ""ExteriorRing"": [ {""X"":0,""Y"":0}, {""X"":10,""Y"":0}, {""X"":10,""Y"":10}, {""X"":0,""Y"":10}, {""X"":0,""Y"":0} ],
                ""InteriorRings"": [
                    [ {""X"":2,""Y"":2}, {""X"":4,""Y"":2}, {""X"":4,""Y"":4}, {""X"":2,""Y"":4}, {""X"":2,""Y"":2} ],
                    [ {""X"":6,""Y"":6}, {""X"":8,""Y"":6}, {""X"":8,""Y"":8} ] ]
            }", DisplayName = "one open hole beside a valid hole")]
        public void PolygonFromJSON_InvalidRingThrowsTheSameForStringAndJObject(string json)
        {
            Assert.ThrowsException<ArgumentException>(() => GeometryJSONExtensions.PolygonFromJSON(json));
            Assert.ThrowsException<ArgumentException>(() => GeometryJSONExtensions.PolygonFromJSON(JObject.Parse(json)));
        }

        /// <summary>
        /// Every hole comes back, in the order written. The generated polygons have at most one hole, so only this
        /// example fails when a parser keeps just the first hole or reorders them.
        /// </summary>
        [TestMethod]
        public void PolygonFromJSON_KeepsEveryHoleInOrder()
        {
            Vector2 firstHoleCorner = new(300001.5, 200001.25);
            Vector2 secondHoleCorner = new(300005.5, 200005.25);
            Vector2[] exterior = [new Vector2(300000, 200000), new Vector2(300010, 200000), new Vector2(300010, 200010), new Vector2(300000, 200010), new Vector2(300000, 200000)];
            Vector2[][] holes =
            [
                [firstHoleCorner, new Vector2(300003, 200001.25), new Vector2(300003, 200003), new Vector2(300001.5, 200003), firstHoleCorner],
                [secondHoleCorner, new Vector2(300008, 200005.25), new Vector2(300008, 200008), new Vector2(300005.5, 200008), secondHoleCorner],
            ];
            Polygon twoHoles = new(exterior, holes);

            Polygon[] parsed =
            [
                GeometryJSONExtensions.PolygonFromJSON(twoHoles.ToJSON()),
                GeometryJSONExtensions.PolygonFromJSON(twoHoles.ToJObject()),
                GeometryJSONExtensions.PolygonsFromJSON(new[] { twoHoles }.ToJArray().ToString())[0],
            ];

            foreach (Polygon p in parsed)
            {
                Assert.IsTrue(SamePolygon(twoHoles, p));
                Assert.AreEqual(2, p.InteriorRings.Count);
                CollectionAssert.Contains(p.InteriorRings[0], firstHoleCorner);
                CollectionAssert.Contains(p.InteriorRings[1], secondHoleCorner);
            }
        }

        /// <summary>
        /// The largest input real use reaches: a contour with thousands of vertices at volume-scale coordinates comes
        /// back bit for bit from both parsers. 4,000 vertices stays under the 5,000-point Debug.Assert in the
        /// <see cref="Polygon"/> constructor.
        /// </summary>
        [TestMethod]
        public void PolygonFromJSON_RoundTripsAContourWithThousandsOfVertices()
        {
            const int vertexCount = 4000;
            Vector2[] ring = new Vector2[vertexCount + 1];
            for (int i = 0; i < vertexCount; i++)
            {
                double angle = 2 * Math.PI * i / vertexCount;
                ring[i] = new Vector2(412345.678 + (1500 * Math.Cos(angle)), 287654.321 + (1500 * Math.Sin(angle)));
            }

            ring[vertexCount] = ring[0];
            Polygon contour = new(ring);

            Assert.AreEqual(vertexCount + 1, contour.ExteriorRing.Length);
            Assert.IsTrue(SamePolygon(contour, GeometryJSONExtensions.PolygonFromJSON(contour.ToJSON())));
            Assert.IsTrue(SamePolygon(contour, GeometryJSONExtensions.PolygonFromJSON(contour.ToJObject())));
        }

        [TestMethod]
        public void PointsFromJSON_RoundTripsToJSON() =>
            CoreCheck.Run(
                Prop.ForAll(VolumeOffset().ArrayOf().ToArbitrary(), points =>
                {
                    string json = points.ToJSON();
                    return (SameRing(points, GeometryJSONExtensions.PointsFromJSON(json)) &&
                            SameRing(points, JArray.Parse(json).PointsFromJSON()))
                        .Label(json);
                }),
                nameof(PointsFromJSON_RoundTripsToJSON));

        [TestMethod]
        public void NullJSONReturnsNull()
        {
            Assert.IsNull(GeometryJSONExtensions.PointsFromJSON((string)null));
            Assert.IsNull(GeometryJSONExtensions.PolygonFromJSON((string)null));
            Assert.IsNull(GeometryJSONExtensions.PolygonFromJSON((JObject)null));
            Assert.IsNull(GeometryJSONExtensions.PolygonsFromJSON(null));
        }

        [TestMethod]
        public void PolylineToJObject_WritesPointsAsXY()
        {
            Polyline line = new([new Vector2(1.5, -2), new Vector2(300000.25, 7)]);
            JObject obj = line.ToJObject();

            Assert.AreEqual(1, obj.Count);
            Vector2[] points = obj["Points"].PointsFromJSON();
            Assert.IsTrue(SameRing([new Vector2(1.5, -2), new Vector2(300000.25, 7)], points));
        }

        [TestMethod]
        public void Shape2DToJObject_DispatchesOnRuntimeType()
        {
            Polygon square = new([new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1), new Vector2(0, 0)]);
            Polyline line = new([new Vector2(0, 0), new Vector2(2, 3)]);
            Vector2 point = new(4.25, -5);

            Assert.IsTrue(JToken.DeepEquals(square.ToJObject(), ((IShape2D)square).ToJObject()));
            Assert.IsTrue(JToken.DeepEquals(line.ToJObject(), ((IShape2D)line).ToJObject()));
            Assert.IsTrue(JToken.DeepEquals(point.ToJObject(), ((IShape2D)point).ToJObject()));

            JArray shapes = new IShape2D[] { square, line, point }.ToJArray();
            Assert.IsNotNull(shapes[0]["ExteriorRing"]);
            Assert.IsNotNull(shapes[1]["Points"]);
            Assert.AreEqual(4.25, (double)shapes[2]["X"]);
        }

        [TestMethod]
        public void Shape2DToJObject_RejectsUnknownShape()
        {
            IShape2D circle = new Circle(new Vector2(0, 0), 1);
            Assert.ThrowsException<ArgumentException>(() => circle.ToJObject());
        }
    }
}
