-- SharedPermittedStructureLink_Delete: removes a permitted link from every annotation database that shares
-- types. Calls VikingShared.dbo.PermittedStructureLink_Delete (DBVersion 112). Errors (THROW): 50006 this database does
-- not share types, 50009 the rule does not exist.
-- Callers: gRPC PermittedStructureLinksService.UpdatePermittedStructureLinks.
CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Delete]
	@SourceTypeID bigint, @TargetTypeID bigint
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_LinkDelete] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
		@TargetTypeID = @TargetTypeID;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedPermittedStructureLink_Delete] TO [AnnotationPowerUser]
    AS [dbo];
