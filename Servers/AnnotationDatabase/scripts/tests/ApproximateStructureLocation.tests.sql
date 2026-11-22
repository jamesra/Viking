-- Tests for dbo.ApproximateStructureLocation (DBVersion 101): for one structure, the volume-space X, Y and the Z of its
-- locations weighted by Radius squared, and the mean Radius. Throwaway test database only (AnnotationTest in the
-- annotation-sql container); every row it adds is rolled back at the end, but the StructureType, Structure and Location
-- identity seeds stay advanced, which is why it refuses any other database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ApproximateStructureLocation.tests.sql'
--
-- Passes only if it prints "ApproximateStructureLocation tests passed.". An assertion failure raises an error (sqlcmd
-- -b exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 101 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the procedure. The body from DBVersion 4
-- failed the points-only case: it divided by a zero sum. The version check sits in its own batch (GO) so an older
-- database is refused by that check, not by a later assertion.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'ApproximateStructureLocation.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF OBJECT_ID(N'dbo.ApproximateStructureLocation', N'P') IS NULL
   OR NOT EXISTS (SELECT 1 FROM dbo.DBVersion WHERE DBVersionID = 101)
    THROW 50000, N'dbo.ApproximateStructureLocation needs DBVersion 101 of CreateUpdateDatabase.sql.', 1;
GO

-- The result shape the EF model reads (ApproximateStructureLocationResult: double? X, Y, Z, Radius).
IF EXISTS (
    SELECT 1
    FROM (VALUES (1, N'X', N'float'), (2, N'Y', N'float'), (3, N'Z', N'float'), (4, N'Radius', N'float'))
         AS Expected(Ordinal, Name, TypeName)
    FULL JOIN sys.dm_exec_describe_first_result_set_for_object(OBJECT_ID(N'dbo.ApproximateStructureLocation'), 0) AS Actual
         ON Actual.column_ordinal = Expected.Ordinal AND Actual.name = Expected.Name AND Actual.system_type_name = Expected.TypeName
    WHERE Expected.Ordinal IS NULL OR Actual.column_ordinal IS NULL)
    THROW 50001, N'ApproximateStructureLocation: the result columns are not X, Y, Z, Radius float.', 1;

-- Absolute tolerance in volume pixels and sections. Each value is a few double operations on numbers below 1e7, so it
-- is exact to about 1e-9.
DECLARE @Tol float = 1e-6;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'ApproximateStructureLocation test');
DECLARE @Type bigint = SCOPE_IDENTITY();

-- Weighted: polygons of mosaic area 100 and 300 (Radius squared is area / pi, so the weights are 1/4 and 3/4) with
-- volume centres (123456.7, 98765.4) on section 100 and (123460.7, 98769.4) on section 104, and a point at
-- (500000, 500000) on section 900, which weighs 0 but still counts in the mean Radius.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Mixed bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Mixed, 100, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123456.2 98764.9, 123457.2 98764.9, 123457.2 98765.9, 123456.2 98765.9, 123456.2 98764.9))', 0)),
    (@Mixed, 104, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 30, 0 30, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123460.2 98768.9, 123461.2 98768.9, 123461.2 98769.9, 123460.2 98769.9, 123460.2 98768.9))', 0)),
    (@Mixed, 900, geometry::Point(5, 5, 0), geometry::Point(500000, 500000, 0));

-- Seven digits, negative Y: one polygon centred on (1234567.891, -2345678.123), section 1500.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Far bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Far, 1500, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((1234567.391 -2345678.623, 1234568.391 -2345678.623, 1234568.391 -2345677.623, 1234567.391 -2345677.623, 1234567.391 -2345678.623))', 0));

-- Centre exactly 0: two polygons of equal weight on section 0, with volume centres (101, 201) and (-101, -201). The
-- three weighted sums are exactly 0 while the weight total is not, so the centre is 0, not NULL: only a zero weight
-- total makes it undefined. (One polygon drawn around the origin does not do this: its centroid comes out near 1e-15.)
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Origin bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Origin, 0, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((100 200, 102 200, 102 202, 100 202, 100 200))', 0)),
    (@Origin, 0, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((-102 -202, -100 -202, -100 -200, -102 -200, -102 -202))', 0));

-- Only points: every weight is 0, so the weighted centre is undefined.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Points bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Points, 7, geometry::Point(1, 2, 0), geometry::Point(1000, 2000, 0)),
    (@Points, 9, geometry::Point(3, 4, 0), geometry::Point(3000, 4000, 0));

-- No locations.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Empty bigint = SCOPE_IDENTITY();

DECLARE @Result TABLE (X float, Y float, Z float, Radius float);

INSERT @Result EXEC dbo.ApproximateStructureLocation @Mixed;
IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result
               WHERE ABS(X - 123459.7) < @Tol AND ABS(Y - 98768.4) < @Tol AND ABS(Z - 103) < @Tol
               AND ABS(Radius - (SQRT(100 / PI()) + SQRT(300 / PI())) / 3) < @Tol)
    THROW 50002, N'ApproximateStructureLocation: wrong weighted centre (expected one row 123459.7 98768.4, Z 103, mean Radius over all three locations).', 1;

DELETE @Result;
INSERT @Result EXEC dbo.ApproximateStructureLocation @Far;
IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result
               WHERE ABS(X - 1234567.891) < @Tol AND ABS(Y + 2345678.123) < @Tol AND ABS(Z - 1500) < @Tol
               AND ABS(Radius - SQRT(100 / PI())) < @Tol)
    THROW 50003, N'ApproximateStructureLocation: wrong centre at seven-digit coordinates (expected one row 1234567.891 -2345678.123, Z 1500).', 1;

DELETE @Result;
INSERT @Result EXEC dbo.ApproximateStructureLocation @Origin;
IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result
               WHERE ABS(X) < @Tol AND ABS(Y) < @Tol AND ABS(Z) < @Tol AND ABS(Radius - SQRT(100 / PI())) < @Tol)
    THROW 50006, N'ApproximateStructureLocation: a structure whose weighted sums are 0 (centred on the volume origin, section 0) should give one row 0 0, Z 0, not NULLs.', 1;

DELETE @Result;
INSERT @Result EXEC dbo.ApproximateStructureLocation @Points;
IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result WHERE X IS NULL AND Y IS NULL AND Z IS NULL AND Radius = 0)
    THROW 50004, N'ApproximateStructureLocation: a structure of points only should give one row of NULL X, Y and Z and Radius 0.', 1;

DELETE @Result;
INSERT @Result EXEC dbo.ApproximateStructureLocation @Empty;
IF (SELECT COUNT(*) FROM @Result) <> 1 OR NOT EXISTS (SELECT 1 FROM @Result WHERE X IS NULL AND Y IS NULL AND Z IS NULL AND Radius IS NULL)
    THROW 50005, N'ApproximateStructureLocation: a structure without locations should give one row of NULLs.', 1;

ROLLBACK;
PRINT N'ApproximateStructureLocation tests passed.';
