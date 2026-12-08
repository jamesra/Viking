#nullable enable

using System;

namespace Viking.VolumeModel
{
    /// <summary>
    /// The numbers Nornir writes in a crushed PNG tile's <c>nornir_crush</c> chunk that say how that tile's codes became counts.
    /// Any of them may be missing; null is "not in the chunk, or not a usable number".
    /// <para>
    /// Nornir's chunk holds the <c>CrushParams</c> the tile was quantized with (<c>step</c>, <c>offset</c>; a coarse level's
    /// chunk holds that level's own) and, once TileGains has run, the tile's <c>gain</c> with <c>effective_step</c> =
    /// <c>step / gain</c> and <c>effective_offset</c> = <c>(step / 2 + offset) / gain</c>. The effective pair already contains the
    /// gain and the half-step: gain-corrected counts are <c>code * effective_step + effective_offset</c>
    /// (nornir <c>tile_gains.stamp_gain_png</c>, <c>noise_crush.level_chunk_text</c>).
    /// </para>
    /// </summary>
    /// <remarks>A class with value equality rather than a record: VolumeModel's net48 build has no <c>IsExternalInit</c>.</remarks>
    public sealed class TileCrushChunk(double? Gain = null, double? Step = null, double? Offset = null,
                                       double? EffectiveStep = null, double? EffectiveOffset = null) : IEquatable<TileCrushChunk>
    {
        /// <summary>The tile's brightness gain (TileGains); corrected counts are the stored counts divided by it.</summary>
        public double? Gain { get; } = Gain;

        /// <summary>Counts per code the tile was quantized with.</summary>
        public double? Step { get; } = Step;

        /// <summary>Counts below the tile's first code.</summary>
        public double? Offset { get; } = Offset;

        /// <summary><c>step / gain</c>: gain-corrected counts per code.</summary>
        public double? EffectiveStep { get; } = EffectiveStep;

        /// <summary><c>(step / 2 + offset) / gain</c>: gain-corrected counts of code 0, half step included.</summary>
        public double? EffectiveOffset { get; } = EffectiveOffset;

        public bool Equals(TileCrushChunk? other) =>
            other is not null && Gain == other.Gain && Step == other.Step && Offset == other.Offset &&
            EffectiveStep == other.EffectiveStep && EffectiveOffset == other.EffectiveOffset;

        public override bool Equals(object? obj) => Equals(obj as TileCrushChunk);

        public override int GetHashCode() => (Gain, Step, Offset, EffectiveStep, EffectiveOffset).GetHashCode();

        public override string ToString() =>
            $"TileCrushChunk {{ Gain = {Gain}, Step = {Step}, Offset = {Offset}, EffectiveStep = {EffectiveStep}, EffectiveOffset = {EffectiveOffset} }}";

        /// <summary>
        /// Gain-corrected counts of this tile's codes, <c>counts = code * PerCode + AtCodeZero</c>, from the chunk alone; null when
        /// the chunk does not say how the tile was quantized (the caller then uses the VikingXML level quanta). The effective pair
        /// wins because it is what Nornir decodes with; without it the tile's own <c>step</c> and <c>offset</c> with its gain.
        /// </summary>
        public (double PerCode, double AtCodeZero)? Counts()
        {
            if (IsPositive(EffectiveStep) && IsFinite(EffectiveOffset))
                return (EffectiveStep!.Value, EffectiveOffset!.Value);

            if (IsPositive(Step) && IsFinite(Offset))
            {
                double g = UsableGain;
                return (Step!.Value / g, ((Step.Value / 2.0) + Offset!.Value) / g);
            }

            return null;
        }

        /// <summary>The gain, or 1 when it is missing or not a positive finite number.</summary>
        public double UsableGain => IsPositive(Gain) ? Gain!.Value : 1.0;

        private static bool IsFinite(double? value) => value is { } v && !double.IsNaN(v) && !double.IsInfinity(v);

        private static bool IsPositive(double? value) => IsFinite(value) && value!.Value > 0;
    }
}
