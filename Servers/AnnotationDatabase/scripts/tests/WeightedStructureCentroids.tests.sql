-- Tests for dbo.ufnWeightedStructureCentroidXY and dbo.WeightedStructureCenters3D (DBVersion 97): the volume-space
-- centroid of a structure's locations, weighted by mosaic area (polygons) or length (lines). Throwaway test database
-- only (AnnotationTest in the annotation-sql container); every row it adds is rolled back at the end, but the
-- StructureType, Structure and Location identity seeds stay advanced, which is why it refuses any other database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/WeightedStructureCentroids.tests.sql'
--
-- Passes only if it prints "WeightedStructureCentroids tests passed.". An assertion failure raises an error (sqlcmd -b
-- exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 97 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the functions. Before DBVersion 97 the
-- six-digit cases fail: the centroid was rounded to six significant digits. The check for the functions sits in its
-- own batch (GO) so a database without them is refused by that check, not by a compile error in the batch that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'WeightedStructureCentroids.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF OBJECT_ID(N'dbo.ufnWeightedStructureCentroidXY', N'FN') IS NULL OR OBJECT_ID(N'dbo.WeightedStructureCenters3D', N'TF') IS NULL
    THROW 50000, N'The weighted centroid functions are missing: the database needs DBVersion 97 of CreateUpdateDatabase.sql.', 1;
GO

-- Absolute tolerance in volume pixels. The centroid is a few double operations on coordinates below 1e7, so it is
-- exact to about 1e-9; the six-digit rounding this guards against was off by 0.02 to 3.
DECLARE @Tol float = 1e-6;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'WeightedStructureCentroids test');
DECLARE @Type bigint = SCOPE_IDENTITY();

-- Mixed: polygons of mosaic area 100 and 300, a line of mosaic length 100 and a point, so the weights are
-- 0.2, 0.6, 0.2 and 0. Volume centres (123456.7, 98765.4), (123460.7, 98769.4) and the line's envelope centre
-- (123451.1, 98760.2); the point at (500000, 500000) must not count. Sections 100, 104, 102 and 900.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Mixed bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Mixed, 100, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123456.2 98764.9, 123457.2 98764.9, 123457.2 98765.9, 123456.2 98765.9, 123456.2 98764.9))', 0)),
    (@Mixed, 104, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 30, 0 30, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((123460.2 98768.9, 123461.2 98768.9, 123461.2 98769.9, 123460.2 98769.9, 123460.2 98768.9))', 0)),
    (@Mixed, 102, geometry::STGeomFromText('LINESTRING(0 0, 100 0)', 0),
     geometry::STGeomFromText('LINESTRING(123450.1 98759.2, 123452.1 98761.2)', 0)),
    (@Mixed, 900, geometry::Point(5, 5, 0), geometry::Point(500000, 500000, 0));

-- Seven digits, negative Y: one polygon centred on (1234567.891, -2345678.123), section 1500. Text of six significant
-- digits would also switch to scientific notation here.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Far bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Far, 1500, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
     geometry::STGeomFromText('POLYGON((1234567.391 -2345678.623, 1234568.391 -2345678.623, 1234568.391 -2345677.623, 1234567.391 -2345677.623, 1234567.391 -2345678.623))', 0));

-- Only points: every weight is 0.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Points bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Points, 7, geometry::Point(1, 2, 0), geometry::Point(1000, 2000, 0)),
    (@Points, 9, geometry::Point(3, 4, 0), geometry::Point(3000, 4000, 0));

-- No locations.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Empty bigint = SCOPE_IDENTITY();

DECLARE @p geometry;

SET @p = dbo.ufnWeightedStructureCentroidXY(@Mixed);
IF @p IS NULL OR @p.STSrid <> 0 OR ABS(@p.STX - 123457.98) > @Tol OR ABS(@p.STY - 98766.76) > @Tol
    THROW 50001, N'ufnWeightedStructureCentroidXY: wrong weighted centroid at six-digit coordinates (expected 123457.98 98766.76, SRID 0).', 1;

SET @p = dbo.ufnWeightedStructureCentroidXY(@Far);
IF @p IS NULL OR ABS(@p.STX - 1234567.891) > @Tol OR ABS(@p.STY + 2345678.123) > @Tol
    THROW 50002, N'ufnWeightedStructureCentroidXY: wrong centroid at seven-digit coordinates (expected 1234567.891 -2345678.123).', 1;

SET @p = dbo.ufnWeightedStructureCentroidXY(@Points);
IF @p IS NULL OR @p.STX <> 0 OR @p.STY <> 0
    THROW 50003, N'ufnWeightedStructureCentroidXY: a structure of points only should give POINT(0 0).', 1;

IF dbo.ufnWeightedStructureCentroidXY(@Empty) IS NOT NULL
    THROW 50004, N'ufnWeightedStructureCentroidXY: a structure without locations should give NULL.', 1;

DECLARE @IDs mem_integer_list;
DECLARE @Centers TABLE (ID bigint, XY geometry, Z float);

INSERT @Centers SELECT ID, XY, Z FROM dbo.WeightedStructureCenters3D(@IDs);
IF EXISTS (SELECT 1 FROM @Centers)
    THROW 50005, N'WeightedStructureCenters3D: an empty ID list should give no rows.', 1;

INSERT @IDs (ID) VALUES (@Mixed), (@Far), (@Points), (@Empty);
INSERT @Centers SELECT ID, XY, Z FROM dbo.WeightedStructureCenters3D(@IDs);

IF (SELECT COUNT(*) FROM @Centers) <> 3 OR EXISTS (SELECT 1 FROM @Centers WHERE ID = @Empty)
    THROW 50006, N'WeightedStructureCenters3D: expected one row per structure that has locations.', 1;
IF NOT EXISTS (SELECT 1 FROM @Centers WHERE ID = @Mixed AND XY.STSrid = 0
               AND ABS(XY.STX - 123457.98) < @Tol AND ABS(XY.STY - 98766.76) < @Tol AND ABS(Z - 102.8) < @Tol)
    THROW 50007, N'WeightedStructureCenters3D: wrong weighted centre at six-digit coordinates (expected 123457.98 98766.76, Z 102.8).', 1;
IF NOT EXISTS (SELECT 1 FROM @Centers WHERE ID = @Far
               AND ABS(XY.STX - 1234567.891) < @Tol AND ABS(XY.STY + 2345678.123) < @Tol AND ABS(Z - 1500) < @Tol)
    THROW 50008, N'WeightedStructureCenters3D: wrong centre at seven-digit coordinates (expected 1234567.891 -2345678.123, Z 1500).', 1;
IF NOT EXISTS (SELECT 1 FROM @Centers WHERE ID = @Points AND XY.STX = 0 AND XY.STY = 0 AND Z = 0)
    THROW 50009, N'WeightedStructureCenters3D: a structure of points only should give POINT(0 0), Z 0.', 1;

-- The two functions agree on every structure.
IF EXISTS (SELECT 1 FROM @Centers C WHERE ISNULL(C.XY.STDistance(dbo.ufnWeightedStructureCentroidXY(C.ID)), 1) > @Tol)
    THROW 50010, N'WeightedStructureCenters3D and ufnWeightedStructureCentroidXY disagree.', 1;

ROLLBACK;
PRINT N'WeightedStructureCentroids tests passed.';
