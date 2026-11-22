-- ApproximateStructureLocations: one row per structure that has locations, ParentID first. X, Y and Z are the
-- VolumeX, VolumeY and Z of its locations averaged with each location weighted by Radius squared; Radius is the mean
-- Radius. X, Y and Z are NULL when every location of the structure has Radius 0 (points only).
-- Parameters: none; reads every row of dbo.Location.
-- Callers: the WCF annotation service (getGraph); mapped by the EF model
-- (AnnotationContextProcedures.ApproximateStructureLocationsAsync).
-- CreateUpdateDatabase.sql creates it in DBVersion 99; keep the two bodies the same.
CREATE PROCEDURE [dbo].[ApproximateStructureLocations]
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SET NOCOUNT ON;

	select ParentID,
		SUM(VolumeX*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as X,
		SUM(VolumeY*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Y,
		SUM(Z*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Z,
		AVG(Radius) as Radius
	from dbo.Location
	group by ParentID
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ApproximateStructureLocations] TO [AnnotationPowerUser]
    AS [dbo];


GO
GRANT VIEW DEFINITION
    ON OBJECT::[dbo].[ApproximateStructureLocations] TO [AnnotationPowerUser]
    AS [dbo];

