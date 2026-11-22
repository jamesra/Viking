-- ufnLineFromThreePoints: the line @P1 to @P2 to @P3, SRID 0. It is 3D when @P1 and @P2 have Z (NULL if @P3 then
-- has none), otherwise 2D. NULL when any point is NULL.
-- Parameters: @P1, @P2, @P3, points in the same space.
-- Callers: ufnIntersectingCurveForCircles; mapped by the EF model (AnnotationContext.ufnLineFromThreePoints).
-- CONVERT(varchar(30), x, 3) writes the 17 significant digits that read back as the same float; shorter text such
-- as STR(x, 10, 8) rounds volume coordinates.
CREATE FUNCTION dbo.ufnLineFromThreePoints(@P1 geometry, @P2 geometry, @P3 geometry)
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
												   CONVERT(varchar(30), @P2.Z, 3) + ', ' +
												   CONVERT(varchar(30), @P3.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P3.STY, 3) + ' ' +
												   CONVERT(varchar(30), @P3.Z, 3) + ')',0)
	ELSE
		SET @ret = geometry::STLineFromText( 'LINESTRING ( ' + CONVERT(varchar(30), @P1.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P1.STY, 3) + ', ' +
												   CONVERT(varchar(30), @P2.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P2.STY, 3) + ', ' +
												   CONVERT(varchar(30), @P3.STX, 3) + ' ' +
												   CONVERT(varchar(30), @P3.STY, 3) + ')',0)
	RETURN @ret
END
				
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ufnLineFromThreePoints] TO PUBLIC
    AS [dbo];

