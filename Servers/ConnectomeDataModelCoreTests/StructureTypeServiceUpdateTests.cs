using Grpc.Core;
using gRPCAnnotationService;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Security.Claims;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Viking.DataModel.Annotation;
using Xunit;
using EfLink = Viking.DataModel.Annotation.PermittedStructureLink;
using EfStructureType = Viking.DataModel.Annotation.StructureType;
using ProtoStructureType = Viking.AnnotationServiceTypes.gRPC.V1.Protos.StructureType;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins the batch <see cref="StructureTypeService.Update"/> over the shared catalog (DBVersion 112): one catalog
    /// call per row, in request order, stamped with the caller's name whatever the payload carries; each row replies
    /// with the stored row read back after its call; an update sets Obsolete only when it changes; a delete marks the
    /// type obsolete and replies in Updated; a row the catalog refuses fails only itself, and a row with no action or
    /// naming a missing Id fails without a catalog call. The catalog's own rules (missing parent, duplicate name,
    /// cycles) are SQL and are tested against the SQL container. No database is contacted: <see cref="FakeCatalog"/>
    /// stands in for the procedures and <see cref="FakeTables"/> answers the read-backs from the catalog's rows.
    /// </summary>
    public class StructureTypeServiceUpdateTests
    {
        /// <summary>Unroutable endpoint; the interceptors suppress the connection and every query.</summary>
        internal const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        [Fact]
        public async Task BatchCreatesGoThroughTheCatalogInOrderAndReplyWithItsIds()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            var response = await UpdateAs("alice", db, catalog, CreateOf("A"), CreateOf("B", parentId: 1000));

            Assert.Equal(new[] { "Create A parent= user=alice", "Create B parent=1000 user=alice" }, catalog.Calls);
            Assert.All(response.Results, r => Assert.True(r.Success));
            Assert.Equal(new[] { (1000L, "A"), (1001L, "B") }, response.Results.Select(r => (r.Created.Id, r.Created.Name)).ToArray());
        }

        [Fact]
        public async Task CreateAndUpdateAreStampedWithTheCallerNotThePayloadUsername()
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Old"));
            using var db = NewContext(catalog);
            var create = CreateOf("New");
            create.Create.Username = "spoofed";
            var update = UpdateOf(1, "Renamed");
            update.Update.Username = "spoofed";

            var response = await UpdateAs("alice", db, catalog, create, update);

            Assert.Equal(new[] { "alice", "alice" }, catalog.Usernames);
            Assert.Equal(new[] { "alice", "alice" }, new[] { response.Results[0].Created.Username, response.Results[1].Updated.Username });
        }

        /// <summary>The proto carries neither MarkupType nor HotKey; the catalog gets Point and CHAR(0).</summary>
        [Fact]
        public async Task CreateSendsPointMarkupAndAnEmptyHotKey()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            using var db = NewContext(catalog);

            await Update(db, catalog, CreateOf("A"));

            var sent = Assert.Single(catalog.Sent);
            Assert.Equal(("Point", "\0"), (sent.MarkupType, sent.HotKey));
        }

        [Fact]
        public async Task UpdateSendsTheProtoFieldsOverTheStoredRowAndRepliesWithTheStoredRow()
        {
            var stored = Stored(1, "Old");
            stored.Notes = "old notes";
            var catalog = new FakeCatalog(firstId: 1000, stored, Stored(2, "Parent"));
            using var db = NewContext(catalog);
            var update = UpdateOf(1, "New", parentId: 2);
            update.Update.Notes = "new notes";
            update.Update.Color = 0xFF0000;

            var response = await Update(db, catalog, update);

            Assert.Equal(new[] { "Update 1 New parent=2 user=unknown" }, catalog.Calls);
            var sent = Assert.Single(catalog.Sent);
            Assert.Equal(("new notes", 0xFF0000), (sent.Notes, sent.Color));
            var row = Assert.Single(response.Results);
            Assert.True(row.Success);
            Assert.Equal((1L, "New", 2L, "new notes"), (row.Updated.Id, row.Updated.Name, row.Updated.ParentId, row.Updated.Notes));
        }

        [Theory]
        [InlineData(false, true)]
        [InlineData(true, false)]
        public async Task UpdateThatChangesObsoleteAlsoSetsIt(bool storedObsolete, bool requested)
        {
            var stored = Stored(1, "T");
            stored.Obsolete = storedObsolete;
            var catalog = new FakeCatalog(firstId: 1000, stored);
            using var db = NewContext(catalog);
            var update = UpdateOf(1, "T");
            update.Update.Obsolete = requested;

            var response = await Update(db, catalog, update);

            Assert.Equal(new[] { "Update 1 T parent= user=unknown", $"SetObsolete 1 {requested} user=unknown" }, catalog.Calls);
            Assert.Equal(requested, Assert.Single(response.Results).Updated.Obsolete);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task UpdateThatKeepsObsoleteDoesNotSetIt(bool obsolete)
        {
            var stored = Stored(1, "T");
            stored.Obsolete = obsolete;
            var catalog = new FakeCatalog(firstId: 1000, stored);
            using var db = NewContext(catalog);
            var update = UpdateOf(1, "T");
            update.Update.Obsolete = obsolete;

            await Update(db, catalog, update);

            Assert.Equal(new[] { "Update 1 T parent= user=unknown" }, catalog.Calls);
        }

        [Fact]
        public async Task UpdateOfAMissingIdFailsItsRowWithoutACatalogCallAndKeepsTheRest()
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Old"));
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, UpdateOf(99, "Ghost"), UpdateOf(1, "New"));

            Assert.Equal(new[] { false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(new[] { "Update 1 New parent= user=unknown" }, catalog.Calls);
        }

        /// <summary>Types are never deleted (DBVersion 112): a delete row marks the type obsolete and replies in Updated.</summary>
        [Fact]
        public async Task DeleteMarksTheTypeObsoleteAndRepliesWithTheStoredRow()
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Retired"));
            using var db = NewContext(catalog);

            var response = await UpdateAs("alice", db, catalog, DeleteOf(1));

            Assert.Equal(new[] { "SetObsolete 1 True user=alice" }, catalog.Calls);
            var row = Assert.Single(response.Results);
            Assert.True(row.Success);
            Assert.Equal(StructureTypeChangeResponse.ActionOneofCase.Updated, row.ActionCase);
            Assert.Equal((1L, "Retired", true), (row.Updated.Id, row.Updated.Name, row.Updated.Obsolete));
        }

        [Theory]
        [InlineData(50001)]
        [InlineData(50002)]
        [InlineData(50003)]
        [InlineData(50004)]
        public async Task RowTheCatalogRefusesFailsAloneAndLaterRowsStillRun(int number)
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Old"));
            catalog.Refuse("Create Dup", number);
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, CreateOf("A"), CreateOf("Dup"), DeleteOf(1));

            Assert.Equal(new[] { true, false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(StructureTypeChangeResponse.ActionOneofCase.None, response.Results[1].ActionCase);
            Assert.Equal(new[] { "Create A parent= user=unknown", "Create Dup parent= user=unknown", "SetObsolete 1 True user=unknown" },
                catalog.Calls);
        }

        [Fact]
        public async Task ChangeWithNoActionFailsItsRowAndKeepsTheRest()
        {
            var catalog = new FakeCatalog(firstId: 1000, Stored(1, "Old"));
            using var db = NewContext(catalog);

            var response = await Update(db, catalog, new StructureTypeChangeRequest(), UpdateOf(1, "New"));

            Assert.Equal(new[] { false, true }, response.Results.Select(r => r.Success).ToArray());
            Assert.Equal(StructureTypeChangeResponse.ActionOneofCase.None, response.Results[0].ActionCase);
            Assert.Equal(new[] { "Update 1 New parent= user=unknown" }, catalog.Calls);
        }

        /// <summary>A failure that is not a catalog refusal (an outage) ends the call as Unknown naming the RPC.</summary>
        [Fact]
        public async Task FailureThatIsNotARefusalEndsTheBatchAsUnknown()
        {
            var catalog = new FakeCatalog(firstId: 1000);
            catalog.Fail("Create B", new InvalidOperationException("database unavailable"));
            using var db = NewContext(catalog);

            var e = await Assert.ThrowsAsync<RpcException>(() => Update(db, catalog, CreateOf("A"), CreateOf("B"), CreateOf("C")));

            Assert.Equal((StatusCode.Unknown, nameof(StructureTypeService.Update)), (e.StatusCode, e.Status.Detail));
            Assert.Equal(new[] { "Create A parent= user=unknown", "Create B parent= user=unknown" }, catalog.Calls);
        }

        private static Task<UpdateStructureTypesResponse> Update(AnnotationContext db, FakeCatalog catalog, params StructureTypeChangeRequest[] changes) =>
            UpdateAs(null, db, catalog, changes);

        /// <summary>Sends the batch as <paramref name="caller"/>; null sends it as an anonymous caller.</summary>
        private static Task<UpdateStructureTypesResponse> UpdateAs(string caller, AnnotationContext db, FakeCatalog catalog,
            params StructureTypeChangeRequest[] changes)
        {
            var request = new UpdateStructureTypesRequest();
            request.Objs.AddRange(changes);
            return new StructureTypeService(db, NullLogger<StructureTypeService>.Instance, catalog).Update(request, new TestCallContext(caller));
        }

        private static StructureTypeChangeRequest UpdateOf(long id, string name, long? parentId = null)
        {
            var type = new ProtoStructureType { Id = id, Name = name, Code = "C" };
            if (parentId.HasValue)
                type.ParentId = parentId.Value;
            return new() { Update = type };
        }

        private static StructureTypeChangeRequest CreateOf(string name, long? parentId = null)
        {
            var type = new ProtoStructureType { Name = name, Code = name };
            if (parentId.HasValue)
                type.ParentId = parentId.Value;
            return new() { Create = type };
        }

        private static StructureTypeChangeRequest DeleteOf(long id) => new() { Delete = id };

        internal static EfStructureType Stored(long id, string name, long? parentId = null) => new()
        {
            Id = id, ParentId = parentId, Name = name, Code = "C", MarkupType = "Point", HotKey = "\0", Username = "stored", Version = new byte[8],
            Created = new DateTime(2020, 1, 1), LastModified = new DateTime(2020, 1, 1),
        };

        /// <summary>A context whose connection and queries <see cref="FakeTables"/> answers from <paramref name="catalog"/>'s rows.</summary>
        internal static AnnotationContext NewContext(FakeCatalog catalog) =>
            new(new DbContextOptionsBuilder<AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .AddInterceptors(new FakeTables(catalog))
                .Options);

        /// <summary>
        /// Stands in for the VikingShared procedures: keeps the shared rows (<see cref="Types"/>, <see cref="Links"/>),
        /// allocates type IDs from <c>firstId</c>, and records each call as text in <see cref="Calls"/>, the row each
        /// Create or Update was sent in <see cref="Sent"/>, and the token each ran under in <see cref="Tokens"/>. A call
        /// whose text starts with a prefix given to <see cref="Refuse"/> or <see cref="Fail"/> throws instead, after
        /// it is recorded.
        /// </summary>
        internal sealed class FakeCatalog(long firstId, params EfStructureType[] types) : ISharedStructureTypeCatalog
        {
            private long _next = firstId;
            private readonly List<(string Prefix, Exception Error)> _failures = new();

            public List<EfStructureType> Types { get; } = types.ToList();
            public List<EfLink> Links { get; } = new();
            public List<string> Calls { get; } = new();
            public List<EfStructureType> Sent { get; } = new();
            public List<CancellationToken> Tokens { get; } = new();

            /// <summary>Username of every type write (Create, Update, SetObsolete), in call order.</summary>
            public List<string> Usernames { get; } = new();

            /// <summary>Calls starting with <paramref name="prefix"/> throw the refusal THROW <paramref name="number"/> would raise.</summary>
            public void Refuse(string prefix, int number) =>
                _failures.Add((prefix, new SharedCatalogRefusal(number, $"refused {number}")));

            /// <summary>Calls starting with <paramref name="prefix"/> throw <paramref name="error"/>.</summary>
            public void Fail(string prefix, Exception error) => _failures.Add((prefix, error));

            public Task<long> CreateAsync(EfStructureType row, CancellationToken ct)
            {
                Record($"Create {row.Name} parent={row.ParentId} user={row.Username}", ct, row);
                var stored = Copy(row);
                stored.Id = _next++;
                Types.Add(stored);
                return Task.FromResult(stored.Id);
            }

            public Task UpdateAsync(EfStructureType row, CancellationToken ct)
            {
                Record($"Update {row.Id} {row.Name} parent={row.ParentId} user={row.Username}", ct, row);
                var index = Types.FindIndex(t => t.Id == row.Id);
                var stored = Copy(row);
                stored.Obsolete = Types[index].Obsolete;
                Types[index] = stored;
                return Task.CompletedTask;
            }

            public Task SetObsoleteAsync(long id, bool obsolete, string username, CancellationToken ct)
            {
                Record($"SetObsolete {id} {obsolete} user={username}", ct);
                Usernames.Add(username);
                var stored = Types.Single(t => t.Id == id);
                stored.Obsolete = obsolete;
                stored.Username = username;
                return Task.CompletedTask;
            }

            public Task InsertLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct)
            {
                Record($"LinkInsert {sourceTypeId}->{targetTypeId} {bidirectional}", ct);
                Links.Add(new EfLink { SourceTypeId = sourceTypeId, TargetTypeId = targetTypeId, Bidirectional = bidirectional });
                return Task.CompletedTask;
            }

            public Task UpdateLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct)
            {
                Record($"LinkUpdate {sourceTypeId}->{targetTypeId} {bidirectional}", ct);
                Links.Single(l => l.SourceTypeId == sourceTypeId && l.TargetTypeId == targetTypeId).Bidirectional = bidirectional;
                return Task.CompletedTask;
            }

            public Task DeleteLinkAsync(long sourceTypeId, long targetTypeId, CancellationToken ct)
            {
                Record($"LinkDelete {sourceTypeId}->{targetTypeId}", ct);
                Links.RemoveAll(l => l.SourceTypeId == sourceTypeId && l.TargetTypeId == targetTypeId);
                return Task.CompletedTask;
            }

            private void Record(string call, CancellationToken ct, EfStructureType sent = null)
            {
                Calls.Add(call);
                Tokens.Add(ct);
                if (sent != null)
                {
                    Sent.Add(Copy(sent));
                    Usernames.Add(sent.Username);
                }

                var failure = _failures.FirstOrDefault(f => call.StartsWith(f.Prefix, StringComparison.Ordinal));
                if (failure.Error != null)
                    throw failure.Error;
            }

            /// <summary>The row as the catalog would store it: fixed timestamps and a rowversion.</summary>
            private static EfStructureType Copy(EfStructureType row) => new()
            {
                Id = row.Id, ParentId = row.ParentId, Name = row.Name, Notes = row.Notes, MarkupType = row.MarkupType,
                Tags = row.Tags, StructureTags = row.StructureTags, Abstract = row.Abstract, Color = row.Color, Code = row.Code,
                HotKey = row.HotKey, Username = row.Username, Obsolete = row.Obsolete, Version = new byte[8],
                Created = new DateTime(2021, 1, 1), LastModified = new DateTime(2021, 1, 1),
            };
        }

        /// <summary>
        /// Stands in for the StructureType and PermittedStructureLink tables: opening the connection is suppressed and
        /// each query is answered from <see cref="FakeCatalog"/>'s current rows. A StructureType query
        /// (<c>WHERE [t].[ID] = @p</c>) returns the type with that Id; a PermittedStructureLink query returns the link
        /// whose source and target are its two parameters, in that order. Columns come in the order the SELECT names
        /// them.
        /// </summary>
        internal sealed class FakeTables(FakeCatalog catalog) : IDbConnectionInterceptor, IDbCommandInterceptor
        {
            private static readonly Regex SelectedColumn = new(@"\]\.\[(\w+)\]");
            private static readonly Regex FromTable = new(@"FROM \[(\w+)\]");

            private static readonly Dictionary<string, (Type Type, Func<EfStructureType, object> Value)> TypeColumns = new()
            {
                ["ID"] = (typeof(long), t => t.Id),
                ["ParentID"] = (typeof(long), t => t.ParentId),
                ["Abstract"] = (typeof(bool), t => t.Abstract),
                ["Code"] = (typeof(string), t => t.Code),
                ["Color"] = (typeof(int), t => t.Color),
                ["Created"] = (typeof(DateTime), t => t.Created),
                ["HotKey"] = (typeof(string), t => t.HotKey),
                ["LastModified"] = (typeof(DateTime), t => t.LastModified),
                ["MarkupType"] = (typeof(string), t => t.MarkupType),
                ["Name"] = (typeof(string), t => t.Name),
                ["Notes"] = (typeof(string), t => t.Notes),
                ["Obsolete"] = (typeof(bool), t => t.Obsolete),
                ["StructureTags"] = (typeof(string), t => t.StructureTags),
                ["Tags"] = (typeof(string), t => t.Tags),
                ["Username"] = (typeof(string), t => t.Username),
                ["Version"] = (typeof(byte[]), t => t.Version),
            };

            public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
                InterceptionResult.Suppress();

            public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult.Suppress());

            public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                var text = command.CommandText;
                var key = command.Parameters.Cast<DbParameter>().Select(p => Convert.ToInt64(p.Value)).ToArray();
                var selectList = text.Substring(0, text.IndexOf("FROM", StringComparison.Ordinal));
                var columns = SelectedColumn.Matches(selectList).Select(m => m.Groups[1].Value).ToArray();

                var table = new DataTable();
                if (FromTable.Match(text).Groups[1].Value == "StructureType")
                {
                    foreach (var column in columns)
                        table.Columns.Add(column, TypeColumns[column].Type);
                    foreach (var row in catalog.Types.Where(t => t.Id == key[0]))
                        table.Rows.Add(columns.Select(c => TypeColumns[c].Value(row) ?? DBNull.Value).ToArray());
                }
                else
                {
                    foreach (var column in columns)
                        table.Columns.Add(column, column == "Bidirectional" ? typeof(bool) : typeof(long));
                    foreach (var row in catalog.Links.Where(l => l.SourceTypeId == key[0] && l.TargetTypeId == key[1]))
                        table.Rows.Add(columns.Select(c => c switch
                        {
                            "SourceTypeID" => (object)row.SourceTypeId,
                            "TargetTypeID" => row.TargetTypeId,
                            "Bidirectional" => row.Bidirectional,
                            _ => throw new InvalidOperationException($"Unexpected PermittedStructureLink column {c}"),
                        }).ToArray());
                }

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
            }
        }

        /// <summary>
        /// Call context carrying an HTTP context (as ASP.NET Core hosting supplies) and the call's token, uncancelled
        /// unless the test passes one. The HTTP context is anonymous unless a caller name is given, which signs it in
        /// under that name.
        /// </summary>
        internal sealed class TestCallContext : ServerCallContext
        {
            /// <summary>Key Grpc.AspNetCore's GetHttpContext reads from <see cref="ServerCallContext.UserState"/>.</summary>
            private const string HttpContextKey = "__HttpContext";

            private readonly CancellationToken _callToken;

            public TestCallContext(string caller = null, CancellationToken callToken = default)
            {
                _callToken = callToken;
                var http = new DefaultHttpContext();
                if (caller != null)
                    http.User = new ClaimsPrincipal(new ClaimsIdentity(new[] { new Claim(ClaimTypes.Name, caller) }, authenticationType: "test"));
                UserState[HttpContextKey] = http;
            }

            protected override string MethodCore => "test";
            protected override string HostCore => "localhost";
            protected override string PeerCore => "127.0.0.1";
            protected override DateTime DeadlineCore => DateTime.MaxValue;
            protected override Metadata RequestHeadersCore { get; } = new();
            protected override CancellationToken CancellationTokenCore => _callToken;
            protected override Metadata ResponseTrailersCore { get; } = new();
            protected override Status StatusCore { get; set; }
            protected override WriteOptions WriteOptionsCore { get; set; }
            protected override AuthContext AuthContextCore => null;

            protected override ContextPropagationToken CreatePropagationTokenCore(ContextPropagationOptions options) =>
                throw new NotSupportedException();

            protected override Task WriteResponseHeadersAsyncCore(Metadata responseHeaders) => Task.CompletedTask;
        }
    }
}
