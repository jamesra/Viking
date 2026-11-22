-- ufnCenterToCenterIntersectionPoint: where the segment from the centroid of @AShape to the centroid of @BShape
-- meets @BShape. Returns the centroid of @AShape when @BShape contains it; otherwise the part of that segment
-- inside @BShape (for a convex @BShape, a line from where the segment crosses its boundary to its centroid).
-- NULL when @AShape has no centroid (points and lines), or when @BShape has none and does not contain the centroid
-- of @AShape.
-- Parameters: @AShape, @BShape, geometries in the same space; @BShape should be a closed shape.
-- Callers: none in CreateUpdateDatabase.sql (DBVersion 96 creates it); mapped by the EF model
-- (AnnotationContext.ufnCenterToCenterIntersectionPoint).
CREATE FUNCTION ufnCenterToCenterIntersectionPoint
(
	@AShape geometry,
	@BShape geometry
)
RETURNS geometry
AS
BEGIN
	DECLARE @ACenter geometry
	DECLARE @BCenter geometry
	DECLARE @line    geometry
	DECLARE @intersections    geometry

	set @ACenter = @AShape.STCentroid()
	set @BCenter = @BShape.STCentroid()

	if( 1 = @BShape.STContains(@ACenter)  )
	BEGIN
		return @ACenter
	END
	
	set @line = dbo.ufnLineFromPoints(@ACenter, @BCenter)

	set @intersections = @BShape.STIntersection(@Line)
	return @intersections
END
