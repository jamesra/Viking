CREATE FUNCTION dbo.ZScale()
										RETURNS float 
										WITH SCHEMABINDING
										AS 
										-- Returns the scale in the Z axis
										BEGIN
										RETURN $(Z_SCALE_NM) END
GO
GRANT EXECUTE
    ON OBJECT::[dbo].[ZScale] TO PUBLIC
    AS [dbo];

