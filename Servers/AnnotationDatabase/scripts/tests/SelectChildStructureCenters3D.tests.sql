-- Tests for dbo.SelectChildStructureCenters3D (DBVersion 100): per structure that has a parent, the volume-space X, Y
-- and the Z of its locations weighted by each location's share of the structure's MosaicShape area (polygons) or
-- length (lines). Throwaway test database only (AnnotationTest in the annotation-sql container); every row it adds is
-- rolled back at the end, but the StructureType, Structure and Location identity seeds stay advanced, which is why it
-- refuses any other database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/SelectChildStructureCenters3D.tests.sql'
--
-- Passes only if it prints "SelectChildStructureCenters3D tests passed.". An assertion failure raises an error (sqlcmd
-- -b exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 100 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the procedure. The check for the
-- procedure sits in its own batch (GO) so a database without it is refused by that check, not by a compile error.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'SelectChildStructureCenters3D.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF OBJECT_ID(N'dbo.SelectChildStructureCenters3D', N'P') IS NULL
    THROW 50000, N'dbo.SelectChildStructureCenters3D is missing: the database needs DBVersion 100 of CreateUpdateDatabase.sql.', 1;
GO

-- The result shape the EF model reads (SelectChildStructureCenters3DResult: long StructureID, double? X, Y, Z).
IF EXISTS (
    SELECT 1
    FROM (VALUES (1, N'StructureID', N'bigint'), (2, N'X', N'float'), (3, N'Y', N'float'), (4, N'Z', N'float'))
         AS Expected(Ordinal, Name, TypeName)
    FULL JOIN sys.dm_exec_describe_first_result_set_for_object(OBJECT_ID(N'dbo.SelectChildStructureCenters3D'), 0) AS Actual
         ON Actual.column_ordinal = Expected.Ordinal AND Actual.name = Expected.Name AND Actual.system_type_name = Expected.TypeName
    WHERE Expected.Ordinal IS NULL OR Actual.column_ordinal IS NULL)
    THROW 50001, N'SelectChildStructureCenters3D: the result columns are not StructureID bigint, X, Y, Z float.', 1;

-- Absolute tolerance in volume pixels and sections. Each value is a few double operations on numbers below 1e7, so it
-- is exact to about 1e-9.
DECLARE @Tol float = 1e-6;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'SelectChildStructureCenters3D test');
DECLARE @Type bigint = SCOPE_IDENTITY();

-- The parent has locations of its own but no parent, so it gets no row.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Parent bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Parent, 50, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((10 10, 20 10, 20 20, 10 20, 10 10))', 0));

-- Area weighted: polygons of mosaic area 100 and 300 (weights 1/4 and 3/4) with volume centres (123456.7, 98765.4) on
-- section 100 and (123460.7, 98769.4) on section 104, and a point at (500000, 500000) on section 900, which weighs 0.
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Parent);
DECLARE @Mixed bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Mixed, 100, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123456.2 98764.9, 123457.2 98764.9, 123457.2 98765.9, 123456.2 98765.9, 123456.2 98764.9))', 0)),
    (@Mixed, 104, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 30, 0 30, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123460.2 98768.9, 123461.2 98768.9, 123461.2 98769.9, 123460.2 98769.9, 123460.2 98768.9))', 0)),
    (@Mixed, 900, geometry::Point(5, 5, 0), geometry::Point(500000, 500000, 0));

-- Length weighted, seven digits, negative Y: mosaic lines of length 10 and 30 (weights 1/4 and 3/4) with volume
-- centres (1234567.891, -2345678.123) on section 1500 and (1234571.891, -2345674.123) on section 1504.
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Parent);
DECLARE @Lines bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Lines, 1500, geometry::STGeomFromText('LINESTRING(0 0, 10 0)', 0),
     geometry::STGeomFromText('LINESTRING(1234567.391 -2345678.123, 1234568.391 -2345678.123)', 0)),
    (@Lines, 1504, geometry::STGeomFromText('LINESTRING(0 0, 0 30)', 0),
     geometry::STGeomFromText('LINESTRING(1234571.891 -2345674.623, 1234571.891 -2345673.623)', 0));

-- Only points: every weight is 0, so the centre is 0, 0, 0 (the documented behaviour).
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Parent);
DECLARE @Points bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Points, 7, geometry::Point(1, 2, 0), geometry::Point(1000, 2000, 0)),
    (@Points, 9, geometry::Point(3, 4, 0), geometry::Point(3000, 4000, 0));

-- A child with no locations.
INSERT dbo.Structure (TypeID, ParentID) VALUES (@Type, @Parent);
DECLARE @Empty bigint = SCOPE_IDENTITY();

DECLARE @Result TABLE (StructureID bigint, X float, Y float, Z float);
INSERT @Result EXEC dbo.SelectChildStructureCenters3D;

IF EXISTS (SELECT StructureID FROM @Result GROUP BY StructureID HAVING COUNT(*) > 1)
    THROW 50002, N'SelectChildStructureCenters3D: a structure has more than one row.', 1;
IF (SELECT COUNT(*) FROM @Result WHERE StructureID IN (@Mixed, @Lines, @Points)) <> 3
    OR EXISTS (SELECT 1 FROM @Result WHERE StructureID IN (@Parent, @Empty))
    THROW 50003, N'SelectChildStructureCenters3D: expected one row per child structure with locations, none for the parent or an empty child.', 1;
IF EXISTS (SELECT 1 FROM @Result R JOIN dbo.Structure S ON S.ID = R.StructureID WHERE S.ParentID IS NULL)
   OR EXISTS (SELECT 1 FROM @Result R WHERE NOT EXISTS (SELECT 1 FROM dbo.Location L WHERE L.ParentID = R.StructureID))
    THROW 50004, N'SelectChildStructureCenters3D: a row names a structure without a parent or without locations.', 1;

IF NOT EXISTS (SELECT 1 FROM @Result WHERE StructureID = @Mixed
               AND ABS(X - 123459.7) < @Tol AND ABS(Y - 98768.4) < @Tol AND ABS(Z - 103) < @Tol)
    THROW 50005, N'SelectChildStructureCenters3D: wrong area-weighted centre (expected 123459.7 98768.4, Z 103).', 1;

IF NOT EXISTS (SELECT 1 FROM @Result WHERE StructureID = @Lines
               AND ABS(X - 1234570.891) < @Tol AND ABS(Y + 2345675.123) < @Tol AND ABS(Z - 1503) < @Tol)
    THROW 50006, N'SelectChildStructureCenters3D: wrong length-weighted centre (expected 1234570.891 -2345675.123, Z 1503).', 1;

IF NOT EXISTS (SELECT 1 FROM @Result WHERE StructureID = @Points AND X = 0 AND Y = 0 AND Z = 0)
    THROW 50007, N'SelectChildStructureCenters3D: a structure of points only should give X, Y and Z 0.', 1;

ROLLBACK;
PRINT N'SelectChildStructureCenters3D tests passed.';
