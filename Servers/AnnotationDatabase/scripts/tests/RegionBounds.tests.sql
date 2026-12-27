-- Tests for the region searches of DBVersion 113: LocationsInMosaicBounds and LocationsInVolumeBounds find exactly the
-- locations whose shape intersects the region, for every kind of shape, and the region procedures return them with
-- their links. Throwaway test database only (AnnotationTest in the annotation-sql container); everything it adds is
-- rolled back at the end.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -I -b -d AnnotationTest -i /scripts/tests/RegionBounds.tests.sql'
--
-- Passes only if it prints "RegionBounds tests passed.". An assertion failure raises an error (sqlcmd -b exits
-- non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 113 or later).

SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'RegionBounds.tests.sql runs only in the throwaway AnnotationTest database.', 1;

BEGIN TRAN;

DECLARE @Z bigint = 1 + (SELECT MAX(Z) + 1 FROM dbo.Location);
DECLARE @Parent bigint = (SELECT MIN(ID) FROM dbo.Structure);

-- A grid of shapes of each kind, 100 apart, on section @Z and the one above. The volume shape is a disc 5000 to the
-- right, so an answer that mixes the two spaces up is wrong.
WITH N AS (SELECT TOP (10) ROW_NUMBER() OVER (ORDER BY (SELECT NULL)) - 1 AS n FROM sys.objects),
Shapes AS (
    SELECT X.n * 100.0 AS x, Y.n * 100.0 AS y, S.n AS Section, (X.n + Y.n) % 4 AS Kind
    FROM N X CROSS JOIN N Y CROSS JOIN (VALUES (0), (1)) S(n))
INSERT dbo.Location (ParentID, Z, Closed, TypeCode, Width, Username, MosaicShape, VolumeShape)
SELECT @Parent, @Z + Section, 1, CASE Kind WHEN 0 THEN 1 WHEN 1 THEN 4 WHEN 2 THEN 3 ELSE 0 END,
       CASE Kind WHEN 2 THEN 1 END, N'test', geometry::STGeomFromText(W.wkt, 0), geometry::STGeomFromText(W.wkt, 0)
FROM Shapes
CROSS APPLY (SELECT CASE Kind
    WHEN 0 THEN CONCAT('CURVEPOLYGON(CIRCULARSTRING(', x - 30, ' ', y, ',', x, ' ', y + 30, ',', x + 30, ' ', y, ',', x, ' ', y - 30, ',', x - 30, ' ', y, '))')
    WHEN 1 THEN CONCAT('POLYGON((', x, ' ', y, ',', x + 60, ' ', y, ',', x, ' ', y + 60, ',', x, ' ', y, '))')
    WHEN 2 THEN CONCAT('LINESTRING(', x, ' ', y, ',', x + 70, ' ', y + 70, ')')
    ELSE CONCAT('POINT(', x, ' ', y, ')') END AS wkt) W;
UPDATE dbo.Location SET VolumeShape = geometry::STGeomFromText(CONCAT('POINT(', 5000 + X, ' ', Y, ')'), 0).STBuffer(25)
    WHERE Z IN (@Z, @Z + 1);

INSERT dbo.LocationLink (A, B, Username)
SELECT A.ID, B.ID, N'test' FROM dbo.Location A
    INNER JOIN dbo.Location B ON B.Z = A.Z + 1 AND B.MosaicShape.STEquals(A.MosaicShape) = 1
    WHERE A.Z = @Z;

IF (SELECT COUNT(*) FROM dbo.LocationLink WHERE Username = N'test') <> 100
    THROW 50001, N'The test data is not 100 linked pairs.', 1;

-- Regions: inside one shape, over many, touching a corner, over a box but not its shape, nowhere, and everything.
DECLARE @Regions TABLE (Name nvarchar(40), x0 float, y0 float, x1 float, y1 float);
INSERT @Regions VALUES (N'inside a circle', -5, -5, 5, 5), (N'many', 150, 150, 520, 430), (N'touches a corner', 160, -5, 170, 5),
    (N'box but not the triangle', 145, 45, 158, 58), (N'box but not the circle', 25, 25, 29, 29), (N'nowhere', 2000, 2000, 2100, 2100),
    (N'everything', -100, -100, 1100, 1100);

