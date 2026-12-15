using Grpc.Core;
using gRPCAnnotationService;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Linq;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.DataModel.Annotation;
using Xunit;
using static ConnectomeDataModelCoreTests.StructureTypeServiceUpdateTests;
using ProtoStructureType = Viking.AnnotationServiceTypes.gRPC.V1.Protos.StructureType;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins <see cref="StructureTypeService.CreateStructureType"/> over the shared catalog (DBVersion 112): one
    /// catalog Create stamped with the caller's name rather than the payload's, the stored row with the catalog's ID
    /// echoed, a catalog refusal mapped to its status (<see cref="SharedCatalogRefusal.CodeFor"/>) with the database's
    /// message as the detail, any other failure mapped to Unknown, and a batch row with no action failing without a
    /// catalog call. No database is contacted (<see cref="FakeCatalog"/>, <see cref="FakeTables"/>).
    /// </summary>
    public class StructureTypeServiceCreateTests
    {
        [Fact]
        public async Task CreateStampsTheCallerAndEchoesTheStoredRowWithTheCatalogsId()
        {
            var catalog = new FakeCatalog(firstId: 777);
            using var db = NewContext(catalog);

            var response = await Create(db, catalog, new ProtoStructureType { Name = "Synapse", Code = "S", Username = "spoofed" });

            Assert.Equal(new[] { "Create Synapse parent= user=unknown" }, catalog.Calls);
            Assert.Equal(777L, response.Result.Id);
            Assert.Equal(("Synapse", "S", "unknown"), (response.Result.Name, response.Result.Code, response.Result.Username));
            Assert.False(response.Result.HasParentId);
        }

        [Fact]
        public async Task CreateUnderAParentSendsItAndEchoesIt()
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Parent"));
            using var db = NewContext(catalog);

            var response = await Create(db, catalog, new ProtoStructureType { Name = "Child", Code = "C", ParentId = 1 });

            Assert.Equal(new[] { "Create Child parent=1 user=unknown" }, catalog.Calls);
            Assert.Equal((1000L, true, 1L), (response.Result.Id, response.Result.HasParentId, response.Result.ParentId));
        }

        /// <summary>
        /// 50001 parent missing is NotFound, 50002 duplicate name AlreadyExists, 50004 cycle InvalidArgument, 50006 (this
        /// database does not share types) FailedPrecondition; the detail is the database's message.
        /// </summary>
        [Theory]
        [InlineData(50001, StatusCode.NotFound)]
        [InlineData(50002, StatusCode.AlreadyExists)]
        [InlineData(50004, StatusCode.InvalidArgument)]
        [InlineData(50006, StatusCode.FailedPrecondition)]
        public async Task CatalogRefusalMapsToItsStatusWithTheDatabaseMessage(int number, StatusCode expected)
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Refuse("Create", number);
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => Create(db, catalog, new ProtoStructureType { Name = "A", Code = "A" }));

            Assert.Equal((expected, $"refused {number}"), (e.StatusCode, e.Status.Detail));
            Assert.Empty(catalog.Types);
        }

        [Fact]
        public async Task CreateFailureIsReportedAsUnknownWithTheRpcName()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Fail("Create", new InvalidOperationException("database unavailable"));
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => Create(db, catalog, new ProtoStructureType { Name = "A", Code = "A" }));

            Assert.Equal((StatusCode.Unknown, nameof(StructureTypeService.CreateStructureType)), (e.StatusCode, e.Status.Detail));
        }

        [Fact]
        public async Task CreateWithoutAStructureTypeIsInvalidArgumentWithoutACatalogCall()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => new StructureTypeService(db, NullLogger<StructureTypeService>.Instance, catalog)
                .CreateStructureType(new CreateStructureTypeRequest(), new TestCallContext()));

            Assert.Equal((StatusCode.InvalidArgument, "A structure type is required"), (e.StatusCode, e.Status.Detail));
            Assert.Empty(catalog.Calls);
        }

        [Fact]
        public async Task BatchRowsWithoutAnActionFailWithoutACatalogCall()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var response = await new StructureTypeService(db, NullLogger<StructureTypeService>.Instance, catalog).Update(
                new UpdateStructureTypesRequest { Objs = { new StructureTypeChangeRequest(), new StructureTypeChangeRequest() } },
                new TestCallContext());

            Assert.Equal(new[] { false, false }, response.Results.Select(r => r.Success).ToArray());
            Assert.Empty(catalog.Calls);
        }

        private static Task<CreateStructureTypeResponse> Create(AnnotationContext db, FakeCatalog catalog, ProtoStructureType type) =>
            new StructureTypeService(db, NullLogger<StructureTypeService>.Instance, catalog)
                .CreateStructureType(new CreateStructureTypeRequest { Obj = type }, new TestCallContext());
    }
}
