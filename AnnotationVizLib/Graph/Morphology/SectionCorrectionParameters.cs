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
        /// Lattice spacings tried per volume, nm; the one that best smooths the held-out structures is used, as with the
        /// weights below (James's decision, 2026-12-23). Each is twice the one before: on eight volumes (3 to 64 um tried)
        /// the best of these four is within 0.5% of the best of all. Finer ones never did better by more than 0.02 nm.
        /// The median does not see tears and folds, which a wide spacing blurs; damaged sections use the same spacing.
        /// </summary>
        public double[] PitchCandidatesNm { get; set; } = [6000.0, 12000.0, 24000.0, 48000.0];

        /// <summary>
        /// The spacing the volume's published set has now, or null. It is kept unless another candidate lowers the held-out
        /// error by <see cref="PitchChangeGain"/>, so a few edits do not move every published position.
        /// </summary>
        public double? CurrentPitchNm { get; set; }

        /// <summary>
        /// Share by which another spacing must lower the held-out error to replace the current one. Resampling whole
        /// sections moved a difference between two spacings by up to 0.3% of the error (RC1, RPC1), so 0.5% is not chance.
        /// </summary>
        public const double PitchChangeGain = 0.005;

        /// <summary>Lattice spacing of one fit: the unknown per-section shifts sit at (gx * Pitch, gy * Pitch).</summary>
        public double PitchNm { get; set; } = 6000.0;

        /// <summary>
        /// Weights of the membrane penalty between neighbouring lattice nodes on one section, tried per volume
        /// (larger: smoother registration across XY).
        /// </summary>
        public double[] SpatialCandidates { get; set; } = [0.3, 3.0, 30.0];

        /// <summary>
        /// Ridge weights tried per volume (larger: assumes smaller registration errors). Every spatial x ridge pair is
        /// fit on the non-held-out structures; the pair that best smooths the held-out structures is used.
        /// </summary>
        public double[] RidgeCandidates { get; set; } = [0.0001, 0.001, 0.01, 0.1, 1.0];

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
        public double KernelRadiusNm => KernelRadiusFor(PitchNm);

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
