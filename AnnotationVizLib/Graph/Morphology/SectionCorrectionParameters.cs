using System.Collections.Generic;

namespace AnnotationVizLib
{
    /// <summary>
    /// Parameters of the published correction field, fitted by <see cref="JointRegistrationSolver"/>. How the fit works, and
    /// the held-out measurements (RC1, RC2, RPC1, InferiorMonkey; 2026-12-22) behind each value:
    /// <c>Documentation/source/server/section-correction-parameters.md</c>. Update that page when a value changes.
    /// </summary>
    public sealed class JointRegistrationOptions
    {
        /// <summary>
        /// Smallest structure, in locations, the correction builder loads (SQL prefilter <c>dbo.ResidualFieldCandidateLocations</c>).
        /// A process needs three annotations in a row to have a second difference.
        /// </summary>
        public const int MinStructureLocations = 3;

        /// <summary>
        /// Spacings of the nested lattices whose shifts add up to a section's correction, coarse to fine, nm. Every volume
        /// and section uses the same levels (James, 2026-12-30: one method for all volumes). A finer level has nodes only
        /// where annotations of that section lie in the cells around them, so dense areas get fine detail and sparse areas
        /// (the ends of a volume, partly annotated regions) keep the coarse shift. Each spacing is a whole multiple of the
        /// next, so the sum is exactly a bilinear lattice at the finest spacing, which is what is published.
        /// <para>
        /// 6 um finest: a 3 um finest level was no better on NM, CPED, RPC1 and RPC2 (held-out scan, 2026-12-28). 48 um
        /// coarsest: the widest single spacing that was best on any volume tried was 32-64 um (NM, InferiorMonkey;
        /// 2026-12-23). Evidence: <c>Documentation/source/server/section-correction-parameters.md</c>.
        /// </para>
        /// </summary>
        public static readonly double[] LevelPitchesNm = [48000.0, 24000.0, 12000.0, 6000.0];

        /// <summary>Spacing of the published lattice: the finest level. Node (gx, gy) sits at (gx * PitchNm, gy * PitchNm).</summary>
        public static double PitchNm => LevelPitchesNm[LevelPitchesNm.Length - 1];

        /// <summary>
        /// Weights of the membrane penalty between neighbouring nodes of one level on one section (larger: smoother
        /// registration across XY). Every spatial x coarse ridge x fine ridge combination is fit on the non-held-out
        /// structures; the one that best smooths the held-out structures is used. Grid of the 2026-12-28 scan.
        /// </summary>
        public double[] SpatialCandidates { get; set; } = [0.3, 3.0, 30.0];

        /// <summary>Ridge weights of the coarsest level (larger: assumes smaller registration errors).</summary>
        public double[] CoarseRidgeCandidates { get; set; } = [0.01, 0.1, 1.0];

        /// <summary>
        /// Ridge weights of the finer levels. Larger keeps the finer levels near zero, so a few annotations cannot pull a
        /// local shift away from the coarse one.
        /// </summary>
        public double[] FineRidgeCandidates { get; set; } = [0.1, 1.0, 10.0, 100.0];

        /// <summary>A finer-level node exists when at least this many triples centred on its section lie in the cells around it.</summary>
        public int MinFineLevelTriples { get; set; } = 1;

        /// <summary>Huber threshold on a process's second difference (nm) for the robust reweighting.</summary>
        public double HuberNm { get; set; } = 150.0;

        public int IrlsIterations { get; set; } = 3;

        /// <summary>Largest section gap between consecutive annotations of a process that still forms a triple.</summary>
        public int MaxSectionGap { get; set; } = 2;

        /// <summary>Triples whose raw second difference exceeds this are not used (mis-links, branches).</summary>
        public double MaxSecondDifferenceNm { get; set; } = 5000.0;

        /// <summary>Share of structures (by ID hash) held out to choose the ridge and to check the fit helps.</summary>
        public int HeldOutPercent { get; set; } = 15;

        /// <summary>Held-out triples needed before the held-out check is trusted; below it the middle ridge is used.</summary>
        public int MinHeldOutTriples { get; set; } = 500;

        /// <summary>A lattice node is published when at least this many triples touch it.</summary>
        public int MinSupport { get; set; } = 1;

        public int MaxCgIterations { get; set; } = 4000;

        public double CgRelativeTolerance { get; set; } = 1e-7;

        /// <summary>Section held at zero shift (the identity). Null: the median section of the data.</summary>
        public int? PinSection { get; set; }

        /// <summary>Reach of <see cref="Geometry.LatticeInterpolation"/>'s fallback for a point whose cell has no node, nm.</summary>
        public static double KernelRadiusNm => KernelRadiusFor(PitchNm);

        /// <summary>Two lattice steps, so a point one cell outside the annotated area still reaches a node.</summary>
        public static double KernelRadiusFor(double pitchNm) => 2.0 * pitchNm;

        /// <summary>
        /// Damaged sections (the volume block's <c>NonStosSectionNumbers</c>: torn, folded or otherwise left out of
        /// slice-to-volume registration). A damaged section never corrects another section: the main fit uses no
        /// annotation on it and bridges the sections either side. Each damaged section's own shift is fitted
        /// afterwards from its annotations against the corrected sections either side. Empty: no section is damaged.
        /// </summary>
        public IReadOnlyCollection<int> DamagedSections { get; set; } = [];

        /// <summary>A copy that can be given a volume's own <see cref="DamagedSections"/> without changing this one.</summary>
        public JointRegistrationOptions Clone() => (JointRegistrationOptions)MemberwiseClone();
    }
}
