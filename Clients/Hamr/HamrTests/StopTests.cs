using AnnotationVizLib;
using Hamr;
using Hamr.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using MonogameTestbed;
using MorphologyMesh;
using MorphologyMeshTest;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using UnitsAndScale;
using Viking.AnnotationServiceTypes.Interfaces;
using Path = System.IO.Path;
using Vector2 = Geometry.Vector2;

namespace HamrTests
{
    /// <summary>What Stop leaves behind: the finished structures, no late results, and a report file the next run can replace.</summary>
    [TestClass]
    public class StopTests
    {
        internal const double SectionNm = 90;
        static readonly IScale Scale = new Scale(new AxisUnits(1, "nm"), new AxisUnits(1, "nm"), new AxisUnits(SectionNm, "nm"));

        #region The view

        static BajajMultiOTVAssignmentView Structure(ulong id, bool finished)
        {
            BajajMultiOTVAssignmentView structure = new(new MorphologyGraph(id, Scale), Vector2.Zero)
            {
                meshAssemblyPlan = new MeshAssemblyPlanner(new AssemblyPlannerLeaf(id), [], [])
            };
            if (finished)
                structure.meshAssemblyPlan.MeshAssembledEvent.Set();
            return structure;
        }

        static BajajMultiAssignmentTest Meshing(params BajajMultiOTVAssignmentView[] structures)
        {
            BajajMultiAssignmentTest view = new() { StructureCount = structures.Length };
            foreach (BajajMultiOTVAssignmentView structure in structures)
                view.AddWrapView(structure);
            view.Initialized = true;
            return view;
        }

        [TestMethod]
        public void StoppingADownloadLeavesNothingToShow()
        {
            BajajMultiAssignmentTest view = new();
            Assert.IsFalse(view.Stop());
            Assert.IsTrue(view.IsStopped);
        }

        [TestMethod]
        public void StoppingBeforeAnyStructureIsFinishedLeavesNothingToShow()
        {
            BajajMultiAssignmentTest view = Meshing(Structure(1, false), Structure(2, false));
            Assert.IsFalse(view.Stop());
            Assert.IsFalse(view.CanSave);
        }

        [TestMethod]
        public void FinishedStructuresStayAndCanBeSaved()
        {
            BajajMultiAssignmentTest view = Meshing(Structure(1, true), Structure(2, false), Structure(3, true));
            Assert.IsTrue(view.Stop());
            Assert.AreEqual((2, 3), view.StructureProgress);
            Assert.IsTrue(view.CanSave);
        }

        /// <summary>A slice that was being tiled can complete its structure after the stop.</summary>
        [TestMethod]
        public void AStructureThatFinishesAfterTheStopIsNotCounted()
        {
            BajajMultiOTVAssignmentView late = Structure(2, false);
            BajajMultiAssignmentTest view = Meshing(Structure(1, true), late);
            view.Stop();
            late.meshAssemblyPlan.MeshAssembledEvent.Set();
            Assert.AreEqual((1, 2), view.StructureProgress);
        }

        [TestMethod]
        [DataRow(3, 5, false, "Meshing: 3 of 5 structures")]
        [DataRow(5, 5, false, "Meshed 5 structures")]
        [DataRow(3, 5, true, "Stopped: 3 of 5 structures are finished")]
        [DataRow(5, 5, true, "Meshed 5 structures")]
        public void TheStatusSaysWhatIsFinished(int done, int total, bool stopped, string text) =>
            Assert.AreEqual(text, HamrText.Progress(done, total, stopped, requested: 5, childrenIncluded: true));

        #endregion

        #region The mesher

        /// <summary>A process of one square per section.</summary>
        internal static MorphologyGraph Process(int sections, ulong id = 180)
        {
            MorphologyGraph graph = new(id, Scale);
            for (int section = 1; section <= sections; section++)
            {
                graph.AddNode(new MorphologyNode((ulong)section, new TestLocation
                {
                    ID = (ulong)section,
                    ParentID = id,
                    UnscaledZ = section,
                    Z = section * SectionNm,
                    TypeCode = LocationType.POLYGON,
                    VolumeGeometryWKT = "POLYGON((0 0, 200 0, 200 200, 0 200, 0 0))"
                }, graph));
                if (section > 1)
                    graph.AddEdge(new MorphologyEdge(graph, (ulong)section - 1, (ulong)section));
            }
            return graph;
        }

