-- ufnLineFromPoints: the line from point @P1 to point @P2, SRID 0. It is 3D when both points have Z, otherwise 2D.
-- NULL when either point is NULL.
-- Parameters: @P1, @P2, points in the same space.
-- Callers: ufnLineFromLinkedShapes, ufnPerpendicularLineToIntersectionPointOfCircles,
-- ufnCenterToCenterIntersectionPoint; mapped by the EF model (AnnotationContext.ufnLineFromPoints).
-- CONVERT(varchar(30), x, 3) writes the 17 significant digits that read back as the same float; shorter text such
-- as STR(x, 10, 8) rounds volume coordinates.
CREATE FUNCTION dbo.ufnLineFromPoints(@P1 geometry, @P2 geometry)
RETURNS geometry 
AS 
BEGIN
	DECLARE @ret geometry
	if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
		SET @ret = geometry::STLineFromText( 'LINESTRING ( ' + CONVERT(varchar(30), @P1.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P1.STY, 3) + ' ' +
												   CONVERT(varchar(30), @P1.Z, 3) + ', ' +
												   CONVERT(varchar(30), @P2.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P2.STY, 3) + ' ' +
												   CONVERT(varchar(30), @P2.Z, 3) + ')',0)
	ELSE
		SET @ret = geometry::STLineFromText( 'LINESTRING ( ' + CONVERT(varchar(30), @P1.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P1.STY, 3) + ', ' +
												   CONVERT(varchar(30), @P2.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P2.STY, 3) + ')',0)
	RETURN @ret
END
				
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ufnLineFromPoints] TO PUBLIC
    AS [dbo];

