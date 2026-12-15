-- Synonyms for the VikingShared catalog procedures (DBVersion 112). The volume procedures dbo.SharedStructureType_* and
-- dbo.SharedPermittedStructureLink_* call the catalog through these, so a renamed catalog is one synonym change.
CREATE SYNONYM [dbo].[SharedCatalog_Create] FOR [VikingShared].[dbo].[StructureType_Create];
GO
CREATE SYNONYM [dbo].[SharedCatalog_Update] FOR [VikingShared].[dbo].[StructureType_Update];
GO
CREATE SYNONYM [dbo].[SharedCatalog_SetObsolete] FOR [VikingShared].[dbo].[StructureType_SetObsolete];
GO
CREATE SYNONYM [dbo].[SharedCatalog_LinkInsert] FOR [VikingShared].[dbo].[PermittedStructureLink_Insert];
GO
CREATE SYNONYM [dbo].[SharedCatalog_LinkUpdate] FOR [VikingShared].[dbo].[PermittedStructureLink_Update];
GO
CREATE SYNONYM [dbo].[SharedCatalog_LinkDelete] FOR [VikingShared].[dbo].[PermittedStructureLink_Delete];
GO
