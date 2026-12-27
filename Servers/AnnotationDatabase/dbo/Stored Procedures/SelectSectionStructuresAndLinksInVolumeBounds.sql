-- SelectSectionStructuresAndLinksInVolumeBounds: structures with a location on section @Z that intersects @BBox, and every
-- structure link with an end among them. With @QueryDate, only the structures that were modified, or had a link
-- modified, since then.
CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinksInVolumeBounds]
	@Z float,
	@BBox geometry,
	@MinRadius float,
	@QueryDate datetime
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @StructureIDs TABLE (ID bigint NOT NULL PRIMARY KEY)

	INSERT INTO @StructureIDs (ID)
		SELECT DISTINCT ParentID FROM dbo.LocationsInVolumeBounds(@Z, @BBox, @MinRadius)

	IF @QueryDate IS NOT NULL
		DELETE IDs FROM @StructureIDs IDs
			WHERE NOT EXISTS (SELECT 1 FROM Structure S WHERE S.ID = IDs.ID AND S.LastModified >= @QueryDate)
			  AND NOT EXISTS (SELECT 1 FROM StructureLink SL WHERE SL.SourceID = IDs.ID AND SL.LastModified >= @QueryDate)
			  AND NOT EXISTS (SELECT 1 FROM StructureLink SL WHERE SL.TargetID = IDs.ID AND SL.LastModified >= @QueryDate)

	SELECT S.* FROM Structure S
		INNER JOIN @StructureIDs IDs ON IDs.ID = S.ID

	SELECT SL.* FROM StructureLink SL
		WHERE SL.TargetID IN (SELECT ID FROM @StructureIDs) OR SL.SourceID IN (SELECT ID FROM @StructureIDs)
END
