
		CREATE PROCEDURE DeepDeleteStructure
		@DeleteID bigint
		AS
		BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		if OBJECT_ID('tempdb..#StructuresToDelete') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END

		create table #StructuresToDelete (ID bigint NOT NULL PRIMARY KEY)

		insert into #StructuresToDelete (ID) select ID from Structure where ID = @DeleteID

		-- Add the next level down until a pass finds none. The NOT EXISTS skips structures already collected, so a
		-- ParentID cycle ends.
		while @@ROWCOUNT > 0
		BEGIN
			insert into #StructuresToDelete (ID)
			select S.ID from Structure S
			where S.ParentID in (Select ID From #StructuresToDelete)
			  and not exists (select 1 from #StructuresToDelete D where D.ID = S.ID)
		END

		delete from LocationLink
		where A in
		(
		Select ID from Location
		where ParentID in (Select ID From #StructuresToDelete) )

		delete from LocationLink
		where B in
		(
		Select ID from Location where ParentID in (Select ID From #StructuresToDelete) )

		delete from Location
		where ParentID in (Select ID From #StructuresToDelete)

		delete from StructureLink where SourceID in (Select ID From #StructuresToDelete) or TargetID in (Select ID From #StructuresToDelete)

		-- One statement: FK_Structure_Structure is checked once all the rows are gone, so the order inside the
		-- chain does not matter.
		delete from Structure
		where ID in (Select ID From #StructuresToDelete)

		if OBJECT_ID('tempdb..#StructuresToDelete') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END
	END
