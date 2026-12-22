using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Linq;
using Viking.VolumeModel;

namespace VolumeModelTests
{
    /// <summary>
    /// Pins <see cref="VolumeToSectionMappingExtensions.TryMapShapeSectionToVolume(IVolumeToSectionTransform, Polygon)"/> and
    /// <see cref="VolumeToSectionMappingExtensions.TryMapShapeVolumeToSection(IVolumeToSectionTransform, Polygon)"/>:
    /// a polygon is unmappable (null) when any vertex of its exterior ring or of any interior ring cannot be mapped,
    /// and a fully mappable polygon keeps its holes. The <see cref="Polyline"/> overloads follow the same rule:
    /// null when any point cannot be mapped, otherwise the mapped points with <see cref="Polyline.AllowsSelfIntersection"/> kept.
    /// </summary>
    [TestClass]
    public class TryMapShapeInteriorRingTests
    {
        /// <summary>Identity transform, in both directions, that can only map points for which <c>canMap</c> is true.</summary>
        private sealed class MaskedIdentityTransform(Func<Vector2, bool> canMap) : IVolumeToSectionTransform
        {
            public long ID => 0;
            public Rectangle? SectionBounds => null;
            public Rectangle? VolumeBounds => null;

            public bool TryVolumeToSection(Vector2 P, out Vector2 transformedP)
            {
                transformedP = P;
                return canMap(P);
            }

            public bool[] TryVolumeToSection(in Vector2[] Points, out Vector2[] transformedP)
            {
                transformedP = [.. Points];
                return [.. Points.Select(canMap)];
            }

            public bool TrySectionToVolume(Vector2 P, out Vector2 transformedP) => TryVolumeToSection(P, out transformedP);
            public bool[] TrySectionToVolume(in Vector2[] Points, out Vector2[] transformedP) => TryVolumeToSection(Points, out transformedP);
            public Vector2 SectionToVolume(Vector2 P) => throw new NotSupportedException();
            public Vector2 VolumeToSection(Vector2 P) => throw new NotSupportedException();
            public Vector2[] SectionToVolume(Vector2[] Points) => throw new NotSupportedException();
            public Vector2[] VolumeToSection(Vector2[] Points) => throw new NotSupportedException();
        }

        /// <summary>A vertex of the hole only; every exterior vertex maps.</summary>
        private static readonly Vector2 UnmappableHoleVertex = new(40_000, 40_000);

        /// <summary>Square at volume-scale coordinates with a square hole.</summary>
        private static Polygon SquareWithHole()
        {
            Polygon shape = new([new Vector2(0, 0), new Vector2(100_000, 0), new Vector2(100_000, 100_000), new Vector2(0, 100_000), new Vector2(0, 0)]);
            shape.AddInteriorRing([UnmappableHoleVertex, new Vector2(60_000, 40_000), new Vector2(60_000, 60_000), new Vector2(40_000, 60_000), UnmappableHoleVertex]);
            return shape;
        }

        private static MaskedIdentityTransform AllButHoleVertex() => new(p => p != UnmappableHoleVertex);

        [TestMethod]
        public void SectionToVolume_UnmappableHoleVertex_ReturnsNull()
        {
            Assert.IsNull(AllButHoleVertex().TryMapShapeSectionToVolume(SquareWithHole()));
        }

        [TestMethod]
        public void VolumeToSection_UnmappableHoleVertex_ReturnsNull()
        {
            Assert.IsNull(AllButHoleVertex().TryMapShapeVolumeToSection(SquareWithHole()));
        }

        [TestMethod]
        public void SectionToVolume_FullyMappable_KeepsHole()
        {
            Polygon shape = SquareWithHole();
            Polygon mapped = new MaskedIdentityTransform(_ => true).TryMapShapeSectionToVolume(shape);

            AssertSameRings(shape, mapped);
        }

        [TestMethod]
        public void VolumeToSection_FullyMappable_KeepsHole()
        {
            Polygon shape = SquareWithHole();
            Polygon mapped = new MaskedIdentityTransform(_ => true).TryMapShapeVolumeToSection(shape);

            AssertSameRings(shape, mapped);
        }

        [TestMethod]
        public void UnmappableExteriorVertex_ReturnsNull()
        {
            MaskedIdentityTransform mapper = new(p => p != new Vector2(100_000, 0));

            Assert.IsNull(mapper.TryMapShapeSectionToVolume(SquareWithHole()));
            Assert.IsNull(mapper.TryMapShapeVolumeToSection(SquareWithHole()));
        }