        /// <summary>Mesh a process and stop it where <paramref name="arrange"/> says; how many slices reached the mesh.</summary>
        static async Task<int> SlicesDeliveredAsync(Action<StructureMeshHooks, CancellationTokenSource> arrange)
        {
            int delivered = 0;
            using CancellationTokenSource stop = new();
            StructureMeshHooks hooks = new()
            {
                PlanCreated = (plan, _) => plan.OnNodeCompleted += (node, _, _) => delivered += node.IsLeaf ? 1 : 0
            };
            arrange(hooks, stop);
            try
            {
                await StructureMesher.MeshAsync(Process(20), Vector2.Zero, ContourSimplifyOptions.Default, null, hooks, stop.Token);
            }
            catch (OperationCanceledException) when (stop.IsCancellationRequested)
            {
            }
            return Volatile.Read(ref delivered);
        }

        [TestMethod, Timeout(60000)]
        public async Task WithoutAStopEverySliceArrives() =>
            Assert.IsTrue(await SlicesDeliveredAsync((_, _) => { }) > 0);

        [TestMethod, Timeout(60000)]
        public async Task StoppingWhileOutlinesArePreparedEndsTheRun() =>
            Assert.AreEqual(0, await SlicesDeliveredAsync((hooks, stop) => hooks.TopologyReady = (_, _) => stop.Cancel()));

        [TestMethod, Timeout(60000)]
        public async Task StoppingBeforeTheFirstSliceStartsNone() =>
            Assert.AreEqual(0, await SlicesDeliveredAsync((hooks, stop) => hooks.AfterTopology = () => { stop.Cancel(); return Task.CompletedTask; }));

        /// <summary>The slices left out are not tiled at all, which is what frees the processor.</summary>
        [TestMethod, Timeout(60000)]
        public async Task AStopTilesNoMoreSlices()
        {
            SliceGraph slices = await SliceGraph.Create(Process(20), ContourSimplifyOptions.Default, Vector2.Zero);
            int tiled = 0;
            await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => BajajMeshGenerator.ConvertToMesh(slices, (_, _, _) => tiled++, cancellationToken: new CancellationToken(true)));
            Assert.AreEqual(0, tiled);
        }

        [TestMethod, Timeout(60000)]
        public async Task AStoppedRunPlansNothing()
        {
            bool planned = false;
            StructureMeshHooks hooks = new() { PlanCreated = (_, _) => planned = true };
            Assert.IsNull(await StructureMesher.MeshAsync(Process(3), Vector2.Zero, ContourSimplifyOptions.Default, null, hooks, new CancellationToken(true)));
            Assert.IsFalse(planned);
        }

        /// <summary>The wait is for something that must not happen; it takes milliseconds when it does.</summary>
        [TestMethod, Timeout(60000)]
        public async Task AStopPreparesNoMoreOutlines()
        {
            SliceGraph slices = await SliceGraph.CreateWithoutTopology(Process(20), ContourSimplifyOptions.Default, Vector2.Zero);
            int prepared = 0;
            await Assert.ThrowsExceptionAsync<TaskCanceledException>(() => slices.InitializeTopologyAsync((_, _) => Interlocked.Increment(ref prepared), new CancellationToken(true)));
            Assert.IsFalse(SpinWait.SpinUntil(() => Volatile.Read(ref prepared) > 0, TimeSpan.FromMilliseconds(500)));
        }

        /// <summary>IsCurrent alone starts no fewer slices, so every one of them arrives late here.</summary>
        [TestMethod, Timeout(60000)]
        public async Task SlicesThatArriveLateAreIgnored()
        {
            bool current = true;
            Assert.AreEqual(0, await SlicesDeliveredAsync((hooks, _) =>
            {
                hooks.IsCurrent = () => Volatile.Read(ref current);
                hooks.AfterTopology = () => { Volatile.Write(ref current, false); return Task.CompletedTask; };
            }));
        }

        #endregion

