using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging;
using Viking.GrpcSectionCorrectionService;
using Viking.SectionCorrectionBuilder;

namespace GrpcSectionCorrectionService.Tests
{
    sealed class StaticIdentityVolumeSource : IIdentityVolumeSource
    {
        readonly IReadOnlyList<IdentityVolumeRow> _rows;

        public StaticIdentityVolumeSource(IReadOnlyList<IdentityVolumeRow> rows)
        {
            _rows = rows ?? [];
        }

        public Task<IReadOnlyList<IdentityVolumeRow>> ListAsync(CancellationToken cancellationToken) =>
            Task.FromResult(_rows);
    }

    sealed class RecordingPublisher : IVolumeCorrectionPublisher
    {
        public List<(string Connection, string VolumeUrl, string Output, string StosGroups)> Calls { get; } = [];

        /// <summary>The Force option and the cancellation token of each SQL publish call, in the order of <see cref="Calls"/>.</summary>
        public List<(bool Force, CancellationToken Token)> CallArguments { get; } = [];

        public Task<int> PublishVolumeAsync(
            string annotationConnection,
            string volumeUrl,
            CorrectionPublishOptions options,
            CancellationToken cancellationToken)
        {
            Calls.Add((annotationConnection, volumeUrl, options.OutputDirectory, options.StosGroups));
            CallArguments.Add((options.Force, cancellationToken));
            OnPublish?.Invoke();
            if (ThrowOnVolumeUrl is not null && volumeUrl == ThrowOnVolumeUrl)
                throw ThrowError ?? new InvalidOperationException("publish failed");
            return Task.FromResult(0);
        }

        public List<(Uri OData, string VolumeUrl, string Output)> ODataCalls { get; } = [];

        public Task<int> PublishVolumeFromODataAsync(
            Uri odataEndpoint,
            string volumeUrl,
            CorrectionPublishOptions options,
            CancellationToken cancellationToken)
        {
            ODataCalls.Add((odataEndpoint, volumeUrl, options.OutputDirectory));
            return Task.FromResult(0);
        }

        public string ThrowOnVolumeUrl { get; set; }

        /// <summary>Thrown for <see cref="ThrowOnVolumeUrl"/>; null throws an <see cref="InvalidOperationException"/>.</summary>
        public Exception ThrowError { get; set; }

        /// <summary>Runs inside each SQL publish call, so a test can look at the rebuild status mid-group.</summary>
        public Action OnPublish { get; set; }
    }

    sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<(LogLevel Level, string Message)> Entries { get; } = [];

        public IDisposable BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception exception,
            Func<TState, Exception, string> formatter) =>
            Entries.Add((logLevel, formatter(state, exception)));
    }

    sealed class ThrowingIdentityVolumeSource : IIdentityVolumeSource
    {
        public Task<IReadOnlyList<IdentityVolumeRow>> ListAsync(CancellationToken cancellationToken) =>
            throw new InvalidOperationException("identity unreachable");
    }
}
