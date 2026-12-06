-- Tests for dbo.DeepDeleteStructure: deleting a structure removes every structure below it (children, their
-- children, and so on), with their locations, location links and structure links, and nothing else. Throwaway test
-- database only (AnnotationTest in the annotation-sql container); every row it adds is rolled back at the end.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/DeepDeleteStructure.tests.sql'
--
-- Passes only if it prints "DeepDeleteStructure tests passed.". An assertion failure raises an error (sqlcmd -b
-- exits non-zero). Before DBVersion 106 the procedure removed only one level of children, so deleting a cell whose
-- child had its own child failed on FK_Structure_Structure (RC1 and RC2 both hold such chains).
--
-- It refuses to run in any database but AnnotationTest: the IDENTITY_INSERT rows below move the Structure and
-- StructureType identity seeds to 9e17, and a ROLLBACK does not move them back.

-- sqlcmd starts with QUOTED_IDENTIFIER OFF; the Location deletes need it ON for the persisted computed columns.
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'DeepDeleteStructure.tests.sql runs only in the throwaway AnnotationTest database.', 1;

BEGIN TRAN;

DECLARE @Base bigint = 900000000000003000;
DECLARE @Start datetime = DATEADD(second, -1, GETUTCDATE());

SET IDENTITY_INSERT dbo.StructureType ON;
INSERT dbo.StructureType (ID, Name, HotKey) VALUES (@Base, N'DeepDeleteStructure test', 'z');
SET IDENTITY_INSERT dbo.StructureType OFF;
INSERT dbo.PermittedStructureLink (SourceTypeID, TargetTypeID, Bidirectional) VALUES (@Base, @Base, 1);

-- Chain: cell @Base+1 > child @Base+2 > grandchild @Base+3 > great-grandchild @Base+4, plus a second child @Base+5.
-- Bystanders that must survive: unrelated cell @Base+11 with child @Base+12.
-- Cycle: @Base+21 and @Base+22 are each other's parent (FK_Structure_Structure allows it).
-- Middle of a tree: cell @Base+31 > children @Base+32 and @Base+33, grandchild @Base+34 under @Base+32. Deleting
-- @Base+32 takes @Base+34 only: its parent and its sibling stay.
SET IDENTITY_INSERT dbo.Structure ON;
INSERT dbo.Structure (ID, TypeID, ParentID) VALUES
    (@Base + 1, @Base, NULL), (@Base + 11, @Base, NULL), (@Base + 21, @Base, NULL), (@Base + 31, @Base, NULL);
INSERT dbo.Structure (ID, TypeID, ParentID) VALUES
    (@Base + 2, @Base, @Base + 1), (@Base + 5, @Base, @Base + 1), (@Base + 12, @Base, @Base + 11),
    (@Base + 22, @Base, @Base + 21), (@Base + 32, @Base, @Base + 31), (@Base + 33, @Base, @Base + 31);
INSERT dbo.Structure (ID, TypeID, ParentID) VALUES (@Base + 3, @Base, @Base + 2), (@Base + 34, @Base, @Base + 32);
INSERT dbo.Structure (ID, TypeID, ParentID) VALUES (@Base + 4, @Base, @Base + 3);
SET IDENTITY_INSERT dbo.Structure OFF;
UPDATE dbo.Structure SET ParentID = @Base + 22 WHERE ID = @Base + 21;

-- Two linked locations on the grandchild, one on the great-grandchild, one on the bystander child.
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Base + 3, 1, geometry::Point(1, 2, 0), geometry::Point(1, 2, 0)),
    (@Base + 3, 2, geometry::Point(1, 2, 0), geometry::Point(1, 2, 0)),
    (@Base + 4, 1, geometry::Point(1, 2, 0), geometry::Point(1, 2, 0)),
    (@Base + 12, 1, geometry::Point(1, 2, 0), geometry::Point(1, 2, 0));
