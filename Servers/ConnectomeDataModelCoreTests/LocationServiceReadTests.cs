using gRPCAnnotationService;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using NetTopologySuite.Geometries;
using NetTopologySuite.IO;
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
using Xunit;
using static ConnectomeDataModelCoreTests.LocationServiceUpdateDeleteTests;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Pins the offline read behavior of <see cref="LocationService.GetLinkedLocations"/> (the peer ID of every
    /// link, in either direction, never the requested ID itself) and the row filters of
    /// <see cref="LocationService.GetLocationsForSection"/> (Z) and <see cref="LocationService.GetStructureLocations"/>
    /// (ParentId), plus GetLocationsForSection's QueryExecutedTime stamp being taken before the read. No database is
    /// contacted: an interceptor answers the Location and LocationLink queries from an in-memory table. A Location
    /// row cannot be materialized offline (its geometry columns are read through SqlDataReader), so the filter tests
    /// store rows that must NOT match and expect an empty answer: a filter that matched them would fail the read.
    /// </summary>
    public class LocationServiceReadTests
    {
        private const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        [Fact]
        public async Task GetLocationsForSectionWithNoLocationsOnThatZReturnsNoResults()
        {
            var table = new FakeLocationReadTable();
            table.AddLocation(1, parentId: 5, z: 10);
            using var db = NewContext(table);

            var response = await NewService(db).GetLocationsForSection(new GetLocationsForSectionRequest { Section = 99 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        /// <summary>
        /// QueryExecutedTime is read before the query runs: a polling caller that stores it as the next watermark
        /// cannot miss a row written while the read was in flight.
        /// </summary>
        [Fact]
        public async Task GetLocationsForSectionStampsQueryExecutedTimeBeforeTheRead()
        {
            var table = new FakeLocationReadTable();
            using var db = NewContext(table);
            var before = DateTime.UtcNow;

            var response = await NewService(db).GetLocationsForSection(new GetLocationsForSectionRequest { Section = 99 }, new TestCallContext());

            var stamp = response.QueryExecutedTime.ToDateTime();
            Assert.InRange(stamp, before, table.FirstReadAt.Value);
        }

        [Fact]
        public async Task GetStructureLocationsOfAStructureWithNoLocationsReturnsNoResults()
        {
            var table = new FakeLocationReadTable();
            table.AddLocation(1, parentId: 5, z: 10);
            using var db = NewContext(table);

            var response = await NewService(db).GetStructureLocations(new GetStructureLocationsRequest { StructureId = 99 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        /// <summary>
        /// The IDs come back as the other end of each link whichever end the requested ID is on; the requested ID
        /// is never in its own result, and links between other locations are ignored.
        /// </summary>
        [Fact]
        public async Task GetLinkedLocationsReturnsTheOtherEndOfEveryLinkInEitherDirection()
        {
            var table = new FakeLocationReadTable();
            table.AddLink(3, 8); // 8 is B
            table.AddLink(8, 9); // 8 is A
            table.AddLink(1, 2); // unrelated to 8
            using var db = NewContext(table);

            var response = await NewService(db).GetLinkedLocations(new GetLinkedLocationsRequest { Id = 8 }, new TestCallContext());

            Assert.Equal(new[] { 3L, 9L }, response.Results.OrderBy(id => id).ToArray());
            Assert.DoesNotContain(8L, response.Results);
        }

        [Fact]
        public async Task GetLinkedLocationsWithNoMatchingLinksReturnsNoResults()
        {
            var table = new FakeLocationReadTable();
            table.AddLink(1, 2);
            using var db = NewContext(table);

            var response = await NewService(db).GetLinkedLocations(new GetLinkedLocationsRequest { Id = 99 }, new TestCallContext());

            Assert.Empty(response.Results);
        }

        private static LocationService NewService(Viking.DataModel.Annotation.AnnotationContext db) =>
            new(db, NullLogger<LocationService>.Instance);

        private static Viking.DataModel.Annotation.AnnotationContext NewContext(FakeLocationReadTable table) =>
            new(new DbContextOptionsBuilder<Viking.DataModel.Annotation.AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .AddInterceptors(table)
                .Options);

        /// <summary>
        /// Stands in for the Location and LocationLink tables: opening the connection is suppressed and the
        /// commands are the never-run <see cref="FakeCommand"/>. A Location query is answered with every stored row
        /// unless its WHERE clause tests Z or ParentID against one parameter (<c>=</c> keeps the matches, <c>&lt;&gt;</c>
        /// the rest) or the ID against a list (rows whose ID is in a parameter's values). A LocationLink query is
        /// answered with every stored link whose A or B is among the parameter values (both ends when the WHERE clause
        /// joins them with AND, so a swapped connective is not masked).
        /// </summary>
        private sealed class FakeLocationReadTable : IDbConnectionInterceptor, IDbCommandInterceptor
        {
            private static readonly Regex SelectedColumn = new(@"\]\.\[(\w+)\]");

            private readonly List<(long Id, long ParentId, long Z)> _locations = new();
            private readonly List<(long A, long B)> _links = new();

            /// <summary>Number of queries run.</summary>
            public int Reads { get; private set; }

            /// <summary>When the first query ran.</summary>
            public DateTime? FirstReadAt { get; private set; }

            public void AddLocation(long id, long parentId, long z) => _locations.Add((id, parentId, z));

            public void AddLink(long a, long b) => _links.Add((a, b));

            public InterceptionResult<DbCommand> CommandCreating(CommandCorrelatedEventData eventData, InterceptionResult<DbCommand> result) =>
                InterceptionResult<DbCommand>.SuppressWithResult(new FakeCommand());

            public InterceptionResult ConnectionOpening(DbConnection connection, ConnectionEventData eventData, InterceptionResult result) =>
                InterceptionResult.Suppress();

            public ValueTask<InterceptionResult> ConnectionOpeningAsync(DbConnection connection, ConnectionEventData eventData, InterceptionResult result, CancellationToken cancellationToken = default) =>
                ValueTask.FromResult(InterceptionResult.Suppress());

            public ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
            {
                Reads++;
                FirstReadAt ??= DateTime.UtcNow;

                var sql = command.CommandText;
                var selectList = sql.Substring(0, sql.IndexOf("FROM", StringComparison.Ordinal));
                var columns = SelectedColumn.Matches(selectList).Select(m => m.Groups[1].Value).Distinct().ToArray();
                var table = new DataTable();

                if (sql.Contains("FROM [Location] AS", StringComparison.Ordinal))
                {
                    foreach (var column in columns)
                        table.Columns.Add(column, LocationColumnType(column));
                    foreach (var row in FilteredLocations(command))
                        table.Rows.Add(columns.Select(c => LocationColumnValue(row, c)).ToArray());
                }
                else if (sql.Contains("FROM [LocationLink] AS", StringComparison.Ordinal))
                {
                    var keys = Keys(command);
                    var where = sql.Substring(sql.IndexOf("WHERE", StringComparison.Ordinal));
                    var both = Regex.IsMatch(where, @"\bAND\b", RegexOptions.IgnoreCase);
                    // Only a column the WHERE clause names is tested, so a query that drops one end finds only half the links.
                    var testA = where.Contains("[A]", StringComparison.Ordinal);
                    var testB = where.Contains("[B]", StringComparison.Ordinal);
                    bool Hit(long a, long b) =>
                        both ? (!testA || keys.Contains(a)) && (!testB || keys.Contains(b))
                             : (testA && keys.Contains(a)) || (testB && keys.Contains(b));
                    var rows = _links.Where(l => Hit(l.A, l.B));
                    foreach (var column in columns)
                        table.Columns.Add(column, LinkColumnType(column));
                    foreach (var row in rows)
                        table.Rows.Add(columns.Select(c => LinkColumnValue(row, c)).ToArray());
                }
                else
                {
                    throw new InvalidOperationException($"Unexpected query: {sql}");
                }

                return ValueTask.FromResult(InterceptionResult<DbDataReader>.SuppressWithResult(table.CreateDataReader()));
            }

            /// <summary>Every ID value the command's parameters carry: a number, or a JSON array of them for a Contains list.</summary>
            private static HashSet<long> Keys(DbCommand command) =>
                command.Parameters.Cast<DbParameter>().SelectMany(p => p.Value switch
                {
                    long l => new[] { l },
                    int i => new[] { (long)i },
                    string json when json.StartsWith('[') => JsonSerializer.Deserialize<long[]>(json),
                    _ => Array.Empty<long>()
                }).ToHashSet();

            private IEnumerable<(long Id, long ParentId, long Z)> FilteredLocations(DbCommand command)
            {
                var sql = command.CommandText;
                var values = command.Parameters.Cast<DbParameter>()
                    .ToDictionary(p => p.ParameterName.TrimStart('@'), p => p.Value);

                var z = Regex.Match(sql, @"\[Z\]\s*(=|<>)\s*@(\w+)");
                if (z.Success)
                {
                    var value = Convert.ToInt64(values[z.Groups[2].Value]);
                    return _locations.Where(l => (l.Z == value) == (z.Groups[1].Value == "="));
                }

                var parent = Regex.Match(sql, @"\[ParentID\]\s*(=|<>)\s*@(\w+)");
                if (parent.Success)
                {
                    var value = Convert.ToInt64(values[parent.Groups[2].Value]);
                    return _locations.Where(l => (l.ParentId == value) == (parent.Groups[1].Value == "="));
                }

                if (Regex.IsMatch(sql, @"\[ID\]\s*(IN|=)|OPENJSON", RegexOptions.IgnoreCase))
                {
                    var keys = Keys(command);
                    return _locations.Where(l => keys.Contains(l.Id));
                }

                return _locations;
            }

            private static Type LocationColumnType(string column) => column switch
            {
                "ID" or "ParentID" or "Z" => typeof(long),
                "Closed" or "Terminal" or "OffEdge" => typeof(bool),
                "Version" or "Overlay" or "MosaicShape" or "VolumeShape" => typeof(byte[]),
                "Tags" or "Username" => typeof(string),
                "TypeCode" => typeof(short),
                "LastModified" or "Created" => typeof(DateTime),
                "X" or "Y" or "VolumeX" or "VolumeY" or "Width" or "Radius" => typeof(double),
                _ => throw new InvalidOperationException($"Unexpected Location column {column}")
            };

            private static object LocationColumnValue((long Id, long ParentId, long Z) row, string column) => column switch
            {
                "ID" => row.Id,
                "ParentID" => row.ParentId,
                "Z" => row.Z,
                "Closed" => true,
                "Terminal" or "OffEdge" => false,
                "Version" => new byte[8],
                "Overlay" or "Tags" => DBNull.Value,
                "Username" => "someone",
                "TypeCode" => (short)4, // polygon
                "LastModified" or "Created" => new DateTime(2026, 1, 1),
                "MosaicShape" or "VolumeShape" => SquareBytes(),
                "Width" => DBNull.Value,
                _ => 0.0
            };

            private static byte[] SquareBytes()
            {
                var factory = new GeometryFactory();
                var square = factory.CreatePolygon(new[]
                {
                    new Coordinate(0, 0), new Coordinate(10, 0), new Coordinate(10, 10), new Coordinate(0, 10), new Coordinate(0, 0)
                });
                return new SqlServerBytesWriter { IsGeography = false }.Write(square);
            }

            private static Type LinkColumnType(string column) => column switch
            {
                "A" or "B" => typeof(long),
                "Created" => typeof(DateTime),
                "Username" => typeof(string),
                _ => throw new InvalidOperationException($"Unexpected LocationLink column {column}")
            };

            private static object LinkColumnValue((long A, long B) row, string column) => column switch
            {
                "A" => row.A,
                "B" => row.B,
                "Created" => new DateTime(2026, 1, 1),
                "Username" => "someone",
                _ => throw new InvalidOperationException($"Unexpected LocationLink column {column}")
            };
        }
    }
}
