-- Tests for dbo.ufnLineFromThreePoints (DBVersion 102): the line through three points keeps every coordinate exactly,
-- in 2D and, when the first two points have Z, in 3D. It only reads: no row or object is added.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnLineFromThreePoints.tests.sql'
--
-- Passes only if it prints "ufnLineFromThreePoints tests passed.". An assertion failure raises an error (sqlcmd -b
-- exits non-zero). Before DBVersion 102 the volume-magnitude cases fail: each coordinate was written with
-- STR(x, 10, 8), ten characters in all, so 120003.3333 became 120003.333 and -120003.3333 became -120003.33. The check
-- for the function sits in its own batch (GO) so a database without it is refused by that check, not by a compile
-- error in the batch that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.ufnLineFromThreePoints', N'FN') IS NULL
    THROW 50000, N'dbo.ufnLineFromThreePoints is missing: the database needs CreateUpdateDatabase.sql.', 1;
GO

-- Every comparison is exact (=): the function must hand the coordinates through unchanged.
DECLARE @r geometry;
DECLARE @X1 float = 120003.3333, @Y1 float = -120003.3333, @Z1 float = 1234.56789012,
        @X2 float = 1234567.891, @Y2 float = 98765.4321, @Z2 float = -0.123456789012345,
        @X3 float = -98765.4321, @Y3 float = 456789.0123, @Z3 float = 2345.6789;

-- 2D at volume magnitudes, in the order given.
SET @r = dbo.ufnLineFromThreePoints(geometry::Point(@X1, @Y1, 0), geometry::Point(@X2, @Y2, 0), geometry::Point(@X3, @Y3, 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR @r.STNumPoints() <> 3 OR @r.STSrid <> 0 OR @r.HasZ <> 0
   OR @r.STPointN(1).STX <> @X1 OR @r.STPointN(1).STY <> @Y1
   OR @r.STPointN(2).STX <> @X2 OR @r.STPointN(2).STY <> @Y2
   OR @r.STPointN(3).STX <> @X3 OR @r.STPointN(3).STY <> @Y3
    THROW 50001, N'2D: expected LINESTRING (120003.3333 -120003.3333, 1234567.891 98765.4321, -98765.4321 456789.0123), SRID 0, no Z.', 1;

-- 3D when the first two points have Z.
DECLARE @P1 geometry = geometry::STGeomFromText('POINT (120003.3333 -120003.3333 1234.56789012)', 0),
        @P2 geometry = geometry::STGeomFromText('POINT (1234567.891 98765.4321 -0.123456789012345)', 0),
        @P3 geometry = geometry::STGeomFromText('POINT (-98765.4321 456789.0123 2345.6789)', 0);
SET @r = dbo.ufnLineFromThreePoints(@P1, @P2, @P3);
IF @r IS NULL OR @r.STNumPoints() <> 3 OR @r.STSrid <> 0 OR @r.HasZ <> 1
   OR @r.STPointN(1).STX <> @X1 OR @r.STPointN(1).STY <> @Y1 OR @r.STPointN(1).Z <> @Z1
   OR @r.STPointN(2).STX <> @X2 OR @r.STPointN(2).STY <> @Y2 OR @r.STPointN(2).Z <> @Z2
   OR @r.STPointN(3).STX <> @X3 OR @r.STPointN(3).STY <> @Y3 OR @r.STPointN(3).Z <> @Z3
    THROW 50002, N'3D: expected all three points, with Z 1234.56789012, -0.123456789012345 and 2345.6789, unchanged.', 1;

-- The first or second point lacks Z: the line is 2D, whatever the third has.
SET @r = dbo.ufnLineFromThreePoints(@P1, geometry::Point(@X2, @Y2, 0), @P3);
IF @r IS NULL OR @r.HasZ <> 0 OR @r.STPointN(1).STX <> @X1 OR @r.STPointN(2).STY <> @Y2 OR @r.STPointN(3).STX <> @X3
    THROW 50003, N'Second point without Z: expected a 2D line through the three points.', 1;
SET @r = dbo.ufnLineFromThreePoints(geometry::Point(@X1, @Y1, 0), @P2, @P3);
IF @r IS NULL OR @r.HasZ <> 0 OR @r.STPointN(1).STY <> @Y1 OR @r.STPointN(2).STX <> @X2 OR @r.STPointN(3).STY <> @Y3
    THROW 50004, N'First point without Z: expected a 2D line through the three points.', 1;

-- The first two have Z and the third does not: no line (the 3D text has no Z for it).
IF dbo.ufnLineFromThreePoints(@P1, @P2, geometry::Point(@X3, @Y3, 0)) IS NOT NULL
    THROW 50005, N'Third point without Z after two with Z: expected NULL.', 1;

-- Small values and zero.
SET @r = dbo.ufnLineFromThreePoints(geometry::Point(0, 0.000000001, 0), geometry::Point(0.123456789012345, -7.5e-12, 0),
                                    geometry::Point(-3.25e-7, 1, 0));
IF @r IS NULL OR @r.STPointN(1).STX <> 0 OR @r.STPointN(1).STY <> 0.000000001e0
   OR @r.STPointN(2).STX <> 0.123456789012345e0 OR @r.STPointN(2).STY <> -7.5e-12
   OR @r.STPointN(3).STX <> -3.25e-7 OR @r.STPointN(3).STY <> 1
    THROW 50006, N'Small values: expected (0, 1e-9), (0.123456789012345, -7.5e-12) and (-3.25e-7, 1) unchanged.', 1;

IF dbo.ufnLineFromThreePoints(NULL, @P2, @P3) IS NOT NULL OR dbo.ufnLineFromThreePoints(@P1, NULL, @P3) IS NOT NULL
   OR dbo.ufnLineFromThreePoints(@P1, @P2, NULL) IS NOT NULL
    THROW 50007, N'A NULL point should give NULL.', 1;

-- Generated points: either sign, magnitudes 1e-3 to 1e7, 2D and 3D.
DECLARE @i int = 0, @a float, @b float, @c float, @d float, @e float, @f float, @g float, @h float, @k float,
        @msg nvarchar(600);
WHILE @i < 500
BEGIN
    SELECT @a = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @b = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @c = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @d = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @g = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @h = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @e = RAND(CHECKSUM(NEWID())) * 10000,
           @f = RAND(CHECKSUM(NEWID())) * 10000,
           @k = RAND(CHECKSUM(NEWID())) * 10000;
    SET @msg = CONCAT(N'Generated points (', CONVERT(varchar(30), @a, 3), N' ', CONVERT(varchar(30), @b, 3), N' ',
                      CONVERT(varchar(30), @e, 3), N'), (', CONVERT(varchar(30), @c, 3), N' ', CONVERT(varchar(30), @d, 3),
                      N' ', CONVERT(varchar(30), @f, 3), N'), (', CONVERT(varchar(30), @g, 3), N' ',
                      CONVERT(varchar(30), @h, 3), N' ', CONVERT(varchar(30), @k, 3), N'): a coordinate changed.');

    SET @r = dbo.ufnLineFromThreePoints(geometry::Point(@a, @b, 0), geometry::Point(@c, @d, 0), geometry::Point(@g, @h, 0));
    IF @r IS NULL OR @r.STPointN(1).STX <> @a OR @r.STPointN(1).STY <> @b
       OR @r.STPointN(2).STX <> @c OR @r.STPointN(2).STY <> @d
       OR @r.STPointN(3).STX <> @g OR @r.STPointN(3).STY <> @h
        THROW 50008, @msg, 1;

    SET @r = dbo.ufnLineFromThreePoints(
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @a, 3), ' ', CONVERT(varchar(30), @b, 3), ' ', CONVERT(varchar(30), @e, 3), ')'), 0),
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @c, 3), ' ', CONVERT(varchar(30), @d, 3), ' ', CONVERT(varchar(30), @f, 3), ')'), 0),
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @g, 3), ' ', CONVERT(varchar(30), @h, 3), ' ', CONVERT(varchar(30), @k, 3), ')'), 0));
    IF @r IS NULL OR @r.STPointN(1).STX <> @a OR @r.STPointN(1).STY <> @b OR @r.STPointN(1).Z <> @e
       OR @r.STPointN(2).STX <> @c OR @r.STPointN(2).STY <> @d OR @r.STPointN(2).Z <> @f
       OR @r.STPointN(3).STX <> @g OR @r.STPointN(3).STY <> @h OR @r.STPointN(3).Z <> @k
        THROW 50009, @msg, 1;

    SET @i += 1;
