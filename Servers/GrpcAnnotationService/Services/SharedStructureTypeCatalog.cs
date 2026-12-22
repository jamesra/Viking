using System;
using System.Data;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Grpc.Core;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Viking.DataModel.Annotation;

namespace gRPCAnnotationService
{
    /// <summary>
    /// Writes structure types and permitted structure links. Both tables are copies of the VikingShared catalog in
    /// every annotation database (DBVersion 112): the catalog allocates type IDs and copies each change into every
    /// member in one transaction, and a trigger refuses direct writes. Each method is one change, committed when it
    /// returns. A refusal throws <see cref="SharedCatalogRefusal"/>.
    /// </summary>
    public interface ISharedStructureTypeCatalog
    {
        /// <summary>Adds <paramref name="row"/> (its Id is ignored) and returns the ID the catalog allocated.</summary>
        Task<long> CreateAsync(StructureType row, CancellationToken ct);

        /// <summary>Replaces the editable fields of type <paramref name="row"/>.Id; Obsolete is not one of them.</summary>
        Task UpdateAsync(StructureType row, CancellationToken ct);

        /// <summary>Marks a type obsolete or current. Types are never deleted.</summary>
        Task SetObsoleteAsync(long id, bool obsolete, string username, CancellationToken ct);

        Task InsertLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct);