        /// <summary>Identity transform scaled by <paramref name="scale"/> about the origin, in both directions.</summary>
        private sealed class ShrinkTransform(double scale) : IVolumeToSectionTransform
        {
            public long ID => 0;
            public Rectangle? SectionBounds => null;
            public Rectangle? VolumeBounds => null;

            public bool TryVolumeToSection(Vector2 P, out Vector2 transformedP)
            {
                transformedP = new Vector2(P.X * scale, P.Y * scale);
                return true;
            }

            public bool[] TryVolumeToSection(in Vector2[] Points, out Vector2[] transformedP)
            {
                transformedP = [.. Points.Select(p => new Vector2(p.X * scale, p.Y * scale))];
                return [.. Points.Select(_ => true)];
            }

            public bool TrySectionToVolume(Vector2 P, out Vector2 transformedP) => TryVolumeToSection(P, out transformedP);
            public bool[] TrySectionToVolume(in Vector2[] Points, out Vector2[] transformedP) => TryVolumeToSection(Points, out transformedP);
            public Vector2 SectionToVolume(Vector2 P) => throw new NotSupportedException();
            public Vector2 VolumeToSection(Vector2 P) => throw new NotSupportedException();
            public Vector2[] SectionToVolume(Vector2[] Points) => throw new NotSupportedException();
            public Vector2[] VolumeToSection(Vector2[] Points) => throw new NotSupportedException();
        }

        /// <summary>
        /// Two hole vertices just apart before mapping coincide after it. The mapping threw "Exterior polygon ring must be valid"
        /// out of a pen retrace (Slack, Becca, 2026-12-22); it now keeps one of them.
        /// </summary>
        [TestMethod]
        public void HoleVerticesThatMergeWhenMapped_AreKeptOnce()
        {
            Polygon shape = new([new Vector2(0, 0), new Vector2(100, 0), new Vector2(100, 100), new Vector2(0, 100), new Vector2(0, 0)]);
            shape.AddInteriorRing([new Vector2(40, 40), new Vector2(60, 40), new Vector2(60, 40.0015), new Vector2(60, 60), new Vector2(40, 60), new Vector2(40, 40)]);
            ShrinkTransform mapper = new(0.5);

            foreach (Polygon mapped in new[] { mapper.TryMapShapeSectionToVolume(shape), mapper.TryMapShapeVolumeToSection(shape) })
            {
                Assert.IsNotNull(mapped);
                Assert.AreEqual(5, mapped.InteriorPolygons[0].ExteriorRing.Length);
                Assert.AreEqual(100, mapped.InteriorPolygons[0].Area, 0.01);
            }
        }

        /// <summary>A hole that collapses to a point is not a polygon: the mapping returns null, as its name promises.</summary>
        [TestMethod]
        public void HoleThatCollapsesWhenMapped_ReturnsNull()
        {
            Polygon shape = SquareWithHole();
            ShrinkTransform mapper = new(1e-9);

            Assert.IsNull(mapper.TryMapShapeSectionToVolume(shape));
            Assert.IsNull(mapper.TryMapShapeVolumeToSection(shape));
        }

        private static Polyline OpenLine(bool allowsSelfIntersection) =>
            new([new Vector2(0, 0), new Vector2(50_000, 20_000), new Vector2(100_000, 0)], allowsSelfIntersection);

        [TestMethod]
        public void Polyline_UnmappablePoint_ReturnsNull()
        {
            MaskedIdentityTransform mapper = new(p => p != new Vector2(50_000, 20_000));

            Assert.IsNull(mapper.TryMapShapeSectionToVolume(OpenLine(false)));
            Assert.IsNull(mapper.TryMapShapeVolumeToSection(OpenLine(false)));
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void Polyline_FullyMappable_KeepsPointsAndSelfIntersectionSetting(bool allowsSelfIntersection)
        {
            Polyline line = OpenLine(allowsSelfIntersection);
            MaskedIdentityTransform mapper = new(_ => true);

            foreach (Polyline mapped in new[] { mapper.TryMapShapeSectionToVolume(line), mapper.TryMapShapeVolumeToSection(line) })
            {
                Assert.IsNotNull(mapped);
                CollectionAssert.AreEqual(line.Points.ToArray(), mapped.Points.ToArray());
                Assert.AreEqual(allowsSelfIntersection, mapped.AllowsSelfIntersection);
            }
        }

        private static void AssertSameRings(Polygon expected, Polygon actual)
        {
            Assert.IsNotNull(actual);
            CollectionAssert.AreEqual(expected.ExteriorRing, actual.ExteriorRing);
            Assert.AreEqual(1, actual.InteriorPolygons.Count);
            CollectionAssert.AreEqual(expected.InteriorPolygons[0].ExteriorRing, actual.InteriorPolygons[0].ExteriorRing);
        }
    }
}
