 CREATE PROCEDURE SplitStructure
			-- Add the parameters for the stored procedure here
			@LocationIDOfSplitStructure bigint,
			@SplitStructureID bigint OUTPUT
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			IF OBJECT_ID('tempdb..#LocationLinkPool') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID('tempdb..#LocationsInKeepSubGraph') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID('tempdb..#LocationsInSplitSubGraph') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID('tempdb..#StructureLocations') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID('tempdb..#ChildLocations') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID('tempdb..#NearestSection') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID('tempdb..#DistanceBound') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID('tempdb..#DistanceToEachStructure') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID('tempdb..#DistanceToNearestStructure') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID('tempdb..#ParentIDForChildStructure') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			set @SplitStructureID = 0
			DECLARE @KeepStructureID bigint

			set @KeepStructureID = (select ParentID from Location where ID = @LocationIDOfSplitStructure)

			SELECT A,B into #LocationLinkPool from dbo.StructureLocationLinks(@KeepStructureID) order by A

			CREATE TABLE #LocationsInSplitSubGraph(ID bigint)
			insert into #LocationsInSplitSubGraph (ID) values (@LocationIDOfSplitStructure)

			--Loop over the pool adding to the subgraph until we cannot find any more locations
			DECLARE @RowsAddedToSubgraph bigint
			set @RowsAddedToSubgraph = 1
			While @RowsAddedToSubgraph > 0
			BEGIN
				insert into #LocationsInSplitSubGraph (ID)
					Select B as ID from #LocationLinkPool where A in (select ID from #LocationsInSplitSubGraph)
					union
					Select A as ID from #LocationLinkPool where B in (select ID from #LocationsInSplitSubGraph)

				set @RowsAddedToSubgraph = @@ROWCOUNT

				--Remove links we have already added
				delete LLP from #LocationLinkPool LLP
				join #LocationsInSplitSubGraph SA ON SA.ID = LLP.A
				join #LocationsInSplitSubGraph SB ON SB.ID = LLP.B
			END

			select ID into #LocationsInKeepSubGraph from Location where ParentID = @KeepStructureID AND ID not in (select ID from #LocationsInSplitSubGraph)

			IF ((select COUNT(ID) from #LocationsInKeepSubGraph) = 0)
				THROW 50000, N'The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again', 1;

			--We have built the list of annotations to be used for the old and new structure.  Create a new structure for the split and capture the ID
			--The new structure's Notes record the split, after any notes copied from the kept structure (DBVersion 110).
			--SplitStructure gets no user name from its callers, so the line names the SQL login that ran it.
			DECLARE @SplitLine nvarchar(400) = '*****SPLIT FROM ' + CONVERT(nvarchar(80), @KeepStructureID)
				+ ' at ' + CONVERT(nvarchar(19), getutcdate(), 120) + ' UTC by SQL login ' + ISNULL(SUSER_SNAME(), N'unknown') + '*****'

			INSERT INTO Structure (TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified)
				SELECT TypeID,
					CASE WHEN Notes IS NULL OR Notes = N'' THEN @SplitLine ELSE Notes + CHAR(13) + CHAR(10) + @SplitLine END,
					Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified from Structure S where
					S.ID = @KeepStructureID
			set @SplitStructureID = SCOPE_IDENTITY()

			--Status tags describe the original cell's tracing, not the piece split off (DBVersion 107).
			update Structure set Tags.modify('delete /Structure/Attrib[lower-case(string(@Name)) = "done" or lower-case(string(@Name)) = "in progress"]')
				where ID = @SplitStructureID AND Tags is not NULL

			--Volume pixels per section, so section differences and XY distances can be combined (DBVersion 108).
			DECLARE @SectionPixels float = dbo.ZScale() / dbo.XYScale()

			select L.VolumeShape, L.Z, L.ID, @KeepStructureID as ParentID into #StructureLocations
			FROM Location L
			JOIN #LocationsInKeepSubGraph KL ON KL.ID = L.ID
			WHERE L.VolumeShape is not NULL
			UNION ALL
			select L.VolumeShape, L.Z, L.ID, @SplitStructureID as ParentID FROM Location L
			JOIN #LocationsInSplitSubGraph SL ON SL.ID = L.ID
			WHERE L.VolumeShape is not NULL

			CREATE CLUSTERED INDEX IX_StructureLocations_Z ON #StructureLocations (Z)

			select L.ID as LocationID, L.ParentID as StructureID, L.Z, L.VolumeShape into #ChildLocations
				from Location L
				where L.ParentID in (select ID from Structure where ParentID = @KeepStructureID) AND L.VolumeShape is not NULL

			--The nearest section that holds a location of either part, for each child location
			select CL.LocationID, MIN(ABS(SZ.Z - CL.Z)) as SectionDelta into #NearestSection
				from #ChildLocations CL
				cross join (select distinct Z from #StructureLocations) SZ
				group by CL.LocationID

			--An upper bound on each child location's nearest distance: the nearest part location on that section
			select CL.LocationID,
				MIN(SQRT(SQUARE(SL.VolumeShape.STDistance(CL.VolumeShape)) + SQUARE(NS.SectionDelta * @SectionPixels))) as Bound
				into #DistanceBound
				from #ChildLocations CL
				join #NearestSection NS ON NS.LocationID = CL.LocationID
				join #StructureLocations SL ON SL.Z = CL.Z - NS.SectionDelta OR SL.Z = CL.Z + NS.SectionDelta
				group by CL.LocationID

			--Nearest distance from each child to each part, measuring only sections within the bound
			select CL.StructureID as StructureID, SL.ParentID as NewParentID,
				MIN(SQRT(SQUARE(SL.VolumeShape.STDistance(CL.VolumeShape)) + SQUARE((SL.Z - CL.Z) * @SectionPixels))) as Distance
				INTO #DistanceToEachStructure
				from #ChildLocations CL
				join #DistanceBound DB ON DB.LocationID = CL.LocationID
				join #StructureLocations SL ON SL.Z BETWEEN CL.Z - (DB.Bound / @SectionPixels) - 0.001 AND CL.Z + (DB.Bound / @SectionPixels) + 0.001
				group by CL.StructureID, SL.ParentID

			select SD.StructureID as StructureID, MIN(SD.Distance) as Distance
			INTO #DistanceToNearestStructure from #DistanceToEachStructure SD
			group by SD.StructureID

			--The part at the nearest distance; a tie goes to the kept structure
			select SD.StructureID as StructureID,
				CASE WHEN MIN(CASE WHEN SD.NewParentID = @KeepStructureID THEN 0 ELSE 1 END) = 0
					THEN @KeepStructureID ELSE @SplitStructureID END as NewParentID
			into #ParentIDForChildStructure from #DistanceToEachStructure SD
			join #DistanceToNearestStructure SN ON SN.StructureID = SD.StructureID AND SN.Distance = SD.Distance
			group by SD.StructureID

			update Location set ParentID = @SplitStructureID
			FROM Location L
				INNER JOIN #LocationsInSplitSubGraph LS ON LS.ID = L.ID

			update Structure set ParentID = PCS.NewParentID
			FROM Structure S
				JOIN #ParentIDForChildStructure PCS ON S.ID = PCS.StructureID
				WHERE PCS.NewParentID = @SplitStructureID

			IF OBJECT_ID('tempdb..#LocationLinkPool') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID('tempdb..#LocationsInKeepSubGraph') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID('tempdb..#LocationsInSplitSubGraph') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID('tempdb..#StructureLocations') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID('tempdb..#ChildLocations') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID('tempdb..#NearestSection') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID('tempdb..#DistanceBound') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID('tempdb..#DistanceToEachStructure') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID('tempdb..#DistanceToNearestStructure') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID('tempdb..#ParentIDForChildStructure') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			RETURN 0
		END   