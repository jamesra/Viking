 CREATE FUNCTION [dbo].[ufnStructureVolume]
			(
				-- Add the parameters for the function here
				@StructureID bigint
			)
			RETURNS float
			WITH SCHEMABINDING
			AS
			BEGIN
				-- Volume of the structure in nm^3: the summed areas of its location shapes in mosaic space (pixels^2),
				-- times the pixel area in nm^2 (XYScale squared), times the section thickness in nm (ZScale).
				-- NULL when the structure has no locations. (CreateUpdateDatabase.sql DBVersion 105.)
				declare @Volume float
				declare @VolumeScalar float
				set @VolumeScalar = dbo.XYScale() * dbo.XYScale() * dbo.ZScale()

				select top 1 @Volume = sum(MosaicShape.STArea()) * @VolumeScalar from dbo.Location 
				where ParentID = @StructureID
				group by ParentID
	  
				-- Return the result of the function
				RETURN @Volume 
			END