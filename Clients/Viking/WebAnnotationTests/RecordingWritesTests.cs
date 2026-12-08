using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ServiceModel;
using AnnotationService.Types;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using WebAnnotationModel;
using WebAnnotationModel.Service;

namespace WebAnnotationTests
{
    /// <summary>
    /// Record mode (<see cref="RecordingWrites.KeepInMemory"/>) never reaches the server, also through the index-key save
    /// that locations and structures use (Docs RC, 2026-12-07: a recorded Replace boundary called IAnnotateLocations.Update).
    /// </summary>
    [TestClass]
    public class RecordingWritesTests
    {
        private bool saved;

        [TestInitialize]
        public void SetUp() => saved = RecordingWrites.KeepInMemory;

        [TestCleanup]
        public void TearDown() => RecordingWrites.KeepInMemory = saved;

        private static LocationObj Changed(long id, DBACTION action) =>
            new(new Location { ID = id, ParentID = 1, Section = 5, DBAction = action });

        [TestMethod]
        public void AnUpdateStaysInMemoryAndNeverCallsTheServer()
        {
            RecordingWrites.KeepInMemory = true;
            FakeLocationStore store = new();
            LocationObj location = Changed(7, DBACTION.UPDATE);

            Assert.IsTrue(store.SaveList([location]));

            Assert.AreEqual(0, store.ServerCalls);
            Assert.AreEqual(DBACTION.NONE, location.DBAction, "kept as if saved");
        }

        [TestMethod]
        public void AnInsertThrowsAndNeverCallsTheServer()
        {
            RecordingWrites.KeepInMemory = true;
            FakeLocationStore store = new();

            Assert.ThrowsException<InvalidOperationException>(() => store.SaveList([Changed(-3, DBACTION.INSERT)]));
            Assert.AreEqual(0, store.ServerCalls);
        }

        [TestMethod]
        public void OutsideRecordModeTheSaveCallsTheServer()
        {
            RecordingWrites.KeepInMemory = false;
            FakeLocationStore store = new();

            store.SaveList([Changed(7, DBACTION.UPDATE)]);

            Assert.AreEqual(1, store.ServerCalls);
        }

        /// <summary>A location store with no channel: <see cref="CreateProxy"/> counts the call and fails as a refused login would.</summary>
        private sealed class FakeLocationStore : StoreBaseWithIndexKey<AnnotateLocationsClient, IAnnotateLocations, long, LongIndexGenerator, LocationObj, Location>
        {
            public int ServerCalls;

            public bool SaveList(List<LocationObj> objects) => Save(objects);

            protected override IClientChannel CreateProxy()
            {
                ServerCalls++;
                throw new System.ServiceModel.Security.SecurityAccessDeniedException("Access is denied.");
            }

            protected override long[] ProxyUpdate(IAnnotateLocations proxy, Location[] objects) => throw new NotSupportedException();
            public override void Init() { }
            public override LocationObj Add(LocationObj obj) => throw new NotSupportedException();
            public override ICollection<LocationObj> Add(ICollection<LocationObj> objs) => throw new NotSupportedException();
            public override bool Remove(LocationObj obj) => throw new NotSupportedException();
            protected override Location ProxyGetByID(IAnnotateLocations proxy, long ID) => throw new NotSupportedException();
            protected override Location[] ProxyGetByIDs(IAnnotateLocations proxy, long[] IDs) => throw new NotSupportedException();

            protected override Location[] ProxyGetBySection(IAnnotateLocations proxy, long SectionNumber, DateTime LastQuery,
                out long TicksAtQueryExecute, out long[] DeletedLocations) => throw new NotSupportedException();

            protected override IAsyncResult ProxyBeginGetBySection(IAnnotateLocations proxy, long SectionNumber, DateTime LastQuery,
                AsyncCallback callback, object asynchState) => throw new NotSupportedException();

            protected override Location[] ProxyGetBySectionRegion(IAnnotateLocations proxy, long SectionNumber, BoundingRectangle BBox,
                double MinRadius, DateTime LastQuery, out long TicksAtQueryExecute, out long[] DeletedLocations) => throw new NotSupportedException();

            protected override IAsyncResult ProxyBeginGetBySectionRegion(IAnnotateLocations proxy, long SectionNumber, BoundingRectangle BBox,
                double MinRadius, DateTime LastQuery, AsyncCallback callback, object asynchState) => throw new NotSupportedException();

            protected override Location[] ProxyGetBySectionCallback(out long TicksAtQueryExecute, out long[] DeletedLocations,
                GetObjectBySectionCallbackState<IAnnotateLocations, LocationObj> state, IAsyncResult result) => throw new NotSupportedException();

            protected override Location[] ProxyGetBySectionRegionCallback(out long TicksAtQueryExecute, out long[] DeletedLocations,
                GetObjectBySectionCallbackState<IAnnotateLocations, LocationObj> state, IAsyncResult result) => throw new NotSupportedException();

            public override ConcurrentDictionary<long, LocationObj> GetLocalObjectsForSection(long SectionNumber) => new();
        }
    }
}
