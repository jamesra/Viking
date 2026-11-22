-- ufnShapeDistance3D: 3D distance between the nearest points of two shapes on two sections, in the units of
-- XYScaleUnits() and ZScaleUnits(): the XY distance (STDistance) times XYScale() and the section difference times
-- ZScale(), combined by Pythagoras.
-- Parameters: @AShape, @BShape, volume-space geometries; @AZ, @BZ, their section numbers.
-- Callers: none in CreateUpdateDatabase.sql (DBVersion 96 creates it); mapped by the EF model
-- (AnnotationContext.ufnShapeDistance3D).
CREATE FUNCTION ufnShapeDistance3D 
(
	@AShape geometry,
	@AZ float,
	@BShape geometry,
	@BZ float
)
RETURNS FLOAT
AS
BEGIN
	DECLARE @XYDistance FLOAT
	DECLARE @ZDist FLOAT
	DECLARE @XYZ_Distance FLOAT
	set @ZDist = (@AZ - @BZ) * [dbo].ZScale()
	set @XYDistance = @AShape.STDistance( @BShape ) * [dbo].XYScale()
	 
	set @XYZ_Distance = SQRT( POWER(@ZDist,2) + POWER(@XYDistance, 2) )

	return @XYZ_Distance
END
