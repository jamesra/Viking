using Geometry;
using Geometry.Meshing;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Linq;

namespace MorphologyMeshTest
{
    /// <summary>A fork with a branch beside its parent: the parent is divided between its branches and each part becomes a tube.</summary>
    [TestClass]
    public class SplitForkTests
    {
        private const double SectionNm = 70;
        private const double TrunkRadius = 300;

        private static Polygon Circle(double radius, Vector2 centre, int corners = 16) => new([.. Enumerable.Range(0, corners + 1)
            .Select(i => 2 * Math.PI * (i % corners) / corners).Select(a => centre + new Vector2(Math.Cos(a), Math.Sin(a)) * radius)]);

        private static SliceTopology Topology(Polygon[] shapes, bool[] isUpper, params (int A, int B)[] links)
        {
            bool[,] linked = new bool[shapes.Length, shapes.Length];
            for (int i = 0; i < shapes.Length; i++)
                linked[i, i] = true;
            foreach ((int a, int b) in links)
                linked[a, b] = linked[b, a] = true;
            return new SliceTopology(shapes, isUpper, isUpper.Select(u => u ? SectionNm : 0), sliceThickness: SectionNm, shapesAreLinked: linked);
        }

        /// <summary>A trunk at the origin, a large branch over it and a small one beside it in every direction.</summary>
        private static IEnumerable<(string Name, SliceTopology Topology)> Forks()
        {
            foreach (double distance in new[] { 1.5 * TrunkRadius, 3 * TrunkRadius })
            {
                for (int degrees = 0; degrees < 360; degrees += 15)
                {
                    Vector2 way = new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
                    Polygon[] shapes = [Circle(TrunkRadius, Vector2.Zero), Circle(0.9 * TrunkRadius, way * (-0.2 * TrunkRadius)), Circle(0.4 * TrunkRadius, way * distance)];
                    yield return ($"branch at {distance} nm, {degrees} degrees", Topology(shapes, [false, true, true], (0, 1), (0, 2)));
                }
            }
        }

        private static int SelfCrossings(List<Vector3[]> faces)
        {
            RingLoft.Obstacles all = new(faces);
            return faces.Count(f => all.Meet(f[0], f[1], f[2]));
        }

        private static double Area(IReadOnlyList<Vector2> ring) => SplitForkCutSearch.Area(ring);

        /// <summary>The most a part may miss its share by, in area: the cut's ends move to a corner this close (SnapToVertexFraction).</summary>
        private const double AreaTolerance = 0.015;

        [TestMethod]
        public void EachPartHasTheShareOfItsBranch()
        {
            foreach ((string name, SliceTopology topology) in Forks())
            {
                Assert.IsTrue(topology.IsSplitFork, name);
                double[] part = [.. new[] { 1, 2 }.Select(b => Area(topology.SplitFork.Parts[(0, b)]))];
                double[] branch = [.. new[] { 1, 2 }.Select(b => ((Polygon)topology.Shapes[b]).Area)];
                Assert.AreEqual(branch[1] / branch.Sum(), part[1] / part.Sum(), AreaTolerance, name);
                Assert.AreEqual(((Polygon)topology.Shapes[0]).Area, part.Sum(), 1e-6 * part.Sum(), $"{name}: the parts must cover the trunk");
            }
        }

        /// <summary>RC1 1271082: a branch that forks itself used to count for only a share of its own area.</summary>
        [TestMethod]
        public void ABranchThatForksItselfCountsWithItsWholeArea()
        {
            Polygon[] shapes = [Circle(300, Vector2.Zero), Circle(200, new Vector2(700, 0)), Circle(200, new Vector2(-700, 0)), Circle(150, new Vector2(1300, 0))];
            SliceTopology topology = Topology(shapes, [false, true, true, false], (0, 1), (0, 2), (1, 3));
            Assert.AreEqual(0.5, Area(topology.SplitFork.Parts[(0, 1)]) / shapes[0].Area, AreaTolerance);
        }