DECLARE @L1 bigint = (SELECT MIN(ID) FROM dbo.Location WHERE ParentID = @Base + 3);
DECLARE @L2 bigint = (SELECT MAX(ID) FROM dbo.Location WHERE ParentID = @Base + 3);
DECLARE @LOutside bigint = (SELECT ID FROM dbo.Location WHERE ParentID = @Base + 12);
-- The second link has only its A end in the chain and the third only its B end, so each of the procedure's two
-- LocationLink deletes is needed.
INSERT dbo.LocationLink (A, B) VALUES (@L1, @L2), (@L2, @LOutside), (@LOutside, @L1);

-- A structure link from the grandchild to the bystander child, one from the bystander cell to the great-grandchild
-- (only its target is in the chain), and one between the bystanders.
INSERT dbo.StructureLink (SourceID, TargetID, Bidirectional) VALUES
    (@Base + 3, @Base + 12, 0), (@Base + 11, @Base + 4, 0), (@Base + 11, @Base + 12, 0);

DECLARE @Id bigint = @Base + 1;
EXEC dbo.DeepDeleteStructure @DeleteID = @Id;

IF EXISTS (SELECT 1 FROM dbo.Structure WHERE ID BETWEEN @Base + 1 AND @Base + 5)
    THROW 50001, N'DeepDeleteStructure left a structure of the deleted chain.', 1;
IF EXISTS (SELECT 1 FROM dbo.Location WHERE ParentID BETWEEN @Base + 1 AND @Base + 5)
    THROW 50002, N'DeepDeleteStructure left a location of the deleted chain.', 1;
IF EXISTS (SELECT 1 FROM dbo.LocationLink WHERE A IN (@L1, @L2) OR B IN (@L1, @L2))
    THROW 50003, N'DeepDeleteStructure left a location link of the deleted chain.', 1;
IF EXISTS (SELECT 1 FROM dbo.StructureLink WHERE SourceID = @Base + 3 OR TargetID = @Base + 4)
    THROW 50004, N'DeepDeleteStructure left a structure link of the deleted chain.', 1;
IF (SELECT COUNT(*) FROM dbo.DeletedStructures WHERE ID BETWEEN @Base + 1 AND @Base + 5 AND DeletedOn >= @Start) <> 5
    THROW 50005, N'DeepDeleteStructure did not log all five structures of the chain as deleted.', 1;

IF (SELECT COUNT(*) FROM dbo.Structure WHERE ID IN (@Base + 11, @Base + 12)) <> 2
    OR NOT EXISTS (SELECT 1 FROM dbo.Location WHERE ParentID = @Base + 12)
    OR NOT EXISTS (SELECT 1 FROM dbo.StructureLink WHERE SourceID = @Base + 11 AND TargetID = @Base + 12)
    THROW 50006, N'DeepDeleteStructure removed a structure, location or link outside the deleted chain.', 1;

-- A parent cycle ends instead of looping: both structures of the cycle go.
SET @Id = @Base + 21;
EXEC dbo.DeepDeleteStructure @DeleteID = @Id;
IF EXISTS (SELECT 1 FROM dbo.Structure WHERE ID IN (@Base + 21, @Base + 22))
    THROW 50007, N'DeepDeleteStructure left a structure of a parent cycle.', 1;

-- Only what is below the deleted structure goes: its parent and its sibling stay.
SET @Id = @Base + 32;
EXEC dbo.DeepDeleteStructure @DeleteID = @Id;
IF EXISTS (SELECT 1 FROM dbo.Structure WHERE ID IN (@Base + 32, @Base + 34))
    THROW 50008, N'DeepDeleteStructure left the deleted structure or its child.', 1;
IF (SELECT COUNT(*) FROM dbo.Structure WHERE ID IN (@Base + 31, @Base + 33)) <> 2
    THROW 50009, N'DeepDeleteStructure removed the parent or a sibling of the deleted structure.', 1;

ROLLBACK;
PRINT N'DeepDeleteStructure tests passed.';
