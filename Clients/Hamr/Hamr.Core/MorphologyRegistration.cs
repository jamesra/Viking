using AnnotationVizLib;
using Geometry;
using Grpc.Core;
using MorphologyMesh;
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading.Tasks;
using Grpc.Net.Client;
using Viking.Common;
using Viking.SectionCorrection;
using Viking.SectionCorrectionClient;

namespace Hamr.Core
{
    /// <summary>
    /// Runs the <see cref="CorrectionMode"/> flags on a morphology graph before SliceGraph.Create.
    /// Each flag is an independent fix; the default is <see cref="CorrectionMode.Neighbor"/>, what the correction service
    /// applies. <see cref="CorrectionMode.CurveFit"/> is opt-in here only; the service dropped it on 2026-10-27.
    /// Residual fields prefer a live correction-service URL, then a local <c>--corrections-dir</c>.
    /// Without either, positions stay as registered.
    /// </summary>
    /// <remarks>
    /// One instance per set of <see cref="MeshingOptions"/>: the field it downloads or loads is kept on the instance,
    /// so a caller that corrects several graphs (BajajTest's repro cases) fetches it once.
    /// </remarks>
    public sealed class MorphologyRegistration(MeshingOptions options)
    {
        static readonly ConcurrentDictionary<Uri, GrpcChannel> CorrectionChannels = new();

        /// <summary>Calls the correction service at <paramref name="service"/> over one channel per address.</summary>
        internal static CallInvoker Invoker(Uri service) =>
            CorrectionChannels.GetOrAdd(service, u => GrpcChannel.ForAddress(u, new GrpcChannelOptions
            {
                HttpHandler = GrpcHttpHandlers.CreateSocketsHttpHandler(),
                MaxReceiveMessageSize = GrpcHttpHandlers.MaxMessageBytes,
                MaxSendMessageSize = GrpcHttpHandlers.MaxMessageBytes,
            })).CreateCallInvoker();

        /// <summary>Which correction the outlines got, for the person at the window.</summary>
        public string Summary
        {
            get
            {
                if (!Options.Correction.HasFlag(CorrectionMode.Neighbor))
                    return $"Registration correction: {FormatMode(Options.Correction)}";
                if (LoadedServiceSet is { } service)
                    return $"Registration correction: {service.StosGroup}, {service.Sections.Count} sections{Uncovered}";
                if (LoadedPublishedSet is { } published)
                    return $"Registration correction: {published.StosGroup}, {published.Sections.Count} sections{Uncovered}";
                return "Registration correction: NOT APPLIED, no published correction fits this volume or the service did not answer";
            }
        }

        /// <summary>What the correction does not reach in this cell, to follow the correction's name; empty when it reaches all.</summary>
        public string Uncovered { get; private set; } = "";

        /// <summary>
        /// Names the sections where the correction had nothing for some of the cells' annotations, such as a damaged section.
        /// The outlines there can jump against their neighbours.
        /// </summary>
        internal static string DescribeUncovered(MorphologyGraph root, IReadOnlySet<ulong> handled)
        {
            MorphologyNode[] all = [.. root.Subgraphs.Values.SelectMany(cell => cell.Nodes.Values)];
            MorphologyNode[] missed = [.. all.Where(n => !handled.Contains(n.Key))];
            if (missed.Length == 0)
                return "";

            int[] sections = [.. missed.Select(n => (int)Math.Round(n.UnscaledZ)).Distinct().Order()];
            return $". Not corrected: {missed.Length} of {all.Length} annotations of the cell, on {(sections.Length == 1 ? "section" : "sections")} {string.Join(", ", sections)}";
        }

        /// <summary>
        /// What to say when the published correction was asked for and <see cref="ApplyAsync(MorphologyGraph)"/> found none to
        /// apply; null when it was applied or not asked for.
        /// </summary>
        /// <param name="noGroup">What <see cref="CorrectionGroups.FillInAsync"/> returned.</param>
        public string MissingNotice(string noGroup) =>
            Options.Correction.HasFlag(CorrectionMode.Neighbor) && LoadedServiceSet is null && LoadedPublishedSet is null
                ? $"The registration correction was not applied, so the outlines are as registered. {noGroup ?? _problem}".TrimEnd()
                : null;