DECLARE @Name nvarchar(40), @x0 float, @y0 float, @x1 float, @y1 float, @Mosaic geometry, @Volume geometry, @Message nvarchar(400);
DECLARE @Expected TABLE (ID bigint);
DECLARE @Found TABLE (ID bigint);
DECLARE @NonEmpty int = 0, @Count int;
DECLARE @Links TABLE (A bigint, B bigint, Username nvarchar(254), Created datetime);
DECLARE Region CURSOR LOCAL FAST_FORWARD FOR SELECT Name, x0, y0, x1, y1 FROM @Regions;
OPEN Region;
FETCH NEXT FROM Region INTO @Name, @x0, @y0, @x1, @y1;
WHILE @@FETCH_STATUS = 0
BEGIN
    SET @Mosaic = geometry::STGeomFromText(CONCAT('POLYGON((', @x0, ' ', @y0, ',', @x1, ' ', @y0, ',', @x1, ' ', @y1, ',', @x0, ' ', @y1, ',', @x0, ' ', @y0, '))'), 0);
    SET @Volume = geometry::STGeomFromText(CONCAT('POLYGON((', @x0 + 5000, ' ', @y0, ',', @x1 + 5000, ' ', @y0, ',', @x1 + 5000, ' ', @y1, ',', @x0 + 5000, ' ', @y1, ',', @x0 + 5000, ' ', @y0, '))'), 0);

    -- Mosaic space against a scan of the section.
    DELETE @Expected; DELETE @Found;
    INSERT @Expected SELECT ID FROM dbo.Location WHERE Z = @Z AND Radius >= 0 AND MosaicShape.STIntersects(@Mosaic) = 1;
    INSERT @Found SELECT ID FROM dbo.LocationsInMosaicBounds(@Z, @Mosaic, 0);
    IF EXISTS (SELECT ID FROM @Expected EXCEPT SELECT ID FROM @Found) OR EXISTS (SELECT ID FROM @Found EXCEPT SELECT ID FROM @Expected)
    BEGIN SET @Message = CONCAT(N'LocationsInMosaicBounds differs from a scan: ', @Name); THROW 50002, @Message, 1; END
    IF EXISTS (SELECT 1 FROM @Expected) SET @NonEmpty += 1;

    -- The links of those locations: every pair crosses from @Z to the section above.
    SET @Count = (SELECT COUNT(*) FROM @Expected);
    DELETE @Links;
    INSERT @Links EXEC dbo.SelectSectionLocationLinksInMosaicBounds @Z = @Z, @bbox = @Mosaic, @MinRadius = 0, @QueryDate = NULL;
    IF (SELECT COUNT(*) FROM @Links) <> @Count
    BEGIN SET @Message = CONCAT(N'SelectSectionLocationLinksInMosaicBounds missed or added links: ', @Name); THROW 50003, @Message, 1; END

    -- Volume space.
    DELETE @Expected; DELETE @Found;
    INSERT @Expected SELECT ID FROM dbo.Location WHERE Z = @Z AND Radius >= 0 AND VolumeShape.STIntersects(@Volume) = 1;
    INSERT @Found SELECT ID FROM dbo.LocationsInVolumeBounds(@Z, @Volume, 0);
    IF EXISTS (SELECT ID FROM @Expected EXCEPT SELECT ID FROM @Found) OR EXISTS (SELECT ID FROM @Found EXCEPT SELECT ID FROM @Expected)
    BEGIN SET @Message = CONCAT(N'LocationsInVolumeBounds differs from a scan: ', @Name); THROW 50004, @Message, 1; END

    FETCH NEXT FROM Region INTO @Name, @x0, @y0, @x1, @y1;
END
CLOSE Region; DEALLOCATE Region;

IF @NonEmpty < 4
    THROW 50005, N'Too few test regions contain anything; the comparison proves nothing.', 1;

-- The two procedures DBVersion 83 left returning nothing: their last result is the links of the region's locations.
SET @Mosaic = geometry::STGeomFromText('POLYGON((-100 -100, 1100 -100, 1100 1100, -100 1100, -100 -100))', 0);
SET @Volume = geometry::STGeomFromText('POLYGON((4900 -100, 6100 -100, 6100 1100, 4900 1100, 4900 -100))', 0);
EXEC dbo.SelectSectionLocationsAndLinksInMosaicBounds @Z = @Z, @BBox = @Mosaic, @Radius = 0, @QueryDate = NULL;
IF @@ROWCOUNT <> 100 THROW 50006, N'SelectSectionLocationsAndLinksInMosaicBounds did not return the 100 links.', 1;
EXEC dbo.SelectSectionLocationsAndLinksInVolumeBounds @Z = @Z, @BBox = @Volume, @Radius = 0, @QueryDate = NULL;
IF @@ROWCOUNT = 0 THROW 50007, N'SelectSectionLocationsAndLinksInVolumeBounds returned nothing.', 1;

-- A moved annotation is found at its new place and no longer at the old one: the box follows the shape.
DECLARE @Moved bigint = (SELECT MIN(ID) FROM dbo.Location WHERE Z = @Z);
UPDATE dbo.Location SET MosaicShape = geometry::STGeomFromText('POINT(2050 2050)', 0) WHERE ID = @Moved;
SET @Mosaic = geometry::STGeomFromText('POLYGON((2000 2000, 2100 2000, 2100 2100, 2000 2100, 2000 2000))', 0);
IF (SELECT COUNT(*) FROM dbo.LocationsInMosaicBounds(@Z, @Mosaic, 0) WHERE ID = @Moved) <> 1
    THROW 50008, N'A moved annotation was not found at its new place.', 1;
SET @Mosaic = geometry::STGeomFromText('POLYGON((-5 -5, 5 -5, 5 5, -5 5, -5 -5))', 0);
IF EXISTS (SELECT 1 FROM dbo.LocationsInMosaicBounds(@Z, @Mosaic, 0) WHERE ID = @Moved)
    THROW 50009, N'A moved annotation was still found at its old place.', 1;

ROLLBACK TRAN;

PRINT N'RegionBounds tests passed.';
