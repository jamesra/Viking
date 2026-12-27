-- SelectSectionLocationLinksInVolumeBounds: location links that pass through or end on section @Z with both ends inside
-- @BBox. The ends may be on any section, so the boxes and the links are matched first and only the shapes of linked
-- locations are tested.
CREATE PROCEDURE [dbo].[SelectSectionLocationLinksInVolumeBounds]
	@Z float,
	@bbox geometry,
	@MinRadius float,
	@QueryDate datetime
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @Boxes TABLE (ID bigint NOT NULL PRIMARY KEY, Z bigint NOT NULL)
	DECLARE @Links TABLE (A bigint NOT NULL, B bigint NOT NULL, PRIMARY KEY (A, B))
	DECLARE @LinkedIDsInBounds TABLE (ID bigint NOT NULL PRIMARY KEY)

	INSERT INTO @Boxes (ID, Z)
		SELECT ID, Z FROM dbo.LocationBoxesInVolumeBounds(NULL, @bbox, @MinRadius)

	INSERT INTO @Links (A, B)
		SELECT LL.A, LL.B FROM LocationLink LL
			INNER JOIN @Boxes BA ON BA.ID = LL.A
			INNER JOIN @Boxes BB ON BB.ID = LL.B
			WHERE ((BA.Z >= @Z AND BB.Z <= @Z) OR (BA.Z <= @Z AND BB.Z >= @Z))
			  AND (@QueryDate IS NULL OR LL.Created >= @QueryDate)

	INSERT INTO @LinkedIDsInBounds (ID)
		SELECT L.ID FROM Location L
			INNER JOIN (SELECT A AS ID FROM @Links UNION SELECT B FROM @Links) IDs ON IDs.ID = L.ID
			WHERE L.VolumeShape.STIntersects(@bbox) = 1

	SELECT LL.* FROM LocationLink LL
		INNER JOIN @Links K ON K.A = LL.A AND K.B = LL.B
		INNER JOIN @LinkedIDsInBounds A ON A.ID = LL.A
		INNER JOIN @LinkedIDsInBounds B ON B.ID = LL.B
END
