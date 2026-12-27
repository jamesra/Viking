-- SelectSectionStructuresInVolumeBounds: structures with a location on section @Z that intersects @BBox. With @QueryDate,
-- only those modified since then.
CREATE PROCEDURE [dbo].[SelectSectionStructuresInVolumeBounds]
	@Z float,
	@BBox geometry,
	@MinRadius float,
	@QueryDate datetime
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @StructureIDsInBounds TABLE (ID bigint NOT NULL PRIMARY KEY)

	INSERT INTO @StructureIDsInBounds (ID)
		SELECT DISTINCT ParentID FROM dbo.LocationsInVolumeBounds(@Z, @BBox, @MinRadius)

	SELECT S.* FROM Structure S
		INNER JOIN @StructureIDsInBounds IDs ON IDs.ID = S.ID
		WHERE @QueryDate IS NULL OR S.LastModified >= @QueryDate
END
