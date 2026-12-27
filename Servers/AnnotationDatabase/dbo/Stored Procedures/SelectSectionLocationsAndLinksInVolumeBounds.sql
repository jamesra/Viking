-- SelectSectionLocationsAndLinksInVolumeBounds: locations on section @Z that intersect @BBox, and every location link with
-- an end among them. With @QueryDate, only the locations modified and the links created since then.
CREATE PROCEDURE [dbo].[SelectSectionLocationsAndLinksInVolumeBounds]
	@Z float,
	@BBox geometry,
	@Radius float,
	@QueryDate datetime
AS
BEGIN
	SET NOCOUNT ON;

	DECLARE @LocationIDsInBounds TABLE (ID bigint NOT NULL PRIMARY KEY)

	INSERT INTO @LocationIDsInBounds (ID)
		SELECT ID FROM dbo.LocationsInVolumeBounds(@Z, @BBox, @Radius)

	SELECT L.* FROM Location L
		INNER JOIN @LocationIDsInBounds IDs ON IDs.ID = L.ID
		WHERE @QueryDate IS NULL OR L.LastModified >= @QueryDate
		ORDER BY L.ID

	SELECT LL.* FROM LocationLink LL
		WHERE (LL.A IN (SELECT ID FROM @LocationIDsInBounds) OR LL.B IN (SELECT ID FROM @LocationIDsInBounds))
		  AND (@QueryDate IS NULL OR LL.Created >= @QueryDate)
END