        string _problem;

        /// <summary>The options this instance corrects with.</summary>
        public MeshingOptions Options { get; } = options;

        public PublishedCorrectionSet LoadedPublishedSet { get; private set; }

        /// <summary>Field downloaded from <c>--correction-url</c>, when that path was used.</summary>
        public DownloadedCorrectionSet LoadedServiceSet { get; private set; }

        /// <inheritdoc cref="ApplyAsync(MorphologyGraph, MeshingOptions)"/>
        public Task ApplyAsync(MorphologyGraph graph) => ApplyAsync(graph, Options);

        /// <inheritdoc cref="TryLoadPublishedOrServiceSetAsync(MeshingOptions)"/>
        public Task<bool> TryLoadPublishedOrServiceSetAsync() => TryLoadPublishedOrServiceSetAsync(Options);

        /// <summary>
        /// Apply enabled registration fixes. Neighbor is the spatial residual field; CurveFit is a later
        /// outlier pass for folds/tears the field cannot represent. They do not fill each other's holes.
        /// </summary>
        async Task ApplyAsync(MorphologyGraph graph, MeshingOptions options)
        {
            if (graph is null || options is null)
                return;

            CorrectionMode mode = options.Correction;
            if ((mode & ~CorrectionMode.All) != 0)
                throw new ArgumentOutOfRangeException(nameof(options), mode, "Unknown CorrectionMode flag.");

            if (mode == CorrectionMode.None)
            {
                Console.WriteLine("Registration correction: none");
                await TryLoadPublishedOrServiceSetAsync(options).ConfigureAwait(false);
                return;
            }

            Console.WriteLine($"Registration correction: {FormatMode(mode)}");

            if (mode.HasFlag(CorrectionMode.Neighbor))
                await ApplyResidualFieldAsync(graph, options).ConfigureAwait(false);
            else
                await TryLoadPublishedOrServiceSetAsync(options).ConfigureAwait(false);

            if (mode.HasFlag(CorrectionMode.CurveFit))
                ApplyOutlierCurveFit(graph, options);
        }

        /// <summary>
        /// Loads a published or service field for overlay / inspection without applying Neighbor correction.
        /// </summary>
        async Task<bool> TryLoadPublishedOrServiceSetAsync(MeshingOptions options)
        {
            if (await TryLoadServiceSetAsync(options).ConfigureAwait(false))
                return true;
            return TryLoadPublishedSet(options);
        }

        bool TryLoadPublishedSet(MeshingOptions options)
        {
            if (LoadedPublishedSet != null)
                return true;
            if (options is null || string.IsNullOrWhiteSpace(options.CorrectionsDirectory))
                return false;
            if (!Directory.Exists(options.CorrectionsDirectory))
            {
                Console.WriteLine($"Published corrections directory not found: {options.CorrectionsDirectory}");
                return false;
            }

            using CorrectionCatalog catalog = new(options.CorrectionsDirectory);
            catalog.Load();
            // A set belongs to one StosGroup; another group's set would shift positions, so none is guessed.
            if (string.IsNullOrWhiteSpace(options.CorrectionStosGroup))
            {
                Console.WriteLine($"Published corrections not used: no --stos-group given for {options.CorrectionsDirectory}");
                return false;
            }

            if (!catalog.TryGet(options.CorrectionStosGroup, out PublishedCorrectionSet set))
                throw new InvalidOperationException($"No published correction set '{options.CorrectionStosGroup}' under {options.CorrectionsDirectory}.");

            LoadedPublishedSet = set;
            Console.WriteLine($"Loaded published residual field {set.StosGroup} ({set.Sections.Count} sections) from {options.CorrectionsDirectory}");
            return true;
        }

