-- SharedPermittedStructureLink_Update: sets Bidirectional on a permitted link in every annotation database that
-- shares types. Calls VikingShared.dbo.PermittedStructureLink_Update (DBVersion 112). Errors (THROW): 50006 this
-- database does not share types, 50009 the rule does not exist.
-- Callers: gRPC PermittedStructureLinksService.UpdatePermittedStructureLinks.
CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Update]
	@SourceTypeID bigint, @TargetTypeID bigint, @Bidirectional bit
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_LinkUpdate] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
		@TargetTypeID = @TargetTypeID, @Bidirectional = @Bidirectional;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedPermittedStructureLink_Update] TO [AnnotationPowerUser]
    AS [dbo];
