-- Tests for dbo.SelectNearestParentAttachCandidatesForLocations and the three procedures built on it (DBVersion 104):
-- for a child location, the locations of its structure's parent structure within one section in Z, or, when there are
-- none, those at the smallest Z distance. SelectNearestChildAttachLocationCandidates answers for the children of given
-- parent structures, SelectNearestParentAttachLocationCandidates for given child structures and
-- SelectAllNearestParentChildAttachLocationCandidates for every child location. Throwaway test database only
-- (AnnotationTest in the annotation-sql container); every row it adds is rolled back at the end, but the StructureType,
-- Structure and Location identity seeds stay advanced, which is why it refuses any other database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/SelectNearestParentAttachCandidatesForLocations.tests.sql'
--
-- Passes only if it prints "SelectNearestParentAttachCandidatesForLocations tests passed.". An assertion failure raises
-- an error (sqlcmd -b exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 104 or later),
-- which is what Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the procedures. The check
-- for the procedures sits in its own batch (GO) so a database without them is refused by that check, not by a compile
-- error.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'SelectNearestParentAttachCandidatesForLocations.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF OBJECT_ID(N'dbo.SelectNearestParentAttachCandidatesForLocations', N'P') IS NULL
   OR OBJECT_ID(N'dbo.SelectNearestChildAttachLocationCandidates', N'P') IS NULL
   OR OBJECT_ID(N'dbo.SelectNearestParentAttachLocationCandidates', N'P') IS NULL
   OR OBJECT_ID(N'dbo.SelectAllNearestParentChildAttachLocationCandidates', N'P') IS NULL
    THROW 50000, N'A nearest parent attach candidate procedure is missing: the database needs DBVersion 104 of CreateUpdateDatabase.sql.', 1;
GO

-- The result columns are ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID, all bigint.
IF EXISTS (
    SELECT 1
    FROM (VALUES (N'dbo.SelectNearestParentAttachCandidatesForLocations'), (N'dbo.SelectAllNearestParentChildAttachLocationCandidates')) AS P(Name)
    CROSS JOIN (VALUES (1, N'ChildLocationID'), (2, N'ChildStructureID'), (3, N'ParentLocationID'), (4, N'ParentStructureID'))
         AS Expected(Ordinal, ColumnName)
    WHERE NOT EXISTS (
        SELECT 1 FROM sys.dm_exec_describe_first_result_set_for_object(OBJECT_ID(P.Name), 0) AS Actual
        WHERE Actual.column_ordinal = Expected.Ordinal AND Actual.name = Expected.ColumnName
          AND Actual.system_type_name = N'bigint'))
    THROW 50001, N'The result columns are not ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID bigint.', 1;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'SelectNearestParentAttach test');
DECLARE @Type bigint = SCOPE_IDENTITY();
DECLARE @Pt geometry = geometry::Point(1, 1, 0);

-- Parent structure with locations on sections 100, 101 and 109, which the child locations below pair with, and on 98
-- and 200, which none may pair with. 98 is two sections from the child location on 100, just outside "within one
-- section". 200 is above every child location by more than its nearest distance, so the nearest-section fallback
-- must compare the absolute Z distance to leave it out.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Parent bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Parent, 98, @Pt, @Pt), (@Parent, 200, @Pt, @Pt);
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Parent, 100, @Pt, @Pt);
DECLARE @P100 bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Parent, 101, @Pt, @Pt);
DECLARE @P101 bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Parent, 109, @Pt, @Pt);
DECLARE @P109 bigint = SCOPE_IDENTITY();

-- Child structure: on section 100 (parents 100 and 101 are within one section, 98 is not), on 105 (none within one
-- section; 101 and 109 tie at 4) and on 120 (none within one section; 109 is nearest at 11).
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Parent);
DECLARE @Child bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Child, 100, @Pt, @Pt);
DECLARE @C100 bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Child, 105, @Pt, @Pt);
DECLARE @C105 bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Child, 120, @Pt, @Pt);
DECLARE @C120 bigint = SCOPE_IDENTITY();

-- Grandchild: its parent is the child structure, not the parent, so it pairs with the child's location on 100 only.
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Child);
DECLARE @Grandchild bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Grandchild, 100, @Pt, @Pt);
DECLARE @G100 bigint = SCOPE_IDENTITY();

-- A structure with no parent, and a child of a parent that has no locations: neither gets a row.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Orphan bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Orphan, 100, @Pt, @Pt);
DECLARE @O100 bigint = SCOPE_IDENTITY();
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @EmptyParent bigint = SCOPE_IDENTITY();
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @EmptyParent);
DECLARE @Stranded bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES (@Stranded, 100, @Pt, @Pt);
DECLARE @S100 bigint = SCOPE_IDENTITY();

