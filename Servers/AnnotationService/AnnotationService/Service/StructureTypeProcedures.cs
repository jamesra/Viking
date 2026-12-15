using System;
using System.Data;
using System.Data.Entity;
using System.Data.SqlClient;
using System.ServiceModel;
using AnnotationService.Types;

namespace Annotation
{
    /// <summary>
    /// Structure types are shared by every annotation database on the SQL instance (review q002045, plan
    /// <c>structure-types-shared-across-databases.md</c> in Viking dev). The VikingShared catalog allocates the IDs, and
    /// each create, update or delete goes through a stored procedure that writes the catalog and every member database
    /// in one transaction. A trigger refuses any other write to <c>dbo.StructureType</c>, so the service never adds,
    /// changes or removes a type through EF. The procedures are reached through synonyms in the volume's own database.
    /// Each call commits on its own.
    /// </summary>
    public static class StructureTypeProcedures
    {
        /// <summary>The parent type does not exist.</summary>
        public const int ParentMissing = 50001;

        /// <summary>Another type already has the name (case-insensitive).</summary>
        public const int NameUsed = 50002;

        /// <summary>The type does not exist.</summary>
        public const int TypeMissing = 50003;

        /// <summary>The update would make the type its own ancestor.</summary>
        public const int ParentCycle = 50004;

        /// <summary>This database is not a member of the shared catalog (e.g. a test copy), so it refuses type writes.</summary>
        public const int NotShared = 50006;

        /// <summary>
        /// Creates a type and returns its new ID. The caller becomes its creator (<paramref name="username"/>).
        /// </summary>
        /// <exception cref="FaultException">The procedure refused (see <see cref="FaultFor"/>).</exception>
        public static long Create(DbContext db, StructureType type, string username)
        {
            SqlParameter id = new("@ID", SqlDbType.BigInt) { Direction = ParameterDirection.Output };
            Run(db, type, "EXEC dbo.SharedStructureType_Create @ParentID, @Name, @Notes, @MarkupType, @Tags, @StructureTags, @Abstract, @Color, @Code, @HotKey, @Username, @ID OUTPUT",
                [.. FieldParameters(type, username), id]);
            return (long)id.Value;
        }

        /// <summary>
        /// Writes <paramref name="type"/>'s fields to type <paramref name="id"/>, keeping <paramref name="username"/> (the
        /// creator) as it was. Returns false when there is no such type.
        /// </summary>
        /// <exception cref="FaultException">The procedure refused for another reason (see <see cref="FaultFor"/>).</exception>
        public static bool Update(DbContext db, long id, StructureType type, string username)
        {
            SqlParameter[] parameters = [new SqlParameter("@ID", SqlDbType.BigInt) { Value = id }, .. FieldParameters(type, username)];
            return Run(db, type, "EXEC dbo.SharedStructureType_Update @ID, @ParentID, @Name, @Notes, @MarkupType, @Tags, @StructureTags, @Abstract, @Color, @Code, @HotKey, @Username",
                parameters);
        }

        /// <summary>
        /// Marks type <paramref name="id"/> obsolete (<paramref name="obsolete"/> true) or current again. Types are never
        /// deleted (review q002050): structures of an obsolete type keep it. <paramref name="username"/> is who changed it.
        /// Returns false when there is no such type.
        /// </summary>
        /// <exception cref="FaultException">The procedure refused (see <see cref="FaultFor"/>).</exception>
        public static bool SetObsolete(DbContext db, long id, string name, bool obsolete, string username) =>
            Run(db, new StructureType { ID = id, Name = name }, "EXEC dbo.SharedStructureType_SetObsolete @ID, @Obsolete, @Username",
            [
                new SqlParameter("@ID", SqlDbType.BigInt) { Value = id },
                new SqlParameter("@Obsolete", SqlDbType.Bit) { Value = obsolete },
                new SqlParameter("@Username", SqlDbType.NVarChar, 254) { Value = (object)username?.Trim() ?? DBNull.Value },
            ]);

        /// <summary>
        /// The procedures' field parameters, as <see cref="StructureTypeExtensions.Sync"/> stores the fields: tags
        /// joined with ';', the hotkey as one character (CHAR(0) when none, the stored "no hotkey" value since DBVersion 91).
        /// </summary>
        public static SqlParameter[] FieldParameters(StructureType type, string username) =>
        [
            new("@ParentID", SqlDbType.BigInt) { Value = (object)type.ParentID ?? DBNull.Value },
            new("@Name", SqlDbType.NVarChar) { Value = type.Name?.Trim() ?? "" },
            new("@Notes", SqlDbType.NVarChar) { Value = (object)type.Notes ?? DBNull.Value },
            new("@MarkupType", SqlDbType.NVarChar) { Value = (object)type.MarkupType ?? DBNull.Value },
            new("@Tags", SqlDbType.Xml) { Value = StructureTypeExtensions.JoinTags(type.Tags) },
            new("@StructureTags", SqlDbType.Xml) { Value = StructureTypeExtensions.JoinTags(type.StructureTags) },
            new("@Abstract", SqlDbType.Bit) { Value = type.Abstract },
            new("@Color", SqlDbType.Int) { Value = type.Color },
            new("@Code", SqlDbType.NVarChar) { Value = (object)type.Code ?? DBNull.Value },
            new("@HotKey", SqlDbType.Char, 1) { Value = type.HotKey.ToString() },
            new("@Username", SqlDbType.NVarChar, 254) { Value = (object)username?.Trim() ?? DBNull.Value },
        ];

