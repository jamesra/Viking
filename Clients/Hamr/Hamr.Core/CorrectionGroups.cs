using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Viking.SectionCorrectionClient;
using Viking.SectionCorrectionServiceTypes.gRPC.V2.Protos;

namespace Hamr.Core
{
    /// <summary>One published correction: the StosGroup it corrects, how many sections it covers and when it was built.</summary>
    public sealed record CorrectionGroup(string Name, int Sections, DateTime BuiltUtc = default)
    {
        /// <summary>The choice that turns the correction off.</summary>
        public static CorrectionGroup None { get; } = new("None", 0);

        public override string ToString() => this == None ? "None (no correction)" : $"{Name} ({Sections} sections)";
    }

    /// <summary>
    /// The corrections the correction service publishes for a volume, and which of them fits the volume's stored positions.
    /// </summary>
    /// <param name="Groups">The published groups that cover at least one section.</param>
    /// <param name="Default">
    /// The group the stored positions are in: the one built last.  The service rebuilds only the group that the volume's
    /// current file uses, so a set left over from an earlier alignment keeps its old date (RC1's grid16).  Null when nothing
    /// is published.
    /// </param>
    public sealed record CorrectionGroups(IReadOnlyList<CorrectionGroup> Groups, CorrectionGroup Default)
    {
        /// <summary>Ask the service that <paramref name="options"/> names about the volume they name.</summary>
        /// <exception cref="InvalidOperationException">The service does not know the volume.</exception>
        public static async Task<CorrectionGroups> LoadAsync(MeshingOptions options)
        {
            Uri service = new(options.CorrectionServiceUrl);
            AnnotateSectionCorrections.AnnotateSectionCorrectionsClient client = new(MorphologyRegistration.Invoker(service));
            string hint = MorphologyRegistration.VolumeNameHint(options);
            ListVolumesResponse volumes = await client.ListVolumesAsync(new Empty()).ResponseAsync.ConfigureAwait(false);
            string volume = GrpcPublishedCorrectionLoader.MatchVolumeName(volumes.Volumes, hint, options.EndpointUri)
                ?? throw new InvalidOperationException($"The correction service does not know the volume {hint ?? options.EndpointParam}.");

            ListCorrectionSetsResponse sets = await client.ListCorrectionSetsAsync(new ListCorrectionSetsRequest { VolumeName = volume })
                .ResponseAsync.ConfigureAwait(false);
            List<CorrectionGroup> groups = [.. sets.Sets.Where(s => s.Id is not null && s.Z.Count > 0)
                .Select(s => new CorrectionGroup(s.Id.StosGroup, s.Z.Count, s.BuiltUtc?.ToDateTime() ?? default))];
            return Choose(groups);
        }

        internal static CorrectionGroups Choose(IReadOnlyList<CorrectionGroup> groups) => new(groups, groups.MaxBy(g => g.BuiltUtc));

        /// <summary>
        /// Name the volume's own group in <paramref name="options"/> when they ask for the published correction without
        /// naming one.  When that fails the options stay as they are, and the run goes on uncorrected and says so.
        /// </summary>
        /// <returns>Why there is no group, as a sentence; null when nothing went wrong.</returns>
        public static async Task<string> FillInAsync(MeshingOptions options)
        {
            if (!options.Correction.HasFlag(AnnotationVizLib.CorrectionMode.Neighbor) || !string.IsNullOrWhiteSpace(options.CorrectionStosGroup)
                || string.IsNullOrWhiteSpace(options.CorrectionServiceUrl))
                return null;

            try
            {
                options.CorrectionStosGroup = (await LoadAsync(options).ConfigureAwait(false)).Default?.Name;
                return options.CorrectionStosGroup is null ? "The correction service has published nothing for this volume." : null;
            }
            catch (Exception ex) when (IsUnavailable(ex))
            {
                Trace.WriteLine($"The correction service did not name a group: {ex.Message}");
                return ex is InvalidOperationException ? ex.Message : $"The correction service at {options.CorrectionServiceUrl} did not answer.";
            }
        }

        /// <summary>The service cannot be reached or does not know the volume.</summary>
        public static bool IsUnavailable(Exception ex) =>
            ex is RpcException or HttpRequestException or InvalidOperationException or UriFormatException or IOException or TaskCanceledException;
    }
}
