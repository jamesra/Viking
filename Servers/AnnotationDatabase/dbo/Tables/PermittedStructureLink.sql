CREATE TABLE [dbo].[PermittedStructureLink] (
    [SourceTypeID]  BIGINT NOT NULL,
    [TargetTypeID]  BIGINT NOT NULL,
    [Bidirectional] BIT    NOT NULL,
    CONSTRAINT [PK_PermittedStructureLink] PRIMARY KEY CLUSTERED ([SourceTypeID] ASC, [TargetTypeID] ASC),
    CONSTRAINT [FK_PermittedStructureLink_SourceType] FOREIGN KEY ([SourceTypeID]) REFERENCES [dbo].[StructureType] ([ID]),
    CONSTRAINT [FK_PermittedStructureLink_TargetType] FOREIGN KEY ([TargetTypeID]) REFERENCES [dbo].[StructureType] ([ID]),
    CONSTRAINT [PermittedStructureLink_source_target_unique] UNIQUE NONCLUSTERED ([SourceTypeID] ASC, [TargetTypeID] ASC)
);

GO
-- PermittedStructureLink_SharedOnly: refuses every change of PermittedStructureLink that does not come from the VikingShared catalog procedures, which set the
-- session flag Viking.StructureTypeSync while they copy a change into each member (DBVersion 112).
-- Use dbo.SharedPermittedStructureLink_Insert, _Update or _Delete instead.
CREATE TRIGGER [dbo].[PermittedStructureLink_SharedOnly]
   ON [dbo].[PermittedStructureLink]
   AFTER INSERT, UPDATE, DELETE
AS
BEGIN
	SET NOCOUNT ON;
	IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
		RETURN;
	IF ISNULL(CAST(SESSION_CONTEXT(N'Viking.StructureTypeSync') AS int), 0) <> 1
		THROW 50007, N'PermittedStructureLink is shared by every annotation database: change it with dbo.SharedPermittedStructureLink_Insert, _Update or _Delete', 1;
END
