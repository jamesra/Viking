using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using Viking.gRPC.SegmentationServiceTypes.V1;
using WebAnnotation.UI.Commands.Segmentation;
using CoordinateSpace = Viking.gRPC.Geometry.V1.CoordinateSpace;
using TileGrid = Viking.gRPC.Geometry.V1.TileGrid;

namespace WebAnnotationTests.Commands
{
    /// <summary>
    /// <see cref="CellPrefetch"/> warms the structure being segmented: one call when a command starts, a re-send from each
    /// new section while the structure is recent, a cancel with structure 0, and nothing more once the server says it has
    /// no PrefetchCell.
    /// </summary>
    [TestClass]
    public class CellPrefetchTests
    {
        private static readonly TileGrid Grid = new()
        {
            Volume = "RC1",
            Channel = "TEM",
            Transform = "|Grid",
            Downsample = 1,
            Space = CoordinateSpace.Mosaic,
        };

        private DateTime now;
        private List<PrefetchCellRequest> sent = null!;
        private CellPrefetch prefetch = null!;

        [TestInitialize]
        public void Setup()
        {
            now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            sent = [];
            prefetch = new CellPrefetch(Timeout.Infinite, () => now);
        }

        private Task<PrefetchCellResponse> Record(PrefetchCellRequest request)
        {
            sent.Add(request);
            return Task.FromResult(new PrefetchCellResponse { Locations = 3, Sections = 3 });
        }

        [TestMethod]
        public async Task BeginSendsTheStructureFromTheCurrentSectionWithTheClickGrid()
        {
            await prefetch.Begin(Record, 7, 1234, Grid, 250);

            Assert.AreEqual(1, sent.Count);
            PrefetchCellRequest request = sent[0];
            Assert.AreEqual(7L, request.AnnotationContextId);
            Assert.AreEqual(1234L, request.StructureId);
            Assert.AreEqual(250, request.StartSection);
            Assert.AreEqual("|Grid", request.Grid.Transform);
            Assert.AreEqual("TEM", request.Grid.Channel);
            Assert.AreEqual(CoordinateSpace.Mosaic, request.Grid.Space);
            Assert.IsTrue(request.Generation > 0);
        }

        [TestMethod]
        public async Task SectionChangeResendsFromTheNewSectionWithAHigherGeneration()
        {
            await prefetch.Begin(Record, 7, 1234, Grid, 250);
            prefetch.OnSectionChanged(251);
            prefetch.OnSectionChanged(252);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(2, sent.Count, "two quick section changes send one call");
            Assert.AreEqual(1234L, sent[1].StructureId);
            Assert.AreEqual(252, sent[1].StartSection);
            Assert.IsTrue(sent[1].Generation > sent[0].Generation);
            Assert.IsFalse(string.IsNullOrEmpty(sent[0].ClientId));
            Assert.AreEqual(sent[0].ClientId, sent[1].ClientId, "one client id for the viewer's lifetime");
        }

        [TestMethod]
        public async Task SectionChangeWithoutAStructureSendsNothing()
        {
            prefetch.OnSectionChanged(251);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(0, sent.Count);
        }

        [TestMethod]
        public async Task SectionChangesStopAfterTheIdleLimit()
        {
            await prefetch.Begin(Record, 7, 1234, Grid, 250);
            now += CellPrefetch.IdleLimit + TimeSpan.FromSeconds(1);
            prefetch.OnSectionChanged(251);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(1, sent.Count);
        }

        [TestMethod]
        public async Task ANewStructureReplacesTheOld()
        {
            await prefetch.Begin(Record, 7, 1234, Grid, 250);
            await prefetch.Begin(Record, 7, 99, Grid, 250);
            prefetch.OnSectionChanged(260);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(99L, sent[2].StructureId);
            Assert.AreEqual(99L, prefetch.StructureId);
        }

        [TestMethod]
        public async Task CancelSendsStructureZeroOnceAndStopsResending()
        {
            await prefetch.Begin(Record, 7, 1234, Grid, 250);
            await prefetch.Cancel();
            await prefetch.Cancel();
            prefetch.OnSectionChanged(251);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(2, sent.Count);
            Assert.AreEqual(0L, sent[1].StructureId);
            Assert.AreEqual(7L, sent[1].AnnotationContextId);
            Assert.AreEqual(sent[0].ClientId, sent[1].ClientId, "the cancel names the same client");
            Assert.IsTrue(sent[1].Generation > sent[0].Generation);
        }

        [TestMethod]
        public async Task AServerWithoutPrefetchCellIsNotCalledAgain()
        {
            int calls = 0;
            Task<PrefetchCellResponse> unimplemented(PrefetchCellRequest request)
            {
                calls++;
                throw new RpcException(new Status(StatusCode.Unimplemented, "no PrefetchCell"));
            }

            await prefetch.Begin(unimplemented, 7, 1234, Grid, 250);
            await prefetch.Begin(unimplemented, 7, 1234, Grid, 251);
            prefetch.OnSectionChanged(252);
            await prefetch.SendPendingSectionAsync();
            await prefetch.Cancel();

            Assert.AreEqual(1, calls);
        }

        [TestMethod]
        public async Task OtherFailuresAreLoggedAndTheNextCallStillGoesOut()
        {
            int calls = 0;
            Task<PrefetchCellResponse> busy(PrefetchCellRequest request)
            {
                calls++;
                throw new RpcException(new Status(StatusCode.Unavailable, "busy"));
            }

            await prefetch.Begin(busy, 7, 1234, Grid, 250);
            prefetch.OnSectionChanged(251);
            await prefetch.SendPendingSectionAsync();

            Assert.AreEqual(2, calls);
        }

        [TestMethod]
        public async Task NoStructureOrContextSendsNothing()
        {
            await prefetch.Begin(Record, 7, 0, Grid, 250);
            await prefetch.Begin(Record, 0, 1234, Grid, 250);

            Assert.AreEqual(0, sent.Count);
        }
    }
}
