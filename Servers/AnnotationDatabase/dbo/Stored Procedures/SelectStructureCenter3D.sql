-- SelectStructureCenter3D: StructureCenters3D for each given structure: StructureID and the weighted centre X, Y and Z
-- of its locations. An ID with no locations gets no row.
-- Parameters: @IDs (integer_list), the structure IDs.
-- Callers: none in the services; Servers/SQL/InDevelopment scripts (INSERT ... EXECUTE).
-- Created on deployed databases by DBVersion 103 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectStructureCenter3D](
	@IDs integer_list READONLY
	)
AS
BEGIN
	SET NOCOUNT ON;

	select C.StructureID, C.X, C.Y, C.Z
		from @IDs I
		cross apply (select * from dbo.StructureCenters3D() where StructureID = I.ID) C
END
