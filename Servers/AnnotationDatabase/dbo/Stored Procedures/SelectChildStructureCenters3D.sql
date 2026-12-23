-- SelectChildStructureCenters3D: StructureCenters3D for every structure that has a parent structure: StructureID and
-- the weighted centre X, Y and Z of its locations.
-- Parameters: none; reads every location of every structure with a ParentID.
-- Callers: AnnotationContextProcedures.SelectChildStructureCenters3DAsync (EF Core); no service calls it.
-- Created on deployed databases by DBVersion 100 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectChildStructureCenters3D]
AS
BEGIN
	SET NOCOUNT ON;

	select C.StructureID, C.X, C.Y, C.Z
		from dbo.StructureCenters3D() C
		inner join Structure S ON S.ID = C.StructureID
		where S.ParentID is not NULL
END
