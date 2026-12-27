using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using Viking.DataModel.Annotation;
using Xunit;

namespace ConnectomeDataModelCoreTests
{
    /// <summary>
    /// Offline schema drift check across the four places the annotation schema is written down:
    /// <c>Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql</c> (what deployed databases have), the
    /// SSDT project (<c>Servers/AnnotationDatabase/dbo/Tables</c>), the smoke-test script
    /// (<c>scripts/minimal-schema.sql</c>) and the EF model (<see cref="AnnotationContext"/>). It compares
    /// table names, column names, column types and nullability, and checks that every object
    /// <c>minimal-schema.sql</c> creates also exists under <c>dbo/</c> and in <c>AnnotationDatabase.sqlproj</c>.
    /// No database is contacted: the SQL is read as text and the EF model is built without a connection.
    /// <para>
    /// <c>CreateUpdateDatabase.sql</c> is replayed rather than parsed once (see <see cref="ReplayUpdateScript"/>):
    /// its CREATE TABLE statements and its ALTER TABLE ... ADD, ALTER COLUMN and DROP COLUMN statements are applied
    /// in file order, which is DBVersion order, so the result is the final state of a database built by the script.
    /// </para>
    /// <para>
    /// Every difference must be on <see cref="AllowedDifferences"/>, each with a reason. An allow-list entry
    /// that no longer matches a difference also fails, so fixing the drift forces the entry to be removed.
    /// </para>
    /// <para>
    /// Stored procedures are compared by name, between the update script (replayed by
    /// <see cref="ReplayProcedures"/>) and <c>dbo/Stored Procedures</c>, and the sqlproj build list must hold
    /// exactly those files. The body is otherwise not compared, except for which table-valued type named
    /// <c>..._list</c> (<see cref="ReplayProcedureListTypes"/>) each <c>@parameter</c> or <c>DECLARE</c> uses:
    /// <c>integer_list</c> and <c>mem_integer_list</c> (the memory-optimized one added by DBVersion 79) are not
    /// interchangeable, so using the wrong one changes behavior, unlike a formatting difference elsewhere in the body.
    /// </para>
    /// <para>
    /// Functions get the same name-only check (<see cref="ReplayFunctions"/>, <c>dbo/Functions</c>, the sqlproj build
    /// list). A function statement counts only when its name is followed by a parameter list, so
    /// <c>print N'Create Function for ...'</c> text is not read as a function named "for".
    /// </para>
    /// <para>
    /// Triggers are compared by name and by the table each is ON, between the update script (<see cref="ReplayTriggers"/>),
    /// the trigger statements inside <c>dbo/Tables/*.sql</c> (the sqlproj builds a trigger only through its table's file, so
    /// that file must be on the build list) and <c>minimal-schema.sql</c>. Trigger bodies are not compared.
    /// </para>
    /// <para>
    /// Column defaults, foreign keys, primary keys and unique constraints are compared the same way
    /// (<see cref="ReplayConstraints"/>): defaults by table, column, constraint name and expression; foreign keys by name (or
    /// columns when unnamed), columns, referenced table and columns, and ON DELETE / ON UPDATE actions; primary keys by table,
    /// name, clustering and key columns in order; unique constraints by name (or columns when unnamed), clustering and key
    /// columns in order (column names compared without case, ASC dropped as the default). Check constraints are not compared,
    /// and neither are constraint options such as FILLFACTOR. A table rebuilt by
    /// dynamic SQL (StructureType, DBVersion 112) keeps the constraints read before it, since the ones put back by
    /// <c>EXEC('...' + @Sql)</c> cannot be read.
    /// </para>
    /// <para>
    /// Indexes are compared between the update script (<see cref="ReplayIndexes"/>) and the <c>CREATE INDEX</c> statements
    /// in the built <c>dbo/Tables/*.sql</c> files, by table and name, kind (UNIQUE, CLUSTERED, NONCLUSTERED, SPATIAL), key
    /// columns in order with their direction, and INCLUDE columns. Index options (fill factor, spatial grid and bounding
    /// box, filegroup) are not compared, and <c>minimal-schema.sql</c>, which creates almost no indexes, is left out.
    /// </para>
    /// <para>
    /// What the CREATE TABLE parser handles: <c>CREATE TABLE [dbo].[Name] ( ... )</c> (the <c>dbo.</c> and
    /// the brackets are optional), column names with or without brackets, one type per column (optionally
    /// <c>(n)</c>, <c>(max)</c> or <c>(p,s)</c>, optionally <c>[sys].</c>-qualified), and an explicit
    /// <c>NULL</c> or <c>NOT NULL</c> (a column without one is an error, since SQL Server's default depends on
    /// session settings). Computed columns (<c>AS expr [PERSISTED]</c>) compare by expression text with
    /// whitespace, brackets, parentheses and case removed, not by type, because SQL Server stores the
    /// expression re-bracketed and re-parenthesised; a change that only moves parentheses is not seen.
    /// Check, unique and primary key constraints, identity, indexes (checked separately, see above), extended properties,
    /// statistics, the <c>graph</c> schema and the <c>UserActivity</c> view are not compared. <c>--</c> and
    /// <c>/* */</c> comments are removed before parsing, so a comment sign inside a string literal in a
    /// table definition would be misread. <c>float(53)</c> and <c>float</c> are the same type, and so are
    /// <c>timestamp</c> and <c>rowversion</c>.
    /// </para>
    /// </summary>
    public class SchemaDriftTests
    {
        private const string SqlProject = "sqlproj";
        private const string MinimalSchema = "minimal-schema";
        private const string EfModel = "EF";
        private const string UpdateScript = "CreateUpdateDatabase";

        /// <summary>Unroutable endpoint; building the model never opens a connection.</summary>
        private const string UnreachableConnection =
            "Server=127.0.0.1,1;Database=None;Integrated Security=True;Connect Timeout=1;TrustServerCertificate=True";

        /// <summary>
        /// Every difference the three sources are known to have, keyed by the text <see cref="Compare"/> reports,
        /// with the reason it is accepted. Keep a reason on every entry; do not add one to silence new drift.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedDifferences = new Dictionary<string, string>
        {
            // minimal-schema.sql is the smoke-test schema: it deliberately creates only the tables the
            // gRPC tests need, so the production-only tables are absent from it.
            [$"table dbo.DBVersion only in {SqlProject}, not in {MinimalSchema}"] =
                "Smoke schema omits the schema-version table; the EF model does not map it either.",
            [$"table dbo.StructureSpatialCache only in {SqlProject}, not in {MinimalSchema}"] =
                "Smoke schema omits the spatial cache (its trigger and functions are not created there).",
            [$"table dbo.StructureTemplates only in {SqlProject}, not in {MinimalSchema}"] =
                "Smoke schema omits the template table, which no gRPC service reads.",
            [$"table dbo.StructureSpatialCache only in {EfModel}, not in {MinimalSchema}"] =
                "EF maps the spatial cache; the smoke schema does not create it (see above).",
            [$"table dbo.StructureTemplates only in {EfModel}, not in {MinimalSchema}"] =
                "EF maps the template table; the smoke schema does not create it (see above).",

            // The EF model has no entity for the schema-version table.
            [$"table dbo.DBVersion only in {SqlProject}, not in {EfModel}"] =
                "No EF entity for dbo.DBVersion; the services never read it.",
            [$"table dbo.DBVersion only in {UpdateScript}, not in {EfModel}"] =
                "No EF entity for dbo.DBVersion (see above).",
            [$"table dbo.DBVersion only in {UpdateScript}, not in {MinimalSchema}"] =
                "Smoke schema omits the schema-version table (see above).",
            [$"table dbo.StructureSpatialCache only in {UpdateScript}, not in {MinimalSchema}"] =
                "Smoke schema omits the spatial cache (see above).",
            [$"table dbo.StructureTemplates only in {UpdateScript}, not in {MinimalSchema}"] =
                "Smoke schema omits the template table (see above).",
        }.Concat(BoxColumnDifferences()).ToDictionary(d => d.Key, d => d.Value);

        /// <summary>The box columns of dbo.Location (DBVersion 113), which only the region procedures read.</summary>
        private static IEnumerable<KeyValuePair<string, string>> BoxColumnDifferences() =>
            from space in new[] { "Mosaic", "Volume" }
            from edge in new[] { "MinX", "MinY", "MaxX", "MaxY" }
            from source in new[] { UpdateScript, SqlProject }
            from other in new[]
            {
                (Name: MinimalSchema, Reason: "Smoke schema has none of the region procedures that read the box columns."),
                (Name: EfModel, Reason: "No service reads the box columns, and a mapped column is part of every query, which would " +
                                        "fail on a database not yet upgraded to DBVersion 113."),
            }
            select KeyValuePair.Create($"column dbo.Location.{space}{edge} only in {source}, not in {other.Name}", other.Reason);

        /// <summary>Objects minimal-schema.sql creates that are not in dbo/ or the sqlproj, with the reason.</summary>
        private static readonly Dictionary<string, string> AllowedMissingObjects = new();

        /// <summary>
        /// Differences between the procedures <c>CreateUpdateDatabase.sql</c> leaves behind and the files under
        /// <c>dbo/Stored Procedures</c>, keyed by the text <see cref="CompareProcedures"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedProcedureDifferences = new();

        private const string StaleMemoryOptimizedCopy =
            "A later DBVersion step (after the sqlproj copy under dbo/Stored Procedures was last updated) ALTERed this " +
            "procedure to declare mem_integer_list, the memory-optimized table type (see DBVersion 79), where it had none " +
            "or had integer_list before. The sqlproj has no mem_integer_list type to switch to (see NoSqlProjectFile on " +
            "WeightedStructureCenters3D), so a database built from the SSDT project would run the older, slower body. " +
            "Fixing it needs the memory-optimized type and filegroup added to the sqlproj: a separate, higher-risk SQL change.";

        /// <summary>
        /// Differences in which table-valued type named <c>..._list</c> a procedure's parameters or <c>DECLARE</c>s use,
        /// between <c>CreateUpdateDatabase.sql</c> and <c>dbo/Stored Procedures</c>, keyed by the text
        /// <see cref="CompareProcedureListTypes"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedProcedureListTypeDifferences = new()
        {
            [$"procedure RecursiveSelectChildStructureIDs list types: integer_list,mem_integer_list in {UpdateScript}, integer_list in {SqlProject}"] =
                StaleMemoryOptimizedCopy,
            [$"procedure SelectNetworkDetails list types: integer_list,mem_integer_list in {UpdateScript}, integer_list in {SqlProject}"] =
                StaleMemoryOptimizedCopy,
            [$"procedure SelectSectionAnnotationsInVolumeBounds list types: mem_integer_list in {UpdateScript}, integer_list in {SqlProject}"] =
                StaleMemoryOptimizedCopy,
            [$"procedure SelectSectionAnnotationsInMosaicBounds list types: mem_integer_list in {UpdateScript}, integer_list in {SqlProject}"] =
                StaleMemoryOptimizedCopy,
        };

        /// <summary>
        /// Differences between the functions <c>CreateUpdateDatabase.sql</c> leaves behind and the files under
        /// <c>dbo/Functions</c>, keyed by the text <see cref="CompareFunctions"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedFunctionDifferences = new()
        {
            [$"function WeightedStructureCenters3D only in {UpdateScript}, not in {SqlProject}"] = NoSqlProjectFile,
        };

        /// <summary>
        /// Differences between the indexes <c>CreateUpdateDatabase.sql</c> leaves behind and the ones <c>dbo/Tables</c>
        /// defines, keyed by the text <see cref="CompareIndexes"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedIndexDifferences = new();

        /// <summary>
        /// Differences between the defaults, foreign keys, primary keys and unique constraints <c>CreateUpdateDatabase.sql</c> leaves behind and the ones
        /// <c>dbo/Tables</c> defines, keyed by the text <see cref="CompareConstraints"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedConstraintDifferences = new();

        private const string NoSqlProjectFile =
            "Created by a DBVersion step in CreateUpdateDatabase.sql, but dbo/Functions has no file for it and the sqlproj " +
            "does not build it (Servers/SQL/Functions holds a copy), so a database deployed from the SSDT project lacks it. " +
            "Its parameter is the table type dbo.mem_integer_list, which the sqlproj does not define yet; add that type " +
            "first, then the file and the build entry, and remove this entry.";

        // ---- The checks -------------------------------------------------------------------------------

        [Fact]
        public void UpdateScriptSqlProjectMinimalSchemaAndEfModelAgreeOnTablesAndColumns()
        {
            var sources = new Dictionary<string, Dictionary<string, Column>>[]
            {
                ReplayUpdateScript(ReadUpdateScript()), ReadSqlProjectTables(), ParseCreateTables(ReadMinimalSchema()), ReadEfTables(),
            };
            var names = new[] { UpdateScript, SqlProject, MinimalSchema, EfModel };

            var found = new SortedSet<string>(StringComparer.Ordinal);
            for (var a = 0; a < sources.Length; a++)
                for (var b = a + 1; b < sources.Length; b++)
                    found.UnionWith(Compare(names[a], sources[a], names[b], sources[b]));

            AssertOnlyAllowed(found, AllowedDifferences, "schema difference");
        }

        [Fact]
        public void EveryObjectMinimalSchemaCreatesExistsInDboAndTheSqlProject()
        {
            var sqlprojPath = RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj");
            var projectDirectory = Path.GetDirectoryName(sqlprojPath);
            var missing = FindMissingObjects(
                ReadMinimalSchema(), File.ReadAllText(sqlprojPath), path => File.Exists(Path.Combine(projectDirectory, path)));

            AssertOnlyAllowed(new SortedSet<string>(missing.Keys, StringComparer.Ordinal),
                AllowedMissingObjects, "object missing from dbo/ or the sqlproj");
        }

        [Fact]
        public void AlterTableAddColumnsInMinimalSchemaMatchTheirCreateTable()
        {
            // minimal-schema.sql upgrades older test databases with ALTER TABLE ... ADD; a fresh database
            // gets the column from CREATE TABLE, so the two must say the same thing.
            var sql = ReadMinimalSchema();
            var tables = ParseCreateTables(sql);
            var added = AlterTableAddedColumns(sql).ToList();

            Assert.NotEmpty(added);
            foreach (var (table, column, definition) in added)
            {
                Assert.True(tables.TryGetValue(table, out var columns), $"ALTER TABLE names dbo.{table}, which has no CREATE TABLE");
                Assert.True(columns.TryGetValue(column, out var created), $"dbo.{table}.{column} is added by ALTER TABLE but not in CREATE TABLE");
                Assert.Equal(created, definition);
            }
        }

        [Fact]
        public void ParsersReadEveryTableOfTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            foreach (var tables in new[]
                     {
                         ReplayUpdateScript(ReadUpdateScript()), ReadSqlProjectTables(), ParseCreateTables(ReadMinimalSchema()), ReadEfTables(),
                     })
            {
                Assert.True(tables.Count >= 8, $"only {tables.Count} tables parsed");
                var location = tables["Location"];
                Assert.True(location.Count >= 20, $"dbo.Location parsed with {location.Count} columns");
                Assert.Equal(new Column("bigint", false), location["ParentID"]);
                Assert.Equal(new Column("geometry", false), location["MosaicShape"]);
                Assert.Equal(new Column("float", true), location["Width"]);
                Assert.StartsWith("computed ", location["Radius"].Type);
            }
        }

