-- SharedStructureType_Create: adds a structure type to every annotation database that shares types; @ID returns
-- its new ID. Calls VikingShared.dbo.StructureType_Create (DBVersion 112). Errors (THROW): 50001 parent type does not
-- exist, 50002 name already used, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.CreateStructureType and Update; WCF AnnotateService.CreateStructureType and Update.
CREATE PROCEDURE [dbo].[SharedStructureType_Create]
	@ParentID bigint, @Name nvarchar(128), @Notes nvarchar(max), @MarkupType nvarchar(16), @Tags xml,
	@StructureTags xml, @Abstract bit, @Color int, @Code nvarchar(16), @HotKey char(1), @Username nvarchar(254),
	@ID bigint OUTPUT
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @Caller sysname = DB_NAME();
	EXEC [dbo].[SharedCatalog_Create] @CallerDatabase = @Caller, @ParentID = @ParentID, @Name = @Name,
		@Notes = @Notes, @MarkupType = @MarkupType, @Tags = @Tags, @StructureTags = @StructureTags,
		@Abstract = @Abstract, @Color = @Color, @Code = @Code, @HotKey = @HotKey, @Username = @Username,
		@ID = @ID OUTPUT;
END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[SharedStructureType_Create] TO [AnnotationPowerUser]
    AS [dbo];
