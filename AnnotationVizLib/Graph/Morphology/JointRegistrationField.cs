using Geometry;
using System;
using System.Collections.Generic;
using System.Linq;

namespace AnnotationVizLib
{
    /// <summary>Score of one (spatial weight, coarse ridge, fine ridge) candidate on the held-out structures.</summary>
    public readonly struct RidgeScore(double spatial, double ridge, double fineRidge, double heldOutMedianNm)
    {
        public readonly double Spatial = spatial;
        public readonly double Ridge = ridge;
        public readonly double FineRidge = fineRidge;
        public readonly double HeldOutMedianNm = heldOutMedianNm;
    }

    public sealed class JointRegistrationResult
    {
        /// <summary>The correction field. Empty (identity) when the fit did not improve the held-out structures.</summary>
        public NeighborResidualField Field { get; set; }

        /// <summary>Ridge weight of the coarsest level.</summary>
        public double ChosenRidge { get; set; }

        /// <summary>Ridge weight of the finer levels.</summary>
        public double ChosenFineRidge { get; set; }
        public double ChosenSpatial { get; set; }
        public bool Identity { get; set; }
        public int PinSection { get; set; }
        public int Triples { get; set; }
        public int HeldOutTriples { get; set; }
        public double HeldOutRawMedianNm { get; set; }
        public double HeldOutCorrectedMedianNm { get; set; }
        public IReadOnlyList<RidgeScore> Scores { get; set; }

        /// <summary>Damaged sections the fit was told about (<see cref="JointRegistrationOptions.DamagedSections"/>), ascending.</summary>
        public IReadOnlyList<int> DamagedSections { get; set; } = [];

        /// <summary>Triples centred on a damaged section, which fit the damaged sections' own shifts.</summary>
        public int DamagedTriples { get; set; }

        /// <summary>
        /// Median second difference of the damaged-section triples, against the corrected sections either side, before
        /// and after the damaged sections' own shifts (NaN when there were none). The damaged shifts are published only
        /// when they lower it.
        /// </summary>
        public double DamagedRawMedianNm { get; set; } = double.NaN;
        public double DamagedCorrectedMedianNm { get; set; } = double.NaN;

        /// <summary>
        /// The fit with the chosen ridge on the non-held-out structures only (null when no selection ran). Scoring it
        /// on the held-out structures is an honest estimate of how the published field behaves on new annotations.
        /// </summary>
        public NeighborResidualField SelectionField { get; set; }
    }

    /// <summary>
    /// Three consecutive annotations of one unbranched process: B sits between A (below) and C (above).
    /// </summary>
    public readonly struct ProcessTriple(ulong structureId, int za, Vector2 a, int zb, Vector2 b, int zc, Vector2 c, double alpha)
    {
        public readonly ulong StructureID = structureId;
        public readonly int ZA = za, ZB = zb, ZC = zc;
        public readonly Vector2 A = a, B = b, C = c;

        /// <summary>(zB - zA) / (zC - zA): where B lies between A and C.</summary>
        public readonly double Alpha = alpha;

        /// <summary>B minus the straight line from A to C at B's section (nm).</summary>
        public Vector2 SecondDifference => B - (A * (1 - Alpha)) - (C * Alpha);
    }

    /// <summary>
    /// Per-section registration shifts solved jointly over every section, so that every process is as smooth in Z as
    /// possible after correction.
    /// <para>
    /// Unknowns: one shift e(level, z, gx, gy) per node of each nested lattice (<see cref="JointRegistrationOptions.LevelPitchesNm"/>);
    /// a point's shift is the sum over the levels of the bilinear blend of its four corner nodes, a missing node counting as
    /// zero. Finer levels have nodes only where that section has annotations nearby, so the detail follows annotation
    /// density within each section. For each triple the corrected second difference (B + eB) - (1-a)(A + eA) - a(C + eC)
    /// should be zero. A membrane penalty ties neighbouring nodes of a level, a ridge keeps shifts small where the data are
    /// weak (a separate one for the finer levels), and the pin section is held at zero. The sum is published as one lattice
    /// at the finest spacing (<see cref="Publish"/>), sampled with <see cref="NeighborResidualField.SampleAlways"/>.
    /// Second differences cannot see a shift that changes linearly with Z, so slow drift through the volume (which
    /// is indistinguishable from real tissue tilt) is left alone. Solved by Huber-reweighted least squares
    /// (Jacobi-preconditioned conjugate gradients on the normal equations); X and Y are independent.
    /// </para>
    /// <para>
    /// A field that measures each section against its uncorrected neighbours does not work: with registration error on
    /// every section it estimates e(z) minus the mean of its neighbours' errors, so adjacent sections come out
    /// anti-correlated (about -0.5 on RPC1, RPC2, RC2) and held-out structures get less smooth. Hence one joint solve.
    /// </para>
    /// </summary>
    public static class JointRegistrationSolver
    {
        /// <summary>
        /// Triples of consecutive annotations along each unbranched process, none of them on a damaged section. A damaged
        /// section is skipped as the slice-to-volume registration skips it: the annotations either side form the triple,
        /// and the sections skipped do not count toward <paramref name="maxSectionGap"/>.
        /// </summary>
        public static List<ProcessTriple> CollectTriples(IEnumerable<MorphologyGraph> cells, int maxSectionGap = 2,
            IReadOnlyCollection<int> damagedSections = null)
        {
            ISet<int> damaged = AsSet(damagedSections);
            List<ProcessTriple> triples = [];
            foreach ((MorphologyGraph cell, MorphologyNode[] nodes) in ProcessChains(cells))
            {
                MorphologyNode[] kept = damaged.Count == 0 ? nodes : [.. nodes.Where(n => !damaged.Contains(SectionOf(n)))];
                for (int i = 1; i + 1 < kept.Length; i++)
                {
                    if (TryTriple(cell, kept[i - 1], kept[i], kept[i + 1], maxSectionGap, damaged, out ProcessTriple t))
                        triples.Add(t);
                }
            }
            return triples;
        }

