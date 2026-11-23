-- Candidate attachments of a child location to a location of its structure's parent structure; the result shape of
-- the SelectNearestParentAttach* procedures, which fill a variable of this type.
-- Created on deployed databases by DBVersion 104 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE TYPE [dbo].[udtParentChildLocationPairs] AS TABLE (
    [ChildLocationID]   BIGINT NOT NULL,
    [ChildStructureID]  BIGINT NOT NULL,
    [ParentLocationID]  BIGINT NOT NULL,
    [ParentStructureID] BIGINT NOT NULL,
    PRIMARY KEY CLUSTERED ([ChildLocationID] ASC, [ParentLocationID] ASC),
    INDEX [ChildLocationID_idx] ([ChildLocationID]),
    INDEX [ChildStructureID_idx] ([ChildStructureID]),
    INDEX [ParentLocationID_idx] ([ParentLocationID]),
    INDEX [ParentStructureID_idx] ([ParentStructureID]));
