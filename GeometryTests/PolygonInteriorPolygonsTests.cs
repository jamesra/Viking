using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace GeometryTests
{
    /// <summary>
    /// Pins <see cref="Polygon.InteriorPolygons"/>: a read-only view that stays live over the polygon's holes, so a view
    /// taken before <see cref="Polygon.AddInteriorRing(Polygon)"/>, <see cref="Polygon.RemoveInteriorRing"/> or
    /// <see cref="Polygon.ReplaceInteriorRing"/> shows the change; and, on .NET Framework, that a polygon still
    /// round-trips through <c>BinaryFormatter</c> with the same serialized members.
    /// </summary>
    [TestClass]
    public class PolygonInteriorPolygonsTests
    {
        private static readonly Vector2[] Outer = [new(0, 0), new(1000, 0), new(1000, 1000), new(0, 1000), new(0, 0)];

        /// <summary>A 100 by 100 square hole whose lower-left corner is at (<paramref name="x"/>, <paramref name="y"/>).</summary>
        private static Polygon Hole(double x, double y) =>
            new([new Vector2(x, y), new Vector2(x + 100, y), new Vector2(x + 100, y + 100), new Vector2(x, y + 100), new Vector2(x, y)]);

        [TestMethod]
        public void ViewTakenBeforeEditsShowsAddRemoveAndReplace()
        {
            Polygon poly = new(Outer);
            IReadOnlyList<Polygon> view = poly.InteriorPolygons;
            Assert.AreEqual(0, view.Count);

            Polygon a = Hole(100, 100), b = Hole(400, 400), c = Hole(700, 700), d = Hole(100, 700);
            poly.AddInteriorRing(a);
            poly.AddInteriorRing(b);
            poly.AddInteriorRing(c);
            CollectionAssert.AreEqual(new[] { a, b, c }, view.ToArray());

            poly.RemoveInteriorRing(1);
            CollectionAssert.AreEqual(new[] { a, c }, view.ToArray());

            poly.ReplaceInteriorRing(0, d);
            CollectionAssert.AreEqual(new[] { d, c }, view.ToArray());

            Assert.IsTrue(poly.TryRemoveInteriorRing(1));
            CollectionAssert.AreEqual(new[] { d }, poly.InteriorPolygons.ToArray());
            CollectionAssert.AreEqual(new[] { d }, view.ToArray());
        }

        [TestMethod]
        public void ViewRejectsMutation()
        {
            Polygon poly = new(Outer, [Hole(100, 100).ExteriorRing]);

            IList<Polygon> asList = (IList<Polygon>)poly.InteriorPolygons;
            Assert.IsTrue(asList.IsReadOnly);
            Assert.ThrowsException<NotSupportedException>(() => asList.Add(Hole(400, 400)));
            Assert.ThrowsException<NotSupportedException>(() => asList.RemoveAt(0));
            Assert.AreEqual(1, poly.InteriorPolygons.Count);
        }

        /// <summary>
        /// Every read returns one view object, also after the holes change. A wrapper built per read passes every other
        /// test here but allocates once per hole-vertex access in <see cref="PolygonIndex"/> walks, which is the cost the
        /// cached view removed (<c>PolygonInteriorPolygonsBenchmarks</c> measures it).
        /// </summary>
        [TestMethod]
        public void RepeatedReadsReturnTheSameView()
        {
            Polygon poly = new(Outer, [Hole(100, 100).ExteriorRing]);
            IReadOnlyList<Polygon> view = poly.InteriorPolygons;
            Assert.AreSame(view, poly.InteriorPolygons);

            poly.AddInteriorRing(Hole(400, 400));
            Assert.AreSame(view, poly.InteriorPolygons);
            Assert.AreEqual(2, view.Count);
        }

        [TestMethod]
        public void IndexedVertexOnHoleReadsThroughView()
        {
            Polygon poly = new(Outer, [Hole(100, 100).ExteriorRing, Hole(400, 400).ExteriorRing]);
            Polygon secondHole = poly.InteriorPolygons[1];

            PolygonIndex index = new(0, 1, 2, secondHole.ExteriorRing.Length - 1);
            Assert.AreEqual(secondHole.ExteriorRing[2], index.Point(poly));
            Assert.AreSame(secondHole, index.Polygon(poly));
        }

#if NETFRAMEWORK
        /// <summary>
        /// The members <c>BinaryFormatter</c> writes for <see cref="Polygon"/>. Older streams are read by these names, so
        /// a cache field added to <see cref="Polygon"/> must be <c>[NonSerialized]</c> and leave this list unchanged.
        /// </summary>
        private static readonly string[] SerializedMembers =
            ["_BoundingRect", "_ExteriorRing", "_ExteriorRingArea", "_ExteriorSegments", "_InteriorPolygons"];

        [TestMethod]
        public void SerializedMembersAreUnchanged()
        {
            string[] members = System.Runtime.Serialization.FormatterServices.GetSerializableMembers(typeof(Polygon))
                .Select(m => m.Name).OrderBy(n => n, StringComparer.Ordinal).ToArray();

            CollectionAssert.AreEqual(SerializedMembers, members, string.Join(", ", members));
        }

        [TestMethod]
        public void BinaryFormatterRoundTripKeepsHolesAndLiveView()
        {
            Polygon poly = new(Outer, [Hole(100, 100).ExteriorRing, Hole(400, 400).ExteriorRing]);
            Assert.AreEqual(2, poly.InteriorPolygons.Count);

            var formatter = new System.Runtime.Serialization.Formatters.Binary.BinaryFormatter();
            Polygon copy;
            using (MemoryStream stream = new())
            {
                formatter.Serialize(stream, poly);
                stream.Position = 0;
                copy = (Polygon)formatter.Deserialize(stream);
            }

            Assert.IsTrue(poly.Equals(copy));
            Assert.AreEqual(2, copy.InteriorPolygons.Count);
            Assert.AreEqual(poly.InteriorPolygons[1].ExteriorRing[2], copy.InteriorPolygons[1].ExteriorRing[2]);

            IReadOnlyList<Polygon> view = copy.InteriorPolygons;
            Polygon added = Hole(700, 700);
            copy.AddInteriorRing(added);
            Assert.AreEqual(3, view.Count);
            Assert.AreSame(added, copy.InteriorPolygons[2]);
            Assert.AreEqual(2, poly.InteriorPolygons.Count);
        }
#endif
    }
}
