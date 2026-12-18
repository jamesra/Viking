using AnnotationVizLib;
using FsCheck;
using Geometry;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;

namespace AnnotationVizLibTests.FSCheck
{
    /// <summary>
    /// <see cref="MorphologyGraph.RepairDamagedSectionJumps"/>: locations on damaged sections that sit far from their whole
    /// process (a misregistered region of a folded section) are bridged between their references or shifted with their
    /// section, and the sum of LocationLink lengths never grows.
    /// </summary>
    [TestClass]
    public class DamagedSectionJumpSpec
    {
        const double HalfWidth = 100.0;
        const double SectionZ = 70.0;
        const double StepX = 200.0;
        const double Jump = 120000.0;

        static IScale TestScale => new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionZ, "nm"));

        [TestMethod]
        public void Repair_DoesNotIncreaseLocationLinkLengthSum() =>
            CurveFitCheck.Run(
                Prop.ForAll(Arb.From(GenCase()), spec =>
                {
                    MorphologyGraph graph = Chain(1, spec.Length, 0, spec.JitterX);
                    for (int i = 0; i < spec.Length; i++)
                    {
                        if (spec.Damaged[i] && spec.Displaced[i])
                            Displace(graph, (ulong)(1000 + i + 1), new Vector2(spec.Dx, spec.Dy));
                    }

                    HashSet<int> damaged = [.. Enumerable.Range(0, spec.Length).Where(i => spec.Damaged[i]).Select(i => i + 1)];
                    if (damaged.Count == 0)
                        return true;
                    Dictionary<ulong, Vector2> preFit = Centres(graph);
                    double before = MorphologyGraph.SumLocationLinkLengths(graph);
                    MorphologyGraph.CurveFitProcesses(graph,
                        new MorphologyGraph.CurveFitOptions(MorphologyGraph.DefaultCurveFitHalfWindow, null, null, damaged));
                    double afterFit = MorphologyGraph.SumLocationLinkLengths(graph);
                    MorphologyGraph.RepairDamagedSectionJumps([graph], damaged, preFit);
                    double afterRepair = MorphologyGraph.SumLocationLinkLengths(graph);
                    return afterRepair <= afterFit + 1e-3 && afterRepair <= before + 1e-3;
                }),
                nameof(Repair_DoesNotIncreaseLocationLinkLengthSum));

        /// <summary>
        /// Three locations, the far end on a damaged section too: the fit has one fitting point and leaves the jumped
        /// middle in place (RC1 cell 284, location 72834 on section 108). The bridge puts it between its neighbours.
        /// </summary>
        [TestMethod]
        public void ThreeNodeChain_WithDamagedEnd_IsBridged()
        {
            MorphologyGraph g = Chain(1, 3, 0, null);
            Displace(g, 1002, new Vector2(Jump, 0));
            HashSet<int> damaged = [2, 3];
            Dictionary<ulong, Vector2> preFit = Centres(g);

            CollectionAssert.AreEqual(new ulong[] { 1002 }, MorphologyGraph.FindJumpedLocations(g).ToArray());
            MorphologyGraph.CurveFitProcesses(g,
                new MorphologyGraph.CurveFitOptions(MorphologyGraph.DefaultCurveFitHalfWindow, null, null, damaged));
            Assert.AreEqual(preFit[1002].X, g.Nodes[1002].Center.X, 1e-6, "the fit has too few fitting points here");

            MorphologyGraph.RepairDamagedSectionJumps([g], damaged, preFit);

            Assert.AreEqual(StepX * 2, g.Nodes[1002].Center.X, 1, "bridged halfway between sections 1 and 3");
            Assert.AreEqual(0, MorphologyGraph.FindJumpedLocations(g).Count);
        }

        /// <summary>
        /// A misregistered region moves every location on it alike. Four processes cross the damaged section and the fit
        /// pulls them back. A one-location side branch ending on that section is a tip the fit cannot reach (its chain is
        /// two long), so it takes their offset.
        /// </summary>
        [TestMethod]
        public void TipOnDamagedSection_TakesTheSectionShift()
        {
            const int Section = 5;
            List<MorphologyGraph> cells = [.. Enumerable.Range(0, 4).Select(k => Chain((ulong)(10 + k), 9, 3000 * k, null))];
            foreach (MorphologyGraph c in cells)
                Displace(c, c.StructureID * 1000 + Section, new Vector2(Jump, 0));
            MorphologyGraph branched = Chain(20, 9, 15000, null);
            ulong stub = AddStub(branched, 20 * 1000 + Section - 1, Section, new Vector2((Section - 1) * StepX, 15000 + 1000));
            Displace(branched, stub, new Vector2(Jump, 0));
            cells.Add(branched);
            HashSet<int> damaged = [Section];
            Dictionary<ulong, Vector2> preFit = cells.SelectMany(c => Centres(c)).ToDictionary(p => p.Key, p => p.Value);

            foreach (MorphologyGraph c in cells)
            {
                MorphologyGraph.CurveFitProcesses(c,
                    new MorphologyGraph.CurveFitOptions(MorphologyGraph.DefaultCurveFitHalfWindow, null, null, damaged));
            }
            Assert.AreEqual(preFit[stub].X, branched.Nodes[stub].Center.X, 1e-6, "the fit does not reach the stub");

            MorphologyGraph.RepairDamagedSectionJumps(cells, damaged, preFit);

            Assert.AreEqual(-Jump, branched.Nodes[stub].Center.X - preFit[stub].X, 50, "the stub moves with its section");
            foreach (MorphologyGraph c in cells)
                Assert.AreEqual(0, MorphologyGraph.FindJumpedLocations(c).Count, $"cell {c.StructureID} has no jump left");
        }

        [TestMethod]
        public void LoneJumpedStub_IsLeftAndFlagged()
        {
            const int Section = 5;
            MorphologyGraph g = Chain(20, 9, 0, null);
            ulong stub = AddStub(g, 20 * 1000 + Section - 1, Section, new Vector2((Section - 1) * StepX, 1000));
            Displace(g, stub, new Vector2(Jump, 0));
            HashSet<int> damaged = [Section];
            Dictionary<ulong, Vector2> preFit = Centres(g);

            MorphologyGraph.CurveFitProcesses(g,
                new MorphologyGraph.CurveFitOptions(MorphologyGraph.DefaultCurveFitHalfWindow, null, null, damaged));
            MorphologyGraph.RepairDamagedSectionJumps([g], damaged, preFit);

            CollectionAssert.AreEqual(new[] { stub }, MorphologyGraph.FindJumpedLocations(g).ToArray(),
                "with nothing on its section to agree with, the stub stays and is reported");
        }

        [TestMethod]
        public void JumpedPair_IsNotFlagged()
        {
            MorphologyGraph g = Chain(1, 2, 0, null);
            Displace(g, 1002, new Vector2(Jump, 0));
            Assert.AreEqual(0, MorphologyGraph.FindJumpedLocations(g).Count, "two lone locations: nothing says which is off");
        }

        static ulong AddStub(MorphologyGraph g, ulong fromId, int section, Vector2 at)
        {
            ulong id = g.StructureID * 1000 + 900;
            g.AddNode(new MorphologyNode(id, SquareLocation(id, g.StructureID, at.X, at.Y, section), g));
            g.AddEdge(new MorphologyEdge(g, fromId, id));
            return id;
        }

        static Gen<JumpCase> GenCase() =>
            from length in Gen.Choose(2, 12)
            from jitter in Gen.ArrayOf(length, Gen.Choose(-80, 80))
            from damaged in Gen.ArrayOf(length, Arb.Generate<bool>())
            from displaced in Gen.ArrayOf(length, Arb.Generate<bool>())
            from dx in Gen.Choose(-150000, 150000)
            from dy in Gen.Choose(-150000, 150000)
            select new JumpCase(length, jitter, damaged, displaced, dx, dy);

        sealed class JumpCase(int length, int[] jitterX, bool[] damaged, bool[] displaced, int dx, int dy)
        {
            public int Length { get; } = length;
            public int[] JitterX { get; } = jitterX;
            public bool[] Damaged { get; } = damaged;
            public bool[] Displaced { get; } = displaced;
            public int Dx { get; } = dx;
            public int Dy { get; } = dy;

            public override string ToString() =>
                $"len={Length} damaged=[{string.Join("", Damaged.Select(b => b ? '1' : '0'))}] " +
                $"displaced=[{string.Join("", Displaced.Select(b => b ? '1' : '0'))}] d=({Dx},{Dy})";
        }

        /// <summary>One straight process with one location per section 1..<paramref name="sections"/>; ids sid*1000+section.</summary>
        static MorphologyGraph Chain(ulong sid, int sections, double y, int[] jitterX)
        {
            MorphologyGraph graph = new(sid, TestScale);
            for (int s = 1; s <= sections; s++)
            {
                ulong id = sid * 1000 + (ulong)s;
                double x = s * StepX + (jitterX?[s - 1] ?? 0);
                graph.AddNode(new MorphologyNode(id, SquareLocation(id, sid, x, y, s), graph));
            }

            for (int s = 1; s < sections; s++)
                graph.AddEdge(new MorphologyEdge(graph, sid * 1000 + (ulong)s, sid * 1000 + (ulong)s + 1));
            return graph;
        }

        static void Displace(MorphologyGraph g, ulong id, Vector2 d)
        {
            MorphologyNode n = g.Nodes[id];
            n.Geometry = SqlGeometryUtils.Extensions.Translate(n.Geometry, d);
        }

        static Dictionary<ulong, Vector2> Centres(MorphologyGraph g) => g.Nodes.Values.ToDictionary(n => n.Key, n => n.Center.XY());

        static TestLocation SquareLocation(ulong id, ulong parent, double cx, double cy, int section) => new()
        {
            ID = id,
            ParentID = parent,
            UnscaledZ = section,
            Z = section * SectionZ,
            TypeCode = LocationType.POLYGON,
            VolumeGeometryWKT = string.Format(CultureInfo.InvariantCulture,
                "POLYGON(({0} {1}, {2} {1}, {2} {3}, {0} {3}, {0} {1}))",
                cx - HalfWidth, cy - HalfWidth, cx + HalfWidth, cy + HalfWidth)
        };

        sealed class TestLocation : ILocationReadOnly
        {
            public ulong ID { get; init; }
            public ulong ParentID { get; init; }
            public bool Terminal { get; init; }
            public bool OffEdge { get; init; }
            public bool IsVericosityCap { get; init; }
            public bool IsUntraceable { get; init; }
            public IReadOnlyDictionary<string, string> Attributes { get; init; } = new Dictionary<string, string>();
            public long UnscaledZ { get; init; }
            public LocationType TypeCode { get; init; }
            public double Z { get; init; }
            public double? Width { get; init; }
            public string MosaicGeometryWKT { get; init; }
            public string VolumeGeometryWKT { get; init; }

            public bool Equals(ILocationReadOnly other) => other != null && ID == other.ID;
        }
    }
}
