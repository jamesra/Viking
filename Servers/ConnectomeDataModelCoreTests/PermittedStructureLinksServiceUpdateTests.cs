using Grpc.Core;
using gRPCAnnotationService;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.DataModel.Annotation;
using Xunit;
using static ConnectomeDataModelCoreTests.StructureTypeServiceUpdateTests;
using EfLink = Viking.DataModel.Annotation.PermittedStructureLink;
using ProtoLink = Viking.AnnotationServiceTypes.gRPC.V1.Protos.PermittedStructureLink;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="PermittedStructureLinksService"/> over the shared catalog (DBVersion 112): one catalog call per
    /// batch row, in request order, each row replying with its action and the stored link (a delete echoes the request
    /// key); a row the catalog refuses fails only itself; None succeeds without a call and an action outside the enum
    /// fails without one. A single create maps a refusal to its status with the database's message. The catalog's own
    /// rules (missing type, existing or missing link) are SQL and are tested against the SQL container. No database is
    /// contacted (<see cref="FakeCatalog"/>, <see cref="FakeTables"/>).
    /// </summary>
    public class PermittedStructureLinksServiceUpdateTests
    {
        [Fact]
        public async Task BatchAppliesEachActionThroughTheCatalogInOrder()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Links.Add(Stored(3, 4, false));
            catalog.Links.Add(Stored(5, 6, true));
            using var db = NewContext(catalog);

            var response = await Update(db, catalog,
                Change(DBAction.Insert, 1, 2, true),
                new PermittedStructureLinkChange { Action = DBAction.None },
                Change(DBAction.Update, 3, 4, true),
                Change(DBAction.Delete, 5, 6));

            Assert.Equal(new[] { "LinkInsert 1->2 True", "LinkUpdate 3->4 True", "LinkDelete 5->6" }, catalog.Calls);
            Assert.Equal(new[] { DBAction.Insert, DBAction.None, DBAction.Update, DBAction.Delete }, response.Changes.Select(c => c.Action).ToArray());
            Assert.All(response.Changes, c => Assert.True(c.Sucess));
            Assert.Equal((1L, 2L, true), Key(response.Changes[0].Result));
            Assert.Null(response.Changes[1].Result);
            Assert.Equal((3L, 4L, true), Key(response.Changes[2].Result));
            Assert.Equal(new[] { (1L, 2L, true), (3L, 4L, true) }, catalog.Links.Select(Key).OrderBy(k => k).ToArray());
        }

        /// <summary>A delete replies with the request key (clients reconcile without a read), not the stored row.</summary>
        [Fact]
        public async Task DeleteEchoesTheRequestNotTheStoredRow()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Links.Add(Stored(1, 2, true));
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, Change(DBAction.Delete, 1, 2, false));

            Assert.Equal((1L, 2L, false), Key(Assert.Single(response.Changes).Result));
        }

        [Theory]
        [InlineData(50003)]
        [InlineData(50008)]
        [InlineData(50009)]
        public async Task RowTheCatalogRefusesFailsAloneAndLaterRowsStillRun(int number)
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Links.Add(Stored(5, 6, true));
            catalog.Refuse("LinkInsert 1->2", number);
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, Change(DBAction.Insert, 1, 2), Change(DBAction.Delete, 5, 6));

            Assert.Equal(new[] { false, true }, response.Changes.Select(c => c.Sucess).ToArray());
            Assert.Equal(new[] { DBAction.Insert, DBAction.Delete }, response.Changes.Select(c => c.Action).ToArray());
            Assert.Null(response.Changes[0].Result);
            Assert.Equal(new[] { "LinkInsert 1->2 False", "LinkDelete 5->6" }, catalog.Calls);
        }

        [Fact]
        public async Task ActionOutsideTheEnumFailsThatRowAndEchoesIt()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, Change((DBAction)42, 1, 2), Change(DBAction.Insert, 3, 4));

            Assert.Equal(new[] { false, true }, response.Changes.Select(c => c.Sucess).ToArray());
            Assert.Equal((DBAction)42, response.Changes[0].Action);
            Assert.Equal(new[] { "LinkInsert 3->4 False" }, catalog.Calls);
        }

        [Fact]
        public async Task FailureThatIsNotARefusalEndsTheBatchAsUnknown()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Fail("LinkInsert 1->2", new InvalidOperationException("database unavailable"));
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => Update(db, catalog, Change(DBAction.Insert, 1, 2), Change(DBAction.Insert, 3, 4)));

            Assert.Equal((StatusCode.Unknown, nameof(PermittedStructureLinksService.UpdatePermittedStructureLinks)), (e.StatusCode, e.Status.Detail));
            Assert.Equal(new[] { "LinkInsert 1->2 False" }, catalog.Calls);
        }

        [Fact]
        public async Task EveryCatalogCallRunsUnderTheCallsToken()
        {
            using var cts = new CancellationTokenSource();
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Links.Add(Stored(3, 4, false));
            using var db = NewContext(catalog);

            await Update(db, catalog, cts.Token, Change(DBAction.Insert, 1, 2), Change(DBAction.Update, 3, 4, true), Change(DBAction.Delete, 3, 4));

            Assert.Equal(3, catalog.Tokens.Count);
            Assert.All(catalog.Tokens, t => Assert.Equal(cts.Token, t));
        }

        [Fact]
        public async Task EmptyBatchRepliesEmptyWithoutACatalogCall()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var response = await Update(db, catalog);

            Assert.Empty(response.Changes);
            Assert.Empty(catalog.Calls);
        }

        [Fact]
        public async Task CreateInsertsThroughTheCatalogAndRepliesWithTheStoredLink()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var response = await Create(db, catalog, 1, 2, bidirectional: true);

            Assert.Equal(new[] { "LinkInsert 1->2 True" }, catalog.Calls);
            Assert.Equal((1L, 2L, true), Key(response.Result));
        }

        /// <summary>50003 (a type does not exist) is NotFound and 50008 (the link exists) AlreadyExists, with the database's message.</summary>
        [Theory]
        [InlineData(50003, StatusCode.NotFound)]
        [InlineData(50008, StatusCode.AlreadyExists)]
        [InlineData(50006, StatusCode.FailedPrecondition)]
        public async Task CreateRefusalMapsToItsStatusWithTheDatabaseMessage(int number, StatusCode expected)
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Refuse("LinkInsert", number);
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => Create(db, catalog, 1, 99));

            Assert.Equal((expected, $"refused {number}"), (e.StatusCode, e.Status.Detail));
            Assert.Empty(catalog.Links);
        }

        [Fact]
        public async Task CreateWithoutALinkIsInvalidArgumentWithoutACatalogCall()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => new PermittedStructureLinksService(db, NullLogger<PermittedStructureLinksService>.Instance, catalog)
                .CreatePermittedStructureLink(new CreatePermittedStructureLinkRequest(), new TestCallContext()));

            Assert.Equal((StatusCode.InvalidArgument, "A permitted structure link is required"), (e.StatusCode, e.Status.Detail));
            Assert.Empty(catalog.Calls);
        }

        private static Task<CreatePermittedStructureLinkResponse> Create(AnnotationContext db, FakeCatalog catalog, long source, long target, bool bidirectional = false) =>
            new PermittedStructureLinksService(db, NullLogger<PermittedStructureLinksService>.Instance, catalog).CreatePermittedStructureLink(
                new CreatePermittedStructureLinkRequest { NewObj = new ProtoLink { SourceTypeId = source, TargetTypeId = target, Bidirectional = bidirectional } },
                new TestCallContext());

        private static Task<UpdatePermittedStructureLinksResponse> Update(AnnotationContext db, FakeCatalog catalog, params PermittedStructureLinkChange[] changes) =>
            Update(db, catalog, CancellationToken.None, changes);

        private static Task<UpdatePermittedStructureLinksResponse> Update(AnnotationContext db, FakeCatalog catalog, CancellationToken callToken,
            params PermittedStructureLinkChange[] changes)
        {
            var request = new UpdatePermittedStructureLinksRequest();
            request.Changes.AddRange(changes);
            return new PermittedStructureLinksService(db, NullLogger<PermittedStructureLinksService>.Instance, catalog)
                .UpdatePermittedStructureLinks(request, new TestCallContext(callToken: callToken));
        }

        private static PermittedStructureLinkChange Change(DBAction action, long source, long target, bool bidirectional = false) =>
            new() { Action = action, Result = new ProtoLink { SourceTypeId = source, TargetTypeId = target, Bidirectional = bidirectional } };

        private static EfLink Stored(long source, long target, bool bidirectional) =>
            new() { SourceTypeId = source, TargetTypeId = target, Bidirectional = bidirectional };

        private static (long Source, long Target, bool Bidirectional) Key(ProtoLink link) =>
            (link.SourceTypeId, link.TargetTypeId, link.Bidirectional);

        private static (long Source, long Target, bool Bidirectional) Key(EfLink link) =>
            (link.SourceTypeId, link.TargetTypeId, link.Bidirectional);
    }
}
