-- Tests for dbo.ufnShapeDistance3D (DBVersion 96): the 3D distance between the nearest points of two shapes on two
-- sections. It only reads: no row or object is added. Expected values use the database's own XYScale() and ZScale().
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnShapeDistance3D.tests.sql'
--
-- Passes only if it prints "ufnShapeDistance3D tests passed.". An assertion failure raises an error (sqlcmd -b
-- exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 96 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the function. The check for the
-- function sits in its own batch (GO) so a database without it is refused by that check, not by a compile error
-- in the batch that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.ufnShapeDistance3D', N'FN') IS NULL
    THROW 50000, N'dbo.ufnShapeDistance3D is missing: the database needs DBVersion 96 of CreateUpdateDatabase.sql.', 1;
GO

-- Relative tolerance: the function is a handful of double operations, so it matches the same formula computed here
-- to a few ULP (about 1e-15 relative). 1e-12 leaves room for that without hiding a wrong term.
DECLARE @Rel float = 1e-12;
DECLARE @XY float = dbo.XYScale(), @Z float = dbo.ZScale();
DECLARE @d float, @e float;

-- 10 x 10 squares: B's left edge is 10 right of A's right edge (the centroids are 20 apart). Inside lies within A.
DECLARE @A geometry = geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0);
DECLARE @B geometry = geometry::STGeomFromText('POLYGON((20 0, 30 0, 30 10, 20 10, 20 0))', 0);
DECLARE @Inside geometry = geometry::STGeomFromText('POLYGON((2 2, 4 2, 4 4, 2 4, 2 2))', 0);

SET @d = dbo.ufnShapeDistance3D(@A, 7, @B, 7);
SET @e = 10 * @XY;
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50001, N'Same section: expected the nearest-edge distance (10, not the centroid distance) times XYScale().', 1;

SET @d = dbo.ufnShapeDistance3D(@Inside, 7, @A, 10);
SET @e = 3 * @Z;
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50002, N'Overlapping shapes three sections apart: expected 3 times ZScale().', 1;

SET @e = SQRT(POWER(3 * @Z, 2) + POWER(10 * @XY, 2));
SET @d = dbo.ufnShapeDistance3D(@A, 7, @B, 10);
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50003, N'Apart in XY and Z: expected the XY and Z distances combined by Pythagoras.', 1;

SET @d = dbo.ufnShapeDistance3D(@A, 10, @B, 7);
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50004, N'The distance changed when the two section numbers were swapped.', 1;

SET @d = dbo.ufnShapeDistance3D(@B, 7, @A, 10);
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50005, N'The distance changed when the two shapes were swapped.', 1;

-- A point, as callers pass for a structure centre: 5 right of A's right edge.
SET @d = dbo.ufnShapeDistance3D(geometry::Point(15, 5, 0), 7, @A, 7);
SET @e = 5 * @XY;
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50006, N'Point to polygon on one section: expected 5 times XYScale().', 1;

-- Real magnitudes: six-digit volume coordinates and four-digit sections. The nearest points are two corners,
-- (120010, 40010) and (121000, 40410): 990 apart in X and 400 in Y.
DECLARE @FarA geometry = geometry::STGeomFromText(
    'POLYGON((120000 40000, 120010 40000, 120010 40010, 120000 40010, 120000 40000))', 0);
DECLARE @FarB geometry = geometry::STGeomFromText(
    'POLYGON((121000 40410, 121100 40410, 121100 40500, 121000 40500, 121000 40410))', 0);
SET @d = dbo.ufnShapeDistance3D(@FarA, 1500, @FarB, 1512);
SET @e = SQRT(POWER(12 * @Z, 2) + POWER(SQRT(990e0 * 990e0 + 400e0 * 400e0) * @XY, 2));
IF @d IS NULL OR ABS(@d - @e) > @Rel * @e
    THROW 50007, N'Six-digit coordinates, sections 1500 and 1512: wrong corner-to-corner 3D distance.', 1;

IF dbo.ufnShapeDistance3D(NULL, 7, @A, 7) IS NOT NULL OR dbo.ufnShapeDistance3D(@A, 7, NULL, 7) IS NOT NULL
   OR dbo.ufnShapeDistance3D(@A, NULL, @B, 7) IS NOT NULL OR dbo.ufnShapeDistance3D(@A, 7, @B, NULL) IS NOT NULL
    THROW 50008, N'A NULL shape or section number should give NULL.', 1;

PRINT N'ufnShapeDistance3D tests passed.';