        /// <summary>
        /// Triples centred on an annotation on a damaged section, with A and C the nearest annotations of the process
        /// below and above it on undamaged sections. They fit the damaged sections' own shifts after the main fit.
        /// </summary>
        public static List<ProcessTriple> CollectDamagedTriples(IEnumerable<MorphologyGraph> cells, IReadOnlyCollection<int> damagedSections,
            int maxSectionGap = 2)
        {
            ISet<int> damaged = AsSet(damagedSections);
            List<ProcessTriple> triples = [];
            if (damaged.Count == 0)
                return triples;
            foreach ((MorphologyGraph cell, MorphologyNode[] nodes) in ProcessChains(cells))
            {
                for (int i = 1; i + 1 < nodes.Length; i++)
                {
                    if (!damaged.Contains(SectionOf(nodes[i])))
                        continue;
                    int below = i - 1, above = i + 1;
                    while (below >= 0 && damaged.Contains(SectionOf(nodes[below])))
                        below--;
                    while (above < nodes.Length && damaged.Contains(SectionOf(nodes[above])))
                        above++;
                    if (below < 0 || above >= nodes.Length)
                        continue;
                    if (TryTriple(cell, nodes[below], nodes[i], nodes[above], maxSectionGap, damaged, out ProcessTriple t))
                        triples.Add(t);
                }
            }
            return triples;
        }

        static IEnumerable<(MorphologyGraph Cell, MorphologyNode[] Nodes)> ProcessChains(IEnumerable<MorphologyGraph> cells)
        {
            foreach (MorphologyGraph cell in cells)
            {
                if (cell is null || cell.StructureID == 0)
                    continue;
                foreach (ulong[] process in cell.Processes())
                {
                    if (process.Length >= 3)
                        yield return (cell, [.. process.Select(id => cell.Nodes[id])]);
                }
            }
        }

        static bool TryTriple(MorphologyGraph cell, MorphologyNode a, MorphologyNode b, MorphologyNode c, int maxSectionGap, ISet<int> damaged,
            out ProcessTriple triple)
        {
            triple = default;
            if (IsBranchTriple(cell, a, b, c))
                return false;
            int za = SectionOf(a), zb = SectionOf(b), zc = SectionOf(c);
            if (!WithinGap(za, zb, maxSectionGap, damaged) || !WithinGap(zb, zc, maxSectionGap, damaged))
                return false;
            double alpha = (b.Z - a.Z) / (c.Z - a.Z);
            triple = new ProcessTriple(cell.StructureID, za, a.Center.XY(), zb, b.Center.XY(), zc, c.Center.XY(), alpha);
            return true;
        }

        /// <summary>True when <paramref name="z1"/> is above <paramref name="z0"/> by at most <paramref name="maxSectionGap"/> undamaged sections.</summary>
        static bool WithinGap(int z0, int z1, int maxSectionGap, ISet<int> damaged)
        {
            if (z1 <= z0)
                return false;
            int skipped = 0;
            if (damaged.Count > 0)
            {
                for (int z = z0 + 1; z < z1; z++)
                {
                    if (damaged.Contains(z))
                        skipped++;
                }
            }
            return z1 - z0 - skipped <= maxSectionGap;
        }

        static int SectionOf(MorphologyNode node) => (int)Math.Round(node.UnscaledZ);

        static ISet<int> AsSet(IReadOnlyCollection<int> sections) =>
            sections is null || sections.Count == 0 ? new HashSet<int>() : sections as ISet<int> ?? new HashSet<int>(sections);

