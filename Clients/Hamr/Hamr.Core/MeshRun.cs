using AnnotationVizLib;
using ColladaIO;
using Geometry;
using MorphologyMesh;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace Hamr.Core
{
    /// <summary>What a run without a window gave.</summary>
    /// <param name="Structures">The structures in draw/export order (children first).</param>
    /// <param name="Problems">
    /// Everything that was asked for and is not in the result, one sentence each.  Empty means the result is complete, apart
    /// from the slices the failed-slice report lists.
    /// </param>
    public sealed record MeshRunResult(IReadOnlyList<MeshedStructure> Structures, IReadOnlyList<string> Problems);

    /// <summary>
    /// A whole run without a window: load the structures, apply registration correction, mesh every structure,
    /// write the failed-slice report and, when an output folder is given, the COLLADA files.  The same sequence
    /// the interactive view runs, minus the overlays it draws along the way.
    /// </summary>
    public static class MeshRun
    {
        /// <summary>
        /// Where the failed-slice report goes: the output folder, or the working directory when there is none.
        /// </summary>
        public static string FailedSliceDirectory(string outputPath) =>
            string.IsNullOrWhiteSpace(outputPath) ? Directory.GetCurrentDirectory() : outputPath;

        /// <summary>
        /// Run the whole pipeline.
        /// </summary>
        /// <param name="options">What to load and how to mesh it.</param>
        /// <param name="registration">Registration correction for this run.</param>
        /// <param name="outputPath">Folder for the COLLADA files and failed-slice report; null writes no meshes.</param>
        /// <param name="runStamp">Names the failed-slice report.</param>
        /// <param name="colorForGraph">Material colour per structure (the UI's display colour).</param>
        /// <param name="verbose">When false, report locations are also written to the console.</param>
        public static async Task<MeshRunResult> RunAsync(
            MeshingOptions options,
            MorphologyRegistration registration,
            string outputPath,
            string runStamp,
            Func<MorphologyGraph, RgbaColor> colorForGraph,
            bool verbose)
        {
            ArgumentNullException.ThrowIfNull(options);
            ArgumentNullException.ThrowIfNull(registration);
            ArgumentNullException.ThrowIfNull(colorForGraph);

            Console.Write("Begin OData fetch");

            if (options.Timings)
            {
                MeshPhaseTimings.Reset();
                await MeshPhaseTimings.RecordCpuSnapshotAsync("pre-OData");
            }

            LoadedStructures loaded = await StructureLoader.LoadAsync(options);
            MorphologyGraph graph = loaded.Graph;
            List<string> problems = [];
            if (loaded.NotFoundNotice is not null)
                problems.Add(loaded.NotFoundNotice);

            if (options.Timings)
            {
                await MeshPhaseTimings.RecordCpuSnapshotAsync("post-OData");
                MeshPhaseTimings.StartContinuousSampling();
            }

            string noGroup = await CorrectionGroups.FillInAsync(options);
            await registration.ApplyAsync(graph);
            if (registration.MissingNotice(noGroup) is { } missing)
                problems.Add($"{missing} To mesh without it on purpose, add --correction none.");

            FailedSliceReport failedSlices = new(FailedSliceDirectory(outputPath), runStamp, MeshBatch.DescribeRunForReport(graph, options));
            Trace.WriteLine($"Failed slices are appended to {failedSlices.Path} as they occur");
            if (!verbose)
                Console.WriteLine($"Failed slices are appended to {failedSlices.Path} as they occur");

            ContourSimplifyOptions simplify = options.ContourSimplify;
            List<(MorphologyGraph Graph, Geometry.Vector2? Origin)> work = MeshBatch.CollectStructures(graph);
            MeshedStructure[] structures = new MeshedStructure[work.Count];
            using SemaphoreSlim throttle = new(MeshBatch.MaxConcurrentMeshPipelines);

            Task[] tasks = [.. work.Select((item, i) => MeshOneAsync(item.Graph, item.Origin, simplify, failedSlices, throttle, structures, i))];
            await Task.WhenAll(tasks);

            if (options.Timings)
            {
                MeshPhaseTimings.StopContinuousSampling();
                await MeshPhaseTimings.RecordCpuSnapshotAsync("mesh complete");
            }

            MeshedStructure[] ordered = MeshBatch.ChildrenFirst(structures, s => s.Graph);
            if (NotMeshed(structures) is { } notMeshed)
                problems.Add(notMeshed);

            if (!string.IsNullOrWhiteSpace(outputPath))
            {
                using (MeshPhaseTimings.Measure(MeshPhase.Export))
                {
                    problems.AddRange(MeshExporter.SaveAll(outputPath, options, null, graph, ordered, loaded.Boundaries, colorForGraph));
                }
            }

            failedSlices.Complete();

            if (options.Timings)
                await MeshPhaseTimings.RecordCpuSnapshotAsync("end");

            Console.WriteLine($"All rendering complete");
            Console.WriteLine(MeshPhaseTimings.Report());
            return new MeshRunResult(ordered, problems);
        }

        /// <summary>The sentence for structures that have no mesh; null when every one has.</summary>
        public static string NotMeshed(IEnumerable<MeshedStructure> structures)
        {
            ulong[] ids = [.. structures.Where(s => !s.IsAssembled).Select(s => s.Graph.StructureID).Order()];
            return ids.Length switch
            {
                0 => null,
                1 => $"Structure {ids[0]} could not be meshed and is not in the files.",
                _ => $"{ids.Length} structures could not be meshed and are not in the files: {string.Join(", ", ids)}."
            };
        }

        /// <summary>
        /// One structure's pipeline under the run-wide throttle.  A failure is logged and leaves the structure
        /// without a plan, as the interactive view does, so one bad structure cannot stop the run.
        /// </summary>
        static async Task MeshOneAsync(
            MorphologyGraph graph,
            Geometry.Vector2? origin,
            ContourSimplifyOptions simplify,
            FailedSliceReport failedSlices,
            SemaphoreSlim throttle,
            MeshedStructure[] results,
            int index)
        {
            Geometry.Vector2 sliceOrigin = origin ?? graph.NodesBoundingBox.CenterPoint.XY();
            MeshAssemblyPlanner plan = null;
            await throttle.WaitAsync().ConfigureAwait(false);
            try
            {
                plan = await StructureMesher.MeshAsync(graph, sliceOrigin, simplify, failedSlices).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Trace.WriteLine($"Mesh generation failed for structure {graph.StructureID}: {ex}");
            }
            finally
            {
                throttle.Release();
            }

            results[index] = new MeshedStructure(graph, plan, sliceOrigin);
        }
    }
}
