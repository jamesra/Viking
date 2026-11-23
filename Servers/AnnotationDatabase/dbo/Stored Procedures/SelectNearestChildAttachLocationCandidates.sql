-- SelectNearestChildAttachLocationCandidates: SelectNearestParentAttachCandidatesForLocations for every
-- location of the child structures of the given structures, skipping a given structure that has no locations.
-- Parameters: @ParentStructureIDs (integer_list), the parent structure IDs.
-- Callers: none in the services; mapped by the EF model (AnnotationContextProcedures).
-- Created on deployed databases by DBVersion 104 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectNearestChildAttachLocationCandidates]
	@ParentStructureIDs integer_list READONLY -- Parent StructureIDs who we want to find children of
AS
BEGIN 
	SET NOCOUNT ON;

    declare @ParentChildPairs [dbo].[udtParentChildLocationPairs]
	declare @AllowedZRange float
	Declare @MissingLocIDs integer_list
	set @AllowedZRange = 1

	INSERT INTO @MissingLocIDs select L.ID 
		from @ParentStructureIDs Parent
		inner join Structure Child on Child.ParentID = Parent.ID
		inner join Location L      on L.ParentID = Child.ID
		where EXISTS (SELECT ID from Location PL where PL.ParentID = Parent.ID) --Ensure parent structure has at least one location
		 
	EXEC SelectNearestParentAttachCandidatesForLocations @MissingLocIDs
END