        /// <summary>
        /// True when any point of the triple is a branch. <see cref="MorphologyGraph.Processes"/> ends each chain on
        /// the branch it runs into, so a branch is never B but was A or C of the triple next to it.
        /// <para>
        /// Daughter side (branch, d1, d2): the branch centroid is the middle of the merged area, off to one side of
        /// each daughter's centre line, so d1 read as misregistered by about half the gap between the daughters, in
        /// opposite directions for the two daughters.  That is what made the published shift jump at a split.
        /// </para>
        /// <para>
        /// Parent side (p2, p1, branch): the branch is the same object as p1 one section up, so this triple is usually
        /// valid and could be kept.  It is dropped because the merged area often widens or forms two lobes before it
        /// separates, which moves its centroid off the parent's centre line for reasons of shape, not registration;
        /// and because "no branch is ever A, B or C" is a rule a property test can check.  It costs one triple per
        /// split.
        /// </para>
        /// <para>
        /// Curvefit deliberately keeps the branch on its one-link side (<see cref="MorphologyGraph.CurveFitControlMask"/>).
        /// The difference is intended; do not "unify" the two.  This field averages many cells and can afford to lose
        /// that sample to avoid bias, while curvefit fits one chain and would otherwise lose the parent's only fitting
        /// point above its last node.
        /// </para>
        /// </summary>
        internal static bool IsBranchTriple(MorphologyGraph cell, MorphologyNode a, MorphologyNode b, MorphologyNode c) =>
            a.IsBranchAnchor(cell) || b.IsBranchAnchor(cell) || c.IsBranchAnchor(cell);

        /// <summary>True for structures held out of the ridge-selection fit.</summary>
        public static bool IsHeldOut(ulong structureId, int percent) => (structureId * 2654435761UL) % 100UL < (ulong)percent;

        /// <summary>
        /// The field for <paramref name="cells"/>. Damaged sections (<see cref="JointRegistrationOptions.DamagedSections"/>)
        /// are solved in a second pass so a tear or fold on one cannot pull its neighbours: the main fit runs on triples
        /// with no point on a damaged section; then each damaged section's shift is fitted from triples centred on it,
        /// with A and C corrected by the main fit and held fixed. The damaged shifts are kept only when they lower those
        /// triples' median second difference.
        /// </summary>
        public static JointRegistrationResult Solve(IReadOnlyList<MorphologyGraph> cells, JointRegistrationOptions options = null, Action<string> log = null)
        {
            options ??= new JointRegistrationOptions();
            log ??= _ => { };
            IReadOnlyCollection<int> damaged = options.DamagedSections ?? [];
            JointRegistrationResult result = Solve(CollectTriples(cells, options.MaxSectionGap, damaged), options, log);
            result.DamagedSections = [.. damaged.OrderBy(z => z)];
            if (damaged.Count == 0)
                return result;

            List<ProcessTriple> damagedTriples = [.. CollectDamagedTriples(cells, damaged, options.MaxSectionGap)
                .Select(t => Corrected(t, result.Field))
                .Where(t => t.SecondDifference.Magnitude <= options.MaxSecondDifferenceNm)];
            result.DamagedTriples = damagedTriples.Count;
            if (damagedTriples.Count == 0)
            {
                log($"joint registration: {damaged.Count} damaged sections, no triples centred on them");
                return result;
            }

            ISet<int> damagedSet = AsSet(damaged);
            NeighborResidualField own = Fit(damagedTriples, new Weights(result.ChosenSpatial, result.ChosenRidge, result.ChosenFineRidge),
                int.MinValue, options, log, isFixed: z => !damagedSet.Contains(z));
            double before = Median([.. damagedTriples.Select(t => t.SecondDifference.Magnitude)]);
            double after = HeldOutMedian(own, damagedTriples);
            result.DamagedRawMedianNm = before;
            result.DamagedCorrectedMedianNm = after;
            log($"joint registration: {damaged.Count} damaged sections, {damagedTriples.Count} triples centred on them: " +
                $"median second difference {before:F1} -> {after:F1} nm against the corrected sections either side");
            if (!(after < before))
            {
                log("joint registration: the damaged-section shifts do not help; damaged sections get no shift");
                return result;
            }

            result.Field = NeighborResidualField.FromLattice(
                [.. result.Field.EnumerateNodes(), .. own.EnumerateNodes().Where(n => damagedSet.Contains(n.Z))],
                JointRegistrationOptions.PitchNm, JointRegistrationOptions.KernelRadiusNm);
            return result;
        }

        /// <summary><paramref name="t"/> with A and C moved by <paramref name="field"/>, B unchanged.</summary>
        static ProcessTriple Corrected(ProcessTriple t, NeighborResidualField field) => new(
            t.StructureID,
            t.ZA, t.A + (field.Sample(t.A, t.ZA) ?? Vector2.Zero),
            t.ZB, t.B,
            t.ZC, t.C + (field.Sample(t.C, t.ZC) ?? Vector2.Zero),
            t.Alpha);

