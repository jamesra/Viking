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

        /// <summary>Lattice spacing of the unknown per-section shifts. Nodes sit at (gx * Pitch, gy * Pitch).</summary>
        public double PitchNm { get; set; } = 4000.0;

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
        public double KernelRadiusNm => 2.0 * PitchNm;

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

    /// <summary>
    /// Parameters of the older pooled leave-one-out field (<see cref="NeighborResidualField.Build"/>), which Hamr uses when it
    /// builds a field in process. The grid, radius and votes are also the fallbacks for correction files that don't record
    /// their own; SectionVectorField and PublishedCorrectionSet repeat them (that project does not reference this one).
    /// PROVISIONAL: the measurements in <c>Documentation/source/server/section-correction-parameters.md</c> don't support this
    /// field. It left held-out processes rougher than no correction on RC1, RC2 and RPC1.
    /// </summary>
    public static class PooledFieldParameters
    {
        /// <summary>Lattice node spacing, nm.</summary>
        public const double GridSizeNm = 2000.0;

        /// <summary>Reach of a node's residual votes, nm.</summary>
        public const double KernelRadiusNm = 8000.0;

        /// <summary>Votes a node needs before it is kept.</summary>
        public const int MinAnnotationVotes = 3;

        /// <summary>
        /// Residuals longer than this, nm, are dropped as bad links. Measured: residuals are under 2.5 um or over 20 um, with
        /// almost nothing between.
        /// </summary>
        public const double MaxResidualMagnitudeNm = 5000.0;

        /// <summary>Gaussian vote weight sigma as a fraction of <see cref="KernelRadiusNm"/>.</summary>
        public const double KernelSigmaFraction = 0.5;

        /// <summary>Weight of a one-sided (process tip) residual relative to a two-sided one. The data can't tell 0 from 1.</summary>
        public const double OneSidedVoteWeight = 0.5;
    }
}