        Task UpdateLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct);

        Task DeleteLinkAsync(long sourceTypeId, long targetTypeId, CancellationToken ct);
    }

    /// <summary>
    /// The catalog refused a change. <see cref="Number"/> is the THROW number of the VikingShared procedure (or of a
    /// volume's guard trigger); <see cref="Code"/> is the gRPC status it maps to. <see cref="AnnotationRpc.Failure"/>
    /// turns it into an <see cref="RpcException"/> with the database's message as the detail.
    /// </summary>
    public sealed class SharedCatalogRefusal : Exception
    {
        public int Number { get; }
        public StatusCode Code { get; }

        // THROW numbers of the dbo.SharedStructureType_* / dbo.SharedPermittedStructureLink_* procedures and the
        // guard triggers; each matches the THROW number in the procedure or trigger named beside it.
        private const int FirstCatalogNumber = 50001;
        private const int LastCatalogNumber = 50009;
        private const int ParentMissing = 50001;   // SharedStructureType_Create and _Update: parent type does not exist.
        private const int NameDuplicate = 50002;   // SharedStructureType_Create and _Update: name already used.
        private const int TypeMissing = 50003;     // SharedStructureType_Update and _SetObsolete, SharedPermittedStructureLink_Insert: type does not exist.
        private const int ParentCycle = 50004;     // SharedStructureType_Update: the parent is the type or one of its descendants.
        private const int LinkExists = 50008;      // SharedPermittedStructureLink_Insert: the rule exists.
        private const int LinkMissing = 50009;     // SharedPermittedStructureLink_Update and _Delete: the rule does not exist.

        public SharedCatalogRefusal(int number, string message, Exception inner = null) : base(message, inner)
        {
            Number = number;
            Code = CodeFor(number);
        }

        /// <summary>
        /// 50001 parent missing, 50003 type missing and 50009 link missing are NotFound; 50002 duplicate name and
        /// 50008 link exists are AlreadyExists; 50004 cycle is InvalidArgument; 50006 (database not a ready member)
        /// and 50007 (guard trigger: a write that bypassed the procedures) are FailedPrecondition.
        /// </summary>
        public static StatusCode CodeFor(int number) => number switch
        {
            ParentMissing or TypeMissing or LinkMissing => StatusCode.NotFound,
            NameDuplicate or LinkExists => StatusCode.AlreadyExists,
            ParentCycle => StatusCode.InvalidArgument,
            _ => StatusCode.FailedPrecondition,
        };

        /// <summary>True for the THROW numbers the catalog procedures and guard triggers use (50001-50009).</summary>
        public static bool IsCatalogNumber(int number) => number is >= FirstCatalogNumber and <= LastCatalogNumber;
    }

    /// <summary>
    /// <see cref="ISharedStructureTypeCatalog"/> over the volume's dbo.SharedStructureType_* and
    /// dbo.SharedPermittedStructureLink_* procedures, on the request's <see cref="AnnotationContext"/> connection.
    /// </summary>
    public sealed class SqlSharedStructureTypeCatalog : ISharedStructureTypeCatalog
    {
        private readonly AnnotationContext _context;

        public SqlSharedStructureTypeCatalog(AnnotationContext context) => _context = context;

        public async Task<long> CreateAsync(StructureType row, CancellationToken ct)
        {
            var id = new SqlParameter("@ID", SqlDbType.BigInt) { Direction = ParameterDirection.Output };
            await ExecuteAsync("dbo.SharedStructureType_Create", ct, TypeFields(row).Append(id).ToArray());
            return (long)id.Value;
        }

        public Task UpdateAsync(StructureType row, CancellationToken ct) =>
            ExecuteAsync("dbo.SharedStructureType_Update", ct,
                TypeFields(row).Prepend(new SqlParameter("@ID", SqlDbType.BigInt) { Value = row.Id }).ToArray());

        public Task SetObsoleteAsync(long id, bool obsolete, string username, CancellationToken ct) =>
            ExecuteAsync("dbo.SharedStructureType_SetObsolete", ct,
                new SqlParameter("@ID", SqlDbType.BigInt) { Value = id },
                new SqlParameter("@Obsolete", SqlDbType.Bit) { Value = obsolete },
                new SqlParameter("@Username", SqlDbType.NVarChar, 254) { Value = username });

        public Task InsertLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct) =>
            ExecuteAsync("dbo.SharedPermittedStructureLink_Insert", ct, LinkKey(sourceTypeId, targetTypeId)
                .Append(new SqlParameter("@Bidirectional", SqlDbType.Bit) { Value = bidirectional }).ToArray());

        public Task UpdateLinkAsync(long sourceTypeId, long targetTypeId, bool bidirectional, CancellationToken ct) =>
            ExecuteAsync("dbo.SharedPermittedStructureLink_Update", ct, LinkKey(sourceTypeId, targetTypeId)
                .Append(new SqlParameter("@Bidirectional", SqlDbType.Bit) { Value = bidirectional }).ToArray());

        public Task DeleteLinkAsync(long sourceTypeId, long targetTypeId, CancellationToken ct) =>
            ExecuteAsync("dbo.SharedPermittedStructureLink_Delete", ct, LinkKey(sourceTypeId, targetTypeId));

        private static SqlParameter[] LinkKey(long sourceTypeId, long targetTypeId) => new[]
        {
            new SqlParameter("@SourceTypeID", SqlDbType.BigInt) { Value = sourceTypeId },
            new SqlParameter("@TargetTypeID", SqlDbType.BigInt) { Value = targetTypeId },
        };

        /// <summary>The fields Create and Update share, in the procedures' parameter order. An empty HotKey is CHAR(0).</summary>
        private static SqlParameter[] TypeFields(StructureType row) => new[]
        {
            new SqlParameter("@ParentID", SqlDbType.BigInt) { Value = (object)row.ParentId ?? DBNull.Value },
            new SqlParameter("@Name", SqlDbType.NVarChar, 128) { Value = row.Name ?? string.Empty },
            new SqlParameter("@Notes", SqlDbType.NVarChar, -1) { Value = (object)row.Notes ?? DBNull.Value },
            new SqlParameter("@MarkupType", SqlDbType.NVarChar, 16) { Value = row.MarkupType ?? "Point" },
            new SqlParameter("@Tags", SqlDbType.Xml) { Value = (object)row.Tags ?? DBNull.Value },
            new SqlParameter("@StructureTags", SqlDbType.Xml) { Value = (object)row.StructureTags ?? DBNull.Value },
            new SqlParameter("@Abstract", SqlDbType.Bit) { Value = row.Abstract },
            new SqlParameter("@Color", SqlDbType.Int) { Value = row.Color },
            new SqlParameter("@Code", SqlDbType.NVarChar, 16) { Value = row.Code ?? string.Empty },
            new SqlParameter("@HotKey", SqlDbType.Char, 1) { Value = string.IsNullOrEmpty(row.HotKey) ? "\0" : row.HotKey },
            new SqlParameter("@Username", SqlDbType.NVarChar, 254) { Value = row.Username ?? string.Empty },
        };

        /// <summary>
        /// Runs one procedure. A catalog THROW (50001-50009) becomes <see cref="SharedCatalogRefusal"/>; any other
        /// failure propagates unchanged.
        /// </summary>
        private async Task ExecuteAsync(string procedure, CancellationToken ct, params SqlParameter[] parameters)
        {
            var sql = "EXEC " + procedure + " " + string.Join(", ", parameters.Select(p =>
                p.ParameterName + " = " + p.ParameterName + (p.Direction == ParameterDirection.Output ? " OUTPUT" : "")));
            try
            {
                await _context.Database.ExecuteSqlRawAsync(sql, parameters.Cast<object>(), ct);
            }
            catch (SqlException e) when (e.Errors.Cast<SqlError>().FirstOrDefault(x => SharedCatalogRefusal.IsCatalogNumber(x.Number)) is { } error)
            {
                throw new SharedCatalogRefusal(error.Number, error.Message, e);
            }
        }
    }
}
