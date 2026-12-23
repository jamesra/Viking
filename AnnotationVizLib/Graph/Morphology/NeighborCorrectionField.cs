using Geometry;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace AnnotationVizLib
{
    /// <summary>
    /// A section correction field in memory: one lattice of XY shifts per section, fitted by
    /// <see cref="JointRegistrationSolver"/> or loaded from a published set, and sampled at annotation centroids.
    /// </summary>
    public sealed class NeighborResidualField
    {
        readonly Dictionary<(int Z, int Gx, int Gy), Vector2> _offset;
        readonly Dictionary<(int Z, int Gx, int Gy), int> _annotationVotes;
        readonly double _pitchNm;
        readonly double _kernelRadiusNm;

        NeighborResidualField(
            Dictionary<(int Z, int Gx, int Gy), Vector2> offset,
            Dictionary<(int Z, int Gx, int Gy), int> annotationVotes,
            double pitchNm,
            double kernelRadiusNm)
        {
            if (!(pitchNm > 0) || !(kernelRadiusNm > 0))
                throw new ArgumentOutOfRangeException(nameof(pitchNm), $"A correction lattice needs a positive pitch and kernel radius, got {pitchNm} and {kernelRadiusNm} nm.");
            _offset = offset;
            _annotationVotes = annotationVotes;
            _pitchNm = pitchNm;
            _kernelRadiusNm = kernelRadiusNm;
        }

        public int CellCount => _offset.Count;

        public double PitchNm => _pitchNm;

        public double PublishedKernelRadiusNm => _kernelRadiusNm;

        public IEnumerable<(int Z, int Gx, int Gy, Vector2 Offset, int Votes)> EnumerateNodes()
        {
            foreach (KeyValuePair<(int Z, int Gx, int Gy), Vector2> kv in _offset)
            {
                int n = _annotationVotes.TryGetValue(kv.Key, out int votes) ? votes : 0;
                yield return (kv.Key.Z, kv.Key.Gx, kv.Key.Gy, kv.Value, n);
            }
        }

        /// <summary>
        /// A field from lattice nodes. Sampling uses <paramref name="pitchNm"/> and <paramref name="kernelRadiusNm"/>, which
        /// must be the ones the nodes were fitted with.
        /// </summary>
        public static NeighborResidualField FromLattice(
            IEnumerable<(int Z, int Gx, int Gy, Vector2 Offset, int Votes)> nodes,
            double pitchNm,
            double kernelRadiusNm)
        {
            Dictionary<(int Z, int Gx, int Gy), Vector2> offset = [];
            Dictionary<(int Z, int Gx, int Gy), int> votes = [];
            if (nodes != null)
            {
                foreach ((int Z, int Gx, int Gy, Vector2 Offset, int Votes) node in nodes)
                {
                    // Votes is the number of triples that touch the node.
                    if (node.Votes < 1)
                        continue;
                    var key = (node.Z, node.Gx, node.Gy);
                    offset[key] = node.Offset;
                    votes[key] = node.Votes;
                }
            }

            return new NeighborResidualField(offset, votes, pitchNm, kernelRadiusNm);
        }

        /// <summary>
        /// Consensus correction offset (predicted − actual) at (xy, section).
        /// Null when the query is outside compact support. Apply the returned vector directly.
        /// </summary>
        public Vector2? Sample(Vector2 xy, int sectionZ)
        {
            (Vector2 offset, bool trusted) = SampleAlways(xy, sectionZ);
            return trusted ? offset : null;
        }

        /// <summary>
        /// Always returns an offset. <c>trusted</c> is true inside compact support (occupied 2×2 cell or IDW within the kernel).
        /// Outside support the offset is identity (0, 0).
        /// </summary>
        /// <remarks>
        /// <see cref="LatticeInterpolation.Sample"/>, shared with the service's <c>SectionVectorField</c> and the clients'
        /// <c>SectionLatticeField</c>. A node counts only when at least one annotation voted for it.
        /// </remarks>
        public (Vector2 Offset, bool Trusted) SampleAlways(Vector2 xy, int sectionZ)
        {
            bool TryGet(int gx, int gy, out Vector2 t)
            {
                var key = (sectionZ, gx, gy);
                if (_offset.TryGetValue(key, out t) &&
                    _annotationVotes.TryGetValue(key, out int n) &&
                    n >= 1)
                    return true;
                t = Vector2.Zero;
                return false;
            }

            return LatticeInterpolation.Sample(xy, _pitchNm, _kernelRadiusNm, TryGet);
        }

        /// <summary>
        /// One line of consensus stats per occupied section for console A/B.
        /// </summary>
        public IEnumerable<string> DescribeSections()
        {
            foreach (IGrouping<int, KeyValuePair<(int Z, int Gx, int Gy), Vector2>> group in
                     _offset.GroupBy(kv => kv.Key.Z).OrderBy(g => g.Key))
            {
                int z = group.Key;
                int cells = group.Count();
                double[] mags = [.. group.Select(kv => kv.Value.Magnitude)];
                Array.Sort(mags);
                double medianMag = mags[mags.Length / 2];
                int annotationVotes = group.Sum(kv => _annotationVotes.TryGetValue(kv.Key, out int n) ? n : 0);
                yield return $"Z={z} gridSquares={cells} annotationVotes={annotationVotes} median|r|={medianMag:F1}nm";
            }
        }

    }

    /// <summary>
    /// Outcome of <see cref="MorphologyGraph.ApplyResidualField"/>: which Location IDs had a successful
    /// field sample (including a true zero residual).
    /// </summary>
    public sealed class NeighborCorrectionResult
    {
        public static NeighborCorrectionResult Skipped { get; } = new(false, []);

        public NeighborCorrectionResult(bool applied, HashSet<ulong> handledLocationIds)
        {
            Applied = applied;
            HandledLocationIds = handledLocationIds ?? [];
        }

        /// <summary>False when the field or the graph was empty and no sampling ran.</summary>
        public bool Applied { get; }

        /// <summary>Location IDs where <c>Sample</c> succeeded (zero residual still counts as handled).</summary>
        public HashSet<ulong> HandledLocationIds { get; }
    }

    partial class MorphologyGraph
    {
        /// <summary>
        /// Apply a published field to each target cell: a rigid XY translation of every annotation, sampled at its centroid,
        /// that also moves the child subgraphs attached to it. CurveFit is a separate later pass, not a fallback for
        /// unsampled points.
        /// </summary>
        public static NeighborCorrectionResult ApplyResidualField(
            MorphologyGraph root,
            NeighborResidualField field,
            double? maxOffsetNm = null)
        {
            if (root is null || field is null || field.CellCount == 0)
                return NeighborCorrectionResult.Skipped;

            List<MorphologyGraph> targets = [.. root.Subgraphs.Values.Where(sg => sg.StructureID != 0)];
            if (targets.Count == 0 && root.StructureID != 0 && root.Nodes.Count > 0)
                targets.Add(root);

            if (targets.Count == 0)
                return NeighborCorrectionResult.Skipped;

            ConcurrentBag<ulong> handled = [];
            int nodesTranslated = 0;
            Parallel.ForEach(targets, cell =>
            {
                int translated = ApplyNeighborCorrectionToCell(cell, field, maxOffsetNm, handled);
                Interlocked.Add(ref nodesTranslated, translated);
            });

            root._RTree = null;
            root._NodesByZ = null;
            root.ResetCachedMeasurements();
            Console.WriteLine($"Residual-field correction (published): handled {handled.Count} annotations ({nodesTranslated} translated)");
            return new NeighborCorrectionResult(true, [.. handled]);
        }

        /// <summary>
        /// Sample the residual field at each cell location centroid and rigidly translate that annotation
        /// plus child subgraphs whose nearest parent location is that node.
        /// Adds every successfully sampled Location ID to <paramref name="handled"/> (including zero residual).
        /// </summary>
        static int ApplyNeighborCorrectionToCell(
            MorphologyGraph cell,
            NeighborResidualField field,
            double? maxOffsetNm,
            ConcurrentBag<ulong> handled)
        {
            int translated = 0;
            foreach (MorphologyNode node in cell.Nodes.Values)
            {
                int sectionZ = (int)Math.Round(node.UnscaledZ);
                // Sample returns consensus (predicted − actual); apply directly.
                Vector2? correction = field.Sample(node.Center.XY(), sectionZ);
                if (correction is null)
                    continue;

                handled.Add(node.Key);

                Vector2 offset = ClampProcessOffset(node, correction.Value, maxOffsetNm);
                if (offset.Magnitude <= Tolerance.Epsilon)
                    continue;

                TranslateNodeAndAttachedSubgraphs(cell, node, offset);
                translated++;
            }

            cell._RTree = null;
            cell._NodesByZ = null;
            cell.ResetCachedMeasurements();
            return translated;
        }
    }
}
