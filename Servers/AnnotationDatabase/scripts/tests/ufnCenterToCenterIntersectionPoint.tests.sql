-- Tests for dbo.ufnCenterToCenterIntersectionPoint (DBVersion 96): where the segment between the centroids of two
-- shapes meets the second shape. It only reads: no row or object is added.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnCenterToCenterIntersectionPoint.tests.sql'
--
-- Passes only if it prints "ufnCenterToCenterIntersectionPoint tests passed.". An assertion failure raises an error
-- (sqlcmd -b exits non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 96 or later), which
-- is what Reset-AnnotationTestDatabase.ps1 builds; minimal-schema.sql does not create the function. The check for
-- the function sits in its own batch (GO) so a database without it is refused by that check, not by a compile
-- error in the batch that follows.

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF OBJECT_ID(N'dbo.ufnCenterToCenterIntersectionPoint', N'FN') IS NULL
    THROW 50000, N'dbo.ufnCenterToCenterIntersectionPoint is missing: the database needs DBVersion 96 of CreateUpdateDatabase.sql.', 1;
GO

-- Absolute tolerances in the shapes' own units. ufnLineFromPoints writes the two centroids with STR(x, 10, 8), ten
-- characters in all, so a coordinate keeps 7 or 8 decimals below 100 and 3 decimals at six digits. Each tolerance
-- is at least ten times that rounding.
DECLARE @Tol float = 1e-6, @FarTol float = 5e-3;
DECLARE @r geometry;

-- B is the square (0,0)-(10,10), centroid (5, 5).
DECLARE @B geometry = geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0);
-- Centroid (21, 5): the segment to B's centroid crosses B's right edge at (10, 5).
DECLARE @Outside geometry = geometry::STGeomFromText('POLYGON((20 4, 22 4, 22 6, 20 6, 20 4))', 0);
-- Centroid (2, 2), wholly inside B.
DECLARE @Inside geometry = geometry::STGeomFromText('POLYGON((1 1, 3 1, 3 3, 1 3, 1 1))', 0);
-- Centroid (9, 5) inside B, but the shape reaches past B's right edge.
DECLARE @Straddles geometry = geometry::STGeomFromText('POLYGON((6 4, 12 4, 12 6, 6 6, 6 4))', 0);

SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Outside, @B);
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR ABS(@r.STLength() - 5) > @Tol
   OR @r.STDistance(geometry::Point(10, 5, 0)) > @Tol OR @r.STDistance(geometry::Point(5, 5, 0)) > @Tol
    THROW 50001, N'A outside a square B: expected the line from the boundary crossing (10, 5) to B''s centroid (5, 5).', 1;

SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Inside, @B);
IF @r IS NULL OR @r.STGeometryType() <> N'Point' OR @r.STDistance(geometry::Point(2, 2, 0)) > @Tol
    THROW 50002, N'A inside B: expected A''s centroid (2, 2).', 1;

SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Straddles, @B);
IF @r IS NULL OR @r.STGeometryType() <> N'Point' OR @r.STDistance(geometry::Point(9, 5, 0)) > @Tol
    THROW 50003, N'A''s centroid inside B while A reaches outside it: expected A''s centroid (9, 5).', 1;

-- A circle annotation is a CURVEPOLYGON: radius 5 about (5, 5).
SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Outside,
    geometry::STGeomFromText('CURVEPOLYGON(CIRCULARSTRING(10 5, 5 10, 0 5, 5 0, 10 5))', 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR ABS(@r.STLength() - 5) > @Tol
   OR @r.STDistance(geometry::Point(10, 5, 0)) > @Tol OR @r.STDistance(geometry::Point(5, 5, 0)) > @Tol
    THROW 50004, N'A outside a circle B: expected the line from (10, 5) on the circle to its centre (5, 5).', 1;

-- B with a hole around its centroid: only the part of the segment inside the ring comes back, (10, 5) to (8, 5).
SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Outside,
    geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0), (2 2, 2 8, 8 8, 8 2, 2 2))', 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString' OR ABS(@r.STLength() - 2) > @Tol
   OR @r.STDistance(geometry::Point(10, 5, 0)) > @Tol OR @r.STDistance(geometry::Point(8, 5, 0)) > @Tol
    THROW 50005, N'B with a hole at its centroid: expected the part of the segment inside B, (10, 5) to (8, 5).', 1;

-- A C-shaped B whose centroid lies in its opening, which faces A: the segment never enters B.
SET @r = dbo.ufnCenterToCenterIntersectionPoint(@Outside,
    geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 2, 2 2, 2 8, 10 8, 10 10, 0 10, 0 0))', 0));
IF @r IS NULL OR @r.STIsEmpty() <> 1
    THROW 50006, N'A segment that never enters a concave B should give an empty geometry.', 1;

-- Points and lines have no centroid.
IF dbo.ufnCenterToCenterIntersectionPoint(geometry::Point(30, 5, 0), @B) IS NOT NULL
   OR dbo.ufnCenterToCenterIntersectionPoint(geometry::STGeomFromText('LINESTRING(20 0, 30 0)', 0), @B) IS NOT NULL
    THROW 50007, N'A point or line as A should give NULL.', 1;
IF dbo.ufnCenterToCenterIntersectionPoint(@Outside, geometry::Point(30, 5, 0)) IS NOT NULL
   OR dbo.ufnCenterToCenterIntersectionPoint(@Outside, geometry::STGeomFromText('LINESTRING(0 0, 10 0)', 0)) IS NOT NULL
    THROW 50008, N'A point or line as B that does not contain A''s centroid should give NULL.', 1;
IF dbo.ufnCenterToCenterIntersectionPoint(NULL, @B) IS NOT NULL OR dbo.ufnCenterToCenterIntersectionPoint(@B, NULL) IS NOT NULL
    THROW 50009, N'A NULL shape should give NULL.', 1;

-- Real magnitudes: six-digit volume coordinates, and two right triangles, whose centroid (the mean of the corners)
-- is not the centre of their bounding box. A's centroid has repeating decimals; B's is (121040, 40040). The
-- segment crosses B's left edge, X = 121000.
DECLARE @Ax float = (120000 + 120010 + 120000) / 3e0, @Ay float = (40000 + 40000 + 40010) / 3e0;
DECLARE @CrossY float = @Ay + (121000 - @Ax) * (40040 - @Ay) / (121040 - @Ax);
SET @r = dbo.ufnCenterToCenterIntersectionPoint(
    geometry::STGeomFromText('POLYGON((120000 40000, 120010 40000, 120000 40010, 120000 40000))', 0),
    geometry::STGeomFromText('POLYGON((121000 40000, 121120 40000, 121000 40120, 121000 40000))', 0));
IF @r IS NULL OR @r.STGeometryType() <> N'LineString'
   OR ABS(@r.STLength() - SQRT(POWER(40e0, 2) + POWER(40040 - @CrossY, 2))) > @FarTol
   OR @r.STDistance(geometry::Point(121000, @CrossY, 0)) > @FarTol OR @r.STDistance(geometry::Point(121040, 40040, 0)) > @FarTol
    THROW 50010, N'Six-digit coordinates: expected the line from the crossing of B''s left edge to B''s centroid.', 1;

PRINT N'ufnCenterToCenterIntersectionPoint tests passed.';
