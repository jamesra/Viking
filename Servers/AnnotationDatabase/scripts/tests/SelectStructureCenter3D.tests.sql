-- Tests for dbo.SelectStructureCenter3D and dbo.SelectStructureCenters3D (DBVersion 103): per structure, the
-- volume-space X, Y and the Z of its locations weighted by each location's share of the structure's MosaicShape area
-- (polygons) or length (lines). SelectStructureCenter3D answers for the given IDs, SelectStructureCenters3D for every
-- structure. Throwaway test database only (AnnotationTest in the annotation-sql container); every row it adds is
-- rolled back at the end, but the StructureType, Structure and Location identity seeds stay advanced, which is why it
-- refuses any other database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/SelectStructureCenter3D.tests.sql'
--
-- Passes only if it prints "SelectStructureCenter3D tests passed.". An assertion failure raises an error (sqlcmd -b
-- exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 103 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the procedures. The check for the
-- procedures sits in its own batch (GO) so a database without them is refused by that check, not by a compile error.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'SelectStructureCenter3D.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF OBJECT_ID(N'dbo.SelectStructureCenter3D', N'P') IS NULL OR OBJECT_ID(N'dbo.SelectStructureCenters3D', N'P') IS NULL
    THROW 50000, N'dbo.SelectStructureCenter3D or dbo.SelectStructureCenters3D is missing: the database needs DBVersion 103 of CreateUpdateDatabase.sql.', 1;
GO

-- Both return StructureID bigint, X, Y, Z float.
IF EXISTS (
    SELECT 1
    FROM (VALUES (N'dbo.SelectStructureCenter3D'), (N'dbo.SelectStructureCenters3D')) AS P(Name)
    CROSS JOIN (VALUES (1, N'StructureID', N'bigint'), (2, N'X', N'float'), (3, N'Y', N'float'), (4, N'Z', N'float'))
         AS Expected(Ordinal, ColumnName, TypeName)
    WHERE NOT EXISTS (
        SELECT 1 FROM sys.dm_exec_describe_first_result_set_for_object(OBJECT_ID(P.Name), 0) AS Actual
        WHERE Actual.column_ordinal = Expected.Ordinal AND Actual.name = Expected.ColumnName
          AND Actual.system_type_name = Expected.TypeName))
   OR EXISTS (
    SELECT 1
    FROM (VALUES (N'dbo.SelectStructureCenter3D'), (N'dbo.SelectStructureCenters3D')) AS P(Name)
    CROSS APPLY sys.dm_exec_describe_first_result_set_for_object(OBJECT_ID(P.Name), 0) AS Actual
    WHERE Actual.column_ordinal > 4)
    THROW 50001, N'SelectStructureCenter3D / SelectStructureCenters3D: the result columns are not StructureID bigint, X, Y, Z float.', 1;

-- Absolute tolerance in volume pixels and sections. Each value is a few double operations on numbers below 1e7, so it
-- is exact to about 1e-9.
DECLARE @Tol float = 1e-6;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'SelectStructureCenter3D test');
DECLARE @Type bigint = SCOPE_IDENTITY();

-- Area weighted: polygons of mosaic area 100 and 300 (weights 1/4 and 3/4) with volume centres (123456.7, 98765.4) on
-- section 100 and (123460.7, 98769.4) on section 104, and a point at (500000, 500000) on section 900, which weighs 0.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Mixed bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Mixed, 100, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123456.2 98764.9, 123457.2 98764.9, 123457.2 98765.9, 123456.2 98765.9, 123456.2 98764.9))', 0)),
    (@Mixed, 104, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 30, 0 30, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123460.2 98768.9, 123461.2 98768.9, 123461.2 98769.9, 123460.2 98769.9, 123460.2 98768.9))', 0)),
    (@Mixed, 900, geometry::Point(5, 5, 0), geometry::Point(500000, 500000, 0));

-- Length weighted, seven digits, negative Y: mosaic lines of length 10 and 30 (weights 1/4 and 3/4) with volume
-- centres (1234567.891, -2345678.123) on section 1500 and (1234571.891, -2345674.123) on section 1504.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Lines bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Lines, 1500, geometry::STGeomFromText('LINESTRING(0 0, 10 0)', 0),
     geometry::STGeomFromText('LINESTRING(1234567.391 -2345678.123, 1234568.391 -2345678.123)', 0)),
    (@Lines, 1504, geometry::STGeomFromText('LINESTRING(0 0, 0 30)', 0),
     geometry::STGeomFromText('LINESTRING(1234571.891 -2345674.623, 1234571.891 -2345673.623)', 0));

-- Only points: every weight is 0, so the centre is 0, 0, 0 (the documented behaviour).
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Points bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Points, 7, geometry::Point(1, 2, 0), geometry::Point(1000, 2000, 0)),
    (@Points, 9, geometry::Point(3, 4, 0), geometry::Point(3000, 4000, 0));