        /// <summary>
        /// The field for <paramref name="allTriples"/>. The membrane weight and the two ridges are the candidates that best
        /// smooth the held-out structures; the final fit then uses every structure.
        /// </summary>
        public static JointRegistrationResult Solve(IReadOnlyList<ProcessTriple> allTriples, JointRegistrationOptions options = null, Action<string> log = null)
        {
            options ??= new JointRegistrationOptions();
            log ??= _ => { };
            List<ProcessTriple> triples = [.. allTriples.Where(t => t.SecondDifference.Magnitude <= options.MaxSecondDifferenceNm)];
            if (triples.Count == 0)
            {
                log("joint registration: no process triples; publishing the identity");
                return new JointRegistrationResult { Field = Empty(), Identity = true, Scores = [] };
            }

            int pin = options.PinSection ?? Median(triples.Select(t => (double)t.ZB).ToArray(), round: true);
            List<ProcessTriple> train = [.. triples.Where(t => !IsHeldOut(t.StructureID, options.HeldOutPercent))];
            List<ProcessTriple> held = [.. triples.Where(t => IsHeldOut(t.StructureID, options.HeldOutPercent))];
            double rawHeld = held.Count > 0 ? Median(held.Select(t => t.SecondDifference.Magnitude).ToArray()) : double.NaN;
            log($"joint registration: {triples.Count} triples ({train.Count} fit, {held.Count} held out), pin section {pin}, " +
                $"levels {string.Join(", ", JointRegistrationOptions.LevelPitchesNm)} nm");

            Selection chosen;
            List<RidgeScore> scores = [];
            // Even with a single candidate the held-out fit runs: it is the do-no-harm check.
            if (held.Count >= options.MinHeldOutTriples)
            {
                chosen = SelectWeights(train, held, rawHeld, pin, options, scores, log);
            }
            else
            {
                chosen = new Selection(new Weights(Middle(options.SpatialCandidates, 30.0), Middle(options.CoarseRidgeCandidates, 0.1),
                    Middle(options.FineRidgeCandidates, 10.0)), double.NaN, null);
                log($"joint registration: {held.Count} held-out triples is too few to choose from; using {chosen.Weights}");
            }

            bool identity = held.Count >= options.MinHeldOutTriples && !(chosen.HeldOutMedianNm < rawHeld);
            NeighborResidualField field;
            if (identity)
            {
                log("joint registration: no candidate improves the held-out structures; publishing the identity");
                field = Empty();
            }
            else
            {
                field = Fit(triples, chosen.Weights, pin, options, log);
                log($"joint registration: final fit on all triples, {chosen.Weights}, {field.CellCount} published nodes");
            }

            return new JointRegistrationResult
            {
                Field = field, Identity = identity, ChosenRidge = chosen.Weights.CoarseRidge, ChosenFineRidge = chosen.Weights.FineRidge,
                ChosenSpatial = chosen.Weights.Spatial, PinSection = pin, Triples = triples.Count, HeldOutTriples = held.Count,
                HeldOutRawMedianNm = rawHeld, HeldOutCorrectedMedianNm = chosen.HeldOutMedianNm, Scores = scores, SelectionField = chosen.Field
            };
        }

        /// <summary>Membrane weight and ridges of one fit.</summary>
        public readonly struct Weights(double spatial, double coarseRidge, double fineRidge)
        {
            public double Spatial { get; } = spatial;
            public double CoarseRidge { get; } = coarseRidge;
            public double FineRidge { get; } = fineRidge;

            public override string ToString() => $"spatial {Spatial} ridge {CoarseRidge} fine ridge {FineRidge}";
        }

        /// <summary>The best weights, with their field from the non-held-out structures.</summary>
        internal sealed class Selection(Weights weights, double heldOutMedianNm, NeighborResidualField field)
        {
            public Weights Weights { get; } = weights;
            public double HeldOutMedianNm { get; } = heldOutMedianNm;
            public NeighborResidualField Field { get; } = field;
        }

