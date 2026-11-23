-- SelectNearestParentAttachLocationCandidates: SelectNearestParentAttachCandidatesForLocations for every
-- location of the given structures, skipping a structure with no parent or whose parent has no locations.
-- Parameters: @ChildStructureIDs (integer_list), the child structure IDs.
-- Callers: none in the services; mapped by the EF model (AnnotationContextProcedures).
-- Created on deployed databases by DBVersion 104 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectNearestParentAttachLocationCandidates]
	@ChildStructureIDs integer_list READONLY -- Parent StructureIDs who we want to find children of
AS
BEGIN 
	SET NOCOUNT ON;

    declare @ParentChildPairs [dbo].[udtParentChildLocationPairs]
	declare @AllowedZRange float
	declare @MissingLocIDs integer_list
	set @AllowedZRange = 1

	INSERT INTO @MissingLocIDs select L.ID 
		from @ChildStructureIDs ChildID
		inner join Structure Child  on Child.ID = ChildID.ID
		inner join Structure Parent on Child.ParentID = Parent.ID
		inner join Location L      on L.ParentID = Child.ID
		where EXISTS (SELECT ID from Location PL where PL.ParentID = Parent.ID) --Ensure parent structure has at least one location
		 
	EXEC SelectNearestParentAttachCandidatesForLocations @MissingLocIDs
END
