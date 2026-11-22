-- SelectStructureCenters3D: SelectStructureCenter3D for every structure that has locations, one
-- row each.
-- Parameters: none; reads every row of dbo.Location.
-- Callers: none in the services.
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set
-- reaches the client.
-- Created on deployed databases by DBVersion 103 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE PROCEDURE [dbo].[SelectStructureCenters3D]
AS
BEGIN
	SET NOCOUNT ON;

	declare @TotalArea TABLE(
		StructureID bigint NOT NULL PRIMARY KEY,
		TotalArea float NOT NULL
	);
	  
	DECLARE @StructureLocations TABLE(
		StructureID bigint NOT NULL,
		Area Float NOT NULL,
		X Float NOT NULL,
		Y Float NOT NULL,
		Z Float NOT NULL
	);

	DECLARE @StructureLocationWeights TABLE(
		StructureID bigint NOT NULL,
		[Weight] Float NOT NULL,
		X Float NOT NULL,
		Y Float NOT NULL,
		Z Float NOT NULL
	);
	  
	insert into @StructureLocations 
		select L.ParentID as StructureID, 
			case L.VolumeShape.STDimension()
				when 0 then 0
				when 1 then L.MosaicShape.STLength()
				when 2 then L.MosaicShape.STArea()
				else 0
			end as Area,
			L.VolumeX as X,
			L.VolumeY as Y,
			L.Z as Z 
		from Location L  

	insert into @TotalArea 
		Select L.StructureID as StructureID, SUM(L.Area) as TotalArea 
		from @StructureLocations L
		group by L.StructureID

	
	insert into @StructureLocationWeights
		select SL.StructureID, 
			CASE 
				WHEN A.TotalArea > 0 THEN SL.Area / A.TotalArea
				ELSE 0
			END as [Weight],
			SL.X, SL.Y, SL.Z
			from @StructureLocations SL
			inner join @TotalArea A ON A.StructureID = SL.StructureID

	select SLW.StructureID as StructureID, SUM(SLW.X * SLW.[Weight]) as X,  SUM(SLW.Y * SLW.[Weight]) as Y,  SUM(SLW.Z * SLW.[Weight]) as Z 
		from @StructureLocationWeights SLW
		group by SLW.StructureID 
END