        static Selection SelectWeights(IReadOnlyList<ProcessTriple> train, IReadOnlyList<ProcessTriple> held, double rawHeld, int pin,
            JointRegistrationOptions options, List<RidgeScore> scores, Action<string> log)
        {
            Weights[] grid = [.. from s in Candidates(options.SpatialCandidates, 30.0)
                                 from c in Candidates(options.CoarseRidgeCandidates, 0.1)
                                 from f in Candidates(options.FineRidgeCandidates, 10.0)
                                 select new Weights(s, c, f)];
            double[] heldOut = new double[grid.Length];
            Selection best = null;
            object logLock = new();
            void Locked(string msg)
            {
                lock (logLock)
                    log(msg);
            }
            int parallel = ParallelFits(grid.Length, train, log);
            // Only the best field so far is kept: a published field holds about a hundred bytes per node.
            System.Threading.Tasks.Parallel.For(0, grid.Length, new System.Threading.Tasks.ParallelOptions { MaxDegreeOfParallelism = parallel }, k =>
            {
                NeighborResidualField field = Fit(train, grid[k], pin, options, Locked);
                double median = HeldOutMedian(field, held);
                lock (logLock)
                {
                    heldOut[k] = median;
                    if (best == null || median < best.HeldOutMedianNm || (median == best.HeldOutMedianNm && k < Array.IndexOf(grid, best.Weights)))
                        best = new Selection(grid[k], median, field);
                }
            });
            for (int k = 0; k < grid.Length; k++)
            {
                scores.Add(new RidgeScore(grid[k].Spatial, grid[k].CoarseRidge, grid[k].FineRidge, heldOut[k]));
                log($"joint registration: {grid[k]}: held-out second difference median {heldOut[k]:F1} nm (uncorrected {rawHeld:F1} nm)");
            }

            log($"joint registration: chosen {best.Weights}, held-out median {best.HeldOutMedianNm:F2} nm");
            return best;
        }

        /// <summary>
        /// Selection fits run side by side: at most half the processors (the other half serves requests), and no more than
        /// half the free physical memory holds (net9.0 and later; net48 has no figure, so only the processor bound applies).
        /// </summary>
        static int ParallelFits(int fits, IReadOnlyList<ProcessTriple> train, Action<string> log)
        {
            int byCpu = Math.Max(1, Environment.ProcessorCount / 2);
            int parallel = Math.Min(fits, byCpu);
#if NET
            long perFit = EstimatedFitBytes(train);
            GCMemoryInfo memory = GC.GetGCMemoryInfo();
            long free = Math.Max(0, memory.TotalAvailableMemoryBytes - memory.MemoryLoadBytes) / 2;
            int byMemory = (int)Math.Max(1, Math.Min(int.MaxValue, free / Math.Max(1, perFit)));
            parallel = Math.Min(parallel, byMemory);
            log($"joint registration: {parallel} fits in parallel ({byCpu} by processors, {byMemory} by memory: " +
                $"{free / (1L << 30)} GB usable, about {perFit / (1L << 20)} MB per fit)");
#else
            log($"joint registration: {parallel} fits in parallel");
#endif
            return parallel;
        }

        /// <summary>
        /// Peak memory of one fit: its row arrays (a column index and a coefficient for each of 12 corners per level) and
        /// the published lattice, whose size follows from the coarse cells that hold annotations (<see cref="Publish"/>).
        /// </summary>
        static long EstimatedFitBytes(IReadOnlyList<ProcessTriple> triples)
        {
            double[] P = JointRegistrationOptions.LevelPitchesNm;
            long rowBytes = 12L * P.Length * (sizeof(int) + sizeof(double));
            HashSet<(int, int, int)> cells = [];
            foreach (ProcessTriple t in triples)
            {
                cells.Add((t.ZA, (int)Math.Floor(t.A.X / P[0]), (int)Math.Floor(t.A.Y / P[0])));
                cells.Add((t.ZB, (int)Math.Floor(t.B.X / P[0]), (int)Math.Floor(t.B.Y / P[0])));
                cells.Add((t.ZC, (int)Math.Floor(t.C.X / P[0]), (int)Math.Floor(t.C.Y / P[0])));
            }
            long nodesPerCell = (long)Math.Pow(Math.Round(P[0] / P[P.Length - 1]) + 1, 2);
            return triples.Count * rowBytes + cells.Count * nodesPerCell * BytesPerPublishedNode;
        }

        /// <summary>
        /// Memory of one published node: two dictionary entries (offset and votes) keyed by (z, gx, gy). PROVISIONAL: from
        /// the entry sizes; measure the working set of a published RC2 field to settle it.
        /// </summary>
        const long BytesPerPublishedNode = 128;

        static double[] Candidates(double[] values, double fallback) => values is { Length: > 0 } ? values : [fallback];

        static double Middle(double[] values, double fallback) => values is { Length: > 0 } ? values[values.Length / 2] : fallback;

        static NeighborResidualField Empty() =>
            NeighborResidualField.FromLattice([], JointRegistrationOptions.PitchNm, JointRegistrationOptions.KernelRadiusNm);