        async Task<bool> TryLoadServiceSetAsync(MeshingOptions options)
        {
            if (LoadedServiceSet != null)
                return true;
            if (options is null)
                return false;

            if (string.IsNullOrWhiteSpace(options.CorrectionServiceUrl))
            {
                LogCorrectionService(
                    "Correction service omitted (--correction-url empty). " +
                    "The field comes from --corrections-dir if set; otherwise none is applied.");
                return false;
            }

            // A set belongs to one StosGroup; taking another group's set would shift positions, so none is guessed.
            if (string.IsNullOrWhiteSpace(options.CorrectionStosGroup))
            {
                LogCorrectionService(
                    "Correction service not used: no StosGroup given (pass the group the positions are in). " +
                    "The field comes from --corrections-dir if set; otherwise none is applied.");
                return false;
            }

            if (!Uri.TryCreate(options.CorrectionServiceUrl.Trim(), UriKind.Absolute, out Uri serviceUrl))
            {
                LogCorrectionService(
                    $"Correction service cannot be used: invalid --correction-url '{options.CorrectionServiceUrl}'.");
                throw new ArgumentException($"Invalid --correction-url '{options.CorrectionServiceUrl}'.");
            }

            string explicitVolume = string.IsNullOrWhiteSpace(options.CorrectionVolume)
                ? null
                : options.CorrectionVolume.Trim();
            // EndpointUri already maps -e RC1 → OData URL, or accepts a raw OData URI.
            string volumeHint = VolumeNameHint(options);
            Uri morphologyUri = options.EndpointUri;

            var loader = new GrpcPublishedCorrectionLoader(Invoker);

            LogCorrectionService(
                $"Downloading residual field from {serviceUrl}" +
                (explicitVolume != null
                    ? $" volume={explicitVolume}"
                    : $" (auto volume from ListVolumes; hint={volumeHint ?? "none"}, uri={morphologyUri?.AbsoluteUri ?? "none"})") +
                $" stos={options.CorrectionStosGroup}");

            try
            {
                DownloadedCorrectionSet set = await loader
                    .LoadAsync(
                        serviceUrl,
                        explicitVolume,
                        options.CorrectionStosGroup,
                        volumeNameHint: volumeHint,
                        annotationOrODataUri: morphologyUri)
                    .ConfigureAwait(false);

                if (!set.HasSections)
                {
                    _problem = $"The correction service has no sections for '{set.StosGroup}'.";
                    LogCorrectionService(
                        $"Correction service cannot be used: no section lattices for '{set.VolumeName}' '{set.StosGroup}' at {serviceUrl}. " +
                        "Falling back to --corrections-dir if set.");
                    return false;
                }

                LoadedServiceSet = set;
                LogCorrectionService(
                    $"Loaded service residual field {set.VolumeName}/{set.StosGroup} ({set.Sections.Count} sections, pitch={set.PitchNm:F0}nm) from {serviceUrl}");
                return true;
            }
            catch (Exception ex) when (ex is RpcException or InvalidOperationException or HttpRequestException or IOException or TimeoutException)
            {
                _problem = ex is InvalidOperationException ? ex.Message
                    : ex is RpcException { StatusCode: StatusCode.NotFound } ? $"The correction service has no group '{options.CorrectionStosGroup}' for this volume."
                    : $"The correction service at {serviceUrl} did not answer.";
                LogCorrectionService(
                    $"Correction service cannot be used ({serviceUrl}): {ex.GetType().Name}: {ex.Message}. " +
                    "Falling back to --corrections-dir if set.");
                return false;
            }
        }

        /// <summary>
        /// Console plus <see cref="Trace"/> so <c>-l</c>/<c>-v</c> capture correction-service availability.
        /// </summary>
        static void LogCorrectionService(string message)
        {
            Console.WriteLine(message);
            Trace.WriteLine(message);
        }

        /// <summary>
        /// Name hint for gRPC volume auto-resolve: explicit <c>--correction-volume</c>, else the -e Endpoint enum name
        /// (<c>RC1</c>, …). The real <c>volume_name</c> is confirmed against the service's <c>ListVolumes</c> catalog.
        /// </summary>
        public static string VolumeNameHint(MeshingOptions options)
        {
            if (options is null)
                return null;
            if (!string.IsNullOrWhiteSpace(options.CorrectionVolume))
                return options.CorrectionVolume.Trim();

            if (!string.IsNullOrWhiteSpace(options.EndpointParam))
            {
                try
                {
                    return options.EndpointParam.ToEnum<Endpoint>().ToString();
                }
                catch
                {
                    // Custom OData URL: ListVolumes matches the URI path instead.
                }
            }

            return null;
        }

