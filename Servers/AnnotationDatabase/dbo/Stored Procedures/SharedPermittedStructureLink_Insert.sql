-- SharedPermittedStructureLink_Insert: permits links from type @SourceTypeID to type @TargetTypeID in every
-- annotation database that shares types. Calls VikingShared.dbo.PermittedStructureLink_Insert (DBVersion 112). Errors
-- (THROW): 50003 a type does not exist, 50006 this database does not share types, 50008 the rule exists.
-- Callers: gRPC PermittedStructureLinksService.CreatePermittedStructureLink and UpdatePermittedStructureLinks.
CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Insert]
	@SourceTypeID bigint, @TargetTypeID bigint, @Bidirectional bit
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_LinkInsert] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
		@TargetTypeID = @TargetTypeID, @Bidirectional = @Bidirectional;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedPermittedStructureLink_Insert] TO [AnnotationPowerUser]
    AS [dbo];
