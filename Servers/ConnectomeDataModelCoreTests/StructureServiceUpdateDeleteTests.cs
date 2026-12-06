using FsCheck;
using gRPCAnnotationService;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.DataModel.Annotation;
using Xunit;
using static ConnectomeDataModelCoreTests.LocationServiceUpdateDeleteTests;
using EfStructure = Viking.DataModel.Annotation.Structure;
using ProtoStructure = Viking.AnnotationServiceTypes.gRPC.V1.Protos.Structure;
using Timestamp = Google.Protobuf.WellKnownTypes.Timestamp;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="StructureService.Update"/> when one batch edits a structure and also deletes it, or deletes
    /// its parent. DeepDeleteStructure removes the structure and its child structures inside the batch's
    /// transaction, behind EF's back, so a structure the batch edited earlier must not be saved as an UPDATE of a
    /// row that is gone: SQL Server would report no rows affected and EF would fail and roll back the whole batch.
    /// The edit row keeps its success, as for a location edited and then deleted, and the delete stands.
    /// A create under a deleted structure, or an update that moves a structure under one, fails its own row instead
    /// of the batch's save, and so does a move of a structure under itself or one of its own descendants.
    /// No database is contacted: interceptors stand in for the connection, the transaction, the queries, the
    /// procedure and SaveChanges.
    /// </summary>
    public class StructureServiceUpdateDeleteTests
    {
        private const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        [Fact]
        public async Task UpdatingThenDeletingAStructureCommitsTheDelete()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            using var db = NewContext(store);
            Track(db, store, 1);

            var response = await NewService(db).Update(Request(Update(1), Delete(1)), new TestCallContext());

            Assert.Equal(new[] { (true, 0L), (true, 1L) }, response.Results.Select(r => (r.Success, r.DeletedId)).ToArray());
            Assert.Equal(1L, response.Results[0].Updated.Id);
            Assert.Empty(store.Saved);
            Assert.Empty(store.Rows);
            Assert.True(store.Committed);
        }

        /// <summary>The edit may name the deleted parent, as a client resending the whole structure does.</summary>
        [Theory]
        [InlineData(null)]
        [InlineData(1L)]
        public async Task EditingAChildThenDeletingItsParentCommitsTheDelete(long? editedParentId)
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            using var db = NewContext(store);
            Track(db, store, 2);

            var response = await NewService(db).Update(Request(Update(2, editedParentId), Delete(1)), new TestCallContext());

            Assert.Equal(new[] { (true, 0L), (true, 1L) }, response.Results.Select(r => (r.Success, r.DeletedId)).ToArray());
            Assert.Empty(store.Saved);
            Assert.Empty(store.Rows);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// DeepDeleteStructure takes every structure below the deleted one (DBVersion 106), so an edited grandchild is
        /// gone too and its edit is forgotten instead of failing the save.
        /// </summary>
        [Fact]
        public async Task EditingAGrandchildThenDeletingItsGrandparentCommitsTheDelete()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            store.AddStructure(3, parentId: 2);
            using var db = NewContext(store);
            Track(db, store, 3);

            var response = await NewService(db).Update(Request(Update(3), Delete(1)), new TestCallContext());

            Assert.Equal(new[] { (true, 0L), (true, 1L) }, response.Results.Select(r => (r.Success, r.DeletedId)).ToArray());
            Assert.Empty(store.Saved);
            Assert.Empty(store.Rows);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// A move under a parent the batch also deletes is still an edit of a structure a later row deletes, so it keeps
        /// its Success: the missing-parent failure applies only to a structure that survives the batch's deletes.
        /// </summary>
        [Fact]
        public async Task MovingAChildThenDeletingItAndItsNewParentCommitsTheDeletes()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 2);

            var response = await NewService(db).Update(Request(Update(2, parentId: 5), Delete(1), Delete(5)), new TestCallContext());

            Assert.Equal(new[] { (true, 0L), (true, 1L), (true, 5L) }, response.Results.Select(r => (r.Success, r.DeletedId)).ToArray());
            Assert.NotNull(response.Results[0].Updated);
            Assert.Empty(store.Saved);
            Assert.Empty(store.Rows);
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task DeletingThenUpdatingAStructureFailsTheUpdate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            using var db = NewContext(store);

            var response = await NewService(db).Update(Request(Delete(1), Update(1)), new TestCallContext());

            Assert.Equal(new[] { (true, 1L, false), (false, 0L, false) },
                response.Results.Select(r => (r.Success, r.DeletedId, r.Updated != null)).ToArray());
            Assert.Empty(store.Saved);
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task UpdatingAlongsideAnUnrelatedDeleteSavesTheEdit()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 1);

            var response = await NewService(db).Update(Request(Update(1), Delete(5)), new TestCallContext());

            Assert.Equal(new[] { (true, 0L), (true, 5L) }, response.Results.Select(r => (r.Success, r.DeletedId)).ToArray());
            Assert.Equal("edited", response.Results[0].Updated.Label);
            Assert.Equal(new[] { 1L }, store.Saved);
            Assert.Equal(new[] { 1L }, store.Rows.Keys);
            Assert.True(store.Committed);
        }

        /// <summary>A batch with no delete cannot lose a row behind EF's back, so it costs no extra query.</summary>
        [Fact]
        public async Task UpdatingWithoutADeleteRunsOnlyTheLookup()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            using var db = NewContext(store);
            Track(db, store, 1);

            var response = await NewService(db).Update(Request(Update(1), Update(8)), new TestCallContext());

            Assert.Equal(new[] { true, false }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(new[] { 1L }, store.Saved);
            Assert.Equal(2, store.Queries);
            Assert.Equal(1, store.TypeQueries);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// A create naming a structure type that does not exist would fail the save on FK_StructureBase_StructureType
        /// and roll back every row, so only that create fails.
        /// </summary>
        [Fact]
        public async Task CreatingAStructureOfAMissingTypeFailsOnlyTheCreate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);

            var response = await NewService(db).Update(Request(Create(parentId: null, typeId: 99), Create(parentId: null), Update(5)), new TestCallContext());

            Assert.Equal(new[] { false, true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[0].Created);
            Assert.Equal(7L, response.Results[1].Created.TypeId);
            Assert.Equal(new long?[] { null }, store.CreatedUnder);
            Assert.Equal(new[] { 5L }, store.Saved);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// An update that changes a structure to a type that does not exist would fail the save on
        /// FK_StructureBase_StructureType and roll back every row, so only that update fails and reports no Updated.
        /// </summary>
        [Fact]
        public async Task ChangingAStructureToAMissingTypeFailsOnlyTheUpdate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5, 9);

            var response = await NewService(db).Update(Request(Update(5, typeId: 99), Update(9), Create(parentId: null)), new TestCallContext());

            Assert.Equal(new[] { false, true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[0].Updated);
            Assert.Equal(7L, response.Results[1].Updated.TypeId);
            Assert.Equal(new[] { 9L }, store.Saved);
            Assert.Equal(1, store.TypeQueries);
            Assert.True(store.Committed);
        }

        /// <summary>Proto3 sends an unset TypeId as 0, which keeps the stored type, so it needs no type lookup.</summary>
        [Fact]
        public async Task UpdatingWithTypeIdZeroKeepsTheTypeWithoutALookup()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);

            var response = await NewService(db).Update(Request(Update(5, typeId: 0)), new TestCallContext());

            Assert.True(Assert.Single(response.Results).Success);
            Assert.Equal(1L, response.Results[0].Updated.TypeId);
            Assert.Equal(new[] { 5L }, store.Saved);
            Assert.Equal(0, store.TypeQueries);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// A create under a structure the batch deletes would fail the save on FK_Structure_Structure and roll back
        /// every row, so only that create fails. The order of the create and the delete does not matter.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task CreatingAChildOfADeletedStructureFailsOnlyTheCreate(bool deleteFirst)
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);

            var request = deleteFirst
                ? Request(Delete(1), Create(parentId: 1), Create(parentId: null), Update(5))
                : Request(Create(parentId: 1), Delete(1), Create(parentId: null), Update(5));
            var response = await NewService(db).Update(request, new TestCallContext());

            var childRow = deleteFirst ? 1 : 0;
            Assert.Equal(Enumerable.Range(0, 4).Select(i => i != childRow).ToArray(),
                response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[childRow].Created);
            Assert.NotNull(response.Results[2].Created);
            Assert.Equal(new long?[] { null }, store.CreatedUnder);
            Assert.Equal(new[] { 5L }, store.Saved);
            Assert.Equal(new[] { 5L }, store.Rows.Keys);
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task CreatingAChildOfAStructureWhoseParentIsDeletedFailsOnlyTheCreate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            using var db = NewContext(store);

            var response = await NewService(db).Update(Request(Delete(1), Create(parentId: 2)), new TestCallContext());

            Assert.Equal(new[] { true, false }, response.Results.Select(r => r.Success).ToArray());
            Assert.Empty(store.CreatedUnder);
            Assert.Empty(store.Rows);
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task CreatingAChildOfALiveStructureBesideAnUnrelatedDeleteSavesTheCreate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            using var db = NewContext(store);

            var response = await NewService(db).Update(Request(Create(parentId: 1), Delete(5)), new TestCallContext());

            Assert.Equal(new[] { true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(1L, response.Results[0].Created.ParentId);
            Assert.Equal(new long?[] { 1 }, store.CreatedUnder);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// An update that moves a structure under one the batch deletes would fail the save on FK_Structure_Structure
        /// and roll back every row, so only that update fails. The order of the update and the delete does not matter.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public async Task MovingAStructureUnderADeletedStructureFailsOnlyTheUpdate(bool deleteFirst)
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5, 9);

            var request = deleteFirst
                ? Request(Delete(1), Update(5, parentId: 1), Create(parentId: null), Update(9))
                : Request(Update(5, parentId: 1), Delete(1), Create(parentId: null), Update(9));
            var response = await NewService(db).Update(request, new TestCallContext());

            var movedRow = deleteFirst ? 1 : 0;
            Assert.Equal(Enumerable.Range(0, 4).Select(i => i != movedRow).ToArray(),
                response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[movedRow].Updated);
            Assert.NotNull(response.Results[2].Created);
            Assert.Equal(new long?[] { null }, store.CreatedUnder);
            Assert.Equal(new[] { 9L }, store.Saved);
            Assert.Equal(new long?[] { null, null }, new[] { store.Rows[5], store.Rows[9] });
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task MovingAStructureUnderALiveStructureBesideAnUnrelatedDeleteSavesTheUpdate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5);

            var response = await NewService(db).Update(Request(Update(5, parentId: 1), Delete(9)), new TestCallContext());

            Assert.Equal(new[] { true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(1L, response.Results[0].Updated.ParentId);
            Assert.Equal(new[] { 5L }, store.Saved);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// A create or a move under a structure that does not exist would fail the save on FK_Structure_Structure and
        /// roll back every row even when the batch deletes nothing, so only those rows fail.
        /// </summary>
        [Fact]
        public async Task CreatingOrMovingUnderAMissingStructureWithoutADeleteFailsOnlyThoseRows()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5, 9);

            var response = await NewService(db).Update(
                Request(Create(parentId: 42), Update(5, parentId: 43), Create(parentId: 1), Update(9, parentId: 1)), new TestCallContext());

            Assert.Equal(new[] { false, false, true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[0].Created);
            Assert.Null(response.Results[1].Updated);
            Assert.Equal(1L, response.Results[2].Created.ParentId);
            Assert.Equal(new long?[] { 1 }, store.CreatedUnder);
            Assert.Equal(new[] { 9L }, store.Saved);
            Assert.Equal(new long?[] { null, 1 }, new[] { store.Rows[5], store.Rows[9] });
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task MovingUnderAMissingStructureInABatchOfUpdatesFailsOnlyTheMove()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5, 9);

            var response = await NewService(db).Update(Request(Update(5, parentId: 43), Update(9)), new TestCallContext());

            Assert.Equal(new[] { false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(new[] { 9L }, store.Saved);
            Assert.True(store.Committed);
        }

        /// <summary>An update that keeps its stored parent cannot break FK_Structure_Structure, so it costs no parent query.</summary>
        [Fact]
        public async Task UpdatingAChildThatKeepsItsParentRunsOnlyTheLookup()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            using var db = NewContext(store);
            Track(db, store, 2);

            var response = await NewService(db).Update(Request(Update(2, parentId: 1)), new TestCallContext());

            Assert.True(Assert.Single(response.Results).Success);
            Assert.Equal(new[] { 2L }, store.Saved);
            Assert.Equal(1, store.Queries);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// FK_Structure_Structure allows a structure to name itself as its parent, which leaves a cycle every walk of
        /// the Parent chain loops on, so only that update fails and reports no Updated.
        /// </summary>
        [Fact]
        public async Task MovingAStructureUnderItselfFailsOnlyThatUpdate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            store.AddStructure(9);
            using var db = NewContext(store);
            Track(db, store, 5, 9);

            var response = await NewService(db).Update(Request(Update(5, parentId: 5), Update(9, parentId: 5)), new TestCallContext());

            Assert.Equal(new[] { false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[0].Updated);
            Assert.Equal(new[] { 9L }, store.Saved);
            Assert.Equal(new long?[] { null, 5 }, new[] { store.Rows[5], store.Rows[9] });
            Assert.True(store.Committed);
        }

        /// <summary>Stored chain 1 (root) &lt;- 2 &lt;- 3: the root moved under its child or grandchild, neither tracked.</summary>
        [Theory]
        [InlineData(2L)]
        [InlineData(3L)]
        public async Task MovingAStructureUnderItsOwnDescendantFailsTheUpdate(long descendant)
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            store.AddStructure(3, parentId: 2);
            using var db = NewContext(store);
            Track(db, store, 1);

            var response = await NewService(db).Update(Request(Update(1, parentId: descendant)), new TestCallContext());

            Assert.False(Assert.Single(response.Results).Success);
            Assert.Null(response.Results[0].Updated);
            Assert.Empty(store.Saved);
            Assert.Null(store.Rows[1]);
            Assert.True(store.Committed);
        }

        [Fact]
        public async Task MovingUnderADescendantMadeEarlierInTheBatchFailsTheLaterUpdate()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2);
            using var db = NewContext(store);
            Track(db, store, 1, 2);

            var response = await NewService(db).Update(Request(Update(2, parentId: 1), Update(1, parentId: 2)), new TestCallContext());

            Assert.Equal(new[] { true, false }, response.Results.Select(r => r.Success).ToArray());
            Assert.Null(response.Results[1].Updated);
            Assert.Equal(new[] { 2L }, store.Saved);
            Assert.Equal(new long?[] { null, 1 }, new[] { store.Rows[1], store.Rows[2] });
        }

        /// <summary>Stored tree 1 (root) with children 2 and 3, and 4 under 3: moves under a sibling and a grandparent.</summary>
        [Fact]
        public async Task MovingUnderASiblingOrAnAncestorSavesTheUpdates()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            store.AddStructure(3, parentId: 1);
            store.AddStructure(4, parentId: 3);
            using var db = NewContext(store);
            Track(db, store, 2, 4);

            var response = await NewService(db).Update(Request(Update(2, parentId: 3), Update(4, parentId: 1)), new TestCallContext());

            Assert.Equal(new[] { true, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(new long?[] { 3, 1 }, new[] { store.Rows[2], store.Rows[4] });
            Assert.True(store.Committed);
        }

        /// <summary>
        /// A cycle already stored (1 and 2 name each other) that does not pass through the moved structure ends the
        /// walk instead of looping forever, and the move under it stands.
        /// </summary>
        [Fact]
        public async Task AStoredCycleAboveTheNewParentEndsTheWalk()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1, parentId: 2);
            store.AddStructure(2, parentId: 1);
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);

            var response = await Task.Run(() => NewService(db).Update(Request(Update(5, parentId: 1)), new TestCallContext()))
                .WaitAsync(TimeSpan.FromSeconds(30));

            Assert.True(Assert.Single(response.Results).Success);
            Assert.Equal(new[] { 5L }, store.Saved);
        }

        /// <summary>A kept, cleared or self parent needs no ancestor lookup beyond the update's own query.</summary>
        [Theory]
        [InlineData(1L)]
        [InlineData(null)]
        [InlineData(2L)]
        public async Task KeptClearedOrSelfParentRunsNoAncestorQuery(long? parentId)
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            store.AddStructure(2, parentId: 1);
            using var db = NewContext(store);
            Track(db, store, 2);

            var response = await NewService(db).Update(Request(Update(2, parentId)), new TestCallContext());

            Assert.Equal(parentId != 2, Assert.Single(response.Results).Success);
            Assert.Equal(1, store.Queries);
        }

        /// <summary>
        /// Moves (moved, newParent) over a random stored forest, none of it tracked, applied in order: each fails
        /// exactly when the new parent is the moved structure or below it in the tree the earlier moves left, and the
        /// saved tree is that tree.
        /// </summary>
        [Fact]
        public void MovesFailExactlyWhenTheyWouldCloseACycle()
        {
            var cases =
                from n in Gen.Choose(2, 7)
                from parents in Gen.Sequence(Enumerable.Range(1, n).Select(i => Gen.Choose(0, i - 1)))
                from count in Gen.Choose(1, 4)
                from moves in Gen.ArrayOf(count, Gen.Two(Gen.Choose(1, n)))
                select (Parents: parents.ToArray(), Moves: moves);

            Prop.ForAll(Arb.From(cases), c =>
            {
                var store = new FakeStructureDatabase();
                for (var i = 1; i <= c.Parents.Length; i++)
                    store.AddStructure(i, c.Parents[i - 1] == 0 ? null : c.Parents[i - 1]);
                var expectedParents = new Dictionary<long, long?>(store.Rows);
                var expectedSuccess = c.Moves.Select(m =>
                {
                    for (long? p = m.Item2; p.HasValue; p = expectedParents[p.Value])
                    {
                        if (p == m.Item1)
                            return false;
                    }
                    expectedParents[m.Item1] = m.Item2;
                    return true;
                }).ToArray();

                using var db = NewContext(store);
                var response = Task.Run(() => NewService(db).Update(
                    Request(c.Moves.Select(m => Update(m.Item1, parentId: m.Item2)).ToArray()), new TestCallContext())).GetAwaiter().GetResult();

                Assert.Equal(expectedSuccess, response.Results.Select(r => r.Success).ToArray());
                Assert.Equal(expectedParents.OrderBy(p => p.Key), store.Rows.OrderBy(p => p.Key));
            }).QuickCheckThrowOnFailure();
        }

        /// <summary>The Username a write stores is the caller's, never the one the payload carries.</summary>
        [Fact]
        public async Task CreateAndUpdateAreStampedWithTheCallerNotThePayloadUsername()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);
            var create = Create(parentId: null);
            create.Create.Username = "forged";
            var update = Update(5);
            update.Update.Username = "forged";

            var response = await NewService(db).Update(Request(create, update), new TestCallContext("caller"));

            Assert.Equal("caller", response.Results[0].Created.Username);
            Assert.Equal("caller", response.Results[1].Updated.Username);
        }

        /// <summary>A create's Created and LastModified are the time of the call, never the times the payload carries.</summary>
        [Fact]
        public async Task CreateIsStampedWithTheTimeOfTheCallNotThePayloadTimes()
        {
            var store = new FakeStructureDatabase();
            using var db = NewContext(store);
            var create = Create(parentId: null);
            create.Create.Created = Timestamp.FromDateTime(new DateTime(2001, 1, 1, 0, 0, 0, DateTimeKind.Utc));
            create.Create.LastModified = Timestamp.FromDateTime(new DateTime(2002, 1, 1, 0, 0, 0, DateTimeKind.Utc));

            var before = DateTime.UtcNow;
            var response = await NewService(db).Update(Request(create), new TestCallContext());
            var after = DateTime.UtcNow;

            var created = Assert.Single(response.Results).Created;
            Assert.InRange(created.Created.ToDateTime(), before, after);
            Assert.Equal(created.Created, created.LastModified);
        }

        /// <summary>A change with none of create, update or delete set fails its own row, reporting nothing, and the rest of the batch is saved.</summary>
        [Fact]
        public async Task ChangeWithNoActionFailsItsRowAndKeepsTheRest()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(5);
            using var db = NewContext(store);
            Track(db, store, 5);

            var response = await NewService(db).Update(Request(new StructureChangeRequest(), Update(5)), new TestCallContext());

            Assert.Equal(new[] { false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(StructureChangeResponse.ActionOneofCase.None, response.Results[0].ActionCase);
            Assert.Equal(new[] { 5L }, store.Saved);
            Assert.True(store.Committed);
        }

        /// <summary>A batch with no rows answers with no results and commits, without a query or a change to what is stored.</summary>
        [Fact]
        public async Task EmptyBatchAnswersNoResultsWithoutAQuery()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            using var db = NewContext(store);

            var response = await NewService(db).Update(Request(), new TestCallContext());

            Assert.Empty(response.Results);
            Assert.Equal(0, store.Queries);
            Assert.Equal(0, store.TypeQueries);
            Assert.Empty(store.Saved);
            Assert.Equal(new[] { 1L }, store.Rows.Keys);
            Assert.True(store.Committed);
        }

        /// <summary>
        /// Two updates of one structure in a batch both succeed, in order: each row reports the structure as its own
        /// update left it, and the structure is saved once.
        /// </summary>
        [Fact]
        public async Task UpdatingAStructureTwiceReportsEachUpdateAndSavesItOnce()
        {
            var store = new FakeStructureDatabase();
            store.AddStructure(1);
            using var db = NewContext(store);
            Track(db, store, 1);
            var again = Update(1);
            again.Update.Label = "again";

            var response = await NewService(db).Update(Request(Update(1), again), new TestCallContext());

            Assert.Equal(new[] { (true, "edited"), (true, "again") },
                response.Results.Select(r => (r.Success, r.Updated.Label)).ToArray());
            Assert.Equal(new[] { 1L }, store.Saved);
            Assert.True(store.Committed);
        }

        private static StructureService NewService(AnnotationContext db) => new(db, NullLogger<StructureService>.Instance);

        private static StructureChangeRequest Delete(long id) => new() { Delete = id };

        private static StructureChangeRequest Create(long? parentId, long typeId = 7)
        {
            var structure = new ProtoStructure { TypeId = typeId, Label = "new" };
            if (parentId.HasValue)
                structure.ParentId = parentId.Value;
            return new() { Create = structure };
        }

        private static StructureChangeRequest Update(long id, long? parentId = null, long typeId = 7)
        {
            var structure = new ProtoStructure { Id = id, TypeId = typeId, Label = "edited" };
            if (parentId.HasValue)
                structure.ParentId = parentId.Value;
            return new() { Update = structure };
        }

        private static UpdateStructuresRequest Request(params StructureChangeRequest[] changes)
        {
            var request = new UpdateStructuresRequest();
            request.Objs.AddRange(changes);
            return request;
        }

        /// <summary>
        /// Tracks the stored structures as the service's by-ID query would, so the fake only has to answer that
        /// query with the key (EF returns the tracked instance without reading the other columns).
        /// </summary>
        private static void Track(AnnotationContext db, FakeStructureDatabase store, params long[] ids)
        {
            foreach (var id in ids)
                db.Structures.Attach(new EfStructure { Id = id, ParentId = store.Rows[id], TypeId = 1, Username = "someone" });
        }

        private static AnnotationContext NewContext(FakeStructureDatabase store) =>
            new(new DbContextOptionsBuilder<AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .AddInterceptors(store)
                .Options);

        /// <summary>
        /// Stands in for the Structure table. Opening the connection is suppressed; commands and the transaction
        /// are fakes. A Structure query returns each stored row whose ID is among its parameter values, in the columns
        /// its SELECT list names (columns other than ID and ParentID hold fixed values).
        /// DeepDeleteStructure removes the structure and every structure below it, as the procedure does. SaveChanges is
        /// suppressed and records the structures it would update; an update or delete of one whose row is gone fails
        /// the save with <see cref="DbUpdateConcurrencyException"/>, as EF does when SQL Server reports no rows affected.
        /// An insert or update whose ParentID row is gone fails the save with <see cref="DbUpdateException"/>, as
        /// FK_Structure_Structure does; a saved update stores its ParentID.
        /// A StructureType query returns the IDs among its parameter values that are in <see cref="Types"/>, and an
        /// insert or update naming any other TypeID fails the save, as FK_StructureBase_StructureType does.
        /// </summary>
        private sealed class FakeStructureDatabase : IDbConnectionInterceptor, IDbCommandInterceptor, IDbTransactionInterceptor, ISaveChangesInterceptor
        {
            private static readonly Regex SelectedColumn = new(@"\]\.\[(\w+)\]");

            /// <summary>The Structure columns a query may select, from a stored row's ID and ParentID.</summary>
            private static readonly Dictionary<string, (Type Type, Func<long, long?, object> Value)> Columns = new()
            {
                ["ID"] = (typeof(long), (id, _) => id),
                ["ParentID"] = (typeof(long), (_, parentId) => parentId),
                ["TypeID"] = (typeof(long), (_, _) => 1L),
                ["Confidence"] = (typeof(double), (_, _) => 0.5),
                ["Created"] = (typeof(DateTime), (_, _) => new DateTime(2026, 1, 1)),
                ["LastModified"] = (typeof(DateTime), (_, _) => new DateTime(2026, 1, 1)),
                ["Label"] = (typeof(string), (_, _) => null),
                ["Notes"] = (typeof(string), (_, _) => null),
                ["Tags"] = (typeof(string), (_, _) => null),
                ["Username"] = (typeof(string), (_, _) => "someone"),
                ["Verified"] = (typeof(bool), (_, _) => false),
                ["Version"] = (typeof(byte[]), (_, _) => new byte[8]),
            };

            /// <summary>Stored structures: ID to ParentID.</summary>
            public Dictionary<long, long?> Rows { get; } = new();

            /// <summary>IDs of the structures the batch's save would update.</summary>
            public long[] Saved { get; private set; } = Array.Empty<long>();

            /// <summary>ParentIDs of the structures the batch's save would insert.</summary>
            public long?[] CreatedUnder { get; private set; } = Array.Empty<long?>();

            /// <summary>Stored structure types: the TypeIDs a structure may name.</summary>
            public HashSet<long> Types { get; } = new() { 1, 7 };

            /// <summary>Number of Structure queries the batch ran.</summary>
            public int Queries { get; private set; }

            /// <summary>Number of StructureType queries the batch ran.</summary>
            public int TypeQueries { get; private set; }

            public bool Committed { get; private set; }

            public void AddStructure(long id, long? parentId = null) => Rows[id] = parentId;

            public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
                InterceptionResult.Suppress();

            public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult.Suppress());

            public InterceptionResult<DbCommand> CommandCreating(CommandCorrelatedEventData eventData, InterceptionResult<DbCommand> result) =>
                InterceptionResult<DbCommand>.SuppressWithResult(new FakeCommand());

            public ValueTask<InterceptionResult<DbTransaction>> TransactionStartingAsync(DbConnection connection, TransactionStartingEventData eventData, InterceptionResult<DbTransaction> result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult<DbTransaction>.SuppressWithResult(new FakeTransaction(connection, () => Committed = true)));

            public ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                if (!command.CommandText.Contains("[DeepDeleteStructure]", StringComparison.Ordinal))
                    throw new InvalidOperationException($"Unexpected command: {command.CommandText}");

                var gone = new HashSet<long> { (long)command.Parameters["DeleteID"].Value };
                bool added;
                do
                {
                    var below = Rows.Where(r => r.Value.HasValue && gone.Contains(r.Value.Value)).Select(r => r.Key).ToArray();
                    added = false;
                    foreach (var child in below)
                        added |= gone.Add(child);
                } while (added);
                foreach (var id in gone)
                    Rows.Remove(id);
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(-1));
            }

            public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                var isTypeQuery = command.CommandText.Contains("FROM [StructureType]", StringComparison.Ordinal);
                if (!isTypeQuery && !command.CommandText.Contains("FROM [Structure]", StringComparison.Ordinal))
                    throw new InvalidOperationException($"Unexpected query: {command.CommandText}");

                if (isTypeQuery)
                    TypeQueries++;
                else
                    Queries++;
                var keys = command.Parameters.Cast<DbParameter>().SelectMany(p => KeyValues(p.Value)).ToHashSet();
                var columns = isTypeQuery
                    ? new[] { "ID" }
                    : SelectedColumn.Matches(command.CommandText.Substring(0, command.CommandText.IndexOf("FROM", StringComparison.Ordinal)))
                        .Select(m => m.Groups[1].Value).ToArray();
                var answer = new DataTable();
                foreach (var column in columns)
                    answer.Columns.Add(column, Columns[column].Type);
                foreach (var id in (isTypeQuery ? Types : (IEnumerable<long>)Rows.Keys).Where(keys.Contains))
                    answer.Rows.Add(columns.Select(c => Columns[c].Value(id, isTypeQuery ? null : Rows[id]) ?? DBNull.Value).ToArray());
                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(answer.CreateDataReader()));
            }

            public ValueTask<InterceptionResult<int>> SavingChangesAsync(DbContextEventData eventData, InterceptionResult<int> result, CancellationToken cancellationToken = default)
            {
                var entries = eventData.Context.ChangeTracker.Entries<EfStructure>().ToList();
                // EF counts rows for an UPDATE and a DELETE alike, so marking a vanished row Deleted instead of
                // detaching it would fail the save the same way the stale UPDATE did.
                if (entries.Any(e => (e.State == EntityState.Modified || e.State == EntityState.Deleted) && !Rows.ContainsKey(e.Entity.Id)))
                    throw new DbUpdateConcurrencyException("The database operation was expected to affect 1 row(s), but actually affected 0 row(s).");

                if (entries.Any(e => (e.State == EntityState.Added || e.State == EntityState.Modified) && !Types.Contains(e.Entity.TypeId)))
                    throw new DbUpdateException("The INSERT or UPDATE statement conflicted with the FOREIGN KEY constraint \"FK_StructureBase_StructureType\".");

                var added = entries.Where(e => e.State == EntityState.Added).ToList();
                if (added.Any(e => e.Entity.ParentId.HasValue && !Rows.ContainsKey(e.Entity.ParentId.Value)))
                    throw new DbUpdateException("The INSERT statement conflicted with the FOREIGN KEY SAME TABLE constraint \"FK_Structure_Structure\".");
                CreatedUnder = added.Select(e => e.Entity.ParentId).ToArray();

                var updated = entries.Where(e => e.State == EntityState.Modified).ToList();
                if (updated.Any(e => e.Entity.ParentId.HasValue && !Rows.ContainsKey(e.Entity.ParentId.Value)))
                    throw new DbUpdateException("The UPDATE statement conflicted with the FOREIGN KEY SAME TABLE constraint \"FK_Structure_Structure\".");
                Saved = updated.Select(e => e.Entity.Id).OrderBy(id => id).ToArray();
                foreach (var e in updated)
                    Rows[e.Entity.Id] = e.Entity.ParentId;
                return ValueTask.FromResult(InterceptionResult<int>.SuppressWithResult(updated.Count));
            }

            /// <summary>The ID values a parameter carries: one number, or a JSON array of them for a Contains list.</summary>
            private static IEnumerable<long> KeyValues(object value) => value switch
            {
                long l => new[] { l },
                string json when json.StartsWith('[') => JsonSerializer.Deserialize<long[]>(json),
                _ => Array.Empty<long>()
            };
        }
    }
}
