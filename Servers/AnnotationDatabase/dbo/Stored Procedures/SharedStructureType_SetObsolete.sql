-- SharedStructureType_SetObsolete: marks structure type @ID obsolete (@Obsolete = 1) or current (0) in every
-- annotation database that shares types; types are never deleted. Calls VikingShared.dbo.StructureType_SetObsolete
-- (DBVersion 112). Errors (THROW): 50003 type does not exist, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.Update (delete rows); WCF AnnotateService.Update (delete rows).
CREATE PROCEDURE [dbo].[SharedStructureType_SetObsolete]
	@ID bigint, @Obsolete bit, @Username nvarchar(254)
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_SetObsolete] @CallerDatabase = @Caller, @ID = @ID, @Obsolete = @Obsolete,
		@Username = @Username;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedStructureType_SetObsolete] TO [AnnotationPowerUser]
    AS [dbo];
