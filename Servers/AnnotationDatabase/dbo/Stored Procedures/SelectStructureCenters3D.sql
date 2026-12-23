-- SelectStructureCenters3D: StructureCenters3D for every structure that has locations, one row each.
-- Parameters: none; reads every row of dbo.Location.
-- Callers: none in the services.
-- Created on deployed databases by DBVersion 103 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectStructureCenters3D]
AS
BEGIN
	SET NOCOUNT ON;

	select StructureID, X, Y, Z from dbo.StructureCenters3D()
END