-- A total below 1: one mosaic line of length 0.5 with volume centre (20.25, 30.75) on section 12. Only a total of 0
-- gives the 0, 0, 0 centre; any total above 0 weighs the locations, so this centre is the line's own.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Small bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Small, 12, geometry::STGeomFromText('LINESTRING(0 0, 0.5 0)', 0),
     geometry::STGeomFromText('LINESTRING(19.75 30.75, 20.75 30.75)', 0));

-- A structure with no locations, and one with locations that is not asked for.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Empty bigint = SCOPE_IDENTITY();
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Other bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Other, 3, geometry::STGeomFromText('POLYGON((0 0, 1 0, 1 1, 0 1, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((10 10, 11 10, 11 11, 10 11, 10 10))', 0));

DECLARE @Expected TABLE (StructureID bigint PRIMARY KEY, X float, Y float, Z float);
INSERT @Expected VALUES
    (@Mixed, 123459.7, 98768.4, 103),
    (@Lines, 1234570.891, -2345675.123, 1503),
    (@Points, 0, 0, 0),
    (@Small, 20.25, 30.75, 12);

-- SelectStructureCenter3D: one row for each asked-for structure with locations; none for the empty structure, an ID
-- no structure has, or the structure that was not asked for.
DECLARE @IDs integer_list;
INSERT @IDs (ID) VALUES (@Mixed), (@Lines), (@Points), (@Small), (@Empty), (@Other + 1000000);
DECLARE @One TABLE (StructureID bigint, X float, Y float, Z float);
INSERT @One EXEC dbo.SelectStructureCenter3D @IDs;

IF (SELECT COUNT(*) FROM @One) <> 4 OR (SELECT COUNT(DISTINCT StructureID) FROM @One) <> 4
   OR EXISTS (SELECT 1 FROM @One WHERE StructureID NOT IN (@Mixed, @Lines, @Points, @Small))
    THROW 50002, N'SelectStructureCenter3D: expected one row for each asked-for structure with locations and no others.', 1;
IF EXISTS (SELECT 1 FROM @Expected E LEFT JOIN @One R ON R.StructureID = E.StructureID
           WHERE R.StructureID IS NULL OR ABS(R.X - E.X) >= @Tol OR ABS(R.Y - E.Y) >= @Tol OR ABS(R.Z - E.Z) >= @Tol)
    THROW 50003, N'SelectStructureCenter3D: wrong centre (expected 123459.7 98768.4 Z 103; 1234570.891 -2345675.123 Z 1503; points 0 0 0; total 0.5: 20.25 30.75 Z 12).', 1;
IF NOT EXISTS (SELECT 1 FROM @One WHERE StructureID = @Points AND X = 0 AND Y = 0 AND Z = 0)
    THROW 50004, N'SelectStructureCenter3D: a structure of points only should give X, Y and Z exactly 0.', 1;

-- An empty list gives no rows.
DECLARE @None integer_list;
DELETE @One;
INSERT @One EXEC dbo.SelectStructureCenter3D @None;
IF EXISTS (SELECT 1 FROM @One)
    THROW 50005, N'SelectStructureCenter3D: an empty list should give no rows.', 1;

-- SelectStructureCenters3D: one row per structure with locations, the same centres, none for the empty structure.
DECLARE @All TABLE (StructureID bigint, X float, Y float, Z float);
INSERT @All EXEC dbo.SelectStructureCenters3D;

IF EXISTS (SELECT StructureID FROM @All GROUP BY StructureID HAVING COUNT(*) > 1)
    THROW 50006, N'SelectStructureCenters3D: a structure has more than one row.', 1;
IF (SELECT COUNT(*) FROM @All) <> (SELECT COUNT(DISTINCT ParentID) FROM dbo.Location)
   OR EXISTS (SELECT 1 FROM @All WHERE StructureID = @Empty)
    THROW 50007, N'SelectStructureCenters3D: expected one row per structure with locations and none for an empty structure.', 1;
IF EXISTS (SELECT 1 FROM @Expected E LEFT JOIN @All R ON R.StructureID = E.StructureID
           WHERE R.StructureID IS NULL OR ABS(R.X - E.X) >= @Tol OR ABS(R.Y - E.Y) >= @Tol OR ABS(R.Z - E.Z) >= @Tol)
    THROW 50008, N'SelectStructureCenters3D: wrong centre (expected the same centres as SelectStructureCenter3D).', 1;
IF NOT EXISTS (SELECT 1 FROM @All WHERE StructureID = @Other AND ABS(X - 10.5) < @Tol AND ABS(Y - 10.5) < @Tol AND ABS(Z - 3) < @Tol)
    THROW 50009, N'SelectStructureCenters3D: wrong centre for a one-location structure (expected 10.5 10.5 Z 3).', 1;

ROLLBACK;
PRINT N'SelectStructureCenter3D tests passed.';
