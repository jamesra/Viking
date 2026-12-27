-- LocationBoxesInMosaicBounds: locations whose box (MosaicMinX ... MosaicMaxY, the envelope of MosaicShape) touches the
-- envelope of @BBox and whose Radius is at least @MinRadius, on section @Z, or on every section when @Z is NULL. The box
-- only narrows a search: test MosaicShape itself for an exact answer.
CREATE FUNCTION [dbo].[LocationBoxesInMosaicBounds] (@Z bigint, @BBox geometry, @MinRadius float)
RETURNS @Boxes TABLE (ID bigint NOT NULL PRIMARY KEY, ParentID bigint NOT NULL, Z bigint NOT NULL)
AS
BEGIN
	--The corners are worked out once, here: written inside the query they are worked out again for every row it reads.
	DECLARE @Envelope geometry = @BBox.STEnvelope()
	DECLARE @MinX float = @Envelope.STPointN(1).STX, @MinY float = @Envelope.STPointN(1).STY,
			@MaxX float = @Envelope.STPointN(3).STX, @MaxY float = @Envelope.STPointN(3).STY

	IF @Z IS NOT NULL
		INSERT INTO @Boxes (ID, ParentID, Z)
			SELECT ID, ParentID, Z FROM dbo.Location WITH (INDEX ([MosaicBox]))
				WHERE Z = @Z AND MosaicMinX <= @MaxX AND MosaicMaxX >= @MinX AND MosaicMinY <= @MaxY AND MosaicMaxY >= @MinY
				  AND Radius >= @MinRadius
	ELSE
		INSERT INTO @Boxes (ID, ParentID, Z)
			SELECT ID, ParentID, Z FROM dbo.Location WITH (INDEX ([MosaicBox]))
				WHERE MosaicMinX <= @MaxX AND MosaicMaxX >= @MinX AND MosaicMinY <= @MaxY AND MosaicMaxY >= @MinY
				  AND Radius >= @MinRadius
	RETURN
END