        /// <summary>Median corrected second difference of <paramref name="triples"/> under <paramref name="field"/>.</summary>
        public static double HeldOutMedian(NeighborResidualField field, IReadOnlyList<ProcessTriple> triples)
        {
            if (triples.Count == 0)
                return double.NaN;
            double[] m = new double[triples.Count];
            for (int i = 0; i < triples.Count; i++)
            {
                ProcessTriple t = triples[i];
                Vector2 a = t.A + (field.Sample(t.A, t.ZA) ?? Vector2.Zero);
                Vector2 b = t.B + (field.Sample(t.B, t.ZB) ?? Vector2.Zero);
                Vector2 c = t.C + (field.Sample(t.C, t.ZC) ?? Vector2.Zero);
                m[i] = (b - (a * (1 - t.Alpha)) - (c * t.Alpha)).Magnitude;
            }
            return Median(m);
        }

        static int Median(double[] v, bool round)
        {
            Array.Sort(v);
            return (int)Math.Round(v[v.Length / 2]);
        }

        static double Median(double[] v)
        {
            if (v.Length == 0)
                return double.NaN;
            Array.Sort(v);
            return v.Length % 2 == 1 ? v[v.Length / 2] : 0.5 * (v[v.Length / 2 - 1] + v[v.Length / 2]);
        }

        /// <summary>
        /// One robust least-squares fit over the nested levels; returns the published lattice (<see cref="Publish"/>). A
        /// triple point on a section <paramref name="isFixed"/> accepts adds no unknowns: its position is taken as already
        /// corrected.
        /// </summary>
        public static NeighborResidualField Fit(IReadOnlyList<ProcessTriple> triples, Weights weights, int pin, JointRegistrationOptions options,
            Action<string> log = null, Func<int, bool> isFixed = null)
        {
            double[] P = JointRegistrationOptions.LevelPitchesNm;
            int L = P.Length, slotWidth = 4 * L, W = 3 * slotWidth;
            Dictionary<(int L, int Z, int Gx, int Gy), int> index = [];
            List<(int L, int Z, int Gx, int Gy)> keys = [];
            int R = triples.Count;
            int[] cols = new int[R * W];
            double[] coef = new double[R * W];
            double[] bx = new double[R], by = new double[R];

            // A finer-level node exists only where enough triples centred on its section lie in the cells around it.
            Dictionary<(int L, int Z, int Gx, int Gy), int> centred = [];
            foreach (ProcessTriple t in triples)
            {
                for (int l = 1; l < L; l++)
                {
                    int gx = (int)Math.Floor(t.B.X / P[l]), gy = (int)Math.Floor(t.B.Y / P[l]);
                    for (int i = 0; i < 4; i++)
                    {
                        var k = (l, t.ZB, gx + (i & 1), gy + (i >> 1));
                        centred[k] = (centred.TryGetValue(k, out int n) ? n : 0) + 1;
                    }
                }
            }

            // Coarsest cells holding a point of a section that is solved for: the published lattice covers these.
            HashSet<(int Z, int Gx, int Gy)> occupied = [];
            void Corners(int row, int slot, int z, Vector2 p, double scale)
            {
                for (int l = 0; l < L; l++)
                {
                    double fx = p.X / P[l], fy = p.Y / P[l];
                    int gx = (int)Math.Floor(fx), gy = (int)Math.Floor(fy);
                    double tx = fx - gx, ty = fy - gy;
                    if (l == 0)
                        occupied.Add((z, gx, gy));
                    for (int i = 0; i < 4; i++)
                    {
                        var k = (l, z, gx + (i & 1), gy + (i >> 1));
                        if (l > 0 && (!centred.TryGetValue(k, out int n) || n < options.MinFineLevelTriples))
                            continue;
                        if (!index.TryGetValue(k, out int c))
                        {
                            c = keys.Count;
                            index[k] = c;
                            keys.Add(k);
                        }
                        int o = row * W + slot * slotWidth + l * 4 + i;
                        cols[o] = c;
                        coef[o] = scale * ((i & 1) == 1 ? tx : 1 - tx) * ((i >> 1) == 1 ? ty : 1 - ty);
                    }
                }
            }

            // A fixed point, or a corner with no node, keeps a valid column index (B's coarsest corner) with a zero coefficient.
            for (int r = 0; r < R; r++)
            {
                ProcessTriple t = triples[r];
                Corners(r, 1, t.ZB, t.B, 1.0);
                if (isFixed?.Invoke(t.ZA) != true)
                    Corners(r, 0, t.ZA, t.A, -(1 - t.Alpha));
                if (isFixed?.Invoke(t.ZC) != true)
                    Corners(r, 2, t.ZC, t.C, -t.Alpha);
                int b = cols[r * W + slotWidth];
                for (int j = r * W; j < r * W + W; j++)
                {
                    if (coef[j] == 0)
                        cols[j] = b;
                }
                Vector2 d = t.SecondDifference;
                bx[r] = -d.X;
                by[r] = -d.Y;
            }

            int N = keys.Count;
            int[] support = new int[N];
            for (int r = 0; r < R; r++)
            {
                HashSet<int> seen = [];
                for (int j = r * W; j < r * W + W; j++)
                    if (coef[j] != 0 && seen.Add(cols[j]))
                        support[cols[j]]++;
            }

            List<(int, int)> edges = [];
            double[] ridgeDiag = new double[N];
            for (int i = 0; i < N; i++)
            {
                (int l, int z, int gx, int gy) = keys[i];
                if (index.TryGetValue((l, z, gx + 1, gy), out int j))
                    edges.Add((i, j));
                if (index.TryGetValue((l, z, gx, gy + 1), out j))
                    edges.Add((i, j));
                ridgeDiag[i] = z == pin ? PinRidge : l == 0 ? weights.CoarseRidge : weights.FineRidge;
            }

            double[] w = new double[R];
            for (int r = 0; r < R; r++)
                w[r] = 1.0;
            double[] ex = new double[N], ey = new double[N];
            NormalOperator op = new(cols, coef, R, N, W, edges, weights.Spatial, ridgeDiag);
            for (int it = 0; it < Math.Max(1, options.IrlsIterations); it++)
            {
                op.Weights = w;
                int nx = 0, ny = 0;
                System.Threading.Tasks.Parallel.Invoke(
                    () => nx = op.Solve(bx, ex, options.MaxCgIterations, options.CgRelativeTolerance),
                    () => ny = op.Solve(by, ey, options.MaxCgIterations, options.CgRelativeTolerance));
                double[] res = new double[R];
                for (int r = 0; r < R; r++)
                {
                    double ax = 0, ay = 0;
                    for (int j = r * W; j < r * W + W; j++)
                    {
                        ax += coef[j] * ex[cols[j]];
                        ay += coef[j] * ey[cols[j]];
                    }
                    res[r] = Math.Sqrt((ax - bx[r]) * (ax - bx[r]) + (ay - by[r]) * (ay - by[r]));
                    w[r] = res[r] <= options.HuberNm ? 1.0 : options.HuberNm / res[r];
                }
                log?.Invoke($"joint registration: {weights} pass {it + 1}: {N} unknowns, {R} triples, CG {nx}/{ny} iterations, " +
                            $"median corrected second difference {Median(res):F1} nm");
            }

            Dictionary<(int L, int Z, int Gx, int Gy), (Vector2 Offset, int Support)> nodes = [];
            for (int i = 0; i < N; i++)
            {
                if (support[i] >= options.MinSupport)
                    nodes[keys[i]] = (new Vector2(ex[i], ey[i]), support[i]);
            }
            return Publish(nodes, occupied);
        }

