-- StructureCenters3D: one row per structure that has locations: the volume-space X and Y and the Z of its
-- locations, each location weighted by its MosaicShape area (polygons) or length (lines); points weigh 0.
-- A structure whose weights are all 0 gets X, Y and Z 0.
-- Filter on StructureID; without a filter it reads every row of dbo.Location. For a list of IDs use CROSS APPLY, so
-- each ID is one index seek.
-- Callers: WeightedStructureCenters3D, ufnWeightedStructureCentroidXY, ufnWeightedStructureCentroidZ,
-- SelectChildStructureCenters3D, SelectStructureCenter3D, SelectStructureCenters3D.
-- Created on deployed databases by DBVersion 97 of Servers/SQL/DatabaseCreateUpdate/CreateUpdateDatabase.sql.
CREATE FUNCTION [dbo].[StructureCenters3D]()
RETURNS TABLE
AS
RETURN
(
	SELECT W.ParentID AS StructureID,
		ISNULL(SUM(W.VolumeX * W.[Weight]) / NULLIF(SUM(W.[Weight]), 0), 0) AS X,
		ISNULL(SUM(W.VolumeY * W.[Weight]) / NULLIF(SUM(W.[Weight]), 0), 0) AS Y,
		ISNULL(SUM(W.Z * W.[Weight]) / NULLIF(SUM(W.[Weight]), 0), 0) AS Z
	FROM (SELECT L.ParentID, L.VolumeX, L.VolumeY, L.Z, A.[Weight]
		  FROM dbo.Location L
		  -- MAX over the weight and 0 is the weight. The aggregate makes SQL Server measure each shape once; as a plain
		  -- column the shape is measured again for every SUM, more than three times slower on RC1.
		  CROSS APPLY (SELECT MAX(V.[Weight]) AS [Weight] FROM (VALUES
			(CASE L.VolumeShape.STDimension()
				WHEN 1 THEN L.MosaicShape.STLength()
				WHEN 2 THEN L.MosaicShape.STArea()
				ELSE 0
			END), (0)) AS V([Weight])) AS A) AS W
	GROUP BY W.ParentID
)