        /// <summary>On an outline with few corners both ends of a narrow cut lie near the corners of one edge.</summary>
        [TestMethod]
        public void ASmallBranchOfASquareTrunkGetsOnlyItsShare()
        {
            Polygon trunk = new([new(-300, -300), new(300, -300), new(300, 300), new(-300, 300), new(-300, -300)]);
            foreach (double small in new[] { 20.0, 40.0 })
            {
                Polygon[] branches = [Circle(250, Vector2.Zero), Circle(small, new Vector2(500, 0))];
                SliceTopology topology = Topology([(Polygon)trunk.Clone(), .. branches], [false, true, true], (0, 1), (0, 2));
                Assert.AreEqual(branches[1].Area / branches.Sum(b => b.Area), Area(topology.SplitFork.Parts[(0, 2)]) / trunk.Area, AreaTolerance);
            }
        }

        /// <summary>Two branches that overlap each other: the wall of one tube lies inside the other.</summary>
        [TestMethod]
        public void AForkFacesOutwardWhenItsBranchesOverlap()
        {
            for (int degrees = 0; degrees < 360; degrees += 15)
            {
                Vector2 way = new(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180));
                BajajGeneratorMesh mesh = new(Topology([Circle(300, Vector2.Zero), Circle(150, way * 100), Circle(120, way * -100)], [false, true, true], (0, 1), (0, 2)));
                Assert.IsTrue(mesh.Topology.IsSplitFork);
                BajajMeshGenerator.GenerateFaces(mesh);
                Assert.IsFalse(mesh.GenerationHadErrors, string.Join("; ", mesh.GenerationErrors));

                //The slice is open at the three outlines.  Seen from the middle of the slab, lids there add nothing they would not
                //add to a closed tube, so the sign of the volume tells the side.
                double Volume(double z) => mesh.Faces.Sum(f => Vector3.Dot(Vector3.Cross(mesh[f.iVerts[0]].Position - new Vector3(0, 0, z),
                    mesh[f.iVerts[1]].Position - new Vector3(0, 0, z)), mesh[f.iVerts[2]].Position - new Vector3(0, 0, z)));
                Assert.IsTrue(Volume(SectionNm / 2) > 0, $"inside out at {degrees} degrees");
            }
        }

        private const double OutlineLength = 4000;
        private const double OutlineWidth = 400;

        /// <summary>A long outline with corners every 50 nm, bent by <paramref name="sag"/> at its middle.</summary>
        private static Polygon Band(double left, double right, double sag, double y = 0)
        {
            int n = (int)Math.Round((right - left) / 50);
            Vector2 At(int i, double side) => new(left + (right - left) * i / n, y + side + sag * Math.Sin(Math.PI * i / n));
            List<Vector2> ring = [.. Enumerable.Range(0, n + 1).Select(i => At(i, -OutlineWidth / 2)), .. Enumerable.Range(0, n + 1).Reverse().Select(i => At(i, OutlineWidth / 2))];
            return new([.. ring, ring[0]]);
        }

        /// <summary>RC1 199775 and 200043: long outlines with a small branch beside the middle, and one that runs on past the other.</summary>
        private static IEnumerable<(string Name, SliceTopology Topology)> OutlineForks()
        {
            foreach (double along in new[] { 0.3, 0.5, 0.7 })
                foreach (int side in new[] { -1, 1 })
                    foreach (double shift in new[] { 0, 1000.0, 2000.0 })
                    {
                        Polygon[] shapes = [Band(0, OutlineLength, 200), Band(shift, OutlineLength + shift, 250 - shift),
                            Circle(80, new Vector2(along * OutlineLength, side * 1.5 * OutlineWidth))];
                        //Branches that lie over each other leave no surface without a crossing.
                        if (SliceTopology.OverlapsInterior(shapes[1], Circle(OutlineWidth, shapes[2].Centroid)))
                            continue;
                        yield return ($"branch at {along} of the length, side {side}, shifted {shift} nm", Topology(shapes, [false, true, true], (0, 1), (0, 2)));
                    }
        }