        /// <summary>Ridge of the pin section's nodes: large enough that the pin stays at zero shift.</summary>
        const double PinRidge = 1e4;

        /// <summary>
        /// The sum of the levels as one lattice at the finest spacing. Each spacing is a whole multiple of the next, so a
        /// coarse cell's bilinear blend restricted to a finest cell is bilinear in it, and sampling the published lattice
        /// inside an <paramref name="occupied"/> coarsest cell gives the sum exactly. Every finest node of those cells is
        /// published; its offset is the sum of the levels there, a missing node counting as zero. Its votes are the triples
        /// touching the finest-level node there, or 1 where only a coarser level reaches. Points outside those cells are
        /// sampled from the published nodes nearby, as on any lattice.
        /// </summary>
        internal static NeighborResidualField Publish(IReadOnlyDictionary<(int L, int Z, int Gx, int Gy), (Vector2 Offset, int Support)> nodes,
            IEnumerable<(int Z, int Gx, int Gy)> occupied)
        {
            double[] P = JointRegistrationOptions.LevelPitchesNm;
            int L = P.Length, finest = L - 1;
            int[] ratio = new int[L];
            for (int l = 0; l < L; l++)
            {
                double q = P[l] / P[finest];
                ratio[l] = (int)Math.Round(q);
                if (ratio[l] < 1 || Math.Abs(q - ratio[l]) > 1e-9 || (l > 0 && ratio[l - 1] % ratio[l] != 0))
                    throw new InvalidOperationException($"Lattice levels {string.Join(", ", P)} nm must each be a whole multiple of the next.");
            }

            HashSet<(int Z, int Gx, int Gy)> published = [];
            foreach ((int z, int gx, int gy) in occupied)
            {
                int k = ratio[0];
                for (int fx = gx * k; fx <= (gx + 1) * k; fx++)
                    for (int fy = gy * k; fy <= (gy + 1) * k; fy++)
                        published.Add((z, fx, fy));
            }

            Vector2 At(int z, int fx, int fy)
            {
                double x = 0, y = 0;
                for (int l = 0; l < L; l++)
                {
                    int k = ratio[l];
                    int gx = FloorDiv(fx, k), gy = FloorDiv(fy, k);
                    double tx = (fx - gx * k) / (double)k, ty = (fy - gy * k) / (double)k;
                    for (int i = 0; i < 4; i++)
                    {
                        if (!nodes.TryGetValue((l, z, gx + (i & 1), gy + (i >> 1)), out var n))
                            continue;
                        double q = ((i & 1) == 1 ? tx : 1 - tx) * ((i >> 1) == 1 ? ty : 1 - ty);
                        x += q * n.Offset.X;
                        y += q * n.Offset.Y;
                    }
                }
                return new Vector2(x, y);
            }

            List<(int Z, int Gx, int Gy, Vector2 Offset, int Votes)> lattice = new(published.Count);
            foreach ((int z, int fx, int fy) in published)
            {
                int votes = nodes.TryGetValue((finest, z, fx, fy), out var fine) ? Math.Max(1, fine.Support) : 1;
                lattice.Add((z, fx, fy, At(z, fx, fy), votes));
            }
            return NeighborResidualField.FromLattice(lattice, JointRegistrationOptions.PitchNm, JointRegistrationOptions.KernelRadiusNm);
        }