        static NeighborResidualField ToNeighborField(PublishedCorrectionSet set) =>
            NeighborResidualField.FromLattice(set.EnumerateLattice(), set.Provenance.PitchNm, set.Provenance.KernelRadiusNm);

        static NeighborResidualField ToNeighborField(DownloadedCorrectionSet set)
        {
            IEnumerable<(int Z, int Gx, int Gy, Vector2 Offset, int Votes)> nodes = set.EnumerateLatticeNodes()
                .Select(n => (n.Z, n.Gx, n.Gy, new Vector2(n.Dx, n.Dy), n.Votes));
            return NeighborResidualField.FromLattice(nodes, set.PitchNm, set.KernelRadiusNm);
        }

        /// <summary>
        /// Applies the published correction field, which removes the registration error left after Stos. With no published
        /// field to be had, positions stay as registered; that is not a reason to run CurveFit unless that flag is also set.
        /// </summary>
        async Task ApplyResidualFieldAsync(MorphologyGraph graph, MeshingOptions options)
        {
            if (await TryLoadServiceSetAsync(options).ConfigureAwait(false) && LoadedServiceSet != null)
            {
                LogCorrectionService(
                    $"Residual field: correction service {LoadedServiceSet.VolumeName}/{LoadedServiceSet.StosGroup}");
                using (MeshPhaseTimings.Measure(MeshPhase.NeighborCorrection))
                {
                    Uncovered = DescribeUncovered(graph, MorphologyGraph.ApplyResidualField(
                        graph,
                        ToNeighborField(LoadedServiceSet),
                        options.CorrectionMaxOffsetNm).HandledLocationIds);
                }
                Console.WriteLine(Summary);
                return;
            }

            if (TryLoadPublishedSet(options) && LoadedPublishedSet != null)
            {
                LogCorrectionService(
                    $"Residual field: published directory {LoadedPublishedSet.StosGroup} (correction service not used).");
                using (MeshPhaseTimings.Measure(MeshPhase.NeighborCorrection))
                {
                    Uncovered = DescribeUncovered(graph, MorphologyGraph.ApplyResidualField(
                        graph,
                        ToNeighborField(LoadedPublishedSet),
                        options.CorrectionMaxOffsetNm).HandledLocationIds);
                }
                Console.WriteLine(Summary);
                return;
            }

            LogCorrectionService(
                "Residual field: NOT APPLIED. Neither the correction service nor --corrections-dir gave a published field, " +
                "so positions stay as registered.");
        }

        /// <summary>
        /// Leave-one-out Catmull-Rom on this structure's processes. Recovers large outliers the residual
        /// field is systematically wrong about (section fold, tear, a contour far from the local consensus).
        /// Always a full pass over movable locations — not a fallback for unsampled field points.
        /// </summary>
        void ApplyOutlierCurveFit(MorphologyGraph graph, MeshingOptions options)
        {
            int window = options.CorrectionCurveFitWindow > 0
                ? options.CorrectionCurveFitWindow
                : MorphologyGraph.DefaultCurveFitHalfWindow;
            double? maxOffsetNm = options.CorrectionMaxOffsetNm;
            Console.WriteLine($"Outlier curvefit: window=±{window}" +
                (maxOffsetNm is null ? "" : $", maxOffset={maxOffsetNm:F0}nm"));

            using (MeshPhaseTimings.Measure(MeshPhase.SmoothProcesses, graph.Nodes.Count + graph.Subgraphs.Count))
                MorphologyGraph.CurveFitProcesses(graph, new MorphologyGraph.CurveFitOptions(window, maxOffsetNm, null));
        }

        static string FormatMode(CorrectionMode mode)
        {
            if (mode == CorrectionMode.All)
                return "everything (residual field, then outlier curvefit)";
            if (mode == CorrectionMode.Neighbor)
                return "residual field only";
            if (mode == CorrectionMode.CurveFit)
                return "outlier curvefit only";
            return mode.ToString();
        }
    }
}
