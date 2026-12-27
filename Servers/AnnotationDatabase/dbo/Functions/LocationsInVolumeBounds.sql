-- LocationsInVolumeBounds: locations on section @Z whose VolumeShape intersects @BBox and whose Radius is at least
-- @MinRadius. Every procedure that answers for a region of a section finds its locations here.
CREATE FUNCTION [dbo].[LocationsInVolumeBounds] (@Z bigint, @BBox geometry, @MinRadius float)
RETURNS TABLE
AS
RETURN
(
	SELECT B.ID, B.ParentID
	FROM dbo.LocationBoxesInVolumeBounds(@Z, @BBox, @MinRadius) AS B
	INNER JOIN dbo.Location AS L ON L.ID = B.ID
	WHERE L.VolumeShape.STIntersects(@BBox) = 1
)