        static int FloorDiv(int a, int b) => a >= 0 ? a / b : -((-a + b - 1) / b);

        /// <summary>
        /// x -> (A' W A + s L + diag(ridge)) x for the triple rows A (<c>width</c> entries each: three points, four corners
        /// per level), the lattice graph Laplacian L and the ridge; solved by Jacobi-preconditioned conjugate gradients.
        /// </summary>
        sealed class NormalOperator(int[] cols, double[] coef, int rows, int n, int width, List<(int A, int B)> edges, double spatial, double[] ridge)
        {
            public double[] Weights { get; set; }

            void Apply(double[] x, double[] y)
            {
                for (int i = 0; i < n; i++)
                    y[i] = ridge[i] * x[i];
                for (int r = 0; r < rows; r++)
                {
                    int o = r * width;
                    double t = 0;
                    for (int j = 0; j < width; j++)
                        t += coef[o + j] * x[cols[o + j]];
                    t *= Weights[r];
                    for (int j = 0; j < width; j++)
                        y[cols[o + j]] += coef[o + j] * t;
                }
                foreach ((int a, int b) in edges)
                {
                    double d = spatial * (x[a] - x[b]);
                    y[a] += d;
                    y[b] -= d;
                }
            }

            double[] Diagonal()
            {
                double[] d = new double[n];
                for (int i = 0; i < n; i++)
                    d[i] = ridge[i];
                for (int r = 0; r < rows; r++)
                {
                    int o = r * width;
                    for (int j = 0; j < width; j++)
                        d[cols[o + j]] += Weights[r] * coef[o + j] * coef[o + j];
                }
                foreach ((int a, int b) in edges)
                {
                    d[a] += spatial;
                    d[b] += spatial;
                }
                return d;
            }

            /// <summary>Solves for one component in place, warm-started from <paramref name="x"/>; returns iterations.</summary>
            public int Solve(double[] rhsRows, double[] x, int maxIterations, double tolerance)
            {
                double[] b = new double[n];
                for (int r = 0; r < rows; r++)
                {
                    int o = r * width;
                    double t = Weights[r] * rhsRows[r];
                    for (int j = 0; j < width; j++)
                        b[cols[o + j]] += coef[o + j] * t;
                }
                double[] diag = Diagonal();
                double[] ax = new double[n], rr = new double[n], z = new double[n], p = new double[n], ap = new double[n];
                Apply(x, ax);
                double bnorm = 0, rz = 0;
                for (int i = 0; i < n; i++)
                {
                    rr[i] = b[i] - ax[i];
                    z[i] = rr[i] / diag[i];
                    p[i] = z[i];
                    rz += rr[i] * z[i];
                    bnorm += b[i] * b[i];
                }
                bnorm = Math.Sqrt(bnorm);
                if (bnorm == 0)
                    return 0;
                for (int k = 1; k <= maxIterations; k++)
                {
                    Apply(p, ap);
                    double pap = 0;
                    for (int i = 0; i < n; i++)
                        pap += p[i] * ap[i];
                    if (pap <= 0)
                        return k;
                    double alpha = rz / pap;
                    double rnorm = 0, rzNew = 0;
                    for (int i = 0; i < n; i++)
                    {
                        x[i] += alpha * p[i];
                        rr[i] -= alpha * ap[i];
                        rnorm += rr[i] * rr[i];
                    }
                    if (Math.Sqrt(rnorm) <= tolerance * bnorm)
                        return k;
                    for (int i = 0; i < n; i++)
                    {
                        z[i] = rr[i] / diag[i];
                        rzNew += rr[i] * z[i];
                    }
                    double beta = rzNew / rz;
                    rz = rzNew;
                    for (int i = 0; i < n; i++)
                        p[i] = z[i] + beta * p[i];
                }
                return maxIterations;
            }
        }
    }
}
