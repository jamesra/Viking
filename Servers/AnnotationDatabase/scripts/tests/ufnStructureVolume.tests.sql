-- Tests for dbo.ufnStructureVolume (DBVersion 105) and the StructureSpatialCache.Volume the Location trigger fills from
-- it: the summed mosaic shape areas (pixels^2) times XYScale() squared times ZScale(), in nm^3. Before DBVersion 105 the
-- function multiplied by XYScale() once, so the volume was XYScale() times too small. Also pins dbo.ufnStructureArea
-- (summed outline lengths in pixels times XYScale() times ZScale(), in nm^2), which was right and must stay so.
-- Throwaway test database only (AnnotationTest in the annotation-sql container); every row it adds is rolled back at
-- the end, but the StructureType, Structure and Location identity seeds stay advanced, which is why it refuses any other
-- database.
--
-- Run (bash; the container mounts this scripts folder read-only at /scripts):
--   docker exec viking-annotation-sql sh -c '/opt/mssql-tools18/bin/sqlcmd -S localhost -U sa \
--     -P "$MSSQL_SA_PASSWORD" -C -b -d AnnotationTest -i /scripts/tests/ufnStructureVolume.tests.sql'
--
-- Passes only if it prints "ufnStructureVolume tests passed.". An assertion failure raises an error (sqlcmd -b exits
-- non-zero). It needs a database built by CreateUpdateDatabase.sql (DBVersion 105 or later), which is what
-- Reset-AnnotationTestDatabase.ps1 builds.

SET NOCOUNT ON;
SET XACT_ABORT ON;
-- Location has persisted computed columns and spatial indexes, so inserting needs it; sqlcmd starts with it OFF.
SET QUOTED_IDENTIFIER ON;

IF DB_NAME() <> N'AnnotationTest'
    THROW 50000, N'ufnStructureVolume.tests.sql runs only in the throwaway AnnotationTest database.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.DBVersion WHERE DBVersionID = 105)
    THROW 50000, N'ufnStructureVolume.tests.sql needs DBVersion 105 of CreateUpdateDatabase.sql.', 1;

-- The scales are read from the database, so the test holds for any volume's constants.
DECLARE @XY float = dbo.XYScale(), @Z float = dbo.ZScale();
-- Relative tolerance: each value is a sum of two areas times three constants, a handful of double operations, so it is
-- exact to about 1e-15 relative; 1e-9 leaves room for SQL Server's curve area and still tells XYScale (about 2) apart.
DECLARE @RelTol float = 1e-9;

BEGIN TRAN;

INSERT dbo.StructureType (Name) VALUES (N'ufnStructureVolume test');
DECLARE @Type bigint = SCOPE_IDENTITY();

-- A circle of radius 10 px on section 100 (exact curve, area 100 pi px^2, circumference 20 pi px) and a 10 x 10 px
-- square on section 101 (area 100 px^2, perimeter 40 px), in mosaic space. Their volume shapes are larger, as after a
-- section-to-volume warp, so a measure taken from VolumeShape instead of MosaicShape fails.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Cell bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Cell, 100, geometry::STGeomFromText('CURVEPOLYGON(CIRCULARSTRING(990 1000, 1000 1010, 1010 1000, 1000 990, 990 1000))', 0),
                 geometry::STGeomFromText('CURVEPOLYGON(CIRCULARSTRING(5988 6000, 6000 6012, 6012 6000, 6000 5988, 5988 6000))', 0)),
    (@Cell, 101, geometry::STGeomFromText('POLYGON((0 0, 10 0, 10 10, 0 10, 0 0))', 0),
                 geometry::STGeomFromText('POLYGON((5000 5000, 5012 5000, 5012 5012, 5000 5012, 5000 5000))', 0));

-- A synapse drawn as one 50 px line: no enclosed area, so volume 0.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Line bigint = SCOPE_IDENTITY();
INSERT dbo.Location (ParentID, Z, MosaicShape, VolumeShape) VALUES
    (@Line, 5, geometry::STGeomFromText('LINESTRING(0 0, 30 40)', 0), geometry::STGeomFromText('LINESTRING(0 0, 30 40)', 0));

-- No locations: no volume.
INSERT dbo.Structure (TypeID) VALUES (@Type);
DECLARE @Empty bigint = SCOPE_IDENTITY();

DECLARE @CellVolume float = (100 * PI() + 100) * @XY * @XY * @Z;
DECLARE @CellArea float = (20 * PI() + 40) * @XY * @Z;

IF NOT (ABS(dbo.ufnStructureVolume(@Cell) - @CellVolume) <= @RelTol * @CellVolume)
    THROW 50001, N'ufnStructureVolume: expected (100 pi + 100) px^2 * XYScale^2 * ZScale nm^3 for the circle and square.', 1;
IF dbo.ufnStructureVolume(@Line) <> 0
    THROW 50002, N'ufnStructureVolume: a structure of lines only should have volume 0.', 1;
IF dbo.ufnStructureVolume(@Empty) IS NOT NULL
    THROW 50003, N'ufnStructureVolume: a structure without locations should give NULL.', 1;

IF NOT (ABS(dbo.ufnStructureArea(@Cell) - @CellArea) <= @RelTol * @CellArea)
    THROW 50004, N'ufnStructureArea: expected (20 pi + 40) px * XYScale * ZScale nm^2 for the circle and square.', 1;

-- The trigger on Location filled the cache from the same functions.
IF NOT EXISTS (SELECT 1 FROM dbo.StructureSpatialCache WHERE ID = @Cell
               AND ABS(Volume - @CellVolume) <= @RelTol * @CellVolume AND ABS(Area - @CellArea) <= @RelTol * @CellArea)
    THROW 50005, N'StructureSpatialCache: the circle and square structure should cache the nm^3 volume and nm^2 area.', 1;
IF NOT EXISTS (SELECT 1 FROM dbo.StructureSpatialCache WHERE ID = @Line AND Volume = 0)
    THROW 50006, N'StructureSpatialCache: the line structure should cache volume 0.', 1;

ROLLBACK;
PRINT N'ufnStructureVolume tests passed.';