END

-- The caller: two overlapping circles at volume magnitudes. ufnIntersectingCurveForCircles runs from one boundary
-- crossing through the weighted midpoint to the other, and those points must come back as computed.
DECLARE @S geometry = geometry::Point(120000.3333, 40000.7777, 0).STBuffer(10),
        @T geometry = geometry::Point(120012.4444, 40003.1111, 0).STBuffer(10);
DECLARE @Crossings geometry = @S.STBoundary().STIntersection(@T.STBoundary());
DECLARE @Midpoint geometry = dbo.ufnWeightedMidpointBetweenCircles(@S, @T);
SET @r = dbo.ufnIntersectingCurveForCircles(@S, @T, NULL);
IF @Crossings.STNumGeometries() <> 2 OR @r IS NULL OR @r.STNumPoints() <> 3
   OR @r.STPointN(1).STX <> @Crossings.STGeometryN(1).STX OR @r.STPointN(1).STY <> @Crossings.STGeometryN(1).STY
   OR @r.STPointN(2).STX <> @Midpoint.STX OR @r.STPointN(2).STY <> @Midpoint.STY
   OR @r.STPointN(3).STX <> @Crossings.STGeometryN(2).STX OR @r.STPointN(3).STY <> @Crossings.STGeometryN(2).STY
    THROW 50010, N'ufnIntersectingCurveForCircles: expected crossing, weighted midpoint, crossing, unchanged.', 1;

PRINT N'ufnLineFromThreePoints tests passed.';