        /// <summary>
        /// The fault the client sees for a procedure's refusal <paramref name="number"/>, naming the type; null for
        /// <see cref="TypeMissing"/> (the caller treats a missing type as before: nothing to do) and for numbers that
        /// are not the procedures' own.
        /// </summary>
        public static FaultException FaultFor(int number, StructureType type)
        {
            string what = string.IsNullOrWhiteSpace(type.Name) ? $"Structure type #{type.ID}" : $"Structure type {type.Name.Trim()}" + (type.ID > 0 ? $" (#{type.ID})" : "");
            string message = number switch
            {
                ParentMissing => $"{what} was not saved: its parent type #{type.ParentID} does not exist.",
                NameUsed => $"{what} was not saved: another structure type is already named \"{type.Name?.Trim()}\".",
                ParentCycle => $"{what} was not saved: its parent would be one of its own child types.",
                NotShared => $"{what} was not saved: this volume's database does not take part in the shared structure types, so its types cannot be changed here.",
                _ => null,
            };
            return message is null ? null : new FaultException(message);
        }

        /// <summary>Runs one procedure call; false for <see cref="TypeMissing"/>, a fault for the other refusals.</summary>
        private static bool Run(DbContext db, StructureType type, string sql, SqlParameter[] parameters)
        {
            try
            {
                // The procedure owns its transaction (catalog plus every member database).
                db.Database.ExecuteSqlCommand(TransactionalBehavior.DoNotEnsureTransaction, sql, parameters);
                return true;
            }
            catch (SqlException e) when (e.Number == TypeMissing)
            {
                return false;
            }
            catch (SqlException e) when (FaultFor(e.Number, type) is { } fault)
            {
                throw fault;
            }
        }

        /// <summary>A link rule between the two types already exists.</summary>
        public const int RuleExists = 50008;

        /// <summary>There is no link rule between the two types.</summary>
        public const int RuleMissing = 50009;

        /// <summary>
        /// Adds, changes or removes the link rule <paramref name="link"/> (by <see cref="PermittedStructureLink.DBAction"/>)
        /// through <c>dbo.SharedPermittedStructureLink_Insert</c>, <c>_Update</c> or <c>_Delete</c>: link rules are shared
        /// with the structure types. Returns false when an update or delete finds no rule (as before: nothing to do).
        /// </summary>
        /// <exception cref="FaultException">The procedure refused (see <see cref="LinkFaultFor"/>).</exception>
        public static bool ApplyLink(DbContext db, PermittedStructureLink link)
        {
            SqlParameter source = new("@SourceTypeID", SqlDbType.BigInt) { Value = link.SourceTypeID };
            SqlParameter target = new("@TargetTypeID", SqlDbType.BigInt) { Value = link.TargetTypeID };
            SqlParameter bidirectional = new("@Bidirectional", SqlDbType.Bit) { Value = link.Bidirectional };
            (string sql, SqlParameter[] parameters) = link.DBAction switch
            {
                DBACTION.INSERT => ("EXEC dbo.SharedPermittedStructureLink_Insert @SourceTypeID, @TargetTypeID, @Bidirectional", new[] { source, target, bidirectional }),
                DBACTION.UPDATE => ("EXEC dbo.SharedPermittedStructureLink_Update @SourceTypeID, @TargetTypeID, @Bidirectional", new[] { source, target, bidirectional }),
                DBACTION.DELETE => ("EXEC dbo.SharedPermittedStructureLink_Delete @SourceTypeID, @TargetTypeID", new[] { source, target }),
                _ => (null, null),
            };
            if (sql is null)
                return false;

            try
            {
                db.Database.ExecuteSqlCommand(TransactionalBehavior.DoNotEnsureTransaction, sql, parameters);
                return true;
            }
            catch (SqlException e) when (e.Number == RuleMissing && link.DBAction != DBACTION.INSERT)
            {
                return false;
            }
            catch (SqlException e) when (LinkFaultFor(e.Number, link) is { } fault)
            {
                throw fault;
            }
        }

        /// <summary>The fault the client sees when a link rule procedure refuses with <paramref name="number"/>, else null.</summary>
        public static FaultException LinkFaultFor(int number, PermittedStructureLink link)
        {
            string what = $"The link rule from type #{link.SourceTypeID} to type #{link.TargetTypeID}";
            string message = number switch
            {
                TypeMissing => $"{what} was not saved: one of the two structure types does not exist.",
                RuleExists => $"{what} was not added: it already exists.",
                RuleMissing => $"{what} was not saved: there is no such rule.",
                NotShared => $"{what} was not saved: this volume's database does not take part in the shared structure types, so its link rules cannot be changed here.",
                _ => null,
            };
            return message is null ? null : new FaultException(message);
        }
    }
}
