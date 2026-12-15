-- SharedStructureType_Update: replaces the editable fields of structure type @ID in every annotation database
-- that shares types. Calls VikingShared.dbo.StructureType_Update (DBVersion 112). Errors (THROW): 50001 parent type
-- does not exist, 50002 name already used, 50003 type does not exist, 50004 the parent is the type or one of its
-- descendants, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.Update; WCF AnnotateService.Update.
CREATE PROCEDURE [dbo].[SharedStructureType_Update]
	@ID bigint, @ParentID bigint, @Name nvarchar(128), @Notes nvarchar(max), @MarkupType nvarchar(16), @Tags xml,
	@StructureTags xml, @Abstract bit, @Color int, @Code nvarchar(16), @HotKey char(1), @Username nvarchar(254)
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_Update] @CallerDatabase = @Caller, @ID = @ID, @ParentID = @ParentID, @Name = @Name,
		@Notes = @Notes, @MarkupType = @MarkupType, @Tags = @Tags, @StructureTags = @StructureTags,
		@Abstract = @Abstract, @Color = @Color, @Code = @Code, @HotKey = @HotKey, @Username = @Username;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedStructureType_Update] TO [AnnotationPowerUser]
    AS [dbo];
