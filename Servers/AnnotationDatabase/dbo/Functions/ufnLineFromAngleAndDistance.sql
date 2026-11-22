-- ufnLineFromAngleAndDistance: the line of length @distance centred on @offset at @Angle radians, SRID 0. It runs
-- from @offset - (cos @Angle, sin @Angle) * @distance / 2 to @offset + (cos @Angle, sin @Angle) * @distance / 2, at
-- @offset's Z when @offset has one, otherwise in 2D. NULL when any argument is NULL.
-- Parameters: @Angle in radians; @distance, the line's length; @offset, the centre point.
-- Callers: ufnLineFromLinkedShapes, ufnLineThroughCircle, ufnPerpendicularLineToIntersectionPointOfCircles; mapped by
-- the EF model (AnnotationContext.ufnLineFromAngleAndDistance).
-- CONVERT(varchar(30), x, 3) writes the 17 significant digits that read back as the same float; shorter text such
-- as STR(x, 10, 8) rounds volume coordinates.
CREATE FUNCTION dbo.ufnLineFromAngleAndDistance(@Angle float, @distance float, @offset geometry)
RETURNS geometry
AS 
BEGIN
	DECLARE @ret geometry
	DECLARE @P1X float
	DECLARE @P1Y float
	DECLARE @P2X float
	DECLARE @P2Y float
	DECLARE @Radius float
	DECLARE @Tau float
	set @Radius = @distance / 2.0 

	--Need to create a line centered on 0,0 so we can translate it to the center of S
	set @P1X = (COS(@Angle - PI()) * @Radius) + @offset.STX
	set @P1Y = (SIN(@Angle - PI()) * @Radius) + @offset.STY
	set @P2X = (COS(@Angle) * @Radius) + @offset.STX
	set @P2Y = (SIN(@Angle) * @Radius) + @offset.STY

	if @Offset.Z is NOT NULL
		set @ret = geometry::STLineFromText( 'LINESTRING ( ' + CONVERT(varchar(30), @P1X, 3) + ' ' +
												CONVERT(varchar(30), @P1Y, 3) + ' ' +
												CONVERT(varchar(30), @offset.Z, 3) + ', ' +
												CONVERT(varchar(30), @P2X, 3) + ' ' +
												CONVERT(varchar(30), @P2Y, 3) + ' ' +
												CONVERT(varchar(30), @offset.Z, 3) + ')',0)
	ELSE
		set @ret = geometry::STLineFromText( 'LINESTRING ( ' + CONVERT(varchar(30), @P1X, 3) + ' ' +
												CONVERT(varchar(30), @P1Y, 3) + ', ' +
												CONVERT(varchar(30), @P2X, 3) + ' ' +
												CONVERT(varchar(30), @P2Y, 3) + ')',0)
	RETURN @ret
END
				
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ufnLineFromAngleAndDistance] TO PUBLIC
    AS [dbo];

