			CREATE PROCEDURE SplitStructureAtLocationLink
				@LocationIDOfKeepStructure bigint,
				@LocationIDOfSplitStructure bigint,
				@SplitStructureID bigint OUTPUT
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;
	
				set @SplitStructureID = 0

				--Ensure that the location IDs of the keep and split locations are a location link.  Remove the link and continue;
				IF (0 = (select COUNT(A) from LocationLink where (A = @LocationIDOfKeepStructure AND B = @LocationIDOfSplitStructure) OR 
														  (B = @LocationIDOfKeepStructure AND A = @LocationIDOfSplitStructure)))
					THROW 50000, N'The Split and Keep Location IDs must be linked', 1;

				BEGIN TRY
					BEGIN TRANSACTION split

						Delete LocationLink where (A = @LocationIDOfKeepStructure AND B = @LocationIDOfSplitStructure) OR 
													   (B = @LocationIDOfKeepStructure AND A = @LocationIDOfSplitStructure)
						Exec SplitStructure @LocationIDOfSplitStructure, @SplitStructureID OUTPUT

						--Another chain of links can still join the two locations (a loop through other sections). SplitStructure
						--then moves the keep location as well, and the whole cell would take the new ID.
						IF ((select ParentID from Location where ID = @LocationIDOfKeepStructure) = @SplitStructureID)
							THROW 50000, N'The keep and split locations are still joined by another chain of location links. Remove a link in that chain as well, then split again', 1;

					COMMIT TRANSACTION split
				END TRY
				BEGIN CATCH
					--Undo the deleted link and any partial split, then report the error to the caller.
					IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
					set @SplitStructureID = 0;
					THROW;
				END CATCH

			END 