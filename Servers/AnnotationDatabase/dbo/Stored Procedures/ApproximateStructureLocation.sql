-- ApproximateStructureLocation: one row for the structure. X, Y and Z are the VolumeX, VolumeY and Z of its
-- locations averaged with each location weighted by Radius squared; Radius is the mean Radius. X, Y and Z are NULL
-- when every location has Radius 0 (points only); every column is NULL when the structure has no locations.
-- Parameters: @StructureID, the structure whose locations are averaged.
-- Callers: the WCF annotation service (ApproximateStructureLocation); mapped by the EF model
-- (AnnotationContextProcedures.ApproximateStructureLocationAsync).
-- CreateUpdateDatabase.sql redefines it in DBVersion 101; keep the two bodies the same.
CREATE PROCEDURE [dbo].[ApproximateStructureLocation]
	@StructureID int
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SET NOCOUNT ON;

	select SUM(VolumeX*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as X,
		SUM(VolumeY*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Y,
		SUM(Z*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Z,
		AVG(Radius) as Radius
	from dbo.Location
	where ParentID=@StructureID
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ApproximateStructureLocation] TO [AnnotationPowerUser]
    AS [dbo];


GO
GRANT VIEW DEFINITION
    ON OBJECT::[dbo].[ApproximateStructureLocation] TO [AnnotationPowerUser]
    AS [dbo];

