CREATE FUNCTION dbo.XYScale()
										RETURNS float 
										WITH SCHEMABINDING
										AS 
										-- Returns the scale in the XY axis
										BEGIN
										RETURN $(XY_SCALE_NM) END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[XYScale] TO PUBLIC
    AS [dbo];

