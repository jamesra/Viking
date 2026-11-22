-- Tests for dbo.ufnLineFromPoints (DBVersion 98): the line from one point to another keeps both points' coordinates
-- exactly, in 2D and, when both points have Z, in 3D. It only reads: no row or object is added.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnLineFromPoints.tests.sql'
--
-- Passes only if it prints "ufnLineFromPoints tests passed.". An assertion failure raises an error (sqlcmd -b exits
-- non-zero). Before DBVersion 98 the volume-magnitude cases fail: each coordinate was written with STR(x, 10, 8), ten
-- characters in all, so 120003.3333 became 120003.333 and -120003.3333 became -120003.33. The check for the function
-- sits in its own batch (GO) so a database without it is refused by that check, not by a compile error in the batch
-- that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.ufnLineFromPoints', N'FN') IS NULL
    THROW 50000, N'dbo.ufnLineFromPoints is missing: the database needs CreateUpdateDatabase.sql.', 1;
GO

-- Every comparison is exact (=): the function must hand the coordinates through unchanged.
DECLARE @r geometry;
DECLARE @X1 float = 120003.3333, @Y1 float = -120003.3333, @Z1 float = 1234.56789012,
        @X2 float = 1234567.891, @Y2 float = 98765.4321, @Z2 float = -0.123456789012345;

-- 2D at volume magnitudes.
SET @r = dbo.ufnLineFromPoints(geometry::Point(@X1, @Y1, 0), geometry::Point(@X2, @Y2, 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR @r.STNumPoints() <> 2 OR @r.STSrid <> 0 OR @r.HasZ <> 0
   OR @r.STStartPoint().STX <> @X1 OR @r.STStartPoint().STY <> @Y1
   OR @r.STEndPoint().STX <> @X2 OR @r.STEndPoint().STY <> @Y2
    THROW 50001, N'2D: expected LINESTRING (120003.3333 -120003.3333, 1234567.891 98765.4321), SRID 0, no Z.', 1;

-- 3D when both points have Z.
DECLARE @P1 geometry = geometry::STGeomFromText('POINT (120003.3333 -120003.3333 1234.56789012)', 0),
        @P2 geometry = geometry::STGeomFromText('POINT (1234567.891 98765.4321 -0.123456789012345)', 0);
SET @r = dbo.ufnLineFromPoints(@P1, @P2);
IF @r IS NULL OR @r.STNumPoints() <> 2 OR @r.STSrid <> 0 OR @r.HasZ <> 1
   OR @r.STStartPoint().STX <> @X1 OR @r.STStartPoint().STY <> @Y1 OR @r.STStartPoint().Z <> @Z1
   OR @r.STEndPoint().STX <> @X2 OR @r.STEndPoint().STY <> @Y2 OR @r.STEndPoint().Z <> @Z2
    THROW 50002, N'3D: expected both points, with Z 1234.56789012 and -0.123456789012345, unchanged.', 1;

-- Only one point has Z: the line is 2D.
SET @r = dbo.ufnLineFromPoints(@P1, geometry::Point(@X2, @Y2, 0));
IF @r IS NULL OR @r.HasZ <> 0 OR @r.STStartPoint().STX <> @X1 OR @r.STEndPoint().STY <> @Y2
    THROW 50003, N'One point without Z: expected a 2D line between the two points.', 1;
SET @r = dbo.ufnLineFromPoints(geometry::Point(@X1, @Y1, 0), @P2);
IF @r IS NULL OR @r.HasZ <> 0 OR @r.STStartPoint().STY <> @Y1 OR @r.STEndPoint().STX <> @X2
    THROW 50004, N'One point without Z: expected a 2D line between the two points.', 1;

-- Small values and zero.
SET @r = dbo.ufnLineFromPoints(geometry::Point(0, 0.000000001, 0), geometry::Point(0.123456789012345, -7.5e-12, 0));
IF @r IS NULL OR @r.STStartPoint().STX <> 0 OR @r.STStartPoint().STY <> 0.000000001e0
   OR @r.STEndPoint().STX <> 0.123456789012345e0 OR @r.STEndPoint().STY <> -7.5e-12
    THROW 50005, N'Small values: expected (0, 1e-9) and (0.123456789012345, -7.5e-12) unchanged.', 1;

IF dbo.ufnLineFromPoints(NULL, @P2) IS NOT NULL OR dbo.ufnLineFromPoints(@P1, NULL) IS NOT NULL
    THROW 50006, N'A NULL point should give NULL.', 1;

-- Generated points: either sign, magnitudes 1e-3 to 1e7, 2D and 3D.
DECLARE @i int = 0, @a float, @b float, @c float, @d float, @e float, @f float, @msg nvarchar(400);
WHILE @i < 500
BEGIN
    SELECT @a = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @b = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @c = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @d = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @e = RAND(CHECKSUM(NEWID())) * 10000,
           @f = RAND(CHECKSUM(NEWID())) * 10000;
    SET @msg = CONCAT(N'Generated points (', CONVERT(varchar(30), @a, 3), N' ', CONVERT(varchar(30), @b, 3), N' ',
                      CONVERT(varchar(30), @e, 3), N'), (', CONVERT(varchar(30), @c, 3), N' ', CONVERT(varchar(30), @d, 3),
                      N' ', CONVERT(varchar(30), @f, 3), N'): a coordinate changed.');

    SET @r = dbo.ufnLineFromPoints(geometry::Point(@a, @b, 0), geometry::Point(@c, @d, 0));
    IF @r IS NULL OR @r.STStartPoint().STX <> @a OR @r.STStartPoint().STY <> @b
       OR @r.STEndPoint().STX <> @c OR @r.STEndPoint().STY <> @d
        THROW 50007, @msg, 1;

    SET @r = dbo.ufnLineFromPoints(
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @a, 3), ' ', CONVERT(varchar(30), @b, 3), ' ', CONVERT(varchar(30), @e, 3), ')'), 0),
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @c, 3), ' ', CONVERT(varchar(30), @d, 3), ' ', CONVERT(varchar(30), @f, 3), ')'), 0));
    IF @r IS NULL OR @r.STStartPoint().STX <> @a OR @r.STStartPoint().STY <> @b OR @r.STStartPoint().Z <> @e
       OR @r.STEndPoint().STX <> @c OR @r.STEndPoint().STY <> @d OR @r.STEndPoint().Z <> @f
        THROW 50008, @msg, 1;

    SET @i += 1;
END

-- A caller: two overlapping circles at volume magnitudes. ufnLineFromLinkedShapes joins the two points where their
-- boundaries cross, and those points must come back as STIntersection gave them.
DECLARE @S geometry = geometry::Point(120000.3333, 40000.7777, 0).STBuffer(10),
        @T geometry = geometry::Point(120012.4444, 40003.1111, 0).STBuffer(10);
DECLARE @Crossings geometry = @S.STBoundary().STIntersection(@T.STBoundary());
SET @r = dbo.ufnLineFromLinkedShapes(@S, @T);
IF @Crossings.STNumGeometries() <> 2 OR @r IS NULL
   OR @r.STStartPoint().STX <> @Crossings.STGeometryN(1).STX OR @r.STStartPoint().STY <> @Crossings.STGeometryN(1).STY
   OR @r.STEndPoint().STX <> @Crossings.STGeometryN(2).STX OR @r.STEndPoint().STY <> @Crossings.STGeometryN(2).STY
    THROW 50009, N'ufnLineFromLinkedShapes: expected the line between the two boundary crossings, unchanged.', 1;

PRINT N'ufnLineFromPoints tests passed.';
