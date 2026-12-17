using AnnotationVizLib;

namespace DataExport.Controllers;

/// <summary>
/// Process-wide cache for the volume Scale and the published residual field that every morphology export needs.
/// </summary>
/// <remarks>
/// Registered as a singleton: MVC builds a new <see cref="MorphologyController"/> for every request, so a cache
/// held by the controller would be refetched on each export. Each value is loaded at most once per
/// <see cref="Lifetime"/>: the first request after it expires loads it again, so a correction set published (or a
/// correction service that comes back) after DataExport started is used without a restart. A load that throws is
/// not cached and the next caller retries it. Thread-safe.
/// </remarks>
public sealed class MorphologyExportCache
{
    /// <summary>
    /// How long a loaded Scale or residual field (including "no field available") is used before the next request
    /// loads it again. Long enough that exports do not refetch per request, short enough that a newly published
    /// correction set reaches exports within minutes.
    /// </summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromMinutes(10);

    private readonly ExpiringValue<UnitsAndScale.Scale> _scale;
    private readonly ExpiringValue<NeighborResidualField?> _residualField;

    /// <summary>Creates a cache on the system clock.</summary>
    public MorphologyExportCache() : this(TimeProvider.System)
    {
    }

    /// <summary>Creates a cache on <paramref name="clock"/>; tests pass a clock they advance.</summary>
    internal MorphologyExportCache(TimeProvider clock)
    {
        ArgumentNullException.ThrowIfNull(clock);
        _scale = new ExpiringValue<UnitsAndScale.Scale>(clock);
        _residualField = new ExpiringValue<NeighborResidualField?>(clock);
    }

    /// <summary>
    /// Returns the cached Scale, calling <paramref name="load"/> when none was loaded in the last <see cref="Lifetime"/>.
    /// </summary>
    /// <param name="load">Fetches the Scale, normally from the OData endpoint.</param>
    /// <returns>The Scale shared by every request.</returns>
    public Task<UnitsAndScale.Scale> GetOrLoadScaleAsync(Func<Task<UnitsAndScale.Scale>> load)
    {
        ArgumentNullException.ThrowIfNull(load);
        return _scale.GetOrLoadAsync(_ => load(), CancellationToken.None);
    }

    /// <summary>
    /// Returns the cached residual field, calling <paramref name="load"/> when none was loaded in the last
    /// <see cref="Lifetime"/>. A load that returns <see langword="null"/> (no field available) is cached too.
    /// </summary>
    /// <param name="load">Loads the field from the correction service or the published directory.</param>
    /// <param name="cancellationToken">Cancels waiting for, or running, the load.</param>
    /// <returns>The residual field shared by every request, or <see langword="null"/> when none is available.</returns>
    public Task<NeighborResidualField?> GetOrLoadResidualFieldAsync(
        Func<CancellationToken, Task<NeighborResidualField?>> load,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(load);
        return _residualField.GetOrLoadAsync(load, cancellationToken);
    }

    /// <summary>
    /// One value loaded at most once per <see cref="Lifetime"/>; concurrent callers share one load.
    /// </summary>
    private sealed class ExpiringValue<T>(TimeProvider clock)
    {
        // A record, so "loaded, value null" is published in one write and is distinct from "not loaded".
        private sealed record Entry(T Value, DateTimeOffset LoadedAt);

        private readonly SemaphoreSlim _lock = new(1, 1);
        private volatile Entry? _entry;

        private bool IsFresh(Entry? entry) => entry is not null && clock.GetUtcNow() - entry.LoadedAt < Lifetime;

        public async Task<T> GetOrLoadAsync(Func<CancellationToken, Task<T>> load, CancellationToken cancellationToken)
        {
            Entry? entry = _entry;
            if (IsFresh(entry))
                return entry!.Value;

            await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
            try
            {
                // Another caller may have loaded it while this one waited.
                entry = _entry;
                if (IsFresh(entry))
                    return entry!.Value;

                T value = await load(cancellationToken).ConfigureAwait(false);
                _entry = new Entry(value, clock.GetUtcNow());
                return value;
            }
            finally
            {
                _lock.Release();
            }
        }
    }
}