        #region The whole run, without a window

        const string ReportName = "RC1_180_and_1_more_failed_slices.txt";
        static readonly DateTime Started = new(2026, 12, 23, 14, 30, 1);

        static MorphologyGraph TwoProcesses()
        {
            MorphologyGraph root = new(0, Scale);
            root.AddSubgraph(Process(20));
            root.AddSubgraph(Process(20, 181));
            return root;
        }

        Task RunAsync(BajajMultiAssignmentTest view, string outputPath = null) =>
            view.MeshStructuresAsync(new HamrOptions { EndpointParam = "RC1", OutputPath = outputPath, StructureIDs = [180, 181] }, TwoProcesses(), _folder, Started);

        string Report() => File.ReadAllText(Path.Combine(_folder, ReportName));

        /// <summary>Stop a run whose slices all wait to be tiled, let them go on, and wait for its end; the structures it had.</summary>
        async Task<BajajMultiOTVAssignmentView[]> StopWhileTilingAsync(BajajMultiAssignmentTest view, string outputPath = null)
        {
            SemaphoreSlim slots = MeshParallelism.FaceSlots;
            int held = MeshParallelism.DegreeOfParallelism;
            for (int i = 0; i < held; i++)
                await slots.WaitAsync();

            Task run;
            BajajMultiOTVAssignmentView[] structures;
            try
            {
                run = RunAsync(view, outputPath); //Every structure is queued when this returns.
                structures = [.. view.WrapViews];
                Assert.IsFalse(view.Stop());
            }
            finally
            {
                slots.Release(held);
            }

            await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => run);
            return structures;
        }

        [TestMethod, Timeout(60000)]
        public async Task AStopReachesEveryStructure()
        {
            BajajMultiOTVAssignmentView[] structures = await StopWhileTilingAsync(new BajajMultiAssignmentTest());
            Assert.AreEqual(2, structures.Length);
            Assert.IsFalse(structures.Any(s => s.ToMeshedStructure().IsAssembled));
        }

        [TestMethod, Timeout(60000)]
        public async Task TheReportSaysTheRunWasStoppedAndTheNextRunReplacesIt()
        {
            await StopWhileTilingAsync(new BajajMultiAssignmentTest());
            StringAssert.Contains(Report(), "# Stopped: 0 of 2 structures were finished");
            Assert.IsFalse(Report().Contains("Run complete"));

            await RunAsync(new BajajMultiAssignmentTest());
            StringAssert.Contains(Report(), "# Run complete");
            Assert.IsFalse(Report().Contains("Stopped"));
        }

        /// <summary>The sorted copy is that of the last completed run.</summary>
        [TestMethod, Timeout(60000)]
        public async Task AStoppedRunIsNotReportedAsComplete()
        {
            await StopWhileTilingAsync(new BajajMultiAssignmentTest(), _folder);
            Assert.IsFalse(File.Exists(Path.Combine(_folder, FailedSliceReport.LatestFileName)));
        }

        [TestMethod, Timeout(60000)]
        public async Task ARunStoppedBeforeMeshingLeavesTheOlderReport()
        {
            File.WriteAllText(Path.Combine(_folder, ReportName), "older");
            BajajMultiAssignmentTest view = new();
            view.Stop();
            await Assert.ThrowsExceptionAsync<OperationCanceledException>(() => RunAsync(view));
            Assert.AreEqual("older", Report());
        }

        [TestMethod, Timeout(60000)]
        public async Task StopAfterEverythingIsMeshedChangesNothing()
        {
            BajajMultiAssignmentTest view = new();
            await RunAsync(view);
            Assert.IsTrue(view.Stop());
            Assert.IsFalse(view.IsStopped);
            Assert.AreEqual((2, 2), view.StructureProgress);
        }

        [TestMethod, Timeout(60000)]
        public async Task TheReportNamesTheStartOfTheRun()
        {
            await RunAsync(new BajajMultiAssignmentTest());
            StringAssert.Contains(Report(), "# Run started 12.23.2026 14.30.01");
        }

        #endregion

        #region The failed-slice report

        string _folder;

        [TestInitialize]
        public void MakeFolder() => _folder = Directory.CreateTempSubdirectory("HamrStop").FullName;

        [TestCleanup]
        public void RemoveFolder() => Directory.Delete(_folder, recursive: true);

        string[] Files() => [.. Directory.GetFiles(_folder).Select(Path.GetFileName)];

        static FailedSliceReproRecord Failure(ulong location, ulong structure = 180) => new(structure, [location], SliceFailureKind.Topology, "reason");

        [TestMethod]
        public void TheWindowsReportIsNamedLikeASavedMeshAndReplacesTheOlderOne()
        {
            foreach (ulong location in new ulong[] { 111, 222 })
            {
                using FailedSliceReport report = FailedSliceReport.ForWindow(null, _folder, "RC1 180", "12.23.2026 14.30.01", "12.23.2026 14.35.00", []);
                report.Record(Failure(location));
                report.Complete();
                Assert.AreEqual(Path.Combine(_folder, "RC1_180_failed_slices.txt"), report.Path);
            }

            CollectionAssert.AreEqual(new[] { "RC1_180_failed_slices.txt" }, Files());
            string text = File.ReadAllText(Path.Combine(_folder, "RC1_180_failed_slices.txt"));
            StringAssert.Contains(text, "222");
            Assert.IsFalse(text.Contains("111"), "the older run's failures are gone");
        }

        /// <summary>Import-FailedSlices.ps1 and the launch configurations read these names.</summary>
        [TestMethod]
        public void WithAnOutputFolderTheReportKeepsItsNames()
        {
            using (FailedSliceReport report = FailedSliceReport.ForWindow(_folder, Path.Combine(_folder, "unused"), "RC1 180", "12.23.2026 14.30.01", "12.23.2026 14.35.00", []))
                report.Complete();

            CollectionAssert.AreEquivalent(new[] { "bajajmultitest_failed_slices.txt", "bajajmultitest_failed_slices_12.23.2026_14.30.01.txt" }, Files());
        }

        [TestMethod]
        public void AReportThatCannotBeWrittenIsNotNamedAndDoesNotThrow()
        {
            string path = Path.Combine(_folder, "RC1_180_failed_slices.txt");
            File.WriteAllText(path, "older");
            using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (FailedSliceReport report = FailedSliceReport.ForWindow(null, _folder, "RC1 180", "s", "s", []))
            {
                report.Record(Failure(1));
                report.Complete();
                Assert.AreEqual($"The list could not be saved in {_folder}.", report.Problem);
                Assert.IsNull(report.Path, "the older file is not this run's report");
                Assert.AreEqual(1, report.Count);
            }

            using FailedSliceReport noFolder = FailedSliceReport.ForWindow(null, Path.Combine(path, "a file is no folder"), "RC1 180", "s", "s", []);
            noFolder.Complete();
            Assert.IsNull(noFolder.Path);
        }

        /// <summary>The status bar counts the failures of the structures that stay, so the file must hold the same ones.</summary>
        [TestMethod]
        public void AStoppedReportKeepsOnlyTheFailuresOfFinishedStructures()
        {
            using FailedSliceReport report = FailedSliceReport.ForWindow(null, _folder, "RC1 180", "s", "s", ["header"]);
            report.Record(Failure(111));
            report.Record(Failure(222, structure: 181));
            report.Stop(new HashSet<ulong> { 180, 182 }, 5);

            string text = File.ReadAllText(report.Path);
            StringAssert.Contains(text, "# header");
            StringAssert.Contains(text, "111");
            Assert.IsFalse(text.Contains("222"), "structure 181 was not finished");
            StringAssert.Contains(text, "# Stopped: 2 of 5 structures were finished; 1 slice(s) failed to mesh (1 Topology)");
        }

        /// <summary>Workers of a stopped run can still fail a slice after its report was closed.</summary>
        [TestMethod]
        public void AClosedReportTakesNoMoreLines()
        {
            FailedSliceReport report = FailedSliceReport.ForWindow(null, _folder, "RC1 180", "s", "s", []);
            report.Dispose();
            report.Record(Failure(777));
            Assert.IsFalse(File.ReadAllText(report.Path).Contains("777"));
        }

        #endregion
    }
}