DECLARE @Expected TABLE (ChildLocationID bigint, ChildStructureID bigint, ParentLocationID bigint, ParentStructureID bigint,
                         PRIMARY KEY (ChildLocationID, ParentLocationID));
INSERT @Expected VALUES
    (@C100, @Child, @P100, @Parent), (@C100, @Child, @P101, @Parent),
    (@C105, @Child, @P101, @Parent), (@C105, @Child, @P109, @Parent),
    (@C120, @Child, @P109, @Parent),
    (@G100, @Grandchild, @C100, @Child);

DECLARE @Rows TABLE (ChildLocationID bigint, ChildStructureID bigint, ParentLocationID bigint, ParentStructureID bigint);

-- By location: every case at once, plus an ID that is not a location.
DECLARE @IDs integer_list;
INSERT @IDs (ID) VALUES (@C100), (@C105), (@C120), (@G100), (@O100), (@S100), (@S100 + 1000000);
INSERT @Rows EXEC dbo.SelectNearestParentAttachCandidatesForLocations @IDs;
IF EXISTS (SELECT * FROM @Rows EXCEPT SELECT * FROM @Expected) OR EXISTS (SELECT * FROM @Expected EXCEPT SELECT * FROM @Rows)
   OR (SELECT COUNT(*) FROM @Rows) <> (SELECT COUNT(*) FROM @Expected)
    THROW 50002, N'SelectNearestParentAttachCandidatesForLocations: wrong pairs (expected parents within one section, else the nearest, ties included).', 1;

-- An empty list gives no rows.
DECLARE @None integer_list;
DELETE @Rows;
INSERT @Rows EXEC dbo.SelectNearestParentAttachCandidatesForLocations @None;
IF EXISTS (SELECT 1 FROM @Rows)
    THROW 50003, N'SelectNearestParentAttachCandidatesForLocations: an empty list should give no rows.', 1;

-- By parent structure: the parent gives its child's locations (not the grandchild's); the parent with no locations
-- gives nothing.
DECLARE @Parents integer_list;
INSERT @Parents (ID) VALUES (@Parent), (@EmptyParent);
DELETE @Rows;
INSERT @Rows EXEC dbo.SelectNearestChildAttachLocationCandidates @Parents;
IF EXISTS (SELECT * FROM @Rows EXCEPT SELECT * FROM @Expected WHERE ChildStructureID = @Child)
   OR EXISTS (SELECT * FROM @Expected WHERE ChildStructureID = @Child EXCEPT SELECT * FROM @Rows)
   OR (SELECT COUNT(*) FROM @Rows) <> (SELECT COUNT(*) FROM @Expected WHERE ChildStructureID = @Child)
    THROW 50004, N'SelectNearestChildAttachLocationCandidates: expected the pairs of the child structure''s locations only.', 1;

-- By child structure: the child and grandchild give their pairs; the orphan and the stranded child give nothing.
DECLARE @Children integer_list;
INSERT @Children (ID) VALUES (@Child), (@Grandchild), (@Orphan), (@Stranded);
DELETE @Rows;
INSERT @Rows EXEC dbo.SelectNearestParentAttachLocationCandidates @Children;
IF EXISTS (SELECT * FROM @Rows EXCEPT SELECT * FROM @Expected) OR EXISTS (SELECT * FROM @Expected EXCEPT SELECT * FROM @Rows)
   OR (SELECT COUNT(*) FROM @Rows) <> (SELECT COUNT(*) FROM @Expected)
    THROW 50005, N'SelectNearestParentAttachLocationCandidates: wrong pairs for the child and grandchild structures.', 1;

-- Every child location: the same pairs for this test's locations.
DELETE @Rows;
INSERT @Rows EXEC dbo.SelectAllNearestParentChildAttachLocationCandidates;
DELETE @Rows WHERE ChildLocationID NOT IN (@C100, @C105, @C120, @G100, @O100, @S100);
IF EXISTS (SELECT * FROM @Rows EXCEPT SELECT * FROM @Expected) OR EXISTS (SELECT * FROM @Expected EXCEPT SELECT * FROM @Rows)
   OR (SELECT COUNT(*) FROM @Rows) <> (SELECT COUNT(*) FROM @Expected)
    THROW 50006, N'SelectAllNearestParentChildAttachLocationCandidates: wrong pairs for this test''s locations.', 1;

ROLLBACK;
PRINT N'SelectNearestParentAttachCandidatesForLocations tests passed.';
