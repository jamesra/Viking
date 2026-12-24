using Google.Protobuf.WellKnownTypes;
using Grpc.Core;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using System.Xml;
using Viking.SectionCorrectionClient;
using Viking.SectionCorrectionServiceTypes.gRPC.V2.Protos;

namespace Hamr.Core
{
    /// <summary>One published correction: the StosGroup it corrects and how many sections it covers.</summary>
    public sealed record CorrectionGroup(string Name, int Sections)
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
    /// The group the stored positions are in: the only one published, else the volume's own default.  Null when none fits;
    /// another group's correction would shift the outlines instead of aligning them.
    /// </param>
    public sealed record CorrectionGroups(IReadOnlyList<CorrectionGroup> Groups, CorrectionGroup Default)
    {
        static readonly HttpClient Http = new();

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
                .Select(s => new CorrectionGroup(s.Id.StosGroup, s.Z.Count))];
            if (groups.Count < 2)
                return new(groups, groups.FirstOrDefault());

            string vikingXml = volumes.Volumes.First(v => v.VolumeName == volume).VikingxmlEndpoint;
            using Stream stream = await Http.GetStreamAsync(vikingXml).ConfigureAwait(false);
            return Choose(groups, DefaultStosGroup(stream));
        }

        internal static CorrectionGroups Choose(IReadOnlyList<CorrectionGroup> groups, string volumeDefault) =>
            new(groups, groups.FirstOrDefault(g => string.Equals(g.Name, volumeDefault, StringComparison.OrdinalIgnoreCase)));

        /// <summary>
        /// The group Viking stores volume positions in, by the rule of <c>Volume.ChooseDefaultVolumeTransform</c>
        /// (Clients/VolumeModel): the VikingXML's DefaultStosGroup, else the first group it lists.
        /// </summary>
        internal static string DefaultStosGroup(Stream vikingXml)
        {
            using XmlReader reader = XmlReader.Create(vikingXml, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore });
            string Attribute(string name)
            {
                string value = null;
                while (reader.MoveToNextAttribute())
                {
                    if (reader.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                        value = reader.Value;
                }
                reader.MoveToElement();
                return string.IsNullOrWhiteSpace(value) ? null : value;
            }

            reader.MoveToContent();
            if (Attribute("DefaultStosGroup") is { } named)
                return named;

            while (reader.Read())
            {
                if (reader.NodeType != XmlNodeType.Element)
                    continue;

                string group = reader.Name.ToLowerInvariant() switch
                {
                    "stosgroup" => Attribute("Name"),
                    "stos" => Attribute("GroupName"),
                    _ => null
                };
                if (group is not null)
                    return group;
            }

            return null;
        }

        /// <summary>
        /// Name the volume's own group in <paramref name="options"/> when they ask for the published correction without
        /// naming one.  When that fails the options stay as they are, and the run goes on uncorrected and says so.
        /// </summary>
        public static async Task FillInAsync(MeshingOptions options)
        {
            if (!options.Correction.HasFlag(AnnotationVizLib.CorrectionMode.Neighbor) || !string.IsNullOrWhiteSpace(options.CorrectionStosGroup)
                || string.IsNullOrWhiteSpace(options.CorrectionServiceUrl))
                return;

            try
            {
                options.CorrectionStosGroup = (await LoadAsync(options).ConfigureAwait(false)).Default?.Name;
            }
            catch (Exception ex) when (IsUnavailable(ex))
            {
                Trace.WriteLine($"The correction service did not name a group: {ex.Message}");
            }
        }

        /// <summary>The service, or the volume's file, cannot be reached or does not know the volume.</summary>
        public static bool IsUnavailable(Exception ex) =>
            ex is RpcException or HttpRequestException or InvalidOperationException or UriFormatException or XmlException or IOException or TaskCanceledException;
    }
}