        /// <summary>The straight cut took the share off the outline's far end, micrometres from the branch it belongs to.</summary>
        [TestMethod]
        public void ASmallBranchOfALongOutlineGetsTheShareBesideIt()
        {
            foreach ((string name, SliceTopology topology) in OutlineForks())
            {
                List<Vector2> part = topology.SplitFork.Parts[(0, 2)];
                Polygon trunk = (Polygon)topology.Shapes[0], branch = (Polygon)topology.Shapes[2];
                Assert.AreEqual(branch.Area / (branch.Area + ((Polygon)topology.Shapes[1]).Area), Area(part) / trunk.Area, AreaTolerance, name);
                double nearest = trunk.ExteriorRing.Min(p => Vector2.Distance(p, branch.Centroid));
                Assert.AreEqual(nearest, part.Min(p => Vector2.Distance(p, branch.Centroid)), 1, $"{name}: distance to the branch");
            }
        }

        [TestMethod]
        public void AForkIsOneClosedSurfaceThatNeverCutsThroughItself()
        {
            foreach ((string name, SliceTopology topology) in Forks().Concat(OutlineForks()))
            {
                BajajGeneratorMesh mesh = new(topology);
                BajajMeshGenerator.GenerateFaces(mesh);

                MeshManifoldReport report = MeshManifoldValidator.Validate(mesh);
                Assert.IsTrue(report.IsValidSliceSurface, $"{name}: {report}");
                Assert.IsFalse(mesh.HasUntiledLinkedPairs, name);
                Assert.AreEqual(0, SelfCrossings([.. mesh.Faces.Select(f => f.iVerts.Select(v => mesh[v].Position).ToArray())]), $"{name}: faces that pass through another");
            }
        }

        /// <summary>James, 2026-12-26: only the seam between the parts moves in Z, half a section towards the branches.</summary>
        [TestMethod]
        public void OnlyTheSeamLiesHalfwayAndTheContourStaysWhereItWasDrawn()
        {
            BajajGeneratorMesh mesh = new(Forks().First().Topology);
            BajajMeshGenerator.GenerateFaces(mesh);
            foreach (MorphMeshVertex v in mesh.MorphVerticies)
                Assert.AreEqual(v.ShapeIndex is null ? SectionNm / 2 : mesh.ShapeZ[v.ShapeIndex.ShapeIndex], v.Position.Z, 1e-9);
        }

        /// <summary>RC1 5703 and 5704: circles far apart sideways made a tube that twisted through itself.</summary>
        [TestMethod]
        public void ATubeBetweenCirclesFarApartDoesNotTwist()
        {
            foreach (double other in new[] { 0.3, 1.0, 2.0 })
                foreach (double distance in new[] { 0.5, 2.0, 5.0 })
                    for (int degrees = 0; degrees < 360; degrees += 5)
                    {
                        Vector2 shift = new Vector2(Math.Cos(degrees * Math.PI / 180), Math.Sin(degrees * Math.PI / 180)) * (distance * TrunkRadius);
                        Vector3[] lower = [.. Circle(TrunkRadius, Vector2.Zero).ExteriorRing[..^1].Select(p => p.ToVector3(0))];
                        Vector3[] upper = [.. Circle(other * TrunkRadius, shift, 11).ExteriorRing[..^1].Select(p => p.ToVector3(SectionNm))];
                        List<Vector3[]> band = [.. RingLoft.Band(upper, lower).Select(t => t.Select(c => c.OnUpper ? upper[c.Index] : lower[c.Index]).ToArray())];
                        Assert.AreEqual(upper.Length + lower.Length, band.Count);
                        Assert.AreEqual(0, SelfCrossings(band), $"size {other}, distance {distance}, {degrees} degrees");
                    }
        }
    }
}
