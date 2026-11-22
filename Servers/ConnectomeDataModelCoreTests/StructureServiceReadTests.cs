using gRPCAnnotationService;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using System;
using System.Collections.Generic;
using System.Data;
using System.Data.Common;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using Viking.AnnotationServiceTypes.gRPC.V1.Protos;
using Xunit;
using static ConnectomeDataModelCoreTests.LocationServiceUpdateDeleteTests;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins the offline read behavior of <see cref="StructureService.GetStructures"/>,
    /// <see cref="StructureService.GetStructuresOfType"/>, <see cref="StructureService.GetChildStructures"/> and
    /// <see cref="StructureService.GetLinkedStructures"/>: GetStructures returns every stored structure,
    /// GetStructuresOfType filters by TypeId, GetChildStructures filters by ParentId and is not recursive,
    /// and GetLinkedStructures returns the links that name the requested ID as source or target, in either
    /// direction. Also pins AttachStructureLinksAsync, which the first three RPCs ride on: a link between two
    /// structures both in the result set is attached to each side once, and a link to a structure outside the
    /// result set (a grandchild GetChildStructures does not return) is attached only to the side that is present.
    /// No database is contacted: an interceptor answers the Structure and StructureLink queries from an in-memory
    /// table built by the test.
    /// </summary>
    public class StructureServiceReadTests
    {
        private const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        [Fact]
        public async Task GetStructuresReturnsEveryStructureWithLinksAttached()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1, typeId: 7);
            table.AddStructure(2, typeId: 9, parentId: 1);
            table.AddLink(1, 2);
            using var db = NewContext(table);

            var response = await NewService(db).GetStructures(new GetStructuresRequest(), new TestCallContext());

            Assert.Equal(new[] { 1L, 2L }, response.Results.Select(s => s.Id).OrderBy(id => id).ToArray());
            Assert.Equal(new[] { 2L }, response.Results.Single(s => s.Id == 1).Links.Select(l => l.TargetId).ToArray());
            Assert.Equal(new[] { 1L }, response.Results.Single(s => s.Id == 2).Links.Select(l => l.SourceId).ToArray());
        }

        [Fact]
        public async Task GetStructuresOnAnEmptyTableReturnsNoResults()
        {
            using var db = NewContext(new FakeStructureReadTable());

            var response = await NewService(db).GetStructures(new GetStructuresRequest(), new TestCallContext());

            Assert.Empty(response.Results);
        }

        [Fact]
        public async Task GetStructuresOfTypeFiltersByTypeId()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1, typeId: 7);
            table.AddStructure(2, typeId: 9);
            table.AddStructure(3, typeId: 7);
            using var db = NewContext(table);

            var response = await NewService(db).GetStructuresOfType(new GetStructuresOfTypeRequest { Id = 7 }, new TestCallContext());

            Assert.Equal(new[] { 1L, 3L }, response.Results.Select(s => s.Id).OrderBy(id => id).ToArray());
        }

        [Fact]
        public async Task GetStructuresOfTypeWithNoMatchReturnsNoResults()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1, typeId: 7);
            using var db = NewContext(table);

            var response = await NewService(db).GetStructuresOfType(new GetStructuresOfTypeRequest { Id = 99 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        [Fact]
        public async Task GetChildStructuresReturnsOnlyDirectChildrenNotGrandchildren()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1);
            table.AddStructure(2, parentId: 1);
            table.AddStructure(3, parentId: 2);
            using var db = NewContext(table);

            var response = await NewService(db).GetChildStructures(new GetChildStructuresRequest { StructureId = 1 }, new TestCallContext());

            Assert.Equal(new[] { 2L }, response.Results.Select(s => s.Id).ToArray());
        }

        [Fact]
        public async Task GetChildStructuresOfAChildlessStructureReturnsNoResults()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1);
            using var db = NewContext(table);

            var response = await NewService(db).GetChildStructures(new GetChildStructuresRequest { StructureId = 1 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        /// <summary>
        /// Structure 3's link to 4, a grandchild GetChildStructures does not return, is attached only to 3: the
        /// over-fetching source-or-target query still returns the link (3 is in the chunk), but the byId lookup
        /// that hydrates Structure.Links finds no entry for 4 and skips that side.
        /// </summary>
        [Fact]
        public async Task GetChildStructuresAttachesALinkToAStructureOutsideTheResultSetOnlyOnce()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(1);
            table.AddStructure(3, parentId: 1);
            table.AddStructure(4, parentId: 3);
            table.AddLink(3, 4);
            using var db = NewContext(table);

            var response = await NewService(db).GetChildStructures(new GetChildStructuresRequest { StructureId = 1 }, new TestCallContext());

            var child = Assert.Single(response.Results);
            Assert.Equal(3L, child.Id);
            Assert.Equal(new[] { (3L, 4L) }, child.Links.Select(l => (l.SourceId, l.TargetId)).ToArray());
        }

        /// <summary>A link between two structures that both pass the filter is attached to each side once, not twice.</summary>
        [Fact]
        public async Task ALinkBetweenTwoReturnedStructuresIsAttachedOnceOnEachSide()
        {
            var table = new FakeStructureReadTable();
            table.AddStructure(3, typeId: 7);
            table.AddStructure(8, typeId: 7);
            table.AddLink(3, 8);
            using var db = NewContext(table);

            var response = await NewService(db).GetStructuresOfType(new GetStructuresOfTypeRequest { Id = 7 }, new TestCallContext());

            Assert.Single(response.Results.Single(s => s.Id == 3).Links);
            Assert.Single(response.Results.Single(s => s.Id == 8).Links);
        }

        [Fact]
        public async Task GetLinkedStructuresReturnsLinksWhereTheIdIsSourceOrTarget()
        {
            var table = new FakeStructureReadTable();
            table.AddLink(3, 8); // 8 is the target
            table.AddLink(8, 9); // 8 is the source
            table.AddLink(1, 2); // unrelated to 8
            using var db = NewContext(table);

            var response = await NewService(db).GetLinkedStructures(new GetLinkedStructuresRequest { Id = 8 }, new TestCallContext());

            Assert.Equal(new[] { (3L, 8L), (8L, 9L) },
                response.Results.Select(l => (l.SourceId, l.TargetId)).OrderBy(l => l.Item1).ToArray());
        }

        [Fact]
        public async Task GetLinkedStructuresWithNoMatchingLinksReturnsNoResults()
        {
            var table = new FakeStructureReadTable();
            table.AddLink(1, 2);
            using var db = NewContext(table);

            var response = await NewService(db).GetLinkedStructures(new GetLinkedStructuresRequest { Id = 99 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        private static StructureService NewService(Viking.DataModel.Annotation.AnnotationContext db) =>
            new(db, NullLogger<StructureService>.Instance);

        private static Viking.DataModel.Annotation.AnnotationContext NewContext(FakeStructureReadTable table) =>
            new(new DbContextOptionsBuilder<Viking.DataModel.Annotation.AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .AddInterceptors(table)
                .Options);

        /// <summary>
        /// Stands in for the Structure and StructureLink tables: opening the connection is suppressed. A Structure
        /// query is answered with every stored row (GetStructures' full scan) unless its WHERE clause names
        /// TypeID or ParentID, in which case only the rows matching that one parameter's value are returned. A
        /// StructureLink query (the direct GetLinkedStructures lookup, or AttachStructureLinksAsync's
        /// chunk.Contains(Source) || chunk.Contains(Target), which EF renders as one bigint parameter per ID either
        /// way) is answered with every stored link whose source or target is among the command's parameter values.
        /// </summary>
        private sealed class FakeStructureReadTable : IDbConnectionInterceptor, IDbCommandInterceptor
        {
            private static readonly Regex SelectedColumn = new(@"\]\.\[(\w+)\]");

            private readonly List<(long Id, long TypeId, long? ParentId)> _structures = new();
            private readonly List<(long Source, long Target)> _links = new();

            public void AddStructure(long id, long typeId = 1, long? parentId = null) => _structures.Add((id, typeId, parentId));

            public void AddLink(long source, long target) => _links.Add((source, target));

            public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
                InterceptionResult.Suppress();

            public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult.Suppress());

            public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                var selectList = command.CommandText.Substring(0, command.CommandText.IndexOf("FROM", StringComparison.Ordinal));
                var columns = SelectedColumn.Matches(selectList).Select(m => m.Groups[1].Value).ToArray();
                var table = new DataTable();

                if (command.CommandText.Contains("FROM [Structure] AS", StringComparison.Ordinal))
                {
                    foreach (var column in columns)
                        table.Columns.Add(column, StructureColumnType(column));
                    foreach (var row in FilteredStructures(command))
                        table.Rows.Add(columns.Select(c => StructureColumnValue(row, c)).ToArray());
                }
                else if (command.CommandText.Contains("FROM [StructureLink] AS", StringComparison.Ordinal))
                {
                    var sourceOk = LinkColumnClause(command, "SourceID");
                    var targetOk = LinkColumnClause(command, "TargetID");
                    // The WHERE clause joins the SourceID and TargetID conditions with OR (GetLinkedStructures'
                    // direct lookup and AttachStructureLinksAsync's chunk.Contains both read either end); honor
                    // AND too so a mutant that swapped the connective, or either column's operator, is not masked.
                    var whereClause = command.CommandText.Substring(command.CommandText.IndexOf("WHERE", StringComparison.Ordinal));
                    var rows = Regex.IsMatch(whereClause, @"\bAND\b", RegexOptions.IgnoreCase)
                        ? _links.Where(l => sourceOk(l.Source) && targetOk(l.Target))
                        : _links.Where(l => sourceOk(l.Source) || targetOk(l.Target));
                    foreach (var column in columns)
                        table.Columns.Add(column, LinkColumnType(column));
                    foreach (var row in rows)
                        table.Rows.Add(columns.Select(c => LinkColumnValue(row, c)).ToArray());
                }
                else
                {
                    throw new InvalidOperationException($"Unexpected query: {command.CommandText}");
                }

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
            }

            /// <summary>
            /// The predicate the WHERE clause tests <paramref name="column"/> with: <c>= @p</c> or <c>&lt;&gt; @p</c>
            /// against one parameter's value, or <c>IN (@p1, @p2, ...)</c> against several (AttachStructureLinksAsync's
            /// chunk.Contains); a column the WHERE clause does not mention never matches.
            /// </summary>
            private static Func<long, bool> LinkColumnClause(DbCommand command, string column)
            {
                var values = command.Parameters.Cast<DbParameter>()
                    .ToDictionary(p => p.ParameterName.TrimStart('@'), p => Convert.ToInt64(p.Value));

                var equality = Regex.Match(command.CommandText, $@"\[{column}\]\s*(=|<>)\s*@(\w+)");
                if (equality.Success)
                {
                    var value = values[equality.Groups[2].Value];
                    return equality.Groups[1].Value == "=" ? v => v == value : v => v != value;
                }

                var inList = Regex.Match(command.CommandText, $@"\[{column}\]\s*IN\s*\(([^)]*)\)");
                if (inList.Success)
                {
                    var set = inList.Groups[1].Value.Split(',').Select(p => values[p.Trim().TrimStart('@')]).ToHashSet();
                    return set.Contains;
                }

                return _ => false;
            }

            private IEnumerable<(long Id, long TypeId, long? ParentId)> FilteredStructures(DbCommand command)
            {
                long Only() => Convert.ToInt64(((DbParameter)command.Parameters[0]).Value);

                if (command.CommandText.Contains("[TypeID] = @", StringComparison.Ordinal))
                    return _structures.Where(s => s.TypeId == Only());
                if (command.CommandText.Contains("[ParentID] = @", StringComparison.Ordinal))
                    return _structures.Where(s => s.ParentId == Only());
                return _structures;
            }

            private static Type StructureColumnType(string column) => column switch
            {
                "ID" or "ParentID" or "TypeID" => typeof(long),
                "Confidence" => typeof(double),
                "Verified" => typeof(bool),
                "Label" or "Notes" or "Tags" or "Username" => typeof(string),
                "Created" or "LastModified" => typeof(DateTime),
                "Version" => typeof(byte[]),
                _ => throw new InvalidOperationException($"Unexpected Structure column {column}")
            };

            private static object StructureColumnValue((long Id, long TypeId, long? ParentId) row, string column) => column switch
            {
                "ID" => row.Id,
                "ParentID" => row.ParentId.HasValue ? (object)row.ParentId.Value : DBNull.Value,
                "TypeID" => row.TypeId,
                "Confidence" => 0.5,
                "Verified" => false,
                "Username" => "someone",
                "Created" or "LastModified" => new DateTime(2026, 1, 1),
                "Version" => new byte[8],
                _ => DBNull.Value
            };

            private static Type LinkColumnType(string column) => column switch
            {
                "SourceID" or "TargetID" => typeof(long),
                "Bidirectional" => typeof(bool),
                "Tags" or "Username" => typeof(string),
                "Created" or "LastModified" => typeof(DateTime),
                _ => throw new InvalidOperationException($"Unexpected StructureLink column {column}")
            };

            private static object LinkColumnValue((long Source, long Target) row, string column) => column switch
            {
                "SourceID" => row.Source,
                "TargetID" => row.Target,
                "Bidirectional" => false,
                "Tags" => "",
                "Username" => "someone",
                "Created" or "LastModified" => new DateTime(2026, 1, 1),
                _ => throw new InvalidOperationException($"Unexpected StructureLink column {column}")
            };
        }
    }
}
