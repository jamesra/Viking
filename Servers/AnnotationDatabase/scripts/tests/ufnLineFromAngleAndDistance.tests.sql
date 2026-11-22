-- Tests for dbo.ufnLineFromAngleAndDistance (DBVersion 102): the line of a given length centred on a point at a given
-- angle keeps its computed end points exactly, in 2D and, when the centre has Z, in 3D. It only reads: no row or object
-- is added.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnLineFromAngleAndDistance.tests.sql'
--
-- Passes only if it prints "ufnLineFromAngleAndDistance tests passed.". An assertion failure raises an error (sqlcmd
-- -b exits non-zero). Before DBVersion 102 the volume-magnitude cases fail: each coordinate was written with
-- STR(x, 10, 8), ten characters in all, so an end point near (120003.3333, -120003.3333) lost its second and third
-- decimals. The check for the function sits in its own batch (GO) so a database without it is refused by that check,
-- not by a compile error in the batch that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.ufnLineFromAngleAndDistance', N'FN') IS NULL
    THROW 50000, N'dbo.ufnLineFromAngleAndDistance is missing: the database needs CreateUpdateDatabase.sql.', 1;
GO

-- The expected end points use the function's own arithmetic, so every comparison of a coordinate is exact (=).
DECLARE @r geometry, @Angle float = 0.7, @Distance float = 25.5, @Radius float;
DECLARE @X float = 120003.3333, @Y float = -120003.3333, @Z float = 1234.56789012;
SET @Radius = @Distance / 2.0;
DECLARE @P1X float = (COS(@Angle - PI()) * @Radius) + @X, @P1Y float = (SIN(@Angle - PI()) * @Radius) + @Y,
        @P2X float = (COS(@Angle) * @Radius) + @X, @P2Y float = (SIN(@Angle) * @Radius) + @Y;