        [Fact]
        public void UpdateScriptAndSqlProjectAgreeOnStoredProcedures()
        {
            var differences = new SortedSet<string>(
                CompareProcedures(UpdateScript, ReplayProcedures(ReadUpdateScript()), SqlProject, ReadSqlProjectProcedures()),
                StringComparer.Ordinal);

            AssertOnlyAllowed(differences, AllowedProcedureDifferences, "stored procedure difference");
        }

        [Fact]
        public void SqlProjectBuildListHoldsExactlyTheProcedureFiles()
        {
            var sqlprojPath = RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj");
            var listed = ProcedureBuildEntries(File.ReadAllText(sqlprojPath));
            var files = ReadSqlProjectProcedures().ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.Empty(files.Except(listed, StringComparer.OrdinalIgnoreCase));
            Assert.Empty(listed.Except(files, StringComparer.OrdinalIgnoreCase));
        }

        [Fact]
        public void ProcedureParsersReadTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            var script = ReplayProcedures(ReadUpdateScript());
            var project = ReadSqlProjectProcedures();

            Assert.True(script.Count >= 40, $"only {script.Count} procedures replayed from the update script");
            Assert.True(project.Count >= 40, $"only {project.Count} procedure files read");
            Assert.True(ProcedureBuildEntries(File.ReadAllText(RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj"))).Count >= 40);
            Assert.Contains("SelectSectionStructuresAndLinks", script);
            Assert.Contains("SelectSectionStructuresAndLinks", project);
            Assert.DoesNotContain("SelectStructuresForSection", script);
        }

        [Fact]
        public void UpdateScriptAndSqlProjectAgreeOnFunctions()
        {
            var differences = new SortedSet<string>(
                CompareFunctions(UpdateScript, ReplayFunctions(ReadUpdateScript()), SqlProject, ReadSqlProjectFunctions()),
                StringComparer.Ordinal);

            AssertOnlyAllowed(differences, AllowedFunctionDifferences, "function difference");
        }

        [Fact]
        public void SqlProjectBuildListHoldsExactlyTheFunctionFiles()
        {
            var sqlprojPath = RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj");
            var listed = FunctionBuildEntries(File.ReadAllText(sqlprojPath));
            var files = ReadSqlProjectFunctions().ToHashSet(StringComparer.OrdinalIgnoreCase);

            Assert.Empty(files.Except(listed, StringComparer.OrdinalIgnoreCase));
            Assert.Empty(listed.Except(files, StringComparer.OrdinalIgnoreCase));
        }

        [Fact]
        public void FunctionParsersReadTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            var script = ReplayFunctions(ReadUpdateScript());
            var project = ReadSqlProjectFunctions();

            Assert.True(script.Count >= 30, $"only {script.Count} functions replayed from the update script");
            Assert.True(project.Count >= 30, $"only {project.Count} function files read");
            Assert.True(FunctionBuildEntries(File.ReadAllText(RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj"))).Count >= 30);
            Assert.Contains("SectionLocations", script);
            Assert.Contains("SectionLocations", project);
            Assert.Contains("TypeIDToName", script);
            Assert.DoesNotContain("for", script);
            Assert.DoesNotContain("ufnLastStructureModification", script);
        }

        // ---- Mutation checks: the comparison must see each kind of drift ------------------------------

        [Fact]
        public void ReplayFunctionsAppliesCreateAlterAndDropInFileOrder()
        {
            var functions = ReplayFunctions(
                "-- CREATE FUNCTION InLineComment()\n" +
                "/* CREATE FUNCTION InBlockComment()\n DROP FUNCTION Bracketed */\n" +
                "CREATE FUNCTION [dbo].[Bracketed](@A int) RETURNS int AS BEGIN RETURN 1 END\n" +
                "Create FUNCTION [dbo].MixedBrackets (@A int) RETURNS int AS BEGIN RETURN 1 END\n" +
                "\tCREATE FUNCTION Unqualified\n\t(@A int) RETURNS int AS BEGIN RETURN 1 END\n" +
                "\tEXEC('CREATE FUNCTION [dbo].[InsideExec]() RETURNS int AS BEGIN RETURN 1 END')\n" +
                "\tCREATE OR ALTER FUNCTION dbo.OrAlter() RETURNS int AS BEGIN RETURN 1 END\n" +
                "\tCREATE FUNCTION [dbo].[Dropped]() RETURNS int AS BEGIN RETURN 1 END\n" +
                "\tIF OBJECT_ID (N'dbo.Dropped', N'FN') IS NOT NULL DROP FUNCTION Dropped;\n" +
                "\tDROP FUNCTION dbo.[NeverCreated];\n" +
                "\tCREATE FUNCTION DroppedThenBack() RETURNS int AS BEGIN RETURN 1 END\n" +
                "\tDROP FUNCTION DroppedThenBack\n" +
                "\tCREATE FUNCTION DroppedThenBack() RETURNS int AS BEGIN RETURN 2 END\n" +
                "\tALTER FUNCTION [dbo].[Bracketed](@A int) RETURNS int AS BEGIN RETURN 3 END\n" +
                "\tprint N'Create Function for something'\n" +
                "\tprint N'Create Functions for spatial queries'\n");

            Assert.Equal(
                new[] { "Bracketed", "DroppedThenBack", "InsideExec", "MixedBrackets", "OrAlter", "Unqualified" },
                functions.OrderBy(f => f, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void ReplayFunctionsRejectsAnAlterOfAnUnknownFunctionAndAForeignSchema()
        {
            Assert.Throws<FormatException>(() => ReplayFunctions("ALTER FUNCTION dbo.Missing() RETURNS int AS BEGIN RETURN 1 END"));
            Assert.Throws<FormatException>(() => ReplayFunctions("CREATE FUNCTION dbo.F() RETURNS int AS BEGIN RETURN 1 END\nDROP FUNCTION dbo.F\nALTER FUNCTION dbo.F() RETURNS int AS BEGIN RETURN 1 END"));
            Assert.Throws<FormatException>(() => ReplayFunctions("CREATE FUNCTION [graph].[F]() RETURNS int AS BEGIN RETURN 1 END"));
        }

        [Fact]
        public void FunctionBuildEntriesReadsOnlyFunctionIncludes()
        {
            var listed = FunctionBuildEntries(
                "<Build Include=\"dbo\\Functions\\A.sql\"><Link>x</Link></Build>\n" +
                "<Build Include=\"dbo\\Stored Procedures\\B.sql\" />\n" +
                "<Build Include=\"dbo\\Functions\\C.sql\" />");

            Assert.Equal(new[] { "A", "C" }, listed.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void FunctionCompareReportsAFunctionTheUpdateScriptNoLongerLeaves()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE FUNCTION [dbo].[ResidualFieldCandidateLocations]";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var mutated = ReplayFunctions(script.Replace(create, "CREATE TABLE [dbo].[NotAFunction]"));

            var differences = CompareFunctions(SqlProject, ReadSqlProjectFunctions(), UpdateScript, mutated).ToList();

            Assert.Contains($"function ResidualFieldCandidateLocations only in {SqlProject}, not in {UpdateScript}", differences);
        }

        [Fact]
        public void FunctionCompareReportsAFunctionOnlyTheUpdateScriptLeaves()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE FUNCTION dbo.ufnCreateCircle(";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var mutated = ReplayFunctions(script.Replace(create, "CREATE FUNCTION dbo.ufnCreateCircleRenamed("));

            var differences = CompareFunctions(UpdateScript, mutated, SqlProject, ReadSqlProjectFunctions()).ToList();

            Assert.Contains($"function ufnCreateCircleRenamed only in {UpdateScript}, not in {SqlProject}", differences);
        }

        [Fact]
        public void UpdateScriptSqlProjectAndMinimalSchemaAgreeOnTriggers()
        {
            var sources = new IReadOnlyDictionary<string, string>[]
            {
                ReplayTriggers(ReadUpdateScript()), ReadSqlProjectTriggers(), ReplayTriggers(ReadMinimalSchema()),
            };
            var names = new[] { UpdateScript, SqlProject, MinimalSchema };

            var found = new SortedSet<string>(StringComparer.Ordinal);
            for (var a = 0; a < sources.Length; a++)
                for (var b = a + 1; b < sources.Length; b++)
                    found.UnionWith(CompareTriggers(names[a], sources[a], names[b], sources[b]));

            AssertOnlyAllowed(found, AllowedTriggerDifferences, "trigger difference");
        }

        [Fact]
        public void SqlProjectBuildsEveryTableFileThatDefinesATrigger()
        {
            // The sqlproj has no entry per trigger: a trigger reaches the SSDT build only inside its table's file.
            Assert.Empty(TriggerFilesNotBuilt(
                File.ReadAllText(RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj")), ReadSqlProjectTriggerFiles().Keys));
        }

        [Fact]
        public void TriggerFileChecksReportATriggerOnTheWrongTableAndAnUnbuiltTableFile()
        {
            var misplaced = Assert.ThrowsAny<Exception>(() => TriggersByTableFile(new[]
            {
                ("Location", "CREATE TRIGGER [dbo].[Location_delete] ON [dbo].[Location] FOR DELETE AS SELECT 1"),
                ("Structure", "CREATE TRIGGER [dbo].[Moved] ON [dbo].[Location] FOR DELETE AS SELECT 1"),
            }));
            Assert.Contains("Moved", misplaced.Message);

            var files = TriggersByTableFile(new[]
            {
                ("Location", "CREATE TRIGGER [dbo].[Location_delete] ON [dbo].[Location] FOR DELETE AS SELECT 1"),
                ("Plain", "CREATE TABLE [dbo].[Plain] ([ID] BIGINT NOT NULL)"),
            });
            Assert.Equal(new[] { "Location" }, files.Keys);

            const string sqlproj = "<Build Include=\"dbo\\Tables\\Other.sql\" /><Build Include=\"dbo\\Functions\\Location.sql\" />";
            Assert.Equal(new[] { "Location" }, TriggerFilesNotBuilt(sqlproj, files.Keys));
            Assert.Empty(TriggerFilesNotBuilt(sqlproj + "<Build Include=\"dbo\\Tables\\location.sql\" />", files.Keys));
        }

        [Fact]
        public void TriggerParsersReadTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            var script = ReplayTriggers(ReadUpdateScript());
            var project = ReadSqlProjectTriggers();
            var minimal = ReplayTriggers(ReadMinimalSchema());

            Assert.True(script.Count >= 7, $"only {script.Count} triggers replayed from the update script");
            Assert.True(project.Count >= 7, $"only {project.Count} triggers read from dbo/Tables");
            Assert.Equal("Location", script["UpdateStructureSpatialCache"]);
            Assert.Equal("Location", project["Location_delete"]);
            Assert.Equal("Structure", minimal["Structure_delete"]);
        }

        [Fact]
        public void ReplayTriggersAppliesCreateAlterAndDropInFileOrder()
        {
            var triggers = ReplayTriggers(
                "-- CREATE TRIGGER InLineComment ON T\n" +
                "/* CREATE TRIGGER InBlockComment ON T\n DROP TRIGGER Bracketed */\n" +
                "CREATE TRIGGER [dbo].[Bracketed]\n ON [dbo].[T] FOR UPDATE AS SELECT 1\n" +
                "Create TRIGGER [dbo].MixedBrackets ON dbo.[U] AFTER INSERT AS SELECT 1\n" +
                "\tCREATE TRIGGER Unqualified ON V AFTER INSERT AS SELECT 1\n" +
                "\tEXEC('CREATE TRIGGER [dbo].[InsideExec] ON [dbo].[T] FOR DELETE AS SELECT 1')\n" +
                "\tCREATE OR ALTER TRIGGER dbo.OrAlter ON T FOR DELETE AS SELECT 1\n" +
                "\tCREATE TRIGGER [dbo].[Dropped] ON T FOR DELETE AS SELECT 1\n" +
                "\tIF EXISTS(select * from sys.triggers where name = 'Dropped') DROP TRIGGER [dbo].[Dropped];\n" +
                "\tIF EXISTS(select * from sys.triggers where name = 'Never') DROP TRIGGER dbo.[NeverCreated];\n" +
                "\tCREATE TRIGGER DroppedThenBack ON T FOR DELETE AS SELECT 1\n" +
                "\tDROP TRIGGER DroppedThenBack\n" +
                "\tCREATE TRIGGER DroppedThenBack ON U FOR DELETE AS SELECT 2\n" +
                "\tALTER TRIGGER [dbo].[Bracketed] ON [dbo].[W] FOR UPDATE AS SELECT 3\n" +
                "\tprint N'Verify triggers are added'\n");

            Assert.Equal(
                "Bracketed:W DroppedThenBack:U InsideExec:T MixedBrackets:U OrAlter:T Unqualified:V",
                string.Join(" ", triggers.Select(p => $"{p.Key}:{p.Value}")));
        }

        [Fact]
        public void ReplayTriggersRejectsAnAlterOfAnUnknownTriggerAndAForeignSchema()
        {
            Assert.Throws<FormatException>(() => ReplayTriggers("ALTER TRIGGER dbo.Missing ON T AFTER INSERT AS SELECT 1"));
            Assert.Throws<FormatException>(() => ReplayTriggers("CREATE TRIGGER dbo.T1 ON T AFTER INSERT AS SELECT 1\nDROP TRIGGER dbo.T1\nALTER TRIGGER dbo.T1 ON T AFTER INSERT AS SELECT 1"));
            Assert.Throws<FormatException>(() => ReplayTriggers("CREATE TRIGGER [graph].[T1] ON T AFTER INSERT AS SELECT 1"));
            Assert.Throws<FormatException>(() => ReplayTriggers("CREATE TRIGGER [dbo].[T1] ON [graph].[T] AFTER INSERT AS SELECT 1"));
        }

        [Fact]
        public void TriggerCompareReportsATriggerTheUpdateScriptNoLongerLeaves()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE TRIGGER [dbo].[StructureLink_ReciprocalCheck]";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var mutated = ReplayTriggers(script.Replace(create, "CREATE TABLE [dbo].[NotATrigger]"));

            var differences = CompareTriggers(SqlProject, ReadSqlProjectTriggers(), UpdateScript, mutated).ToList();

            Assert.Contains($"trigger StructureLink_ReciprocalCheck only in {SqlProject}, not in {UpdateScript}", differences);
        }

        [Fact]
        public void TriggerCompareReportsATriggerOnlyTheUpdateScriptLeaves()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE TRIGGER [dbo].[StructureLink_ReciprocalCheck]";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var mutated = ReplayTriggers(script.Replace(create, "CREATE TRIGGER [dbo].[StructureLink_ReciprocalCheckRenamed]"));

            var differences = CompareTriggers(UpdateScript, mutated, SqlProject, ReadSqlProjectTriggers()).ToList();

            Assert.Contains($"trigger StructureLink_ReciprocalCheckRenamed only in {UpdateScript}, not in {SqlProject}", differences);

            var reversed = CompareTriggers(SqlProject, ReadSqlProjectTriggers(), UpdateScript, mutated).ToList();
            Assert.Contains($"trigger StructureLink_ReciprocalCheckRenamed only in {UpdateScript}, not in {SqlProject}", reversed);
            Assert.Contains($"trigger StructureLink_ReciprocalCheck only in {SqlProject}, not in {UpdateScript}", reversed);
        }

        [Fact]
        public void TriggerCompareReportsATriggerMovedToAnotherTable()
        {
            var script = ReadUpdateScript();
            var pattern = new Regex(@"(CREATE TRIGGER \[dbo\]\.\[StructureLink_ReciprocalCheck\]\s+ON\s+)\[dbo\]\.\[StructureLink\]");
            Assert.Single(pattern.Matches(script));
            var mutated = ReplayTriggers(pattern.Replace(script, "$1[dbo].[Structure]"));

            var differences = CompareTriggers(UpdateScript, mutated, SqlProject, ReadSqlProjectTriggers()).ToList();

            Assert.Contains(
                $"trigger StructureLink_ReciprocalCheck: on dbo.Structure in {UpdateScript}, on dbo.StructureLink in {SqlProject}", differences);
        }

        [Fact]
        public void UpdateScriptAndSqlProjectAgreeOnIndexes()
        {
            var differences = CompareIndexes(UpdateScript, ReplayIndexes(ReadUpdateScript()), SqlProject, ReadSqlProjectIndexes()).ToList();
            AssertOnlyAllowed(differences, AllowedIndexDifferences, "index difference");
        }

        [Fact]
        public void IndexParsersReadTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            var script = ReplayIndexes(ReadUpdateScript());
            var project = ReadSqlProjectIndexes();

            Assert.True(script.Count >= 15, $"only {script.Count} indexes replayed from the update script");
            Assert.True(project.Count >= 15, $"only {project.Count} indexes read from dbo/Tables");
            Assert.Equal("NONCLUSTERED (A) INCLUDE (B)", script["LocationLink.a"]);
            Assert.Equal("NONCLUSTERED (ParentID, ID)", project["Structure.Structure_ParentID_ID"]);
            Assert.Equal("SPATIAL (VolumeShape)", project["Location.VolumeShape_Index"]);
        }

        [Fact]
        public void ReplayIndexesAppliesCreateAndDropInFileOrder()
        {
            var indexes = ReplayIndexes(
                "-- CREATE INDEX InLineComment ON T (A)\n" +
                "/* CREATE INDEX InBlockComment ON T (A) */\n" +
                "CREATE NONCLUSTERED INDEX [a] ON [dbo].[T]\n (\n\t[A] ASC\n )\n INCLUDE ( [C], [B]) WITH (PAD_INDEX = OFF) ON [PRIMARY]\n" +
                "CREATE INDEX [a] ON [dbo].[U]([A] DESC, [B])\n" +
                "CREATE UNIQUE CLUSTERED INDEX Unq ON T (ID)\n" +
                "EXEC('CREATE SPATIAL INDEX [Shape_Index] ON [dbo].[T] ([Shape]) USING GEOMETRY_AUTO_GRID WITH (BOUNDING_BOX = (0, 0, 1, 1))')\n" +
                "CREATE INDEX Dropped ON T (A)\n" +
                "DROP INDEX Dropped on dbo.T\n" +
                "DROP INDEX IF EXISTS [NeverCreated] ON [dbo].[T]\n" +
                "CREATE INDEX Replaced ON T (A)\n" +
                "DROP INDEX IF EXISTS [Replaced] ON [dbo].[T]\n" +
                "CREATE INDEX Replaced ON T (B)\n" +
                "CREATE STATISTICS [NotAnIndex] ON [dbo].[T]([A])\n");

            Assert.Equal(
                "T.Replaced=NONCLUSTERED (B)|T.Shape_Index=SPATIAL (Shape)|T.Unq=UNIQUE CLUSTERED (ID)|" +
                "T.a=NONCLUSTERED (A) INCLUDE (B, C)|U.a=NONCLUSTERED (A DESC, B)",
                string.Join("|", indexes.Select(p => $"{p.Key}={p.Value}")));
            Assert.Throws<FormatException>(() => ReplayIndexes("CREATE INDEX [I] ON [graph].[T] ([A])"));
        }

        [Fact]
        public void IndexCompareReportsAMissingIndexAndAChangedKey()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE NONCLUSTERED INDEX [Structure_ParentID_ID] ON [dbo].[Structure]";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var renamed = ReplayIndexes(script.Replace(create, "CREATE NONCLUSTERED INDEX [Structure_ParentID_ID_Renamed] ON [dbo].[Structure]"));

            var differences = CompareIndexes(UpdateScript, renamed, SqlProject, ReadSqlProjectIndexes()).ToList();
            Assert.Contains($"index dbo.Structure.Structure_ParentID_ID_Renamed only in {UpdateScript}, not in {SqlProject}", differences);
            Assert.Contains($"index dbo.Structure.Structure_ParentID_ID only in {SqlProject}, not in {UpdateScript}", differences);

            var keyPattern = new Regex(@"(INDEX \[a\] ON \[dbo\]\.\[LocationLink\]\s*\(\s*)\[A\] ASC");
            Assert.Single(keyPattern.Matches(script));
            var reordered = ReplayIndexes(keyPattern.Replace(script, "$1[A] DESC"));

            differences = CompareIndexes(UpdateScript, reordered, SqlProject, ReadSqlProjectIndexes()).ToList();
            Assert.Contains(differences, d => d.StartsWith("index dbo.LocationLink.a: NONCLUSTERED (A DESC) INCLUDE (B) in " + UpdateScript, StringComparison.Ordinal));
        }

        [Fact]
        public void UpdateScriptAndSqlProjectAgreeOnDefaultsForeignKeysAndKeys()
        {
            var differences = CompareConstraints(UpdateScript, ReplayConstraints(ReadUpdateScript()), SqlProject, ReadSqlProjectConstraints()).ToList();
            AssertOnlyAllowed(differences, AllowedConstraintDifferences, "default, foreign key, primary key or unique constraint difference");
        }

        [Fact]
        public void ConstraintParsersReadTheRealSources()
        {
            // Guards against a parser that silently reads nothing, which would make the drift check vacuous.
            var script = ReplayConstraints(ReadUpdateScript());
            var project = ReadSqlProjectConstraints();

            Assert.True(script.Count >= 30, $"only {script.Count} constraints replayed from the update script");
            Assert.True(project.Count >= 30, $"only {project.Count} constraints read from dbo/Tables");
            Assert.Equal("FK_Location_StructureBase1: (ParentID) -> Structure(ID) ON DELETE CASCADE ON UPDATE NO ACTION",
                script["foreign key dbo.Location.FK_Location_StructureBase1"].Text);
            Assert.Equal("(unnamed): (ID) -> Structure(ID) ON DELETE CASCADE ON UPDATE NO ACTION",
                script["foreign key dbo.StructureSpatialCache(ID)"].Text);
            Assert.Equal("DF_Location_TypeCode DEFAULT 1", project["default dbo.Location.TypeCode"].Text);
            Assert.Equal("PK_LocationLink: PRIMARY KEY CLUSTERED (a, b)", script["primary key dbo.LocationLink"].Text);
            Assert.Equal("PK_LocationLink: PRIMARY KEY CLUSTERED (a, b)", project["primary key dbo.LocationLink"].Text);
            Assert.Equal("source_target_unique: UNIQUE NONCLUSTERED (sourceid, targetid)", script["unique dbo.StructureLink.source_target_unique"].Text);
            Assert.Equal("source_target_unique: UNIQUE NONCLUSTERED (sourceid, targetid)", project["unique dbo.StructureLink.source_target_unique"].Text);
            // The script drops the Radius default and never adds it back.
            Assert.DoesNotContain("default dbo.Location.Radius", script.Keys);
        }

        [Fact]
        public void ReplayConstraintsAppliesCreateAddAndDropInFileOrder()
        {
            var constraints = ReplayConstraints(
                "-- ALTER TABLE T ADD CONSTRAINT [InComment] DEFAULT (1) FOR [A]\n" +
                "CREATE TABLE [dbo].[T] (\n" +
                "  [ID] bigint NOT NULL,\n" +
                "  [B] bit NOT NULL CONSTRAINT [DF_T_B] DEFAULT ((0)),\n" +
                "  [C] nvarchar(8) COLLATE DATABASE_DEFAULT NOT NULL DEFAULT N'x',\n" +
                "  CONSTRAINT [FK_T_P] FOREIGN KEY ([ID]) REFERENCES [dbo].[P] ([ID]) ON DELETE CASCADE,\n" +
                "  CONSTRAINT [PK_T] PRIMARY KEY ([ID]))\n" +
                "ALTER TABLE [dbo].[T] ADD CONSTRAINT [DF_T_D]  DEFAULT (getutcdate()) FOR [D]\n" +
                "ALTER TABLE [dbo].[T]  WITH CHECK ADD  CONSTRAINT [FK_T_Q] FOREIGN KEY([B], [C])\n REFERENCES [Q] ([X], [Y])\n ON UPDATE CASCADE\n" +
                "ALTER TABLE [graph].[T] ADD CONSTRAINT [DF_Other] DEFAULT (1) FOR [Z]\n" +
                "EXEC(' ALTER TABLE T DROP CONSTRAINT DF_T_B ')\n" +
                "ALTER TABLE T DROP CONSTRAINT [FK_NeverCreated]\n" +
                "ALTER TABLE [dbo].[T] DROP CONSTRAINT [DF_T_D]\n" +
                "ALTER TABLE [dbo].[T] ADD CONSTRAINT [DF_T_D]  DEFAULT ((7)) FOR [D]\n");

            Assert.Equal(
                "default dbo.T.C=(unnamed) DEFAULT n'x'|default dbo.T.D=DF_T_D DEFAULT 7|" +
                "foreign key dbo.T.FK_T_P=FK_T_P: (ID) -> P(ID) ON DELETE CASCADE ON UPDATE NO ACTION|" +
                "foreign key dbo.T.FK_T_Q=FK_T_Q: (B, C) -> Q(X, Y) ON DELETE NO ACTION ON UPDATE CASCADE|" +
                "primary key dbo.T=PK_T: PRIMARY KEY CLUSTERED (id)",
                string.Join("|", constraints.Select(p => $"{p.Key}={p.Value.Text}")));
        }

        [Fact]
        public void ReplayConstraintsReadsPrimaryKeysAndUniqueConstraints()
        {
            var constraints = ReplayConstraints(
                "CREATE TABLE [dbo].[A] (\n" +
                "  [ID] bigint NOT NULL CONSTRAINT [PK_A] PRIMARY KEY NONCLUSTERED,\n" +
                "  [X] int NOT NULL UNIQUE,\n" +
                "  [Y] int NOT NULL DEFAULT (1))\n" +
                "CREATE TABLE [dbo].[B] (\n" +
                "  [P] int NOT NULL, [Q] int NOT NULL,\n" +
                "  PRIMARY KEY CLUSTERED ([P] ASC, [Q] DESC) WITH (FILLFACTOR = 90),\n" +
                "  CONSTRAINT [U_B] UNIQUE NONCLUSTERED ([Q] ASC))\n" +
                "CREATE TABLE [dbo].[C] ([ID] int NOT NULL PRIMARY KEY)\n" +
                "CREATE TABLE #Temp ([ID] int NOT NULL PRIMARY KEY)\n" +
                "ALTER TABLE C ADD CONSTRAINT U_C1 UNIQUE(Q1,R1)\n" +
                "EXEC('ALTER TABLE [dbo].[C] ADD  CONSTRAINT [U_C2] UNIQUE NONCLUSTERED \n([Q2] ASC)')\n" +
                "ALTER TABLE [dbo].[C] ADD CONSTRAINT [U_C3] UNIQUE ([Z])\n" +
                "ALTER TABLE [dbo].[C] DROP CONSTRAINT [U_C3]\n" +
                "ALTER TABLE [dbo].[B] DROP CONSTRAINT [U_B]\n");

            Assert.Equal(
                "default dbo.A.Y=(unnamed) DEFAULT 1|primary key dbo.A=PK_A: PRIMARY KEY NONCLUSTERED (id)|primary key dbo.B=(unnamed): PRIMARY KEY CLUSTERED (p, q desc)|" +
                "primary key dbo.C=(unnamed): PRIMARY KEY CLUSTERED (id)|unique dbo.A(x)=(unnamed): UNIQUE NONCLUSTERED (x)|" +
                "unique dbo.C.U_C1=U_C1: UNIQUE NONCLUSTERED (q1, r1)|unique dbo.C.U_C2=U_C2: UNIQUE NONCLUSTERED (q2)",
                string.Join("|", constraints.Select(p => $"{p.Key}={p.Value.Text}")));
        }

        [Fact]
        public void ConstraintCompareReportsAChangedPrimaryKeyAndADroppedUniqueConstraint()
        {
            var script = ReadUpdateScript();
            var project = ReadSqlProjectConstraints();

            const string pk = "CONSTRAINT [PK_LocationLink] PRIMARY KEY CLUSTERED";
            Assert.Single(Regex.Matches(script, Regex.Escape(pk)));
            var changedKey = script.Replace(pk, pk.Replace("CLUSTERED", "NONCLUSTERED"));
            var differences = CompareConstraints(UpdateScript, ReplayConstraints(changedKey), SqlProject, project).ToList();
            Assert.Contains($"primary key dbo.LocationLink: PK_LocationLink: PRIMARY KEY NONCLUSTERED (a, b) in {UpdateScript}, PK_LocationLink: PRIMARY KEY CLUSTERED (a, b) in {SqlProject}", differences);

            var columns = new Regex(@"(CONSTRAINT \[PK_LocationLink\] PRIMARY KEY CLUSTERED\s*\(\s*)\[A\] ASC,\s*\[B\] ASC");
            differences = CompareConstraints(UpdateScript, ReplayConstraints(columns.Replace(script, "$1[B] ASC, [A] ASC")), SqlProject, project).ToList();
            Assert.Contains(differences, d => d.StartsWith("primary key dbo.LocationLink: PK_LocationLink: PRIMARY KEY CLUSTERED (b, a) in " + UpdateScript, StringComparison.Ordinal));

            var dropped = ReplayConstraints(script + "\nALTER TABLE [dbo].[StructureLink] DROP CONSTRAINT [source_target_unique]\n");
            differences = CompareConstraints(UpdateScript, dropped, SqlProject, project).ToList();
            Assert.Contains($"unique dbo.StructureLink.source_target_unique only in {SqlProject}, not in {UpdateScript}", differences);
        }

        [Fact]
        public void ConstraintCompareReportsAChangedDefaultAndAChangedDeleteAction()
        {
            var script = ReadUpdateScript();
            var project = ReadSqlProjectConstraints();

            const string typeCode = "ADD  CONSTRAINT [DF_Location_TypeCode]  DEFAULT ((1)) FOR [TypeCode]";
            Assert.Single(Regex.Matches(script, Regex.Escape(typeCode)));
            var changed = ReplayConstraints(script.Replace(typeCode, typeCode.Replace("((1))", "((2))")));
            var differences = CompareConstraints(UpdateScript, changed, SqlProject, project).ToList();
            Assert.Contains($"default dbo.Location.TypeCode: DF_Location_TypeCode DEFAULT 2 in {UpdateScript}, DF_Location_TypeCode DEFAULT 1 in {SqlProject}", differences);

            var cascade = new Regex(@"(FOREIGN KEY\(\[ParentID\]\)\s*REFERENCES \[dbo\]\.\[Structure\] \(\[ID\]\)\s*)ON DELETE CASCADE");
            Assert.Single(cascade.Matches(script));
            var noCascade = ReplayConstraints(cascade.Replace(script, "$1"));
            differences = CompareConstraints(UpdateScript, noCascade, SqlProject, project).ToList();
            Assert.Contains(differences, d => d.StartsWith("foreign key dbo.Location.FK_Location_StructureBase1: FK_Location_StructureBase1: (ParentID) -> Structure(ID) ON DELETE NO ACTION", StringComparison.Ordinal));

            var dropped = ReplayConstraints(script + "\nALTER TABLE [dbo].[Location] DROP CONSTRAINT [DF_Location_Closed]\n");
            differences = CompareConstraints(UpdateScript, dropped, SqlProject, project).ToList();
            Assert.Contains($"default dbo.Location.Closed only in {SqlProject}, not in {UpdateScript}", differences);
        }

        [Fact]
        public void ReplayProceduresAppliesCreateAlterAndDropInFileOrder()
        {
            var procedures = ReplayProcedures(
                "-- CREATE PROCEDURE InLineComment\n" +
                "/* CREATE PROCEDURE InBlockComment\n DROP PROCEDURE Bracketed */\n" +
                "CREATE PROCEDURE [dbo].[Bracketed] AS SELECT 1\n" +
                "Create PROCEDURE [dbo].MixedBrackets AS SELECT 1\n" +
                "\tCREATE PROCEDURE Unqualified AS SELECT 1\n" +
                "\tCREATE PROC dbo.Short AS SELECT 1\n" +
                "\tEXEC('CREATE PROCEDURE [dbo].[InsideExec] AS SELECT 1')\n" +
                "\tEXEC(' CREATE PROCEDURE ExecUnqualified\n AS SELECT 1')\n" +
                "\tCREATE OR ALTER PROCEDURE dbo.OrAlter AS SELECT 1\n" +
                "\tCREATE PROCEDURE [dbo].[Dropped] AS SELECT 1\n" +
                "\tCREATE PROCEDURE [dbo].[DroppedInExec] AS SELECT 1\n" +
                "\tCREATE PROCEDURE [dbo].[DroppedByObjectId] AS SELECT 1\n" +
                "\tIF EXISTS(select * from sys.procedures where name = 'Dropped') DROP PROCEDURE [dbo].[Dropped]\n" +
                "\tEXEC('DROP PROCEDURE DroppedInExec')\n" +
                "\tIF OBJECT_ID('[DroppedByObjectId]') IS NOT NULL DROP PROCEDURE \n dbo.[DroppedByObjectId]\n" +
                "\tIF OBJECT_ID('Never') IS NOT NULL DROP PROCEDURE dbo.[NeverCreated]\n" +
                "\tCREATE PROCEDURE [dbo].[DroppedThenBack] AS SELECT 1\n" +
                "\tDROP PROCEDURE DroppedThenBack\n" +
                "\tCREATE PROCEDURE DroppedThenBack AS SELECT 2\n" +
                "\tALTER PROCEDURE [dbo].[Bracketed] AS SELECT 3\n" +
                "\tprint N'Create stored procedure for something'\n");

            Assert.Equal(
                new[] { "Bracketed", "DroppedThenBack", "ExecUnqualified", "InsideExec", "MixedBrackets", "OrAlter", "Short", "Unqualified" },
                procedures.OrderBy(p => p, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void ReplayProceduresRejectsAnAlterOfAnUnknownProcedureAndAForeignSchema()
        {
            Assert.Throws<FormatException>(() => ReplayProcedures("ALTER PROCEDURE dbo.Missing AS SELECT 1"));
            Assert.Throws<FormatException>(() => ReplayProcedures("CREATE PROCEDURE dbo.P AS SELECT 1\nDROP PROCEDURE dbo.P\nALTER PROCEDURE dbo.P AS SELECT 1"));
            Assert.Throws<FormatException>(() => ReplayProcedures("CREATE PROCEDURE [graph].[P] AS SELECT 1"));
        }

        [Fact]
        public void ProcedureBuildEntriesReadsOnlyStoredProcedureIncludes()
        {
            var listed = ProcedureBuildEntries(
                "<Build Include=\"dbo\\Stored Procedures\\A.sql\"><Link>x</Link></Build>\n" +
                "<Build Include=\"dbo\\Tables\\B.sql\" />\n" +
                "<Build Include=\"dbo\\Stored Procedures\\C.sql\" />");

            Assert.Equal(new[] { "A", "C" }, listed.OrderBy(n => n, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void ProcedureCompareReportsAProcedureTheUpdateScriptNoLongerLeaves()
        {
            var script = ReadUpdateScript();
            const string create = "CREATE PROCEDURE [dbo].[SelectStructureLabels]";
            Assert.Single(Regex.Matches(script, Regex.Escape(create)));
            var mutated = ReplayProcedures(script.Replace(create, "CREATE TABLE [dbo].[NotAProcedure]"));

            var differences = CompareProcedures(SqlProject, ReadSqlProjectProcedures(), UpdateScript, mutated).ToList();

            Assert.Contains($"procedure SelectStructureLabels only in {SqlProject}, not in {UpdateScript}", differences);
        }

        [Fact]
        public void ProcedureCompareReportsAProcedureTheUpdateScriptStopsDropping()
        {
            var script = ReadUpdateScript();
            const string drop = "DROP PROCEDURE [dbo].[SelectStructuresForSection]";
            Assert.Single(Regex.Matches(script, Regex.Escape(drop)));
            var mutated = ReplayProcedures(script.Replace(drop, "PRINT 0"));

            var differences = CompareProcedures(UpdateScript, mutated, SqlProject, ReadSqlProjectProcedures()).ToList();

            Assert.Contains($"procedure SelectStructuresForSection only in {UpdateScript}, not in {SqlProject}", differences);
        }

        [Fact]
        public void UpdateScriptAndSqlProjectAgreeOnProcedureListTypeUsage()
        {
            var differences = new SortedSet<string>(
                CompareProcedureListTypes(
                    UpdateScript, ReplayProcedureListTypes(ReadUpdateScript()), SqlProject, ReadSqlProjectProcedureListTypes()),
                StringComparer.Ordinal);

            AssertOnlyAllowed(differences, AllowedProcedureListTypeDifferences, "procedure list-type difference");
        }

        [Fact]
        public void ReplayProcedureListTypesIgnoresDescriptiveTextAndStopsAtTheNextStatement()
        {
            // "Added integer_list type" is a PRINT message, not a declaration: this is a real regression an earlier
            // version of this parser had, since it matched any "..._list" word anywhere in the procedure's span.
            // dbo.unrelated_list is likewise text, not a declaration of P's, and must not leak in from past the
            // next statement the span is bounded by.
            var types = ReplayProcedureListTypes(
                "CREATE PROCEDURE [dbo].[P] @A integer_list READONLY AS BEGIN\n" +
                "  DECLARE @B mem_integer_list\n" +
                "  PRINT N'Added integer_list type'\n" +
                "END\n" +
                "CREATE TYPE dbo.unrelated_list AS TABLE ([ID] bigint NOT NULL)\n");

            Assert.Equal(new[] { "integer_list", "mem_integer_list" }, types["P"].ToArray());
        }

        [Fact]
        public void ReplayProcedureListTypesReplacesOnAlterAndForgetsOnDrop()
        {
            var types = ReplayProcedureListTypes(
                "CREATE PROCEDURE [dbo].[P] @A integer_list READONLY AS BEGIN SELECT 1 END\n" +
                "ALTER PROCEDURE [dbo].[P] @A mem_integer_list READONLY AS BEGIN SELECT 1 END\n" +
                "CREATE PROCEDURE [dbo].[Q] @C integer_list READONLY AS BEGIN SELECT 1 END\n" +
                "DROP PROCEDURE Q\n");

            Assert.Equal(new[] { "mem_integer_list" }, types["P"].ToArray());
            Assert.False(types.ContainsKey("Q"), "a dropped procedure should not be reported");
        }

        [Fact]
        public void ProcedureListTypeCompareReportsAKnownMismatchAndNoOthers()
        {
            // Confirms the comparator is not silent by construction: SelectStructureCenter3D agrees on integer_list
            // in both sources, so mutating the sqlproj copy to mem_integer_list must be the one difference reported.
            var script = ReplayProcedureListTypes(ReadUpdateScript());
            var sqlproj = ReadSqlProjectProcedureListTypes();
            Assert.Empty(CompareProcedureListTypes(UpdateScript, script, SqlProject, sqlproj)
                .Where(d => d.StartsWith("procedure SelectStructureCenter3D ")));

            var mutatedSqlproj = new Dictionary<string, SortedSet<string>>(sqlproj)
            {
                ["SelectStructureCenter3D"] = new SortedSet<string>(new[] { "mem_integer_list" }, StringComparer.Ordinal),
            };

            var differences = CompareProcedureListTypes(UpdateScript, script, SqlProject, mutatedSqlproj).ToList();

            Assert.Contains(
                $"procedure SelectStructureCenter3D list types: integer_list in {UpdateScript}, mem_integer_list in {SqlProject}",
                differences);
        }

        [Fact]
        public void CompareReportsADroppedColumn()
        {
            var original = ParseCreateTables(ReadMinimalSchema());
            var mutated = ParseCreateTables(MutateMinimalSchema("[Label]        VARCHAR (64) NULL,", ""));

            var differences = Compare(SqlProject, original, MinimalSchema, mutated).ToList();

            Assert.Contains($"column dbo.Structure.Label only in {SqlProject}, not in {MinimalSchema}", differences);
        }

        [Fact]
        public void CompareReportsAChangedNullability()
        {
            var original = ParseCreateTables(ReadMinimalSchema());
            var mutated = ParseCreateTables(MutateMinimalSchema(
                "[Notes]        NVARCHAR (MAX) NULL,", "[Notes]        NVARCHAR (MAX) NOT NULL,"));

            var differences = Compare(SqlProject, original, MinimalSchema, mutated).ToList();

            Assert.Contains($"column dbo.Structure.Notes: NULL in {SqlProject}, NOT NULL in {MinimalSchema}", differences);
        }

        [Fact]
        public void CompareReportsAChangedType()
        {
            var original = ParseCreateTables(ReadMinimalSchema());
            var mutated = ParseCreateTables(MutateMinimalSchema(
                "[Username]     NVARCHAR (254) CONSTRAINT [DF_Structure_Username]",
                "[Username]     NVARCHAR (100) CONSTRAINT [DF_Structure_Username]"));

            var differences = Compare(SqlProject, original, MinimalSchema, mutated).ToList();

            Assert.Contains($"column dbo.Structure.Username: nvarchar(254) in {SqlProject}, nvarchar(100) in {MinimalSchema}", differences);
        }

        [Fact]
        public void CompareReportsAChangedComputedColumn()
        {
            var original = ParseCreateTables(ReadMinimalSchema());
            var mutated = ParseCreateTables(MutateMinimalSchema(
                "sqrt([MosaicShape].[STArea]() / pi())", "sqrt([MosaicShape].[STArea]() / 3)"));

            var differences = Compare(SqlProject, original, MinimalSchema, mutated).ToList();

            Assert.Contains(differences, d => d.StartsWith("column dbo.Location.Radius:"));
        }

        [Fact]
        public void CompareReportsATableMissingFromOneSource()
        {
            var mutated = new Dictionary<string, Dictionary<string, Column>>(ParseCreateTables(ReadMinimalSchema()));
            mutated.Remove("LocationLink");

            var differences = Compare(SqlProject, ReadSqlProjectTables(), MinimalSchema, mutated).ToList();

            Assert.Contains($"table dbo.LocationLink only in {SqlProject}, not in {MinimalSchema}", differences);
        }

        [Fact]
        public void ObjectCheckReportsAnObjectMissingFromDboOrTheSqlProject()
        {
            const string sql = "CREATE TABLE [dbo].[Present] ([ID] BIGINT NOT NULL);\n" +
                               "EXEC(N'CREATE OR ALTER FUNCTION dbo.NoFile() RETURNS int AS BEGIN RETURN 1 END');\n" +
                               "CREATE TYPE [dbo].[NoProjEntry] AS TABLE ([ID] BIGINT NOT NULL);";
            const string sqlproj = "<Build Include=\"dbo\\Tables\\Present.sql\" /><Build Include=\"dbo\\Functions\\NoFile.sql\" />";

            var missing = FindMissingObjects(sql, sqlproj, path => !path.EndsWith("NoFile.sql"));

            Assert.Equal(
                new[] { "function NoFile", "type NoProjEntry" },
                missing.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
        }

        [Fact]
        public void ParserRejectsAColumnWithoutExplicitNullability()
        {
            Assert.Throws<FormatException>(() => ParseCreateTables("CREATE TABLE [dbo].[T] ([ID] BIGINT);"));
        }

        [Fact]
        public void ParserReadsTypesNullabilityAndComputedColumns()
        {
            var tables = ParseCreateTables(
                "-- comment, with a comma\n" +
                "CREATE TABLE [dbo].[T] (\n" +
                "  [A] BIGINT IDENTITY (1, 1) NOT NULL,\n" +
                "  [B] NVARCHAR (MAX) NULL, /* c */\n" +
                "  [C] FLOAT (53) CONSTRAINT [DF_T_C] DEFAULT ((0.5)) NOT NULL,\n" +
                "  [D] [sys].[geometry] NOT NULL,\n" +
                "  [E] DECIMAL (18, 4) NULL,\n" +
                "  [F] AS (isnull([D].STX, (0))) PERSISTED NOT NULL,\n" +
                "  CONSTRAINT [PK_T] PRIMARY KEY CLUSTERED ([A] ASC));");

            var t = tables["T"];
            Assert.Equal(new[] { "A", "B", "C", "D", "E", "F" }, t.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Equal(new Column("bigint", false), t["A"]);
            Assert.Equal(new Column("nvarchar(max)", true), t["B"]);
            Assert.Equal(new Column("float", false), t["C"]);
            Assert.Equal(new Column("geometry", false), t["D"]);
            Assert.Equal(new Column("decimal(18,4)", true), t["E"]);
            Assert.Equal(new Column("computed isnulld.stx,0", false), t["F"]);
        }

        [Fact]
        public void ReplayAppliesAlterTableStatementsInFileOrder()
        {
            var tables = ReplayUpdateScript(
                "CREATE TABLE [dbo].[T] ([A] [bigint] NOT NULL, [B] [ntext] NULL, [C] [float] NOT NULL, [V] [timestamp] NOT NULL)\n" +
                "CREATE TABLE U (ID bigint NOT NULL PRIMARY KEY CLUSTERED, Shape Geometry NOT NULL)\n" +
                "CREATE TABLE #Temp ([X] INT NULL)\n" +
                "\tALTER TABLE T ALTER COLUMN B NVARCHAR(max) NULL\n" +
                "\tALTER TABLE T ADD G geometry\n" +
                "\tALTER TABLE T ALTER COLUMN [G] geometry NOT NULL\n" +
                "\tALTER TABLE T DROP COLUMN [C]\n" +
                "\tALTER TABLE T ADD C as ISNULL(G.STX, 0) PERSISTED\n" +
                "\tALTER TABLE [dbo].[T] ADD CONSTRAINT [DF_T_A] DEFAULT ((0)) FOR [A]\n" +
                "\tEXEC(' ALTER TABLE T ADD R as\n\t\tCASE G.STDimension()\n\t\tWHEN 0 THEN 0\n\t\tEND PERSISTED NOT NULL ')\n" +
                "\tEXEC('ALTER TABLE [dbo].[U] ADD [Z] NVARCHAR (8) CONSTRAINT [DF_U_Z] DEFAULT (N''z'') NOT NULL')\n" +
                "\tALTER TABLE U ADD W float NULL\n\n");

            Assert.Equal(new[] { "T", "U" }, tables.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            var t = tables["T"];
            Assert.Equal(new[] { "A", "B", "C", "G", "R", "V" }, t.Keys.OrderBy(k => k, StringComparer.Ordinal).ToArray());
            Assert.Equal(new Column("nvarchar(max)", true), t["B"]);
            Assert.Equal(new Column("geometry", false), t["G"]);
            Assert.Equal(new Column("computed isnullg.stx,0", false), t["C"]);
            Assert.Equal(new Column("computed caseg.stdimensionwhen0then0end", false), t["R"]);
            Assert.Equal(new Column("rowversion", false), t["V"]);
            var u = tables["U"];
            Assert.Equal(new Column("geometry", false), u["Shape"]);
            Assert.Equal(new Column("nvarchar(8)", false), u["Z"]);
            Assert.Equal(new Column("float", true), u["W"]);
        }

        [Fact]
        public void ReplayAddsAColumnWithoutNullabilityAsNullable()
        {
            var tables = ReplayUpdateScript("CREATE TABLE T ([A] INT NOT NULL)\nALTER TABLE T ADD B geometry\n");

            Assert.Equal(new Column("geometry", true), tables["T"]["B"]);
        }

        [Fact]
        public void ReplayRejectsAnAlterOfAnUnknownTableOrColumn()
        {
            Assert.Throws<FormatException>(() => ReplayUpdateScript("ALTER TABLE T ADD B INT NULL\n"));
            Assert.Throws<FormatException>(() => ReplayUpdateScript("ALTER TABLE T ADD B INT NULL\nCREATE TABLE T ([A] INT NOT NULL)\n"));
            Assert.Throws<FormatException>(() => ReplayUpdateScript("CREATE TABLE T ([A] INT NOT NULL)\nALTER TABLE T DROP COLUMN B\n"));
            Assert.Throws<FormatException>(() => ReplayUpdateScript("CREATE TABLE T ([A] INT NOT NULL)\nALTER TABLE T ALTER COLUMN B INT NULL\n"));
            Assert.Throws<FormatException>(() => ReplayUpdateScript("CREATE TABLE T ([A] INT NOT NULL)\nALTER TABLE T ADD A INT NULL\n"));
        }

        [Fact]
        public void CompareReportsAnUpdateScriptStepThatChangesAColumn()
        {
            var script = ReadUpdateScript();
            const string step = "ALTER TABLE Location ADD Width float NULL";
            Assert.Single(Regex.Matches(script, Regex.Escape(step)));
            var mutated = ReplayUpdateScript(script.Replace(step, "ALTER TABLE Location ADD Width float NOT NULL"));

            var differences = Compare(UpdateScript, mutated, SqlProject, ReadSqlProjectTables()).ToList();

            Assert.Contains($"column dbo.Location.Width: NOT NULL in {UpdateScript}, NULL in {SqlProject}", differences);
        }

        /// <summary>The script text with one exact snippet replaced; fails if the snippet is not there once.</summary>
        private static string MutateMinimalSchema(string oldText, string newText)
        {
            var sql = ReadMinimalSchema();
            var first = sql.IndexOf(oldText, StringComparison.Ordinal);
            Assert.True(first >= 0 && sql.IndexOf(oldText, first + 1, StringComparison.Ordinal) < 0,
                "the mutation target must occur exactly once in minimal-schema.sql: " + oldText);
            return sql.Replace(oldText, newText);
        }

        // ---- Comparison -------------------------------------------------------------------------------

        /// <summary>One column as the drift check sees it: normalised type text and nullability.</summary>
        private sealed record Column(string Type, bool Nullable);

        private static string NullText(bool nullable) => nullable ? "NULL" : "NOT NULL";

        /// <summary>
        /// Lists the differences between two sources as stable sentences (these are the allow-list keys):
        /// tables present in one only, columns present in one only, and per-column type or nullability changes.
        /// Columns are compared only for tables both sources have.
        /// </summary>
        private static IEnumerable<string> Compare(
            string nameA, Dictionary<string, Dictionary<string, Column>> a,
            string nameB, Dictionary<string, Dictionary<string, Column>> b)
        {
            foreach (var table in a.Keys.Except(b.Keys))
                yield return $"table dbo.{table} only in {nameA}, not in {nameB}";
            foreach (var table in b.Keys.Except(a.Keys))
                yield return $"table dbo.{table} only in {nameB}, not in {nameA}";

            foreach (var table in a.Keys.Intersect(b.Keys))
            {
                var columnsA = a[table];
                var columnsB = b[table];
                foreach (var column in columnsA.Keys.Except(columnsB.Keys))
                    yield return $"column dbo.{table}.{column} only in {nameA}, not in {nameB}";
                foreach (var column in columnsB.Keys.Except(columnsA.Keys))
                    yield return $"column dbo.{table}.{column} only in {nameB}, not in {nameA}";

                foreach (var column in columnsA.Keys.Intersect(columnsB.Keys))
                {
                    var (typeA, nullA) = (columnsA[column].Type, columnsA[column].Nullable);
                    var (typeB, nullB) = (columnsB[column].Type, columnsB[column].Nullable);
                    if (typeA != typeB)
                        yield return $"column dbo.{table}.{column}: {typeA} in {nameA}, {typeB} in {nameB}";
                    if (nullA != nullB)
                        yield return $"column dbo.{table}.{column}: {NullText(nullA)} in {nameA}, {NullText(nullB)} in {nameB}";
                }
            }
        }

        /// <summary>Fails with the new and the stale differences listed, so one run shows everything to fix.</summary>
        private static void AssertOnlyAllowed(IReadOnlyCollection<string> found, Dictionary<string, string> allowed, string what)
        {
            Assert.All(allowed.Values, reason => Assert.False(string.IsNullOrWhiteSpace(reason), "every allow-list entry needs a reason"));

            var unexpected = found.Where(d => !allowed.ContainsKey(d)).ToList();
            var stale = allowed.Keys.Where(k => !found.Contains(k)).ToList();

            var message = new StringBuilder();
            if (unexpected.Count > 0)
                message.AppendLine($"Unexpected {what}(s); fix the drift or, with a reason, allow-list it:")
                       .AppendLine(string.Join(Environment.NewLine, unexpected.Select(d => "  + " + d)));
            if (stale.Count > 0)
                message.AppendLine($"Allow-listed {what}(s) that no longer occur; remove the entry:")
                       .AppendLine(string.Join(Environment.NewLine, stale.Select(d => "  - " + d)));
            Assert.True(message.Length == 0, message.ToString());
        }

        // ---- Stored procedures ------------------------------------------------------------------------

        private static readonly Regex ProcedureStatement = new(
            @"\b(?<verb>CREATE\s+OR\s+ALTER|CREATE|ALTER|DROP)\s+PROC(?:EDURE)?\s+(?:IF\s+EXISTS\s+)?" +
            @"(?:\[?(?<schema>\w+)\]?\.)?\[?(?<name>\w+)\]?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ProcedureBuildEntry = new(
            @"Include=""dbo\\Stored Procedures\\(?<name>[^""\\]+)\.sql""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The dbo procedures a database built by CreateUpdateDatabase.sql ends with: CREATE (also OR ALTER) adds one,
        /// DROP removes it, in file order, whether the statement sits in the batch or inside <c>EXEC('...')</c>.
        /// A DROP of a procedure not created earlier is ignored, since the script guards its drops with
        /// <c>IF EXISTS</c> or <c>OBJECT_ID</c> for procedures older databases had. A repeated CREATE is ignored too:
        /// the script has a dead step (guarded by an already-used DBVersion number) that creates one twice.
        /// Throws <see cref="FormatException"/> for ALTER of a procedure that does not exist then, and for a
        /// non-<c>dbo</c> schema, which the script does not use. <c>--</c> and <c>/* */</c> comments are removed first;
        /// a procedure statement written inside a string literal other than <c>EXEC</c> text would be misread.
        /// </summary>
        private static SortedSet<string> ReplayProcedures(string sql)
        {
            var procedures = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in ProcedureStatement.Matches(StripComments(sql)))
            {
                var schema = m.Groups["schema"];
                var name = m.Groups["name"].Value;
                if (schema.Success && !schema.Value.Equals("dbo", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException($"Procedure {schema.Value}.{name} is not in the dbo schema: {m.Value.Trim()}");

                var verb = Regex.Replace(m.Groups["verb"].Value, @"\s+", " ").ToUpperInvariant();
                if (verb == "DROP")
                    procedures.Remove(name);
                else if (verb == "ALTER" && !procedures.Contains(name))
                    throw new FormatException($"ALTER PROCEDURE {name} before any CREATE PROCEDURE {name}: {m.Value.Trim()}");
                else
                    procedures.Add(name);
            }
            return procedures;
        }

        /// <summary>The procedures of <c>dbo/Stored Procedures/*.sql</c>; each file must create exactly the procedure it is named for.</summary>
        private static SortedSet<string> ReadSqlProjectProcedures()
        {
            var directory = RepoFile("Servers/AnnotationDatabase/dbo/Stored Procedures");
            var procedures = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(directory, "*.sql"))
            {
                var expected = Path.GetFileNameWithoutExtension(file);
                var created = ReplayProcedures(File.ReadAllText(file));
                Assert.True(created.Count == 1 && created.Contains(expected),
                    $"{file} should create exactly dbo.{expected}, found: {string.Join(", ", created)}");
                procedures.Add(expected);
            }
            return procedures;
        }

        private static HashSet<string> ProcedureBuildEntries(string sqlprojText) =>
            ProcedureBuildEntry.Matches(sqlprojText).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>Procedures present in one source only, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareProcedures(
            string nameA, IEnumerable<string> a, string nameB, IEnumerable<string> b)
        {
            var setA = a.ToHashSet(StringComparer.Ordinal);
            var setB = b.ToHashSet(StringComparer.Ordinal);
            foreach (var name in setA.Except(setB))
                yield return $"procedure {name} only in {nameA}, not in {nameB}";
            foreach (var name in setB.Except(setA))
                yield return $"procedure {name} only in {nameB}, not in {nameA}";
        }

        /// <summary>Marks the start of a CREATE/ALTER/DROP of a table, type, procedure, function, trigger or view, used
        /// only to bound one procedure's span in <see cref="ReplayProcedureListTypes"/>: the span runs from its own
        /// CREATE/ALTER to the next statement this matches, so a later object's text (a PRINT message, a sibling
        /// procedure) is never read as part of it.</summary>
        private static readonly Regex DdlStatementStart = new(
            @"\b(?:CREATE(?:\s+OR\s+ALTER)?|ALTER|DROP)\s+(?:PROC(?:EDURE)?|FUNCTION|TRIGGER|TABLE|TYPE|VIEW)\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>An <c>@parameter</c> or <c>DECLARE @variable</c> typed as a table-valued type named <c>..._list</c>.
        /// Requires the leading <c>@</c> so a PRINT message or comment that merely mentions a type's name by itself
        /// (<c>N'Added integer_list type'</c>) is not read as a declaration.</summary>
        private static readonly Regex ListTypeDeclaration = new(@"@\w+\s+(?<type>\w*_list)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// For each dbo procedure a database built by CreateUpdateDatabase.sql ends with (replayed like
        /// <see cref="ReplayProcedures"/>), the set of <c>..._list</c> table-valued types its parameters and
        /// <c>DECLARE</c>s use in its last CREATE/ALTER, bounded by the next statement <see cref="DdlStatementStart"/>
        /// matches (or end of file). CREATE/ALTER replaces the set, DROP removes the entry. Comments are removed first.
        /// </summary>
        private static Dictionary<string, SortedSet<string>> ReplayProcedureListTypes(string sql)
        {
            sql = StripComments(sql);
            var boundaries = DdlStatementStart.Matches(sql).Select(m => m.Index).Append(sql.Length).OrderBy(i => i).ToArray();
            var result = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (Match m in ProcedureStatement.Matches(sql))
            {
                var name = m.Groups["name"].Value;
                var verb = Regex.Replace(m.Groups["verb"].Value, @"\s+", " ").ToUpperInvariant();
                if (verb == "DROP")
                {
                    result.Remove(name);
                    continue;
                }

                var end = boundaries.First(b => b > m.Index);
                var body = sql.Substring(m.Index, end - m.Index);
                result[name] = new SortedSet<string>(
                    ListTypeDeclaration.Matches(body).Select(t => t.Groups["type"].Value.ToLowerInvariant()), StringComparer.Ordinal);
            }
            return result;
        }

        /// <summary>The <c>..._list</c> table-valued types each <c>dbo/Stored Procedures/*.sql</c> file's parameters and
        /// <c>DECLARE</c>s use, by the procedure's file name.</summary>
        private static Dictionary<string, SortedSet<string>> ReadSqlProjectProcedureListTypes()
        {
            var directory = RepoFile("Servers/AnnotationDatabase/dbo/Stored Procedures");
            var result = new Dictionary<string, SortedSet<string>>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(directory, "*.sql"))
            {
                var text = StripComments(File.ReadAllText(file));
                result[Path.GetFileNameWithoutExtension(file)] = new SortedSet<string>(
                    ListTypeDeclaration.Matches(text).Select(t => t.Groups["type"].Value.ToLowerInvariant()), StringComparer.Ordinal);
            }
            return result;
        }

        /// <summary>Procedures present in both sources whose <c>..._list</c> type sets differ, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareProcedureListTypes(
            string nameA, Dictionary<string, SortedSet<string>> a, string nameB, Dictionary<string, SortedSet<string>> b)
        {
            foreach (var name in a.Keys.Intersect(b.Keys))
                if (!a[name].SetEquals(b[name]))
                    yield return $"procedure {name} list types: {string.Join(",", a[name])} in {nameA}, {string.Join(",", b[name])} in {nameB}";
        }

        // ---- Functions --------------------------------------------------------------------------------

        /// <summary>
        /// A CREATE, CREATE OR ALTER, ALTER or DROP of a function. CREATE and ALTER must be followed by the
        /// parameter list's <c>(</c>: that skips <c>print N'Create Function for ...'</c> text, which names no function.
        /// </summary>
        private static readonly Regex FunctionStatement = new(
            @"\b(?:(?<verb>DROP)\s+FUNCTION\s+(?:IF\s+EXISTS\s+)?(?:\[?(?<schema>\w+)\]?\.)?\[?(?<name>\w+)\]?" +
            @"|(?<verb>CREATE\s+OR\s+ALTER|CREATE|ALTER)\s+FUNCTION\s+(?:\[?(?<schema>\w+)\]?\.)?\[?(?<name>\w+)\]?(?=\s*\())",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex FunctionBuildEntry = new(
            @"Include=""dbo\\Functions\\(?<name>[^""\\]+)\.sql""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The dbo functions a database built by CreateUpdateDatabase.sql ends with, replayed like
        /// <see cref="ReplayProcedures"/>: CREATE (also OR ALTER) adds one, DROP removes it, in file order, inside
        /// the batch or inside <c>EXEC('...')</c>. A DROP of a function not created earlier is ignored (the script drops
        /// retired functions under <c>OBJECT_ID</c> guards) and so is a repeated CREATE. Throws
        /// <see cref="FormatException"/> for ALTER of a function that does not exist then, and for a non-<c>dbo</c> schema.
        /// Comments are removed first.
        /// </summary>
        private static SortedSet<string> ReplayFunctions(string sql)
        {
            var functions = new SortedSet<string>(StringComparer.Ordinal);
            foreach (Match m in FunctionStatement.Matches(StripComments(sql)))
            {
                var schema = m.Groups["schema"];
                var name = m.Groups["name"].Value;
                if (schema.Success && !schema.Value.Equals("dbo", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException($"Function {schema.Value}.{name} is not in the dbo schema: {m.Value.Trim()}");

                var verb = Regex.Replace(m.Groups["verb"].Value, @"\s+", " ").ToUpperInvariant();
                if (verb == "DROP")
                    functions.Remove(name);
                else if (verb == "ALTER" && !functions.Contains(name))
                    throw new FormatException($"ALTER FUNCTION {name} before any CREATE FUNCTION {name}: {m.Value.Trim()}");
                else
                    functions.Add(name);
            }
            return functions;
        }

        /// <summary>The functions of <c>dbo/Functions/*.sql</c>; each file must create exactly the function it is named for.</summary>
        private static SortedSet<string> ReadSqlProjectFunctions()
        {
            var directory = RepoFile("Servers/AnnotationDatabase/dbo/Functions");
            var functions = new SortedSet<string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(directory, "*.sql"))
            {
                var expected = Path.GetFileNameWithoutExtension(file);
                var created = ReplayFunctions(File.ReadAllText(file));
                Assert.True(created.Count == 1 && created.Contains(expected),
                    $"{file} should create exactly dbo.{expected}, found: {string.Join(", ", created)}");
                functions.Add(expected);
            }
            return functions;
        }

        private static HashSet<string> FunctionBuildEntries(string sqlprojText) =>
            FunctionBuildEntry.Matches(sqlprojText).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);

        /// <summary>Functions present in one source only, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareFunctions(
            string nameA, IEnumerable<string> a, string nameB, IEnumerable<string> b)
        {
            var setA = a.ToHashSet(StringComparer.Ordinal);
            var setB = b.ToHashSet(StringComparer.Ordinal);
            foreach (var name in setA.Except(setB))
                yield return $"function {name} only in {nameA}, not in {nameB}";
            foreach (var name in setB.Except(setA))
                yield return $"function {name} only in {nameB}, not in {nameA}";
        }

        // ---- Triggers ---------------------------------------------------------------------------------

        /// <summary>
        /// A CREATE, CREATE OR ALTER, ALTER or DROP of a trigger. CREATE and ALTER must be followed by
        /// <c>ON table</c>, which every DML trigger has and which names the table the trigger watches; DROP has none.
        /// </summary>
        private static readonly Regex TriggerStatement = new(
            @"\b(?:(?<verb>DROP)\s+TRIGGER\s+(?:IF\s+EXISTS\s+)?(?:\[?(?<schema>\w+)\]?\.)?\[?(?<name>\w+)\]?" +
            @"|(?<verb>CREATE\s+OR\s+ALTER|CREATE|ALTER)\s+TRIGGER\s+(?:\[?(?<schema>\w+)\]?\.)?\[?(?<name>\w+)\]?" +
            @"\s+ON\s+(?:\[?(?<tableSchema>\w+)\]?\.)?\[?(?<table>\w+)\]?)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex TableBuildEntry = new(
            @"Include=""dbo\\Tables\\(?<name>[^""\\]+)\.sql""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The triggers minimal-schema.sql leaves out, with why; each is checked against both other sources.</summary>
        private static readonly Dictionary<string, string> TriggersMissingFromMinimalSchema = new()
        {
            ["Location_update"] = "Smoke schema omits the trigger that stamps LastModified on UPDATE, so there LastModified keeps its default (the insert time).",
            ["Structure_LastModified"] = "Smoke schema omits the trigger that stamps LastModified on UPDATE (see Location_update).",
            ["StructureType_SharedOnly"] = "Smoke schema has no VikingShared catalog (DBVersion 112), so test-seed.sql writes structure types directly; the guard would refuse it.",
            ["PermittedStructureLink_SharedOnly"] = "Smoke schema has no VikingShared catalog (see StructureType_SharedOnly).",
            ["StructureTemplates_SharedOnly"] = "Smoke schema has no VikingShared catalog (see StructureType_SharedOnly).",
            ["StructureLink_ReciprocalCheck"] = "Smoke schema omits the reciprocal-link check; the gRPC tests never insert reciprocal links.",
            ["UpdateStructureSpatialCache"] = "Smoke schema has no dbo.StructureSpatialCache table for the trigger to maintain (see the table allow-list).",
        };

        /// <summary>
        /// Differences between the triggers <c>CreateUpdateDatabase.sql</c> leaves behind, the ones <c>dbo/Tables</c> defines
        /// and the ones <c>minimal-schema.sql</c> creates, keyed by the text <see cref="CompareTriggers"/> reports.
        /// </summary>
        private static readonly Dictionary<string, string> AllowedTriggerDifferences =
            TriggersMissingFromMinimalSchema
                .SelectMany(t => new[] { UpdateScript, SqlProject }.Select(source =>
                    (Key: $"trigger {t.Key} only in {source}, not in {MinimalSchema}", Reason: t.Value)))
                .ToDictionary(e => e.Key, e => e.Reason);

        /// <summary>
        /// The dbo triggers (name to the table each is ON) a database built from the text ends with, replayed like
        /// <see cref="ReplayProcedures"/>: CREATE (also OR ALTER) adds one, ALTER changes its table, DROP removes it, in
        /// file order, inside the batch or inside <c>EXEC('...')</c>. A DROP of a trigger not created earlier is ignored
        /// (the script and minimal-schema.sql drop under <c>sys.triggers</c> guards). Throws <see cref="FormatException"/>
        /// for ALTER of a trigger that does not exist then, and for a non-<c>dbo</c> trigger or table. Comments are removed first.
        /// </summary>
        private static SortedDictionary<string, string> ReplayTriggers(string sql)
        {
            var triggers = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in TriggerStatement.Matches(StripComments(sql)))
            {
                var name = m.Groups["name"].Value;
                foreach (var schema in new[] { m.Groups["schema"], m.Groups["tableSchema"] })
                    if (schema.Success && !schema.Value.Equals("dbo", StringComparison.OrdinalIgnoreCase))
                        throw new FormatException($"Trigger {name} uses the non-dbo schema {schema.Value}: {m.Value.Trim()}");

                var verb = Regex.Replace(m.Groups["verb"].Value, @"\s+", " ").ToUpperInvariant();
                if (verb == "DROP")
                    triggers.Remove(name);
                else if (verb == "ALTER" && !triggers.ContainsKey(name))
                    throw new FormatException($"ALTER TRIGGER {name} before any CREATE TRIGGER {name}: {m.Value.Trim()}");
                else
                    triggers[name] = m.Groups["table"].Value;
            }
            return triggers;
        }

        /// <summary>
        /// The triggers each <c>dbo/Tables/*.sql</c> file defines, by file name. A trigger must be ON the table its
        /// file is named for, since the SSDT project builds a trigger only through its table's file.
        /// </summary>
        private static Dictionary<string, SortedDictionary<string, string>> ReadSqlProjectTriggerFiles() =>
            TriggersByTableFile(Directory
                .GetFiles(RepoFile("Servers/AnnotationDatabase/dbo/Tables"), "*.sql")
                .Select(file => (Table: Path.GetFileNameWithoutExtension(file), Sql: File.ReadAllText(file))));

        private static Dictionary<string, SortedDictionary<string, string>> TriggersByTableFile(
            IEnumerable<(string Table, string Sql)> tableFiles)
        {
            var files = new Dictionary<string, SortedDictionary<string, string>>(StringComparer.Ordinal);
            foreach (var (table, sql) in tableFiles)
            {
                var triggers = ReplayTriggers(sql);
                foreach (var (name, onTable) in triggers)
                    Assert.True(onTable == table, $"dbo/Tables/{table}.sql defines trigger {name} ON dbo.{onTable}; it belongs in dbo/Tables/{onTable}.sql");
                if (triggers.Count > 0)
                    files.Add(table, triggers);
            }
            return files;
        }

        /// <summary>The table files (by name) that define a trigger but have no <c>dbo\Tables\Name.sql</c> build entry.</summary>
        private static IEnumerable<string> TriggerFilesNotBuilt(string sqlprojText, IEnumerable<string> triggerTableFiles)
        {
            var listed = TableBuildEntry.Matches(sqlprojText).Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            return triggerTableFiles.Where(table => !listed.Contains(table));
        }

        private static SortedDictionary<string, string> ReadSqlProjectTriggers()
        {
            var triggers = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var (_, defined) in ReadSqlProjectTriggerFiles())
                foreach (var (name, table) in defined)
                    triggers.Add(name, table);
            return triggers;
        }

        /// <summary>Triggers present in one source only, and triggers whose table differs, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareTriggers(
            string nameA, IReadOnlyDictionary<string, string> a, string nameB, IReadOnlyDictionary<string, string> b)
        {
            foreach (var name in a.Keys.Except(b.Keys))
                yield return $"trigger {name} only in {nameA}, not in {nameB}";
            foreach (var name in b.Keys.Except(a.Keys))
                yield return $"trigger {name} only in {nameB}, not in {nameA}";
            foreach (var name in a.Keys.Intersect(b.Keys).Where(n => a[n] != b[n]))
                yield return $"trigger {name}: on dbo.{a[name]} in {nameA}, on dbo.{b[name]} in {nameB}";
        }

        // ---- Indexes ----------------------------------------------------------------------------------

        /// <summary>
        /// A CREATE [UNIQUE] [CLUSTERED | NONCLUSTERED | SPATIAL] INDEX with its key list and optional INCLUDE list, or a
        /// DROP INDEX [IF EXISTS] name ON table. Options after the lists (WITH, ON [PRIMARY], USING ..._GRID) are not read.
        /// </summary>
        private static readonly Regex IndexStatement = new(
            @"\b(?:(?<verb>DROP)\s+INDEX\s+(?:IF\s+EXISTS\s+)?\[?(?<name>\w+)\]?\s+ON\s+(?:\[?(?<schema>\w+)\]?\.)?\[?(?<table>\w+)\]?" +
            @"|(?<verb>CREATE)\s+(?<unique>UNIQUE\s+)?(?:(?<kind>NONCLUSTERED|CLUSTERED|SPATIAL)\s+)?INDEX\s+\[?(?<name>\w+)\]?" +
            @"\s+ON\s+(?:\[?(?<schema>\w+)\]?\.)?\[?(?<table>\w+)\]?\s*\((?<keys>[^)]*)\)" +
            @"(?:\s*INCLUDE\s*\((?<include>[^)]*)\))?)",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>
        /// The dbo indexes (keyed "Table.Index", since index names repeat across tables) a database built from the text ends
        /// with, each described by <see cref="DescribeIndex"/>. CREATE adds or replaces one and DROP removes it, in file order,
        /// inside the batch or inside <c>EXEC('...')</c>; a DROP of an index not created earlier is ignored (the script drops
        /// under existence guards). Throws <see cref="FormatException"/> for a non-<c>dbo</c> table. Comments are removed first.
        /// </summary>
        private static SortedDictionary<string, string> ReplayIndexes(string sql)
        {
            var indexes = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (Match m in IndexStatement.Matches(StripComments(sql)))
            {
                var key = $"{m.Groups["table"].Value}.{m.Groups["name"].Value}";
                if (m.Groups["schema"].Success && !m.Groups["schema"].Value.Equals("dbo", StringComparison.OrdinalIgnoreCase))
                    throw new FormatException($"Index {key} is on the non-dbo schema {m.Groups["schema"].Value}: {m.Value.Trim()}");

                if (m.Groups["verb"].Value.Equals("DROP", StringComparison.OrdinalIgnoreCase))
                    indexes.Remove(key);
                else
                    indexes[key] = DescribeIndex(m);
            }
            return indexes;
        }

        /// <summary>
        /// One index as comparable text: UNIQUE when given, the kind (NONCLUSTERED when none is given, as SQL Server does),
        /// the key columns in order with DESC kept and the default ASC dropped, and the INCLUDE columns sorted, since their
        /// order does not change the index. Brackets, case of keywords and whitespace are normalised.
        /// </summary>
        private static string DescribeIndex(Match m)
        {
            static IEnumerable<string> Columns(string list) => list
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(c => Regex.Replace(c.Replace("[", "").Replace("]", ""), @"\s+", " "));

            var keys = Columns(m.Groups["keys"].Value)
                .Select(c => Regex.Replace(c, @"\s+ASC$", "", RegexOptions.IgnoreCase))
                .Select(c => Regex.Replace(c, @"\s+DESC$", " DESC", RegexOptions.IgnoreCase));
            var kind = m.Groups["kind"].Success ? m.Groups["kind"].Value.ToUpperInvariant() : "NONCLUSTERED";
            var text = $"{(m.Groups["unique"].Success ? "UNIQUE " : "")}{kind} ({string.Join(", ", keys)})";
            if (m.Groups["include"].Success)
                text += $" INCLUDE ({string.Join(", ", Columns(m.Groups["include"].Value).OrderBy(c => c, StringComparer.OrdinalIgnoreCase))})";
            return text;
        }

        /// <summary>
        /// The indexes the <c>dbo/Tables/*.sql</c> files on the sqlproj build list define. An index must be ON the table
        /// its file is named for, as a trigger must (<see cref="TriggersByTableFile"/>).
        /// </summary>
        private static SortedDictionary<string, string> ReadSqlProjectIndexes()
        {
            var built = TableBuildEntry.Matches(File.ReadAllText(RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj")))
                .Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var indexes = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(RepoFile("Servers/AnnotationDatabase/dbo/Tables"), "*.sql"))
            {
                var table = Path.GetFileNameWithoutExtension(file);
                if (!built.Contains(table))
                    continue;
                foreach (var (key, definition) in ReplayIndexes(File.ReadAllText(file)))
                {
                    Assert.True(key.StartsWith(table + ".", StringComparison.Ordinal),
                        $"dbo/Tables/{table}.sql defines index {key}; it belongs in the file of its table");
                    indexes.Add(key, definition);
                }
            }
            return indexes;
        }

        /// <summary>Indexes present in one source only, and indexes whose definition differs, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareIndexes(
            string nameA, IReadOnlyDictionary<string, string> a, string nameB, IReadOnlyDictionary<string, string> b)
        {
            foreach (var key in a.Keys.Except(b.Keys))
                yield return $"index dbo.{key} only in {nameA}, not in {nameB}";
            foreach (var key in b.Keys.Except(a.Keys))
                yield return $"index dbo.{key} only in {nameB}, not in {nameA}";
            foreach (var key in a.Keys.Intersect(b.Keys).Where(k => a[k] != b[k]))
                yield return $"index dbo.{key}: {a[key]} in {nameA}, {b[key]} in {nameB}";
        }

        // ---- Defaults and foreign keys ----------------------------------------------------------------

        /// <summary>One default, foreign key, primary key or unique constraint: its table, its name (null when unnamed) and its comparable text, which includes the name.</summary>
        private sealed record Constraint(string Table, string Name, string Text);

        private const string ForeignKeyClause =
            @"FOREIGN\s+KEY\s*\((?<cols>[^)]*)\)\s*REFERENCES\s+(?:\[?dbo\]?\.)?\[?(?<ref>\w+)\]?\s*\((?<refcols>[^)]*)\)" +
            @"(?<actions>(?:\s*ON\s+(?:DELETE|UPDATE)\s+(?:NO\s+ACTION|CASCADE|SET\s+NULL|SET\s+DEFAULT))*)";

        private const string AlterDboTable = @"\bALTER\s+TABLE\s+(?:\[?dbo\]?\.)?\[?(?<table>\w+)\]?\s+";

        private const RegexOptions Ci = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

        /// <summary>ALTER TABLE ... ADD CONSTRAINT name DEFAULT expression FOR column; the expression ends at FOR, on one line.</summary>
        private static readonly Regex AddDefaultStatement = new(
            AlterDboTable + @"ADD\s+CONSTRAINT\s+\[?(?<name>\w+)\]?\s+DEFAULT\s+(?<expr>.+?)\s+FOR\s+\[?(?<column>\w+)\]?", Ci);

        private static readonly Regex AddForeignKeyStatement = new(
            AlterDboTable + @"(?:WITH\s+(?:NO)?CHECK\s+)?ADD\s+CONSTRAINT\s+\[?(?<name>\w+)\]?\s+" + ForeignKeyClause, Ci);

        /// <summary>A constraint dropped by a name written in the text; a name built at run time (<c>' + @Name</c>) is not matched.</summary>
        private static readonly Regex DropConstraintStatement = new(
            AlterDboTable + @"DROP\s+CONSTRAINT\s+(?:IF\s+EXISTS\s+)?\[?(?<name>\w+)\]?", Ci);

        /// <summary>
        /// A primary key or unique constraint: <c>[CONSTRAINT name] PRIMARY KEY|UNIQUE [CLUSTERED|NONCLUSTERED] [(columns)]</c>.
        /// Inside a CREATE TABLE column definition it has no column list (the column is the key).
        /// </summary>
        private const string KeyClause =
            @"(?:\bCONSTRAINT\s+\[?(?<name>\w+)\]?\s+)?\b(?<kind>PRIMARY\s+KEY|UNIQUE)\b\s*(?<cluster>NONCLUSTERED|CLUSTERED)?\s*(?:\((?<cols>[^)]*)\))?";

        private static readonly Regex AddKeyStatement = new(
            AlterDboTable + @"ADD\s+CONSTRAINT\s+\[?(?<name>\w+)\]?\s+(?<kind>PRIMARY\s+KEY|UNIQUE)\b\s*(?<cluster>NONCLUSTERED|CLUSTERED)?\s*\((?<cols>[^)]*)\)", Ci);

        private static readonly Regex InlineKey = new(KeyClause, Ci);

        /// <summary>A foreign key inside a CREATE TABLE item, named or not, table-level or following a column definition.</summary>
        private static readonly Regex InlineForeignKey = new(@"(?:\bCONSTRAINT\s+\[?(?<name>\w+)\]?\s+)?" + ForeignKeyClause, Ci);

        /// <summary>A column's DEFAULT inside a CREATE TABLE item, with its constraint name when it has one.</summary>
        private static readonly Regex InlineDefault = new(
            @"(?:\bCONSTRAINT\s+\[?(?<name>\w+)\]?\s+)?\bDEFAULT\s+(?<expr>.+?)(?=\s+(?:NOT\s+NULL|NULL|CONSTRAINT|PRIMARY|UNIQUE|REFERENCES|FOREIGN|CHECK|IDENTITY)\b|\s*$)",
            Ci | RegexOptions.Singleline);

        /// <summary>
        /// The dbo column defaults (keyed "default dbo.Table.Column") and foreign keys (keyed "foreign key dbo.Table.Name", or
        /// "foreign key dbo.Table(Columns)" when unnamed) a database built from the text ends with, in file order: CREATE TABLE
        /// adds its inline ones to the table's (a rebuilt table keeps the ones put back by dynamic SQL, which is not read),
        /// ALTER TABLE ... ADD CONSTRAINT adds or replaces one, and DROP CONSTRAINT with a literal name removes it. Works
        /// inside <c>EXEC('...')</c>. Check, unique and primary key constraints are not read; defaults compare by expression with
        /// whitespace, brackets, parentheses and case removed (as computed columns do), foreign keys by columns, referenced
        /// table and columns, and ON DELETE / ON UPDATE actions (NO ACTION when absent). Comments are removed first.
        /// </summary>
        private static SortedDictionary<string, Constraint> ReplayConstraints(string sql)
        {
            sql = StripComments(sql);
            var constraints = new SortedDictionary<string, Constraint>(StringComparer.Ordinal);
            var statements = CreateTableHead.Matches(sql).Select(m => (Kind: "table", Match: m))
                .Concat(AddDefaultStatement.Matches(sql).Select(m => (Kind: "default", Match: m)))
                .Concat(AddForeignKeyStatement.Matches(sql).Select(m => (Kind: "foreign key", Match: m)))
                .Concat(AddKeyStatement.Matches(sql).Select(m => (Kind: "key", Match: m)))
                .Concat(DropConstraintStatement.Matches(sql).Select(m => (Kind: "drop", Match: m)))
                .OrderBy(s => s.Match.Index);
            foreach (var (kind, m) in statements)
            {
                switch (kind)
                {
                    case "table":
                        AddInlineConstraints(constraints, m.Groups["name"].Value, BalancedBody(sql, m.Index + m.Length - 1));
                        break;
                    case "default":
                        PutDefault(constraints, m.Groups["table"].Value, m.Groups["column"].Value, m.Groups["name"].Value, m.Groups["expr"].Value);
                        break;
                    case "foreign key":
                        PutForeignKey(constraints, m.Groups["table"].Value, m.Groups["name"].Value, m);
                        break;
                    case "key":
                        PutKey(constraints, m.Groups["table"].Value, m.Groups["name"].Value, m, null);
                        break;
                    default:
                        var table = m.Groups["table"].Value;
                        var name = m.Groups["name"].Value;
                        foreach (var key in constraints.Where(c => c.Value.Table == table && string.Equals(c.Value.Name, name, StringComparison.OrdinalIgnoreCase)).Select(c => c.Key).ToList())
                            constraints.Remove(key);
                        break;
                }
            }
            return constraints;
        }

        private static void AddInlineConstraints(SortedDictionary<string, Constraint> constraints, string table, string body)
        {
            foreach (var item in SplitTopLevel(body))
            {
                var foreignKey = InlineForeignKey.Match(item);
                if (foreignKey.Success)
                    PutForeignKey(constraints, table, foreignKey.Groups["name"].Success ? foreignKey.Groups["name"].Value : null, foreignKey);
                var key = InlineKey.Match(item);
                if (key.Success)
                    PutKey(constraints, table, key.Groups["name"].Success ? key.Groups["name"].Value : null, key,
                        IsTableLevelItem(item) ? null : ColumnStart.Match(item).Groups["name"].Value);
                if (IsTableLevelItem(item))
                    continue;
                var column = ColumnStart.Match(item);
                var @default = InlineDefault.Match(item);
                if (column.Success && @default.Success)
                    PutDefault(constraints, table, column.Groups["name"].Value, @default.Groups["name"].Success ? @default.Groups["name"].Value : null, @default.Groups["expr"].Value);
            }
        }

        private static void PutDefault(SortedDictionary<string, Constraint> constraints, string table, string column, string name, string expression) =>
            constraints[$"default dbo.{table}.{column}"] = new Constraint(table, name, $"{name ?? "(unnamed)"} DEFAULT {NormaliseExpression(expression)}");

        /// <summary>
        /// Records a primary key (keyed "primary key dbo.Table", one per table) or unique constraint (keyed "unique dbo.Table.Name",
        /// or "unique dbo.Table(columns)" when unnamed). <paramref name="column"/> is the key column of a column-level definition,
        /// or null when the match carries a column list. Column names are lower-cased and ASC dropped, since SQL Server ignores
        /// their case and ASC is the default; clustering defaults to CLUSTERED for a primary key and NONCLUSTERED for a unique constraint.
        /// </summary>
        private static void PutKey(SortedDictionary<string, Constraint> constraints, string table, string name, Match m, string column)
        {
            var primary = Regex.IsMatch(m.Groups["kind"].Value, @"^PRIMARY", Ci);
            var columns = column != null
                ? column.ToLowerInvariant()
                : string.Join(", ", m.Groups["cols"].Value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(c => Regex.Replace(c.Replace("[", "").Replace("]", ""), @"\s+ASC$", "", Ci).Trim().ToLowerInvariant()));
            var cluster = m.Groups["cluster"].Success ? m.Groups["cluster"].Value.ToUpperInvariant() : primary ? "CLUSTERED" : "NONCLUSTERED";
            var text = $"{name ?? "(unnamed)"}: {(primary ? "PRIMARY KEY" : "UNIQUE")} {cluster} ({columns})";
            var key = primary ? $"primary key dbo.{table}" : name == null ? $"unique dbo.{table}({columns})" : $"unique dbo.{table}.{name}";
            constraints[key] = new Constraint(table, name, text);
        }

        private static void PutForeignKey(SortedDictionary<string, Constraint> constraints, string table, string name, Match m)
        {
            static string Columns(string list) => string.Join(", ", list.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Select(c => c.Trim('[', ']', ' ')));
            static string Action(string actions, string verb)
            {
                var action = Regex.Match(actions, @"ON\s+" + verb + @"\s+(?<action>NO\s+ACTION|CASCADE|SET\s+NULL|SET\s+DEFAULT)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                return action.Success ? Regex.Replace(action.Groups["action"].Value, @"\s+", " ").ToUpperInvariant() : "NO ACTION";
            }

            var columns = Columns(m.Groups["cols"].Value);
            var actions = m.Groups["actions"].Value;
            var text = $"{name ?? "(unnamed)"}: ({columns}) -> {m.Groups["ref"].Value}({Columns(m.Groups["refcols"].Value)}) " +
                       $"ON DELETE {Action(actions, "DELETE")} ON UPDATE {Action(actions, "UPDATE")}";
            constraints[name == null ? $"foreign key dbo.{table}({columns})" : $"foreign key dbo.{table}.{name}"] = new Constraint(table, name, text);
        }

        /// <summary>The defaults and foreign keys of the <c>dbo/Tables/*.sql</c> files on the sqlproj build list; each must be on the table its file is named for.</summary>
        private static SortedDictionary<string, Constraint> ReadSqlProjectConstraints()
        {
            var built = TableBuildEntry.Matches(File.ReadAllText(RepoFile("Servers/AnnotationDatabase/AnnotationDatabase.sqlproj")))
                .Select(m => m.Groups["name"].Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
            var constraints = new SortedDictionary<string, Constraint>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(RepoFile("Servers/AnnotationDatabase/dbo/Tables"), "*.sql"))
            {
                var table = Path.GetFileNameWithoutExtension(file);
                if (!built.Contains(table))
                    continue;
                foreach (var (key, constraint) in ReplayConstraints(File.ReadAllText(file)))
                {
                    Assert.True(constraint.Table == table, $"dbo/Tables/{table}.sql defines {key}; it belongs in the file of its table");
                    constraints.Add(key, constraint);
                }
            }
            return constraints;
        }

        /// <summary>Constraints present in one source only, and ones whose definition differs, as stable sentences (the allow-list keys).</summary>
        private static IEnumerable<string> CompareConstraints(
            string nameA, IReadOnlyDictionary<string, Constraint> a, string nameB, IReadOnlyDictionary<string, Constraint> b)
        {
            foreach (var key in a.Keys.Except(b.Keys))
                yield return $"{key} only in {nameA}, not in {nameB}";
            foreach (var key in b.Keys.Except(a.Keys))
                yield return $"{key} only in {nameB}, not in {nameA}";
            foreach (var key in a.Keys.Intersect(b.Keys).Where(k => a[k].Text != b[k].Text))
                yield return $"{key}: {a[key].Text} in {nameA}, {b[key].Text} in {nameB}";
        }

        // ---- Objects created by minimal-schema.sql ---------------------------------------------------

        private static readonly Regex CreateObject = new(
            @"\bCREATE\s+(?:OR\s+ALTER\s+)?(?<kind>TABLE|PROCEDURE|PROC|FUNCTION|VIEW|TYPE)\s+\[?dbo\]?\.\[?(?<name>\w+)\]?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        /// <summary>The <c>dbo/</c> folder (and so the sqlproj path) each kind of object lives in.</summary>
        private static string FolderFor(string kind) => kind switch
        {
            "table" => "Tables",
            "procedure" => "Stored Procedures",
            "function" => "Functions",
            "view" => "Views",
            "type" => "User Defined Types",
            _ => throw new ArgumentOutOfRangeException(nameof(kind), kind, null),
        };

        /// <summary>
        /// Objects the script creates (also those created inside <c>EXEC(N'...')</c>) whose file is not under
        /// <c>dbo/</c> or not listed in the sqlproj. Keys read "kind Name"; values say what is missing.
        /// </summary>
        private static Dictionary<string, string> FindMissingObjects(string minimalSchemaSql, string sqlprojText, Func<string, bool> fileExists)
        {
            var missing = new Dictionary<string, string>();
            foreach (Match m in CreateObject.Matches(StripComments(minimalSchemaSql)))
            {
                var kind = m.Groups["kind"].Value.ToLowerInvariant();
                kind = kind == "proc" ? "procedure" : kind;
                var name = m.Groups["name"].Value;
                var relative = $"dbo/{FolderFor(kind)}/{name}.sql";

                var problems = new List<string>();
                if (!fileExists(relative)) problems.Add($"no file {relative}");
                if (sqlprojText.IndexOf($"Include=\"{relative.Replace('/', '\\')}\"", StringComparison.OrdinalIgnoreCase) < 0)
                    problems.Add("not listed in the sqlproj");
                if (problems.Count > 0)
                    missing[$"{kind} {name}"] = string.Join(", ", problems);
            }
            return missing;
        }

        // ---- Parsing the SQL text ---------------------------------------------------------------------

        private static readonly Regex CreateTableHead = new(
            @"\bCREATE\s+TABLE\s+(?:\[?dbo\]?\.)?\[?(?<name>\w+)\]?\s*\(", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex ColumnStart = new(
            @"^\s*(?:\[(?<name>[^\]]+)\]|(?<name>\w+))\s*(?<rest>.*)$", RegexOptions.Singleline | RegexOptions.CultureInvariant);

        /// <summary>
        /// One column change in CreateUpdateDatabase.sql. The script ends statements at a line break, not with
        /// <c>;</c>, so a definition ends at the end of its line, or, for one run by <c>EXEC('...')</c>, at the
        /// quote that closes the string (doubled quotes inside it are skipped), since those may span lines.
        /// </summary>
        private static readonly Regex AlterTableColumn = new(
            @"(?<exec>\bEXEC\s*\(\s*N?'\s*)?\bALTER\s+TABLE\s+(?:\[?dbo\]?\.)?\[?(?<table>\w+)\]?\s+(?:WITH\s+(?:NO)?CHECK\s+)?" +
            @"(?<op>ADD|ALTER\s+COLUMN|DROP\s+COLUMN)\s+(?<body>(?(exec)(?:[^']|'')*|[^'\r\n;]*))",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex TypeAtStart = new(
            @"^(?:\[sys\]\.)?\[?(?<type>\w+)\]?(?:\s*\(\s*(?<length>max|\d+)\s*(?:,\s*(?<scale>\d+)\s*)?\))?",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        private static readonly Regex AlterAddColumn = new(
            @"\bALTER\s+TABLE\s+dbo\.\[?(?<table>\w+)\]?\s+ADD\s+(?<column>\[\w+\]\s+.*?);",
            RegexOptions.IgnoreCase | RegexOptions.Singleline | RegexOptions.CultureInvariant);

        private static readonly string[] TableLevelKeywords = { "CONSTRAINT", "PRIMARY", "FOREIGN", "UNIQUE", "CHECK", "INDEX" };

        /// <summary>Parses every <c>CREATE TABLE [dbo].[Name] (...)</c> in the text into table name to columns.</summary>
        private static Dictionary<string, Dictionary<string, Column>> ParseCreateTables(string sql)
        {
            sql = StripComments(sql);
            var tables = new Dictionary<string, Dictionary<string, Column>>(StringComparer.Ordinal);
            foreach (Match head in CreateTableHead.Matches(sql))
                tables.Add(head.Groups["name"].Value, ParseTableBody(sql, head));
            return tables;
        }

        /// <summary>The columns of the CREATE TABLE whose head (ending at its opening parenthesis) is <paramref name="head"/>.</summary>
        private static Dictionary<string, Column> ParseTableBody(string sql, Match head)
        {
            var columns = new Dictionary<string, Column>(StringComparer.Ordinal);
            foreach (var item in SplitTopLevel(BalancedBody(sql, head.Index + head.Length - 1)))
            {
                if (IsTableLevelItem(item))
                    continue;
                var (name, column) = ParseColumn(item);
                columns.Add(name, column);
            }
            return columns;
        }

        private static bool IsTableLevelItem(string item) =>
            TableLevelKeywords.Any(k => item.TrimStart().StartsWith(k, StringComparison.OrdinalIgnoreCase));

        /// <summary>
        /// The final tables of a database built by CreateUpdateDatabase.sql: each CREATE TABLE sets a table and each
        /// ALTER TABLE ... ADD, ALTER COLUMN or DROP COLUMN changes one, in file order. Temporary (<c>#</c>) tables
        /// are skipped. A column added without NULL or NOT NULL is nullable, as on a connection with SQL Server's
        /// default ANSI_NULL_DFLT_ON; a computed column without one is NOT NULL when its outermost call is
        /// <c>ISNULL</c>, the only form the script uses, and nullable otherwise. Throws <see cref="FormatException"/>
        /// when a statement names a table not created earlier, or adds a column that exists or changes one that does not.
        /// </summary>
        private static Dictionary<string, Dictionary<string, Column>> ReplayUpdateScript(string sql)
        {
            sql = StripComments(sql);
            var tables = new Dictionary<string, Dictionary<string, Column>>(StringComparer.Ordinal);
            var statements = CreateTableHead.Matches(sql).Concat(AlterTableColumn.Matches(sql)).OrderBy(m => m.Index);
            foreach (var m in statements)
            {
                if (m.Groups["name"].Success)
                {
                    tables[m.Groups["name"].Value] = ParseTableBody(sql, m);
                    continue;
                }

                var table = m.Groups["table"].Value;
                var body = m.Groups["body"].Value;
                if (!tables.TryGetValue(table, out var columns))
                    throw new FormatException($"ALTER TABLE {table} before any CREATE TABLE {table}: {m.Value.Trim()}");
                var op = Regex.Replace(m.Groups["op"].Value, @"\s+", " ").ToUpperInvariant();
                if (op == "ADD" && IsTableLevelItem(body))
                    continue;

                //One ADD may list several columns.
                foreach (var item in op == "ADD" ? SplitTopLevel(body) : [body])
                {
                    var (name, column) = op == "DROP COLUMN" ? (item.Trim().Trim('[', ']'), (Column)null) : ParseScriptColumn(item);
                    var exists = columns.ContainsKey(name);
                    if (exists == (op == "ADD"))
                        throw new FormatException($"{op} on dbo.{table}.{name}, which {(exists ? "already exists" : "does not exist")}: {m.Value.Trim()}");
                    if (column == null) columns.Remove(name);
                    else columns[name] = column;
                }
            }
            return tables;
        }

        /// <summary>A column definition from an ALTER TABLE in the update script; see <see cref="ReplayUpdateScript"/> for the nullability defaults.</summary>
        private static (string Name, Column Column) ParseScriptColumn(string item)
        {
            var (name, type, nullable) = ParseColumnParts(item);
            return (name, new Column(type, nullable ?? !type.StartsWith("computed isnull", StringComparison.Ordinal)));
        }

        /// <summary>Parses one column definition such as <c>[ID] BIGINT IDENTITY (1, 1) NOT NULL</c>.</summary>
        private static (string Name, Column Column) ParseColumn(string item)
        {
            var (name, type, nullable) = ParseColumnParts(item);
            //SQL Server accepts NOT NULL on a computed column but not NULL, so one without it is nullable.
            if (nullable == null && type.StartsWith("computed ", StringComparison.Ordinal))
                nullable = true;
            if (nullable == null)
                throw new FormatException($"Column [{name}] has no explicit NULL or NOT NULL: {item.Trim()}");
            return (name, new Column(type, nullable.Value));
        }

        /// <summary>The name, normalised type text and explicit nullability (null when not stated) of one column definition.</summary>
        private static (string Name, string Type, bool? Nullable) ParseColumnParts(string item)
        {
            var start = ColumnStart.Match(item);
            if (!start.Success)
                throw new FormatException($"Unsupported table item (expected a column name): {item.Trim()}");
            var name = start.Groups["name"].Value;
            var rest = start.Groups["rest"].Value.Trim();
            var outsideParens = RemoveParenthesised(rest);

            bool? nullable = null;
            if (Regex.IsMatch(outsideParens, @"\bNOT\s+NULL\b", RegexOptions.IgnoreCase)) nullable = false;
            else if (Regex.IsMatch(outsideParens, @"\bNULL\b", RegexOptions.IgnoreCase)) nullable = true;

            if (Regex.IsMatch(rest, @"^AS\b", RegexOptions.IgnoreCase))
            {
                var expression = Regex.Replace(rest.Substring(2), @"(?:\s*\b(?:PERSISTED|NOT\s+NULL|NULL))+\s*$", "", RegexOptions.IgnoreCase);
                return (name, "computed " + NormaliseExpression(expression), nullable);
            }

            var type = TypeAtStart.Match(rest);
            if (!type.Success)
                throw new FormatException($"Column [{name}] has no recognisable type: {rest}");
            return (name, NormaliseType(type.Groups["type"].Value, type.Groups["length"].Value, type.Groups["scale"].Value), nullable);
        }

        /// <summary>
        /// The ALTER TABLE ... ADD [Column] definitions in the script, parsed like CREATE TABLE columns.
        /// A definition ends at the first <c>;</c>; the script writes one statement per line this way.
        /// </summary>
        private static IEnumerable<(string Table, string Column, Column Definition)> AlterTableAddedColumns(string sql)
        {
            foreach (Match m in AlterAddColumn.Matches(StripComments(sql)))
            {
                var (name, column) = ParseColumn(m.Groups["column"].Value);
                yield return (m.Groups["table"].Value, name, column);
            }
        }

        private static string NormaliseType(string type, string length, string scale)
        {
            type = type.ToLowerInvariant();
            if (type == "float") return "float";
            if (type == "timestamp") return "rowversion";
            var size = length.Length == 0 ? "" : scale.Length == 0 ? $"({length.ToLowerInvariant()})" : $"({length},{scale})";
            return type + size;
        }

        private static string NormaliseExpression(string expression) =>
            Regex.Replace(expression, @"[\s\[\]()]", "").ToLowerInvariant();

        internal static string StripComments(string sql) =>
            Regex.Replace(sql, @"/\*.*?\*/|--[^\r\n]*", " ", RegexOptions.Singleline);

        /// <summary>Text between the parenthesis at <paramref name="open"/> and its matching close parenthesis.</summary>
        private static string BalancedBody(string text, int open)
        {
            var depth = 0;
            for (var i = open; i < text.Length; i++)
            {
                if (text[i] == '(') depth++;
                else if (text[i] == ')' && --depth == 0)
                    return text.Substring(open + 1, i - open - 1);
            }
            throw new FormatException("Unbalanced parentheses: " + text.Substring(open, Math.Min(80, text.Length - open)));
        }

        /// <summary>Splits on commas that are not inside parentheses.</summary>
        private static IEnumerable<string> SplitTopLevel(string body)
        {
            var depth = 0;
            var start = 0;
            for (var i = 0; i < body.Length; i++)
            {
                if (body[i] == '(') depth++;
                else if (body[i] == ')') depth--;
                else if (body[i] == ',' && depth == 0)
                {
                    yield return body.Substring(start, i - start);
                    start = i + 1;
                }
            }
            if (body.Substring(start).Trim().Length > 0)
                yield return body.Substring(start);
        }

        /// <summary>The text with every parenthesised group (nested ones included) removed.</summary>
        private static string RemoveParenthesised(string text)
        {
            var result = new StringBuilder();
            var depth = 0;
            foreach (var c in text)
            {
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0) result.Append(c);
            }
            return result.ToString();
        }

        // ---- Reading the four sources -----------------------------------------------------------------

        private static string ReadMinimalSchema() => File.ReadAllText(RepoFile("Servers/AnnotationDatabase/scripts/minimal-schema.sql"));

        private static string ReadUpdateScript() => File.ReadAllText(RepoFile("Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql"));

        private static Dictionary<string, Dictionary<string, Column>> ReadSqlProjectTables()
        {
            var directory = RepoFile("Servers/AnnotationDatabase/dbo/Tables");
            var tables = new Dictionary<string, Dictionary<string, Column>>(StringComparer.Ordinal);
            foreach (var file in Directory.GetFiles(directory, "*.sql"))
            {
                var parsed = ParseCreateTables(File.ReadAllText(file));
                var expected = Path.GetFileNameWithoutExtension(file);
                Assert.True(parsed.Count == 1 && parsed.ContainsKey(expected),
                    $"{file} should create exactly dbo.{expected}, found: {string.Join(", ", parsed.Keys)}");
                tables.Add(expected, parsed[expected]);
            }
            return tables;
        }

        /// <summary>The tables (not views) the EF model maps in the dbo schema, built offline.</summary>
        private static Dictionary<string, Dictionary<string, Column>> ReadEfTables()
        {
            var model = OfflineModel();
            var tables = new Dictionary<string, Dictionary<string, Column>>(StringComparer.Ordinal);
            foreach (var entity in model.GetEntityTypes())
            {
                var table = entity.GetTableName();
                // Keyless entities are the result shapes of stored procedures and functions, not tables.
                if (table == null || entity.FindPrimaryKey() == null || entity.GetViewName() != null || (entity.GetSchema() ?? "dbo") != "dbo")
                    continue;
                var store = StoreObjectIdentifier.Table(table, entity.GetSchema());

                var columns = new Dictionary<string, Column>(StringComparer.Ordinal);
                foreach (var property in entity.GetProperties())
                {
                    var name = property.GetColumnName(store);
                    if (name == null) continue;
                    var computed = property.GetComputedColumnSql(store);
                    var type = computed != null
                        ? "computed " + NormaliseExpression(computed)
                        : EfTypeText(property.GetColumnType(store));
                    columns.Add(name, new Column(type, property.IsColumnNullable(store)));
                }
                tables.Add(table, columns);
            }
            return tables;
        }

        /// <summary>The design-time <see cref="AnnotationContext"/> model, built without opening a connection.</summary>
        internal static IModel OfflineModel()
        {
            var options = new DbContextOptionsBuilder<AnnotationContext>()
                .UseSqlServer(UnreachableConnection, o => o.UseNetTopologySuite())
                .Options;
            using var db = new AnnotationContext(options);
            return db.GetService<IDesignTimeModel>().Model;
        }

        /// <summary>EF store types read like "nvarchar(254)" or "float"; use the same spelling as the SQL parser.</summary>
        private static string EfTypeText(string storeType)
        {
            var m = TypeAtStart.Match(storeType);
            return NormaliseType(m.Groups["type"].Value, m.Groups["length"].Value, m.Groups["scale"].Value);
        }

        /// <summary>Finds a file in the repository by walking up from the test binaries.</summary>
        internal static string RepoFile(string relativePath)
        {
            for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir != null; dir = dir.Parent)
            {
                var candidate = Path.Combine(dir.FullName, relativePath);
                if (File.Exists(candidate) || Directory.Exists(candidate))
                    return candidate;
            }
            throw new FileNotFoundException("Not found above " + AppContext.BaseDirectory + ": " + relativePath);
        }
    }
}