-- 2D at volume magnitudes.
SET @r = dbo.ufnLineFromAngleAndDistance(@Angle, @Distance, geometry::Point(@X, @Y, 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR @r.STNumPoints() <> 2 OR @r.STSrid <> 0 OR @r.HasZ <> 0
   OR @r.STStartPoint().STX <> @P1X OR @r.STStartPoint().STY <> @P1Y
   OR @r.STEndPoint().STX <> @P2X OR @r.STEndPoint().STY <> @P2Y
    THROW 50001, N'2D: expected the end points of a 25.5 long line at 0.7 radians centred on (120003.3333, -120003.3333), unchanged.', 1;

-- The same line read as geometry, not as arithmetic: its length, centre and direction.
IF ABS(@r.STLength() - @Distance) > 1e-9
   OR ABS((@r.STStartPoint().STX + @r.STEndPoint().STX) / 2 - @X) > 1e-9
   OR ABS((@r.STStartPoint().STY + @r.STEndPoint().STY) / 2 - @Y) > 1e-9
   OR ABS(ATN2(@r.STEndPoint().STY - @r.STStartPoint().STY, @r.STEndPoint().STX - @r.STStartPoint().STX) - @Angle) > 1e-9
    THROW 50002, N'2D: expected length 25.5, centre (120003.3333, -120003.3333) and direction 0.7 radians from start to end.', 1;

-- 3D when the centre has Z: both ends at the centre's Z.
SET @r = dbo.ufnLineFromAngleAndDistance(@Angle, @Distance,
    geometry::STGeomFromText('POINT (120003.3333 -120003.3333 1234.56789012)', 0));
IF @r IS NULL OR @r.STNumPoints() <> 2 OR @r.STSrid <> 0 OR @r.HasZ <> 1
   OR @r.STStartPoint().STX <> @P1X OR @r.STStartPoint().STY <> @P1Y OR @r.STStartPoint().Z <> @Z
   OR @r.STEndPoint().STX <> @P2X OR @r.STEndPoint().STY <> @P2Y OR @r.STEndPoint().Z <> @Z
    THROW 50003, N'3D: expected both end points unchanged, each with Z 1234.56789012.', 1;

IF dbo.ufnLineFromAngleAndDistance(NULL, @Distance, geometry::Point(@X, @Y, 0)) IS NOT NULL
   OR dbo.ufnLineFromAngleAndDistance(@Angle, NULL, geometry::Point(@X, @Y, 0)) IS NOT NULL
   OR dbo.ufnLineFromAngleAndDistance(@Angle, @Distance, NULL) IS NOT NULL
    THROW 50004, N'A NULL argument should give NULL.', 1;

-- Generated lines: angles of either sign up to two turns, lengths 1e-3 to 1e4, centres of either sign 1e-3 to 1e7,
-- 2D and 3D.
DECLARE @i int = 0, @a float, @d float, @cx float, @cy float, @cz float, @msg nvarchar(400);
WHILE @i < 500
BEGIN
    SELECT @a = (RAND(CHECKSUM(NEWID())) * 2 - 1) * 4 * PI(),
           @d = POWER(10e0, RAND(CHECKSUM(NEWID())) * 7 - 3),
           @cx = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @cy = (RAND(CHECKSUM(NEWID())) * 2 - 1) * POWER(10e0, RAND(CHECKSUM(NEWID())) * 10 - 3),
           @cz = RAND(CHECKSUM(NEWID())) * 10000;
    SET @Radius = @d / 2.0;
    SELECT @P1X = (COS(@a - PI()) * @Radius) + @cx, @P1Y = (SIN(@a - PI()) * @Radius) + @cy,
           @P2X = (COS(@a) * @Radius) + @cx, @P2Y = (SIN(@a) * @Radius) + @cy;
    SET @msg = CONCAT(N'Generated line at ', CONVERT(varchar(30), @a, 3), N' radians, length ', CONVERT(varchar(30), @d, 3),
                      N', centre (', CONVERT(varchar(30), @cx, 3), N' ', CONVERT(varchar(30), @cy, 3), N' ',
                      CONVERT(varchar(30), @cz, 3), N'): an end point changed.');

    SET @r = dbo.ufnLineFromAngleAndDistance(@a, @d, geometry::Point(@cx, @cy, 0));
    IF @r IS NULL OR @r.STStartPoint().STX <> @P1X OR @r.STStartPoint().STY <> @P1Y
       OR @r.STEndPoint().STX <> @P2X OR @r.STEndPoint().STY <> @P2Y
        THROW 50005, @msg, 1;

    SET @r = dbo.ufnLineFromAngleAndDistance(@a, @d,
        geometry::STGeomFromText(CONCAT('POINT (', CONVERT(varchar(30), @cx, 3), ' ', CONVERT(varchar(30), @cy, 3), ' ', CONVERT(varchar(30), @cz, 3), ')'), 0));
    IF @r IS NULL OR @r.STStartPoint().STX <> @P1X OR @r.STStartPoint().STY <> @P1Y OR @r.STStartPoint().Z <> @cz
       OR @r.STEndPoint().STX <> @P2X OR @r.STEndPoint().STY <> @P2Y OR @r.STEndPoint().Z <> @cz
        THROW 50006, @msg, 1;

    SET @i += 1;
END

-- A caller: two circles apart at volume magnitudes. ufnLineFromLinkedShapes then draws a line across T, through T's
-- centre and perpendicular to the line between the centres, as long as T's diameter.
DECLARE @S geometry = geometry::Point(120000.3333, -40000.7777, 0).STBuffer(10),
        @T geometry = geometry::Point(120052.4444, -40013.1111, 0).STBuffer(10);
DECLARE @SCenter geometry = @S.STCentroid(), @TCenter geometry = @T.STCentroid();
SELECT @Radius = SQRT(@T.STArea() / PI()),
       @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX) + (PI() / 2.0);
SELECT @P1X = (COS(@Angle - PI()) * @Radius) + @TCenter.STX, @P1Y = (SIN(@Angle - PI()) * @Radius) + @TCenter.STY,
       @P2X = (COS(@Angle) * @Radius) + @TCenter.STX, @P2Y = (SIN(@Angle) * @Radius) + @TCenter.STY;
SET @r = dbo.ufnLineFromLinkedShapes(@S, @T);
IF @r IS NULL OR @r.STStartPoint().STX <> @P1X OR @r.STStartPoint().STY <> @P1Y
   OR @r.STEndPoint().STX <> @P2X OR @r.STEndPoint().STY <> @P2Y
    THROW 50007, N'ufnLineFromLinkedShapes: expected the line across T perpendicular to the centres, ends unchanged.', 1;

PRINT N'ufnLineFromAngleAndDistance tests passed.';
