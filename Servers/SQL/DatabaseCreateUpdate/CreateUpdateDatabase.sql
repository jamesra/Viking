/**** The script is run unedited; everything it needs is a sqlcmd variable (sqlcmd -v NAME=value, or in SSMS
**** Query > SQLCMD Mode with :setvar NAME value at the very top). Every run needs:
****   $(DATABASE_NAME)      = name of the database to create or upgrade (e.g. RC3)
**** A NEW database also needs:
****   $(DATABASE_DIRECTORY) = folder for its files, with the trailing slash (e.g. C:\Databases\); the files go in
****                           a subfolder named after the database
****   $(XY_SCALE_NM)        = nm per mosaic pixel            (RC1: 2.176)
****   $(Z_SCALE_NM)         = section thickness in nm         (RC1: 70)
**** The scale is used by every area, volume and 3D distance. A server without the security and Matlab logins also
**** needs SECURITY_LOGIN_PASSWORD and MATLAB_LOGIN_PASSWORD (see below).
**** Example: sqlcmd -S <server> -i CreateUpdateDatabase.sql -v DATABASE_NAME=RC3 DATABASE_DIRECTORY=C:\Databases\
****          XY_SCALE_NM=2.176 Z_SCALE_NM=70
**** A missing variable stops the script before it does anything.
*/
DECLARE @DATABASE_NAME VARCHAR(100)
SET @DATABASE_NAME = '$(DATABASE_NAME)'
DECLARE @DATABASE_DIRECTORY VARCHAR(100)
SET @DATABASE_DIRECTORY = N'$(DATABASE_DIRECTORY)'
DECLARE @QUERY VARCHAR(8000)

/* An unset sqlcmd variable stays as its reference text, so it shows up as a name starting with a dollar sign and a bracket. SET NOEXEC ON then
   skips every later batch. The folder is needed only when the database doesn't exist yet. */
IF LEFT(@DATABASE_NAME, 2) = N'$' + N'('
	OR (DB_ID(@DATABASE_NAME) IS NULL AND LEFT(@DATABASE_DIRECTORY, 2) = N'$' + N'(')
BEGIN
	RAISERROR(N'Set the sqlcmd variable DATABASE_NAME, and DATABASE_DIRECTORY for a new database (sqlcmd -v, or :setvar in SQLCMD mode). Nothing was run.', 16, 1)
	SET NOEXEC ON
END

/* A new database needs the volume's scale: sqlcmd variables XY_SCALE_NM (nm per mosaic pixel, e.g. 2.176 for RC1) and
   Z_SCALE_NM (section thickness in nm, e.g. 70 for RC1), given with sqlcmd -v or :setvar in SSMS SQLCMD mode. DBVersion
   39 bakes them into dbo.XYScale() and dbo.ZScale(), which every area, volume and 3D distance uses. There is no default:
   a wrong one silently gives wrong measurements. A database that already ran step 39 keeps its functions and needs
   neither variable. An unset variable stays as its reference text, which TRY_CONVERT rejects; SET NOEXEC ON then skips
   every later batch. */
DECLARE @NeedsScale bit = 1
IF OBJECT_ID(QUOTENAME(@DATABASE_NAME) + N'.dbo.DBVersion', N'U') IS NOT NULL
	EXEC sp_executesql N'IF EXISTS (SELECT 1 FROM [$(DATABASE_NAME)].dbo.DBVersion WHERE DBVersionID = 39) SET @n = 0',
		N'@n bit OUTPUT', @n = @NeedsScale OUTPUT
IF @NeedsScale = 1 AND NOT (ISNULL(TRY_CONVERT(float, N'$(XY_SCALE_NM)'), 0) > 0 AND ISNULL(TRY_CONVERT(float, N'$(Z_SCALE_NM)'), 0) > 0)
BEGIN
	RAISERROR(N'A new database needs sqlcmd variables XY_SCALE_NM and Z_SCALE_NM (positive numbers in nm; sqlcmd -v or :setvar). Nothing was run.', 16, 1)
	SET NOEXEC ON
END

USE [master]

/* Create the standard user accounts if they do not exist. Their passwords are sqlcmd variables with no default:
     sqlcmd ... -v SECURITY_LOGIN_PASSWORD="..." MATLAB_LOGIN_PASSWORD="..."
   (SSMS: Query > SQLCMD Mode, then :setvar each one at the top.) Never commit a password here.
   sqlcmd only warns about an undefined variable and leaves the reference text in place, which would become the
   password, so an unset one stops the script here: SET NOEXEC ON skips every later batch. A server that already has
   a login needs no password for it, so upgrades need neither. */
IF (NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = 'security') AND LEFT(N'$(SECURITY_LOGIN_PASSWORD)', 2) = N'$' + N'(')
   OR (NOT EXISTS (SELECT 1 FROM sys.sql_logins WHERE name = 'Matlab') AND LEFT(N'$(MATLAB_LOGIN_PASSWORD)', 2) = N'$' + N'(')
BEGIN
    RAISERROR(N'Set the sqlcmd variables SECURITY_LOGIN_PASSWORD and MATLAB_LOGIN_PASSWORD (sqlcmd -v, or :setvar in SQLCMD mode). Nothing was run.', 16, 1)
    SET NOEXEC ON
END

IF NOT EXISTS(SELECT name FROM sys.sql_logins WHERE name = 'security')
BEGIN
    CREATE LOGIN [security] WITH PASSWORD = N'$(SECURITY_LOGIN_PASSWORD)'
END

IF NOT EXISTS(SELECT name FROM sys.sql_logins WHERE name = 'Matlab')
BEGIN
    CREATE LOGIN [Matlab] WITH PASSWORD = N'$(MATLAB_LOGIN_PASSWORD)'
END

/* Create the database in its initial conifiguration if it doesn't exist */

IF OBJECT_ID(N'tempdb..#UpdateVariables', N'U') IS NOT NULL 
BEGIN
	DROP TABLE #UpdateVariables;
END
	
CREATE TABLE #UpdateVariables ([Name] VARCHAR(100), [Value] VARCHAR(4000));
INSERT INTO #UpdateVariables Values ('DatabaseName', @DATABASE_NAME);
INSERT INTO #UpdateVariables Values ('DatabasePath', @DATABASE_DIRECTORY);

IF OBJECT_ID(N'tempdb..#UpdateVars', N'U') IS NOT NULL 
BEGIN
	DROP TABLE #UpdateVars;
END
	
CREATE TABLE #UpdateVars ([Version] VARCHAR(100));
INSERT INTO #UpdateVars Values (@DATABASE_NAME);

DECLARE @db_id VARCHAR(100);
SET @db_id = db_id(@DATABASE_NAME)

print @db_id


IF @db_id IS NULL
BEGIN
	print N'Database does not exist, creating...' 
	
	declare @Path varchar(512)
	set @Path = @DATABASE_DIRECTORY + @DATABASE_NAME + N'\'

	EXEC master.dbo.xp_create_subdir @Path
	
	/****** Object:  Database [$(DATABASE_NAME)]    Script Date: 06/14/2011 13:13:50 ******/
	CREATE DATABASE [$(DATABASE_NAME)] ON  PRIMARY 
		( NAME = N'$(DATABASE_NAME)', FILENAME = N'$(DATABASE_DIRECTORY)$(DATABASE_NAME)\$(DATABASE_NAME).mdf' , SIZE = 4096KB , MAXSIZE = UNLIMITED, FILEGROWTH = 1024KB )
		 LOG ON 
		( NAME = N'$(DATABASE_NAME)_log', FILENAME = N'$(DATABASE_DIRECTORY)$(DATABASE_NAME)\$(DATABASE_NAME)_log.ldf' , SIZE = 4096KB , MAXSIZE = 2048GB , FILEGROWTH = 10%)
		
	ALTER DATABASE [$(DATABASE_NAME)] SET COMPATIBILITY_LEVEL = 100
	
	IF (1 = FULLTEXTSERVICEPROPERTY('IsFullTextInstalled'))
	begin
		EXEC [$(DATABASE_NAME)].[dbo].[sp_fulltext_database] @action = 'enable'
	end
	
	ALTER DATABASE [$(DATABASE_NAME)] SET ANSI_NULL_DEFAULT OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET ANSI_NULLS OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET ANSI_PADDING ON
	ALTER DATABASE [$(DATABASE_NAME)] SET ANSI_WARNINGS OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET ARITHABORT OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET AUTO_CLOSE OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET AUTO_CREATE_STATISTICS ON
	ALTER DATABASE [$(DATABASE_NAME)] SET AUTO_SHRINK OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET AUTO_UPDATE_STATISTICS ON
	ALTER DATABASE [$(DATABASE_NAME)] SET CURSOR_CLOSE_ON_COMMIT OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET CURSOR_DEFAULT  GLOBAL
	ALTER DATABASE [$(DATABASE_NAME)] SET CONCAT_NULL_YIELDS_NULL OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET NUMERIC_ROUNDABORT OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET QUOTED_IDENTIFIER OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET RECURSIVE_TRIGGERS OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET  DISABLE_BROKER
	ALTER DATABASE [$(DATABASE_NAME)] SET AUTO_UPDATE_STATISTICS_ASYNC OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET DATE_CORRELATION_OPTIMIZATION OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET TRUSTWORTHY OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET ALLOW_SNAPSHOT_ISOLATION OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET PARAMETERIZATION SIMPLE
	ALTER DATABASE [$(DATABASE_NAME)] SET READ_COMMITTED_SNAPSHOT OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET HONOR_BROKER_PRIORITY OFF
	ALTER DATABASE [$(DATABASE_NAME)] SET  READ_WRITE
	ALTER DATABASE [$(DATABASE_NAME)] SET RECOVERY SIMPLE
	ALTER DATABASE [$(DATABASE_NAME)] SET  MULTI_USER
	ALTER DATABASE [$(DATABASE_NAME)] SET PAGE_VERIFY CHECKSUM
	ALTER DATABASE [$(DATABASE_NAME)] SET DB_CHAINING OFF
	
	print N'Created Database...' 
	INSERT INTO #UpdateVars Values (DB_ID(N'CreateTables'));
END

GO 

USE [$(DATABASE_NAME)]
GO

ALTER DATABASE [$(DATABASE_NAME)] SET COMPATIBILITY_LEVEL = 150; --Ensure we are using a recent DB version, needs to be at least 130 for STRING_SPLIT to be available
GO
--------------------------------------------
--- CREATE MEM OPTIMIZED FILEGROUP AND FILES
--------------------------------------------

if not exists (select * from sys.filegroups where name = 'MemOptimizedData')
BEGIN
	DECLARE @DATABASE_NAME varchar(100)	
	SELECT @DATABASE_NAME = UV.Value from #UpdateVariables UV where UV.Name = 'DatabaseName' 

	DECLARE @QUERY nvarchar(4000)
	SET @QUERY = 'ALTER DATABASE [' + @DATABASE_NAME + '] ' + 'ADD FILEGROUP MemOptimizedData CONTAINS MEMORY_OPTIMIZED_DATA'
	Print N'Add filegroup and file for memory optimized tables'
	EXEC(@QUERY)
END
GO 

DECLARE @DB_MEM_FILEGROUP varchar(255)
DECLARE @DATABASE_NAME varchar(255)
SELECT @DATABASE_NAME = UV.Value from #UpdateVariables UV where UV.Name = 'DatabaseName' 
DECLARE @DB_DIRECTORY varchar(255)
SELECT @DB_DIRECTORY = N'$(DATABASE_DIRECTORY)' --UV.Value from #UpdateVariables UV where UV.Name = 'DatabasePath'
SET @DB_MEM_FILEGROUP = @DATABASE_NAME + '_MemOptimizedData'
if not exists (select * from sys.database_files where type = 2 and data_space_id = (select data_space_id from sys.filegroups where name='MemOptimizedData'))
BEGIN
	DECLARE @QUERY varchar(1000)
	DECLARE @FILENAME varchar(100)
	SET @FILENAME = @DB_DIRECTORY + @DATABASE_NAME + '_MemOptimizedData.mdf'
	Print N'Add file for memory optimized tables: ' + @FILENAME 
	SET @QUERY = 'ALTER DATABASE [' + @DATABASE_NAME + '] ' +
					'ADD FILE (name=''' + @DB_MEM_FILEGROUP + ''', filename=''' + @FILENAME + ''') TO FILEGROUP MemOptimizedData' 
	EXEC(@QUERY)
END 

GO

----------------------------------------------

--Need to specify database owner before enabling change tracking
EXEC sp_changedbowner 'sa'
GO

/*Find out if we need to create the tables in our database*/
print N'Checking for table existence'

IF NOT EXISTS (SELECT * FROM sys.tables WHERE name = N'Location' AND type = 'U')
BEGIN 
	INSERT INTO #UpdateVars Values (N'CreateTables');
	print N'Tables are missing, creating them'
END
 
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	/****** Object:  FullTextCatalog [FullTextCatalog]    Script Date: 06/14/2011 13:13:50 ******/
	CREATE FULLTEXT CATALOG [FullTextCatalog]WITH ACCENT_SENSITIVITY = ON
	AS DEFAULT
	AUTHORIZATION [dbo]
	
	
	/****** Object:  User [security]    Script Date: 06/14/2011 13:13:50 ******/
	CREATE USER [security] FOR LOGIN [security] WITH DEFAULT_SCHEMA=[dbo]
	/****** Object:  User [Network Service]    Script Date: 06/14/2011 13:13:50 ******/
	CREATE USER [Network Service] FOR LOGIN [NT AUTHORITY\NETWORK SERVICE] WITH DEFAULT_SCHEMA=[dbo]
	/****** Object:  User [Matlab]    Script Date: 06/14/2011 13:13:50 ******/
	CREATE USER [Matlab] FOR LOGIN [Matlab] WITH DEFAULT_SCHEMA=[dbo]
	
END;
GO

DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	/****** Object:  Table [dbo].[LocationLink]    Script Date: 06/14/2011 13:13:51 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON

	
	CREATE TABLE [dbo].[LocationLink](
		[A] [bigint] NOT NULL,
		[B] [bigint] NOT NULL,
		[Username] [nchar](16) NOT NULL,
		[Created] [datetime] NOT NULL,
	 CONSTRAINT [PK_LocationLink] PRIMARY KEY CLUSTERED 
	(
		[A] ASC,
		[B] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY]
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	CREATE NONCLUSTERED INDEX [a] ON [dbo].[LocationLink] 
	(
		[A] ASC
	)
	INCLUDE ( [B]) WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	CREATE NONCLUSTERED INDEX [b] ON [dbo].[LocationLink] 
	(
		[B] ASC
	)
	INCLUDE ( [A]) WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'The convention is that A is always less than B' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'LocationLink', @level2type=N'COLUMN',@level2name=N'A'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Last username to modify the row' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'LocationLink', @level2type=N'COLUMN',@level2name=N'Username'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Row Creation Date' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'LocationLink', @level2type=N'COLUMN',@level2name=N'Created'
END	

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectAllStructureLocationLinks]    Script Date: 06/14/2011 13:13:52 ******/
	
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	CREATE PROCEDURE [dbo].[SelectAllStructureLocationLinks]
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		-- Insert statements for procedure here
		Select * from LocationLink	 
	END
	')

GO

DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	/****** Object:  Table [dbo].[Location]    Script Date: 06/14/2011 13:13:52 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON
	SET ANSI_PADDING ON
	
	CREATE TABLE [dbo].[Location](
		[ID] [bigint] IDENTITY(1,1) NOT NULL,
		[ParentID] [bigint] NOT NULL,
		[X] [float] NOT NULL,
		[Y] [float] NOT NULL,
		[Z] [float] NOT NULL,
		[Verticies] [varbinary](max) NULL,
		[Closed] [bit] NOT NULL,
		[Version] [timestamp] NOT NULL,
		[Overlay] [varbinary](max) NULL,
		[Tags] [xml] NULL,
		[VolumeX] [float] NOT NULL,
		[VolumeY] [float] NOT NULL,
		[Terminal] [bit] NOT NULL,
		[OffEdge] [bit] NOT NULL,
		[Radius] [float] NOT NULL,
		[TypeCode] [smallint] NOT NULL,
		[LastModified] [datetime] NOT NULL,
		[Created] [datetime] NOT NULL,
		[Username] [nchar](16) NOT NULL,
	 CONSTRAINT [PK_Location] PRIMARY KEY CLUSTERED 
	(
		[ID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY]
	
	/****** Object:  Table [dbo].[DeletedLocations]    Script Date: 06/14/2011 13:13:53 ******/
	CREATE TABLE [dbo].[DeletedLocations](
		[ID] [bigint] NOT NULL,
		[DeletedOn] [datetime] NOT NULL,
	 CONSTRAINT [PK_DeletedLocations] PRIMARY KEY CLUSTERED 
	(
		[ID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY]
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	SET ANSI_PADDING ON
	
	CREATE NONCLUSTERED INDEX [DeletedOn] ON [dbo].[DeletedLocations] 
	(
		[DeletedOn] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	
	CREATE NONCLUSTERED INDEX [LastModified] ON [dbo].[Location] 
	(
		[LastModified] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]

	CREATE NONCLUSTERED INDEX [ParentID] ON [dbo].[Location] 
	(
		[ParentID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	CREATE NONCLUSTERED INDEX [Z] ON [dbo].[Location] 
	(
		[Z] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Structure which we belong to' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'ParentID'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'A binary formatted series of X,Y doubles which can be specified to create polygons or lines' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Verticies'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Defines whether Vertices form a closed figure (The last vertex connects to the first)' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Closed'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'An image centered on X,Y,Z which specifies which surrounding pixels are part of location' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Overlay'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'VolumeX is the location in volume space.  It exists so that data analysis code does not need to implement transforms' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'VolumeX'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'VolumeY is the location in volume space.  It exists so that data analysis code does not need to implement transforms' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'VolumeY'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Set to true if this location is the edge of a structure and cannot be extended.' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Terminal'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'This bit is set if the structure leaves the volume at this location' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'OffEdge'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'0 = Point, 1 = Circle, 2=Ellipse, 3 =PolyLine, 4=Polygon' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'TypeCode'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Date the location was last modified' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'LastModified'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Date the location was created' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Created'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Last username to modify the row' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Username'
END

	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
	EXEC('
	/****** Object:  View [dbo].[UserActivity]    Script Date: 06/14/2011 13:13:53 ******/
	CREATE VIEW [dbo].[UserActivity]
	AS
	SELECT DISTINCT CAST(Username AS NVarchar(16)) AS Username, COUNT(ID) AS TotalModifications, MAX(LastModified) AS LastActiveDate
	FROM         dbo.Location
	GROUP BY Username
	');
	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
BEGIN
	EXEC sys.sp_addextendedproperty @name=N'MS_DiagramPane1', @value=N'[0E232FF0-B466-11cf-A24F-00AA00A3EFFF, 1.00]
	Begin DesignProperties = 
	   Begin PaneConfigurations = 
		  Begin PaneConfiguration = 0
			 NumPanes = 4
			 Configuration = "(H (1[40] 4[20] 2[20] 3) )"
		  End
		  Begin PaneConfiguration = 1
			 NumPanes = 3
			 Configuration = "(H (1 [50] 4 [25] 3))"
		  End
		  Begin PaneConfiguration = 2
			 NumPanes = 3
			 Configuration = "(H (1 [50] 2 [25] 3))"
		  End
		  Begin PaneConfiguration = 3
			 NumPanes = 3
			 Configuration = "(H (4 [30] 2 [40] 3))"
		  End
		  Begin PaneConfiguration = 4
			 NumPanes = 2
			 Configuration = "(H (1 [56] 3))"
		  End
		  Begin PaneConfiguration = 5
			 NumPanes = 2
			 Configuration = "(H (2 [66] 3))"
		  End
		  Begin PaneConfiguration = 6
			 NumPanes = 2
			 Configuration = "(H (4 [50] 3))"
		  End
		  Begin PaneConfiguration = 7
			 NumPanes = 1
			 Configuration = "(V (3))"
		  End
		  Begin PaneConfiguration = 8
			 NumPanes = 3
			 Configuration = "(H (1[56] 4[18] 2) )"
		  End
		  Begin PaneConfiguration = 9
			 NumPanes = 2
			 Configuration = "(H (1 [75] 4))"
		  End
		  Begin PaneConfiguration = 10
			 NumPanes = 2
			 Configuration = "(H (1[66] 2) )"
		  End
		  Begin PaneConfiguration = 11
			 NumPanes = 2
			 Configuration = "(H (4 [60] 2))"
		  End
		  Begin PaneConfiguration = 12
			 NumPanes = 1
			 Configuration = "(H (1) )"
		  End
		  Begin PaneConfiguration = 13
			 NumPanes = 1
			 Configuration = "(V (4))"
		  End
		  Begin PaneConfiguration = 14
			 NumPanes = 1
			 Configuration = "(V (2))"
		  End
		  ActivePaneConfig = 0
	   End
	   Begin DiagramPane = 
		  Begin Origin = 
			 Top = 0
			 Left = 0
		  End
		  Begin Tables = 
			 Begin Table = "Location"
				Begin Extent = 
				   Top = 6
				   Left = 38
				   Bottom = 114
				   Right = 189
				End
				DisplayFlags = 280
				TopColumn = 0
			 End
		  End
	   End
	   Begin SQLPane = 
	   End
	   Begin DataPane = 
		  Begin ParameterDefaults = ""
		  End
		  Begin ColumnWidths = 9
			 Width = 284
			 Width = 1500
			 Width = 1500
			 Width = 2280
			 Width = 1500
			 Width = 1500
			 Width = 1500
			 Width = 1500
			 Width = 1500
		  End
	   End
	   Begin CriteriaPane = 
		  Begin ColumnWidths = 12
			 Column = 1440
			 Alias = 1185
			 Table = 1170
			 Output = 720
			 Append = 1400
			 NewValue = 1170
			 SortType = 1350
			 SortOrder = 1410
			 GroupBy = 1350
			 Filter = 1350
			 Or = 1350
			 Or = 1350
			 Or = 1350
		  End
	   End
	End
	' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'VIEW',@level1name=N'UserActivity'
	
	EXEC sys.sp_addextendedproperty @name=N'MS_DiagramPaneCount', @value=1 , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'VIEW',@level1name=N'UserActivity'

END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')

IF @db_id IS NOT NULL
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectSectionLocationsAndLinks]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	CREATE PROCEDURE [dbo].[SelectSectionLocationsAndLinks]
		-- Add the parameters for the stored procedure here
		@Z float,
		@QueryDate datetime
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
		
		IF @QueryDate IS NOT NULL
			Select * from Location 
			where Z = @Z AND LastModified >= @QueryDate
		ELSE
			Select * from Location 
			where Z = @Z	
			
		IF @QueryDate IS NOT NULL
			-- Insert statements for procedure here
			Select * from LocationLink
			 WHERE (
						(A in 
							(SELECT ID
								FROM [dbo].[Location]
								WHERE Z = @Z
							)
						)
						OR
						(B in 
							(SELECT ID
								FROM [dbo].[Location]
								WHERE Z = @Z
							)
						)
					)
					AND Created >= @QueryDate
		ELSE
			-- Insert statements for procedure here
			Select * from LocationLink
			 WHERE ((A in 
			(SELECT ID
			  FROM [dbo].[Location]
			  WHERE Z = @Z)
			 )
			  OR
			  (B in 
			(SELECT ID
			  FROM [dbo].[Location]
			  WHERE Z = @Z)
			 ))
		
		 
	END
	')
	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectSectionLocationLinks]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	CREATE PROCEDURE [dbo].[SelectSectionLocationLinks]
		-- Add the parameters for the stored procedure here
		@Z float,
		@QueryDate datetime
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
			
		Select * from LocationLink
		 WHERE (((A in 
		(SELECT ID
		  FROM [dbo].[Location]
		  WHERE Z >= @Z)
		 )
		  AND
		  (B in 
		(SELECT ID
		  FROM [dbo].[Location]
		  WHERE Z <= @Z)
		 ))
		 OR
		 ((A in
		 (SELECT ID
		  FROM [dbo].[Location]
		  WHERE Z <= @Z)
		 )
		  AND
		  (B in 
		(SELECT ID
		  FROM [dbo].[Location]
		  WHERE Z >= @Z)
		 )))
		 AND Created >= @QueryDate
		 
	END
	')
	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
	EXEC('
	/****** Object:  StoredProcedure [dbo].[ApproximateStructureLocation]    Script Date: 06/14/2011 13:13:53 ******/
	CREATE PROCEDURE [dbo].[ApproximateStructureLocation]
	@StructureID int
	AS
		select SUM(VolumeX*Radius*Radius)/SUM(Radius*Radius) as X,SUM(VolumeY*Radius*Radius)/SUM(Radius*Radius) as Y,SUM(Z*Radius*Radius)/SUM(Radius*Radius) as Z, AVG(Radius) as Radius
		from dbo.Location where ParentID=@StructureID
	')

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	/****** Object:  Table [dbo].[StructureType]    Script Date: 06/14/2011 13:13:53 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON
	SET ANSI_PADDING ON
	
	CREATE TABLE [dbo].[StructureType](
		[ID] [bigint] IDENTITY(1,1) NOT NULL,
		[ParentID] [bigint] NULL,
		[Name] [nchar](128) NOT NULL,
		[Notes] [ntext] NULL,
		[MarkupType] [nchar](16) NOT NULL,
		[Tags] [xml] NULL,
		[StructureTags] [xml] NULL,
		[Abstract] [bit] NOT NULL,
		[Color] [int] NOT NULL,
		[Version] [timestamp] NOT NULL,
		[Code] [nchar](16) NOT NULL,
		[HotKey] [char](1) NOT NULL,
		[Username] [nchar](16) NOT NULL,
		[LastModified] [datetime] NOT NULL,
		[Created] [datetime] NOT NULL,
	 CONSTRAINT [PK_StructureType] PRIMARY KEY CLUSTERED 
	(
		[ID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
	
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	SET ANSI_PADDING ON
	CREATE NONCLUSTERED INDEX [ParentID] ON [dbo].[StructureType] 
	(
		[ParentID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Point,Line,Poly' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureType', @level2type=N'COLUMN',@level2name=N'MarkupType'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Strings seperated by semicolins' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureType', @level2type=N'COLUMN',@level2name=N'Tags'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Code used to identify these items in the UI' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureType', @level2type=N'COLUMN',@level2name=N'Code'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Hotkey used to create a structure of this type' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureType', @level2type=N'COLUMN',@level2name=N'HotKey'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Last username to modify the row' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureType', @level2type=N'COLUMN',@level2name=N'Username'
	
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	/****** Object:  Table [dbo].[Structure]    Script Date: 06/14/2011 13:13:53 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON
	SET ANSI_PADDING ON
	CREATE TABLE [dbo].[Structure](
		[ID] [bigint] IDENTITY(1,1) NOT NULL,
		[TypeID] [bigint] NOT NULL,
		[Notes] [ntext] NULL,
		[Verified] [bit] NOT NULL,
		[Tags] [xml] NULL,
		[Confidence] [float] NOT NULL,
		[Version] [timestamp] NOT NULL,
		[ParentID] [bigint] NULL,
		[Created] [datetime] NOT NULL,
		[Label] [varchar](64) NULL,
		[Username] [nchar](16) NOT NULL,
		[LastModified] [datetime] NOT NULL,
	 CONSTRAINT [PK_StructureBase] PRIMARY KEY CLUSTERED 
	(
		[ID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
	
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	SET ANSI_PADDING ON
	
	CREATE NONCLUSTERED INDEX [LastModified] ON [dbo].[Structure] 
	(
		[LastModified] DESC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	CREATE NONCLUSTERED INDEX [ParentID] ON [dbo].[Structure] 
	(
		[ParentID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	CREATE NONCLUSTERED INDEX [TypeID] ON [dbo].[Structure] 
	(
		[TypeID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Strings seperated by semicolins' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Tags'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'How certain is it that the structure is what we say it is' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Confidence'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Records last write time' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Version'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'If the structure is contained in a larger structure (Synapse for a cell) this index contains the index of the parent' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'ParentID'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Date the structure was created' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Created'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Additional Label for structure in UI' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Label'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Last username to modify the row' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Structure', @level2type=N'COLUMN',@level2name=N'Username'
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectStructureLocations]    Script Date: 06/14/2011 13:13:53 ******/
	CREATE PROCEDURE [dbo].[SelectStructureLocations]
		-- Add the parameters for the stored procedure here
		@StructureID bigint
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		-- Insert statements for procedure here
		SELECT L.ID
		   ,[ParentID]
		  ,[VolumeX]
		  ,[VolumeY]
		  ,[Z]
		  ,[Radius]
		  ,J.TypeID
		  ,[X]
		  ,[Y]
		  FROM [dbo].[Location] L
		  INNER JOIN 
		   (SELECT ID, TYPEID
			FROM Structure
			WHERE ID = @StructureID OR ParentID = @StructureID) J
		  ON L.ParentID = J.ID
		  ORDER BY ID
	END
	');
	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectStructureLocationLinks]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	CREATE PROCEDURE [dbo].[SelectStructureLocationLinks]
		-- Add the parameters for the stored procedure here
		@StructureID bigint
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		-- Insert statements for procedure here
		Select * from LocationLink
		 WHERE (A in 
		(SELECT L.ID
		  FROM [dbo].[Location] L
		  INNER JOIN 
		   (SELECT ID, TYPEID
			FROM Structure
			WHERE ID = @StructureID OR ParentID = @StructureID ) J
		  ON L.ParentID = J.ID))
		  OR
		  (B in 
		(SELECT L.ID
		  FROM [dbo].[Location] L
		  INNER JOIN 
		   (SELECT ID, TYPEID
			FROM Structure
			WHERE ID = @StructureID OR ParentID = @StructureID ) J
		  ON L.ParentID = J.ID))
		 
	END
	')
	
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL	
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectAllStructureLocations]    Script Date: 06/14/2011 13:13:53 ******/
	CREATE PROCEDURE [dbo].[SelectAllStructureLocations]
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		-- Insert statements for procedure here
		SELECT L.ID
		   ,[ParentID]
		  ,[VolumeX]
		  ,[VolumeY]
		  ,[Z]
		  ,[Radius]
		  ,J.TypeID
		  ,[X]
		  ,[Y]
		  FROM [dbo].[Location] L
		  INNER JOIN 
		   (SELECT ID, TYPEID
			FROM Structure) J
		  ON L.ParentID = J.ID
		  ORDER BY ID
	END
	'); 
GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	/****** Object:  Table [dbo].[StructureTemplates]    Script Date: 06/14/2011 13:13:53 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON
	SET ANSI_PADDING ON
	
	
	CREATE TABLE [dbo].[StructureTemplates](
		[ID] [bigint] IDENTITY(1,1) NOT NULL,
		[Name] [char](64) NOT NULL,
		[StructureTypeID] [bigint] NOT NULL,
		[StructureTags] [text] NOT NULL,
		[Version] [timestamp] NOT NULL,
	 CONSTRAINT [PK_StructureTemplates] PRIMARY KEY CLUSTERED 
	(
		[ID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]
	
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	SET ANSI_PADDING ON
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Name of template' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureTemplates', @level2type=N'COLUMN',@level2name=N'Name'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'The structure type which is created when using the template' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureTemplates', @level2type=N'COLUMN',@level2name=N'StructureTypeID'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'The tags to create with the new structure type' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureTemplates', @level2type=N'COLUMN',@level2name=N'StructureTags'
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN
	/****** Object:  Table [dbo].[StructureLink]    Script Date: 06/14/2011 13:13:53 ******/
	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON
	
	CREATE TABLE [dbo].[StructureLink](
		[SourceID] [bigint] NOT NULL,
		[TargetID] [bigint] NOT NULL,
		[Bidirectional] [bit] NOT NULL,
		[Tags] [xml] NULL,
		[Username] [nchar](16) NOT NULL,
		[Created] [datetime] NOT NULL,
		[LastModified] [datetime] NOT NULL
	) ON [PRIMARY]
	
END

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	CREATE NONCLUSTERED INDEX [SourceID] ON [dbo].[StructureLink] 
	(
		[SourceID] ASC
	)
	INCLUDE ( [TargetID]) WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	CREATE NONCLUSTERED INDEX [TargetID] ON [dbo].[StructureLink] 
	(
		[TargetID] ASC
	)
	INCLUDE ( [SourceID]) WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Last username to modify the row' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureLink', @level2type=N'COLUMN',@level2name=N'Username'
	EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Row Creation Date' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'StructureLink', @level2type=N'COLUMN',@level2name=N'Created'
	
END


GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
	EXEC('
	/****** Object:  StoredProcedure [dbo].[SelectStructuresForSection]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	CREATE PROCEDURE [dbo].[SelectStructuresForSection]
		-- Add the parameters for the stored procedure here
		@Z float,
		@QueryDate datetime
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
		
		declare @StructsOnSection TABLE 
		(
			ID bigint
		)
		INSERT INTO @StructsOnSection (ID)
		Select distinct(ParentID) from Location where Z = @Z
			
		if @QueryDate IS NULL
			Select * from Structure
			where ID in (Select ID from @StructsOnSection)	
		else
			Select * from Structure
			where ID in (Select ID from @StructsOnSection)
				AND LastModified >= @QueryDate
			
		

		Select * from StructureLink L
		where (L.TargetID in (Select ID from @StructsOnSection))
		   OR (L.SourceID in (Select ID from @StructsOnSection)) 
	END
	');
	

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
	EXEC('	
	/****** Object:  StoredProcedure [dbo].[MergeStructures]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	Create PROCEDURE [dbo].[MergeStructures]
		-- Add the parameters for the stored procedure here
		@KeepStructureID bigint,
		@MergeStructureID bigint
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
		
		update Location 
		set ParentID = @KeepStructureID 
		where ParentID = @MergeStructureID

		update Structure
		set ParentID = @KeepStructureID 
		where ParentID = @MergeStructureID
		
		update StructureLink
		set TargetID = @KeepStructureID
		where TargetID = @MergeStructureID
		
		update StructureLink
		set SourceID = @KeepStructureID
		where SourceID = @MergeStructureID

		Delete Structure
		where ID = @MergeStructureID
		
	END
	');
	

GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
	EXEC('
	
	/****** Object:  StoredProcedure [dbo].[SelectStructuresAndLinks]    Script Date: 06/14/2011 13:13:53 ******/
	-- =============================================
	-- Author:		<Author,,Name>
	-- Create date: <Create Date,,>
	-- Description:	<Description,,>
	-- =============================================
	Create PROCEDURE [dbo].[SelectStructuresAndLinks]
		-- Add the parameters for the stored procedure here
	AS
	BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
		
		Select * from Structure
		
		-- Insert statements for procedure here
		Select * from StructureLink
		
	END
	'); 


GO
DECLARE @db_id VARCHAR(100);
SET @db_id = (select * from #UpdateVars where Version='CreateTables')
IF @db_id IS NOT NULL
BEGIN	
	/****** Object:  Default [DF_LocationLink_Username]    Script Date: 06/14/2011 13:13:51 ******/
	ALTER TABLE [dbo].[LocationLink] ADD  CONSTRAINT [DF_LocationLink_Username]  DEFAULT (N'') FOR [Username]
	/****** Object:  Default [DF_LocationLink_Created]    Script Date: 06/14/2011 13:13:51 ******/
	ALTER TABLE [dbo].[LocationLink] ADD  CONSTRAINT [DF_LocationLink_Created]  DEFAULT (getutcdate()) FOR [Created]
	/****** Object:  Default [DF_Location_Closed]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Closed]  DEFAULT ((0)) FOR [Closed]
	/****** Object:  Default [DF_Location_Flagged]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Flagged]  DEFAULT ((0)) FOR [Terminal]
	/****** Object:  Default [DF_Location_OffEdge]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_OffEdge]  DEFAULT ((0)) FOR [OffEdge]
	/****** Object:  Default [DF_Location_Radius]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Radius]  DEFAULT ((128)) FOR [Radius]
	/****** Object:  Default [DF_Location_TypeCode]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_TypeCode]  DEFAULT ((1)) FOR [TypeCode]
	/****** Object:  Default [DF_Location_LastModified]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_LastModified]  DEFAULT (getutcdate()) FOR [LastModified]
	/****** Object:  Default [DF_Location_Created]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Created]  DEFAULT (getutcdate()) FOR [Created]
	/****** Object:  Default [DF_Location_Username]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Username]  DEFAULT (N'') FOR [Username]
	/****** Object:  Default [DF_DeletedLocations_DeletedOn]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[DeletedLocations] ADD  CONSTRAINT [DF_DeletedLocations_DeletedOn]  DEFAULT (getutcdate()) FOR [DeletedOn]
	/****** Object:  Default [DF_StructureType_MarkupType]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_MarkupType]  DEFAULT (N'Point') FOR [MarkupType]
	/****** Object:  Default [DF_StructureType_Abstract]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Abstract]  DEFAULT ((0)) FOR [Abstract]
	/****** Object:  Default [DF_StructureType_Color]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Color]  DEFAULT (0xFFFFFF) FOR [Color]
	/****** Object:  Default [DF_StructureType_Code]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Code]  DEFAULT (N'No Code') FOR [Code]
	/****** Object:  Default [DF_StructureType_HotKey]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_HotKey]  DEFAULT (CHAR(0)) FOR [HotKey]
	/****** Object:  Default [DF_StructureType_Username]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Username]  DEFAULT (N'') FOR [Username]
	/****** Object:  Default [DF_StructureType_LastModified]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_LastModified]  DEFAULT (getutcdate()) FOR [LastModified]
	/****** Object:  Default [DF_StructureType_Created]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Created]  DEFAULT (getutcdate()) FOR [Created]
	/****** Object:  Default [DF_StructureBase_Verified]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_StructureBase_Verified]  DEFAULT ((0)) FOR [Verified]
	/****** Object:  Default [DF_StructureBase_Confidence]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_StructureBase_Confidence]  DEFAULT ((0.5)) FOR [Confidence]
	/****** Object:  Default [DF_Structure_Created]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_Structure_Created]  DEFAULT (getutcdate()) FOR [Created]
	/****** Object:  Default [DF_Structure_Username]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_Structure_Username]  DEFAULT (N'') FOR [Username]
	/****** Object:  Default [DF_Structure_LastModified]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_Structure_LastModified]  DEFAULT (getutcdate()) FOR [LastModified]
	/****** Object:  Default [DF_StructureTemplates_Tags]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureTemplates] ADD  CONSTRAINT [DF_StructureTemplates_Tags]  DEFAULT ('') FOR [StructureTags]
	/****** Object:  Default [DF_StructureLink_Bidirectional]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink] ADD  CONSTRAINT [DF_StructureLink_Bidirectional]  DEFAULT ((0)) FOR [Bidirectional]
	/****** Object:  Default [DF_StructureLink_Username]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink] ADD  CONSTRAINT [DF_StructureLink_Username]  DEFAULT (N'') FOR [Username]
	/****** Object:  Default [DF_StructureLink_Created]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink] ADD  CONSTRAINT [DF_StructureLink_Created]  DEFAULT (getutcdate()) FOR [Created]
	/****** Object:  Default [DF_StructureLink_LastModified]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink] ADD  CONSTRAINT [DF_StructureLink_LastModified]  DEFAULT (getutcdate()) FOR [LastModified]
	/****** Object:  ForeignKey [FK_LocationLink_Location]    Script Date: 06/14/2011 13:13:51 ******/
	ALTER TABLE [dbo].[LocationLink]  WITH CHECK ADD  CONSTRAINT [FK_LocationLink_Location] FOREIGN KEY([A])
	REFERENCES [dbo].[Location] ([ID])
	
	ALTER TABLE [dbo].[LocationLink] CHECK CONSTRAINT [FK_LocationLink_Location]
	
	/****** Object:  ForeignKey [FK_LocationLink_Location1]    Script Date: 06/14/2011 13:13:51 ******/
	ALTER TABLE [dbo].[LocationLink]  WITH CHECK ADD  CONSTRAINT [FK_LocationLink_Location1] FOREIGN KEY([B])
	REFERENCES [dbo].[Location] ([ID])
	
	ALTER TABLE [dbo].[LocationLink] CHECK CONSTRAINT [FK_LocationLink_Location1]
	
	/****** Object:  ForeignKey [FK_Location_StructureBase1]    Script Date: 06/14/2011 13:13:52 ******/
	ALTER TABLE [dbo].[Location]  WITH CHECK ADD  CONSTRAINT [FK_Location_StructureBase1] FOREIGN KEY([ParentID])
	REFERENCES [dbo].[Structure] ([ID])
	ON DELETE CASCADE
	
	ALTER TABLE [dbo].[Location] CHECK CONSTRAINT [FK_Location_StructureBase1]
	
	/****** Object:  ForeignKey [FK_StructureType_StructureType]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureType]  WITH CHECK ADD  CONSTRAINT [FK_StructureType_StructureType] FOREIGN KEY([ParentID])
	REFERENCES [dbo].[StructureType] ([ID])
	
	ALTER TABLE [dbo].[StructureType] CHECK CONSTRAINT [FK_StructureType_StructureType]
	
	/****** Object:  ForeignKey [FK_Structure_Structure]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure]  WITH CHECK ADD  CONSTRAINT [FK_Structure_Structure] FOREIGN KEY([ParentID])
	REFERENCES [dbo].[Structure] ([ID])
	
	ALTER TABLE [dbo].[Structure] CHECK CONSTRAINT [FK_Structure_Structure]
	
	/****** Object:  ForeignKey [FK_StructureBase_StructureType]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[Structure]  WITH CHECK ADD  CONSTRAINT [FK_StructureBase_StructureType] FOREIGN KEY([TypeID])
	REFERENCES [dbo].[StructureType] ([ID])
	
	ALTER TABLE [dbo].[Structure] CHECK CONSTRAINT [FK_StructureBase_StructureType]
	
	/****** Object:  ForeignKey [FK_StructureTemplates_StructureType]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureTemplates]  WITH CHECK ADD  CONSTRAINT [FK_StructureTemplates_StructureType] FOREIGN KEY([StructureTypeID])
	REFERENCES [dbo].[StructureType] ([ID])
	
	ALTER TABLE [dbo].[StructureTemplates] CHECK CONSTRAINT [FK_StructureTemplates_StructureType]
	
	/****** Object:  ForeignKey [FK_StructureLinkSource_StructureBaseID]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink]  WITH CHECK ADD  CONSTRAINT [FK_StructureLinkSource_StructureBaseID] FOREIGN KEY([SourceID])
	REFERENCES [dbo].[Structure] ([ID])
	
	ALTER TABLE [dbo].[StructureLink] CHECK CONSTRAINT [FK_StructureLinkSource_StructureBaseID]
	
	/****** Object:  ForeignKey [FK_StructureLinkTarget_StructureBaseID]    Script Date: 06/14/2011 13:13:53 ******/
	ALTER TABLE [dbo].[StructureLink]  WITH CHECK ADD  CONSTRAINT [FK_StructureLinkTarget_StructureBaseID] FOREIGN KEY([TargetID])
	REFERENCES [dbo].[Structure] ([ID])
	
	ALTER TABLE [dbo].[StructureLink] CHECK CONSTRAINT [FK_StructureLinkTarget_StructureBaseID]
END
	
/* Create a version table that tracks what schema version the database is using.  Create it if it doesn't exist. 
// Modelled after http://www.codeproject.com/KB/database/DatabaseSchemaVersioning.aspx
*/  
GO

Use [$(DATABASE_NAME)]
GO
  
DECLARE @compat_level int
SET @compat_level = (SELECT compatibility_level FROM sys.databases WHERE name = '$(DATABASE_NAME)')
IF(@compat_level < 120)
BEGIN
	print N'Setting the database compatability level to SQL 2014'
	ALTER DATABASE [$(DATABASE_NAME)] SET COMPATIBILITY_LEVEL = 120  
END
GO



BEGIN TRANSACTION main
		
	--make sure the DBVersion table exists
	if(not exists (select (1) from dbo.sysobjects 
		 where id = object_id(N'[dbo].[DBVersion]') and 
		 OBJECTPROPERTY(id, N'IsUserTable') = 1))
	BEGIN
		 print N'Building the foundation ''DBVersion'' Table'
		 BEGIN TRANSACTION one
			 --build the table
			 CREATE TABLE DBVersion (
			  [DBVersionID] int NOT NULL ,
			  [Description] varchar (255) COLLATE SQL_Latin1_General_CP1_CI_AS NOT NULL ,
			  [ExecutionDate] datetime NOT NULL ,
			  [UserID] int NOT NULL
			 )

		 --any potential errors get reported,
		 --and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		 --insert the first version marker
		 INSERT INTO DBVersion values (1,'Build the DBVersion Table',
									   getDate(),User_ID())
		 
		COMMIT TRANSACTION one
	END
   --finished step one
   
   ---------------------------------------------------------------
   ---------------------------------------------------------------
   --Continuing, adding to this script is relatively simple...
   if(not(exists(select (1) from DBVersion where DBVersionID = 2)))
   begin
     print N'Modifying stored procedures for new VikingPlot version'
     BEGIN TRANSACTION two
		
		IF EXISTS(select * from sys.procedures where name = 'SelectAllStructureLocations')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectAllStructureLocations]');
		END
	
		 EXEC('
		 --add the column, or whatever else you may need to do
		 CREATE PROCEDURE [dbo].[SelectAllStructureLocations]
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				-- Insert statements for procedure here
				SELECT L.ID
				   ,[ParentID]
				  ,[VolumeX]
				  ,[VolumeY]
				  ,[Z]
				  ,[Radius]
				  ,[X]
				  ,[Y]
				  FROM [dbo].[Location] L
				  ORDER BY ID
			END
		');
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		IF EXISTS(select * from sys.procedures where name = 'SelectStructureLocations')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectStructureLocations]');
		END
     
		EXEC('
		CREATE PROCEDURE [dbo].[SelectStructureLocations]
			-- Add the parameters for the stored procedure here
			@StructureID bigint
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			-- Insert statements for procedure here
			SELECT L.ID
			   ,[ParentID]
			  ,[VolumeX]
			  ,[VolumeY]
			  ,[Z]
			  ,[Radius]
			  ,[X]
			  ,[Y]
			  FROM [dbo].[Location] L
			  INNER JOIN 
			   (SELECT ID, TYPEID
				FROM Structure
				WHERE ID = @StructureID OR ParentID = @StructureID) J
			  ON L.ParentID = J.ID
			  ORDER BY ID
		END
		');

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		IF EXISTS(select * from sys.procedures where name = 'SelectAllStructures')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectAllStructures]');
		END
	    
		EXEC(' 
		CREATE PROCEDURE [dbo].[SelectAllStructures]
		-- Add the parameters for the stored procedure here
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			-- Insert statements for procedure here
			SELECT [ID]
			   ,[ParentID]
			   ,[TypeID]
			   ,[Label]
			   ,[LastModified]
			  FROM [dbo].Structure S
			  ORDER BY ID
		END
		');

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		IF EXISTS(select * from sys.procedures where name = 'SelectStructure')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectStructure]');
		END
	    
		EXEC('
		CREATE PROCEDURE [dbo].[SelectStructure]
			-- Add the parameters for the stored procedure here
			@StructureID bigint
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			-- Insert statements for procedure here
			SELECT [ID]
			   ,[ParentID]
			   ,[TypeID]
			   ,[Label]
			   ,[LastModified]
			  FROM [dbo].Structure S
			  WHERE ID = @StructureID OR ParentID = @StructureID
			  ORDER BY ID
		END
		');
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		 --insert the second version marker
		 INSERT INTO DBVersion values (2, 
		   'Modified stored procedures for new VikingPlot version',getDate(),User_ID())

   COMMIT TRANSACTION two
end

---------------------------------------------------------------
---------------------------------------------------------------
--Continuing, adding to this script is relatively simple...
   if(not(exists(select (1) from DBVersion where DBVersionID = 3)))
   begin
     print N'Adding SP to calculate average locations for all structures'
     BEGIN TRANSACTION three
		
	    IF EXISTS(select * from sys.procedures where name = 'ApproximateStructureLocation')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[ApproximateStructureLocation]');
		END
		
		 EXEC('
		 CREATE PROCEDURE [dbo].[ApproximateStructureLocation]
         AS
         BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;
				
			 select ParentID, 
				SUM(VolumeX*Radius*Radius)/SUM(Radius*Radius) as X,
				SUM(VolumeY*Radius*Radius)/SUM(Radius*Radius) as Y,
				SUM(Z*Radius*Radius)/SUM(Radius*Radius) as Z,
				AVG(Radius) as Radius
			 from dbo.Location 
			 group by ParentID
		 END');

		 
		 --any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		  --insert the second version marker
		 INSERT INTO DBVersion values (3, 
		   'SP to calculate average locations for all structures',getDate(),User_ID())

	COMMIT TRANSACTION three
end

---------------------------------------------------------------
---------------------------------------------------------------
--Continuing, adding to this script is relatively simple...
   if(not(exists(select (1) from DBVersion where DBVersionID = 4)))
   begin
     print N'Adding SP to calculate average locations for one structure'
     BEGIN TRANSACTION four
     
		 IF EXISTS(select * from sys.procedures where name = 'ApproximateStructureLocation')
		 BEGIN
			EXEC('DROP PROCEDURE [dbo].[ApproximateStructureLocation]');
		 END
	
		 EXEC('
		 CREATE PROCEDURE [dbo].[ApproximateStructureLocation]
		 @StructureID int
         AS
         BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;
				
			select SUM(VolumeX*Radius*Radius)/SUM(Radius*Radius) as X,
				   SUM(VolumeY*Radius*Radius)/SUM(Radius*Radius) as Y,
				   SUM(Z*Radius*Radius)/SUM(Radius*Radius) as Z,
				   AVG(Radius) as Radius
			from dbo.Location 
			where ParentID=@StructureID

		 END');

		 
		 --any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		  --insert the second version marker
		 INSERT INTO DBVersion values (4, 
		   'SP to calculate average locations for all structures',getDate(),User_ID())

	COMMIT TRANSACTION four
	end
	
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 5)))
	begin
     print N'Adding contraints for links'
     BEGIN TRANSACTION five
	
		ALTER TABLE [dbo].[StructureLink]
		ADD CONSTRAINT chk_StructureLink_Self CHECK (SourceID != TargetID)
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		ALTER TABLE [dbo].[LocationLink]
		ADD CONSTRAINT chk_LocationLink_Self CHECK (A != B)
	
		 --any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
		 
		  --insert the second version marker
		 INSERT INTO DBVersion values (5, 
		   'Constraints on location and structure links to the same object',getDate(),User_ID())

	COMMIT TRANSACTION five
	
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 6)))
	begin
     print N'Adding SP for latest modification by user'
     BEGIN TRANSACTION six
     
		IF EXISTS(select * from sys.procedures where name = 'SelectLastModifiedLocationByUsers')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectLastModifiedLocationByUsers]');
		END
	
		EXEC('
			CREATE PROCEDURE [dbo].[SelectLastModifiedLocationByUsers]
	
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			DECLARE @mindate datetime
			set @mindate = (select MIN(LastModified) from Location)

			select L.* from
				(
				select MAX(LastModifiedByUser.ID) as LatestID, LastModifiedByUser.Username
					from (
						select  Username, MAX(LastModified) as lm
							from Location
							where LastModified > @mindate /* Exclude dates with a default value */
								  Group BY Username
							)
							as L 
						inner join Location as LastModifiedByUser on LastModifiedByUser.Username = L.Username and L.lm = LastModifiedByUser.LastModified
					group by LastModifiedByUser.Username
					)
					as IDList
				inner join Location as L on IDList.LatestID = ID
			order by L.Username
		END');
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (6, 
		   'SP to calculate latest modification by user',getDate(),User_ID())

	COMMIT TRANSACTION six
	
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 7)))
	begin
     print N'Adding SP for number of connections per structure'
     BEGIN TRANSACTION seven
     
        IF EXISTS(select * from sys.procedures where name = 'SelectNumConnectionsPerStructure')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectNumConnectionsPerStructure]');
		END
	
		EXEC('
			 CREATE PROCEDURE [dbo].[SelectNumConnectionsPerStructure] 
			 AS 
			 (
				 select CS.ParentID as StructureID, ParentStructure.Label as Label, COUNT(CS.ParentID) as NumConnections 
				 from Structure CS
					INNER JOIN Structure ParentStructure
					ON CS.ParentID = ParentStructure.ID
				 WHERE 
				 (
						CS.ID in
						(
							Select SourceID from StructureLink
								WHERE 
								(SourceID in 
									(
									SELECT S.ID
										FROM [dbo].[Structure] S
									) 
								)
						)
				 )
				 OR 
				 (
						CS.ID in 
						(
							Select TargetID from StructureLink
								WHERE
								(TargetID in 
									(
										SELECT S.ID
										FROM [dbo].[Structure] S
									) 
								)
						)
			     )
				group by CS.ParentID, ParentStructure.Label

			)
			order by NumConnections DESC');
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (7, 
		   'SP to calculate num connections per structure',getDate(),User_ID())

	 COMMIT TRANSACTION seven
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 8)))
	begin
     print N'Adding SP for SelectStructureLocationsNoChildren'
     BEGIN TRANSACTION eight
		IF EXISTS(select * from sys.procedures where name = 'SelectStructureLocationLinksNoChildren')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectStructureLocationLinksNoChildren]');
		END
		
		IF EXISTS(select * from sys.procedures where name = 'SelectChildrenStructureLinks')
		BEGIN
			EXEC('DROP PROCEDURE [dbo].[SelectChildrenStructureLinks]');
		END
		
		EXEC('
			CREATE PROCEDURE [dbo].[SelectStructureLocationLinksNoChildren]
			-- Add the parameters for the stored procedure here
			@StructureID bigint
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				-- Insert statements for procedure here
				Select * from LocationLink
					 WHERE (A in 
						     (SELECT L.ID
							  FROM [dbo].[Location] L
								INNER JOIN 
								(SELECT ID, TYPEID
									FROM Structure
									WHERE ID = @StructureID) J
								ON L.ParentID = J.ID
								)
							)
							OR
							(B in 
								(SELECT L.ID
								 FROM [dbo].[Location] L
									INNER JOIN 
									(SELECT ID, TYPEID
										FROM Structure
										WHERE ID = @StructureID) J
									ON L.ParentID = J.ID
									)
							)
			END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   print N'SelectStructureLocationLinksNoChildren creation error'
		   ROLLBACK TRANSACTION
		   
		   RETURN
		 end
			
		EXEC('CREATE PROCEDURE [dbo].[SelectChildrenStructureLinks]
				-- Add the parameters for the stored procedure here
				@StructureID bigint
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				-- Insert statements for procedure here
				select * from StructureLink where 
				SourceID in (Select ID from Structure where ParentID = @StructureID) 
				or
				TargetID in (Select ID from Structure where ParentID = @StructureID)
			END');	
		
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   print N'SelectChildrenStructureLinks creation error'
		   ROLLBACK TRANSACTION
		   
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (8, 
		   'Adding SP for SelectStructureLocationsNoChildren',getDate(),User_ID())

	 COMMIT TRANSACTION eight
	end

    if(not(exists(select (1) from DBVersion where DBVersionID = 9)))
	begin
     print N'Adding SP for SelectStructureLabels'
     BEGIN TRANSACTION nine
	
		EXEC('
			 CREATE PROCEDURE [dbo].[SelectStructureLabels]
			 AS
			 BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;
 
				select ID, Label from Structure where Label is NOT NULL
			 END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (9, 
		   'Adding SP for SelectStructureLabels',getDate(),User_ID())

	 COMMIT TRANSACTION nine
	end
	
	
    if(not(exists(select (1) from DBVersion where DBVersionID = 10)))
	begin
     print N'Adding SP for CountChildStructuresByType'
     BEGIN TRANSACTION ten
		
		EXEC('
			 CREATE PROCEDURE [dbo].[CountChildStructuresByType]
				@StructureID bigint
			 AS
			 BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;
 
				select TypeID, COUNT(TypeID) as Count from Structure 
				where ParentID = @StructureID
				group by TypeID
			 END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (10, 
		   'Adding SP for CountChildStructuresByType',getDate(),User_ID())

	 COMMIT TRANSACTION ten
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 11)))
	begin
     print N'Adding SP for SelectRootStructures'
     BEGIN TRANSACTION eleven
		
		EXEC('
			 CREATE PROCEDURE [dbo].[SelectRootStructures]
			 AS
			 BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;
 
				select * from Structure 
				where ParentID IS NULL
			 END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (11, 
		   'Adding SP for SelectRootStructures',getDate(),User_ID())

	 COMMIT TRANSACTION eleven
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 12)))
	begin
     print N'Adding SP for SelectUnfinishedStructureBranches'
     BEGIN TRANSACTION twelve
		
		EXEC('
			 CREATE PROCEDURE SelectUnfinishedStructureBranches
				@StructureID bigint
			 AS
			 BEGIN
			 SET NOCOUNT ON;
  
			 select ID from 
				(select LocationID, COUNT(LocationID) as NumLinks from 
					(
						select A as LocationID from LocationLink 
							where
							(A in (Select L.ID from Location L where L.ParentID = @StructureID))
						union ALL
							select B as LocationID from LocationLink 
							where
							(B in (Select L.ID from Location L where L.ParentID = @StructureID))
					) as LinkedIDs
					Group BY LocationID ) as AllLocationLinks
					INNER JOIN
						(SELECT ID, Terminal, OffEdge from Location where Terminal = 0 and OffEdge = 0) L
					ON AllLocationLinks.LocationID = L.ID
					
					where AllLocationLinks.NumLinks <= 1
				order by ID 
			  END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (12, 
		   'Adding SP for SelectUnfinishedStructureBranches',getDate(),User_ID())

	 COMMIT TRANSACTION twelve
	end
	
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 13)))
	begin
     print N'Adding SP for SelectUnfinishedStructureBranchesWithPosition'
     BEGIN TRANSACTION thirteen
		
		EXEC('
			 CREATE PROCEDURE SelectUnfinishedStructureBranchesWithPosition
				@StructureID bigint
			 AS
			 BEGIN
			 SET NOCOUNT ON;
  
			 select ID, X, Y, Z, Radius from 
				(select LocationID, COUNT(LocationID) as NumLinks from 
					(
						select A as LocationID from LocationLink 
							where
							(A in (Select L.ID from Location L where L.ParentID = @StructureID))
						union ALL
							select B as LocationID from LocationLink 
							where
							(B in (Select L.ID from Location L where L.ParentID = @StructureID))
					) as LinkedIDs
					Group BY LocationID ) as AllLocationLinks
					INNER JOIN
						(SELECT ID, X,Y,Z, Radius from Location where Terminal = 0 and OffEdge = 0) L
					ON AllLocationLinks.LocationID = L.ID
					
					where AllLocationLinks.NumLinks <= 1
				order by ID
			  END');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (13, 
		   'Adding SP for SelectUnfinishedStructureBranchesWithPosition',getDate(),User_ID())

	 COMMIT TRANSACTION thirteen
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 14)))
	begin
     print N'Verify triggers are added'
     BEGIN TRANSACTION fourteen
		IF EXISTS(select * from sys.triggers where name = 'Location_update')
		BEGIN
			DROP TRIGGER [dbo].[Location_update];
		END
		
		IF EXISTS(select * from sys.triggers where name = 'Location_delete')
		BEGIN
			DROP TRIGGER [dbo].[Location_delete];
		END
		
		IF EXISTS(select * from sys.triggers where name = 'Structure_LastModified')
		BEGIN
			DROP TRIGGER [dbo].[Structure_LastModified];
		END
		
		IF EXISTS(select * from sys.triggers where name = 'StructureType_LastModified')
		BEGIN
			DROP TRIGGER [dbo].[StructureType_LastModified];
		END
		
		EXEC('
			 CREATE TRIGGER [dbo].[Location_update] 
				ON  [dbo].[Location]
				FOR UPDATE
				AS 
					Update dbo.Location
					Set LastModified = (GETUTCDATE())
					WHERE ID in (SELECT ID FROM inserted)
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;');
								
		EXEC('
			 CREATE TRIGGER [dbo].[Location_delete] 
			   ON  [dbo].[Location]
			   FOR DELETE
			 AS 
				INSERT INTO [dbo].[DeletedLocations] (ID)
				SELECT deleted.ID FROM deleted
				
				delete from LocationLink 
					where A in  (SELECT deleted.ID FROM deleted)
						or B in (SELECT deleted.ID FROM deleted)
				
				SET NOCOUNT ON;');
				
		EXEC('CREATE TRIGGER [dbo].[Structure_LastModified] 
			   ON  [dbo].[Structure]
			   FOR UPDATE
			AS 
				Update dbo.[Structure]
				Set LastModified = (GETUTCDATE())
				WHERE ID in (SELECT ID FROM inserted)
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;');
				
		EXEC('CREATE TRIGGER [dbo].[StructureType_LastModified] 
			   ON  [dbo].[StructureType]
			   FOR UPDATE
			AS 
				Update dbo.[StructureType]
				Set LastModified = (GETUTCDATE())
				WHERE ID in (SELECT ID FROM inserted)
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (14, 
		   'Verify triggers are added',getDate(),User_ID())

	 COMMIT TRANSACTION fourteen
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 15)))
	begin
     print N'Verify structure link Source->Target are unique'
     BEGIN TRANSACTION fifteen
		
		;WITH cte
			 AS (SELECT ROW_NUMBER() OVER (PARTITION BY SourceID, TargetID
											   ORDER BY ( SELECT 0)) RN
				 FROM StructureLink)
		delete from cte where RN > 1
		
		ALTER TABLE dbo.StructureLink
		    ADD CONSTRAINT source_target_unique UNIQUE(SOURCEID,TARGETID)
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (15, 
		   'Verify structure link Source->Target are unique',getDate(),User_ID())

	 COMMIT TRANSACTION fifteen
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 16)))
	begin
     print N'Add procedure for power users to more safely change structures type without UPDATE SET WHERE query'
     BEGIN TRANSACTION sixteen
		  

		EXEC('
			 CREATE PROCEDURE UpdateStructureType
				@StructureID bigint,
				@TypeID bigint
			 AS
			 BEGIN
			 SET NOCOUNT ON;
  
			 UPDATE STRUCTURE SET TypeID=@TypeID WHERE ID = @STRUCTUREID
			 END');
				
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (16, 
		   'Add procedure for power users to more safely change structures type without UPDATE SET WHERE query',getDate(),User_ID())

	 COMMIT TRANSACTION sixteen
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 17)))
	begin
     print N'Create role for change logging'
     BEGIN TRANSACTION seventeen

	    CREATE ROLE [ChangeTracker]
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (17, 
		   'Create role for change logging',getDate(),User_ID())

	 COMMIT TRANSACTION seventeen
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 18)))
	begin
     print N'Enable change logging'
	 BEGIN TRANSACTION eighteen
		
		EXEC sys.sp_cdc_enable_db
		
		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'Location',
			@capture_instance = N'Location',
			@role_name = N'ChangeTracker',
			@supports_net_changes = 1
		
		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'Structure',
			@capture_instance = N'Structure',
			@role_name = N'ChangeTracker',
			@supports_net_changes = 1

		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'StructureType',
			@capture_instance = N'StructureType',
			@role_name = N'ChangeTracker',
			@supports_net_changes = 1

		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'StructureLink',
			@capture_instance = N'StructureLink',
			@role_name = N'ChangeTracker'

		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'LocationLink',
			@capture_instance = N'LocationLink',
			@role_name = N'ChangeTracker'
				

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (18, 
		   'Enable change logging',getDate(),User_ID())

	 COMMIT TRANSACTION eighteen
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 19)))
	begin
     print N'Add stored procedures to query changes'
	 BEGIN TRANSACTION nineteen
		  
		EXEC('
			CREATE PROCEDURE [dbo].SelectStructureChangeLog
				-- Add the parameters for the stored procedure here
				@structure_ID bigint = NULL,
				@begin_time datetime = NULL,
				@end_time datetime = NULL 
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				DECLARE @capture_instance_name varchar(128)
				set @capture_instance_name = ''Structure''

				DECLARE @from_lsn binary(10), @to_lsn binary(10), @filter NVarChar(64)
				IF @begin_time IS NOT NULL
					set @from_lsn = sys.fn_cdc_map_time_to_lsn(''smallest greater than'', @begin_time)
				ELSE
					set @from_lsn  = sys.fn_cdc_get_min_lsn(@capture_instance_name)
	 
				IF @end_time IS NOT NULL
					set @to_lsn = sys.fn_cdc_map_time_to_lsn(''largest less than or equal'', @end_time)
				ELSE
					set @to_lsn  = sys.fn_cdc_get_max_lsn()
	 
				set @filter = N''all''

				if @structure_ID IS NOT NULL
					SELECT *
						FROM cdc.fn_cdc_get_all_changes_Structure(@from_lsn, @to_lsn, @filter) 
						where ID=@structure_ID 
						order by __$seqval
				ELSE 
					SELECT *
						FROM cdc.fn_cdc_get_all_changes_Structure(@from_lsn, @to_lsn, @filter) 
						order by __$seqval
			END')

		EXEC('
			CREATE PROCEDURE [dbo].SelectStructureLocationChangeLog
				-- Add the parameters for the stored procedure here
				@structure_ID bigint = NULL,
				@begin_time datetime = NULL,
				@end_time datetime = NULL 
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				DECLARE @capture_instance_name varchar(128)
				set @capture_instance_name = ''Location''

				DECLARE @from_lsn binary(10), @to_lsn binary(10), @filter NVarChar(64)
				IF @begin_time IS NOT NULL
					set @from_lsn = sys.fn_cdc_map_time_to_lsn(''smallest greater than'', @begin_time)
				ELSE
					set @from_lsn  = sys.fn_cdc_get_min_lsn(@capture_instance_name)
	 
				IF @end_time IS NOT NULL
					set @to_lsn = sys.fn_cdc_map_time_to_lsn(''largest less than or equal'', @end_time)
				ELSE
					set @to_lsn  = sys.fn_cdc_get_max_lsn()
	 
				set @filter = N''all''

				if @structure_ID IS NOT NULL
					SELECT *
						FROM cdc.fn_cdc_get_all_changes_Location(@from_lsn, @to_lsn, @filter) 
						where ParentID=@structure_ID 
						order by __$seqval
				ELSE 
					SELECT *
						FROM cdc.fn_cdc_get_all_changes_Location(@from_lsn, @to_lsn, @filter) 
						order by __$seqval
			END
		')
		
				

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (19, 
		   'Add stored procedures to query changes',getDate(),User_ID())

	 COMMIT TRANSACTION nineteen
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 20)))
	begin
     print N'Disable capture data cleanup job so change data is always retained'
	 BEGIN TRANSACTION twenty
		  
		EXECUTE sys.sp_cdc_drop_job 
			@job_type = N'cleanup'

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (20, 
		   'Disable capture data cleanup job so change data is always retained',getDate(),User_ID())

	 COMMIT TRANSACTION twenty
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 21)))
	begin
     print N'Replace deprecated text fields with nvarchar(max)'
	 BEGIN TRANSACTION twentyone
		
		ALTER TABLE Structure ALTER COLUMN Notes NVARCHAR(max) NULL
		ALTER TABLE StructureType ALTER COLUMN Notes NVARCHAR(max) NULL

		ALTER TABLE [dbo].[StructureTemplates] DROP CONSTRAINT [DF_StructureTemplates_Tags]
		ALTER TABLE StructureTemplates ALTER COLUMN StructureTags NVARCHAR(max) NOT NULL

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (21, 
		   'Replace deprecated text fields with nvarchar(max)',getDate(),User_ID())

	 COMMIT TRANSACTION twentyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 22)))
	begin
     print N'Copy notes on structure merge'
	 BEGIN TRANSACTION twentytwo
		
		EXEC('
			ALTER PROCEDURE [dbo].[MergeStructures]
			-- Add the parameters for the stored procedure here
			@KeepStructureID bigint,
			@MergeStructureID bigint
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			declare @MergeNotes nvarchar(max)
			set @MergeNotes = (select notes from Structure where ID = @MergeStructureID)

			update Location 
			set ParentID = @KeepStructureID 
			where ParentID = @MergeStructureID

			update Structure
			set ParentID = @KeepStructureID 
			where ParentID = @MergeStructureID

			IF NOT (@MergeNotes IS NULL OR @MergeNotes = '''')
			BEGIN
				declare @crlf nvarchar(2)
				set @crlf = CHAR(13) + CHAR(10)

				declare @MergeHeader nvarchar(80)
				declare @MergeFooter nvarchar(80)
				set @MergeHeader = ''*****BEGIN MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''
				set @MergeFooter = ''*****END MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''

				update Structure
				set Notes = Notes + @crlf + @MergeHeader + @crlf + @MergeNotes + @crlf + @MergeFooter + @crlf
				where ID = @KeepStructureID
			END

			update StructureLink
			set TargetID = @KeepStructureID
			where TargetID = @MergeStructureID
		
			update StructureLink
			set SourceID = @KeepStructureID
			where SourceID = @MergeStructureID

			update Structure
			set Notes = ''Merged into structure '' + CONVERT(nvarchar(80), @KeepStructureID)
			where ID = @MergeStructureID

			delete Structure
			where ID = @MergeStructureID
		END
		')


		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (22, 
		   'Copy notes on structure merge',getDate(),User_ID())

	 COMMIT TRANSACTION twentytwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 23)))
	begin
     print N'Add procedure to select structures linked to specified structure via child structures'
	 BEGIN TRANSACTION twentythree
		
		EXEC('
			CREATE PROCEDURE [dbo].[SelectStructuresLinkedViaChildren]
			-- Add the parameters for the stored procedure here
			@StructureID bigint 
			AS
			BEGIN  

				IF OBJECT_ID(''tempdb..#ChildStructure'') IS NOT NULL DROP TABLE #ChildStructure
				IF OBJECT_ID(''tempdb..#LinkedStructures'') IS NOT NULL DROP TABLE #LinkedStructures 

				select ID into #ChildStructure from structure where ParentID = @StructureID
				select * into #LinkedStructures from StructureLink where SourceID in (Select ID from #ChildStructure) or TargetID in (Select ID from #CHildStructure)
				
				select Distinct ParentID from Structure where ID in (select SourceID from #LinkedStructures) or ID in (select TargetID from #LinkedStructures)

				DROP TABLE #ChildStructure
				DROP TABLE #LinkedStructures 
			END
			')
		
					
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (23, 
		   N'Add procedure to select structures linked to specified structure via child structures',getDate(),User_ID())

	 COMMIT TRANSACTION twentythree
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 24)))
	begin
     print N'Convert to spatial data types, create columns and populate'
	 BEGIN TRANSACTION twentyfour
		 
		ALTER TABLE Location ADD MosaicShape geometry
		ALTER TABLE Location ADD VolumeShape geometry

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
      INSERT INTO DBVersion values (24, 
		    N'Convert to spatial data types, create columns and populate',getDate(),User_ID())

	  COMMIT TRANSACTION twentyfour
	 end
    go

	if(not(exists(select (1) from DBVersion where DBVersionID = 25)))
	begin
     print N'Convert to spatial data types, remove old columns'
	 BEGIN TRANSACTION twentyfive

		ALTER TABLE Location DROP COLUMN Verticies

		Update Location SET MosaicShape='CURVEPOLYGON(CIRCULARSTRING (' + STR(X-Radius,16,2) + ' ' + STR(Y,16,2) + ' ' + STR(Z) + ', '
																		+ STR(X,16,2) + ' '		   + STR(Y+Radius,16,2) + ' ' + STR(Z) + ', '
																		+ STR(X+Radius,16,2) + ' ' + STR(Y,16,2) + ' ' + STR(Z) + ', '
																		+ STR(X,16,2) + ' '		   + STR(Y-Radius,16,2) + ' ' + STR(Z) + ', '
																		+ STR(X-Radius,16,2) + ' ' + STR(Y,16,2) + ' ' + STR(Z) + ' ))' FROM Location WHERE Radius >= 0.1

		Update Location SET VolumeShape='CURVEPOLYGON(CIRCULARSTRING (' + STR(VolumeX-Radius,16,2) + ' ' + STR(VolumeY,16,2) + ' ' + STR(Z) + ', '
																		+ STR(VolumeX,16,2) + ' '		 + STR(VolumeY+Radius,16,2) + ' ' + STR(Z) + ', '
																		+ STR(VolumeX+Radius,16,2) + ' ' + STR(VolumeY,16,2) + ' ' + STR(Z) + ', '
																		+ STR(VolumeX,16,2) + ' '		 + STR(VolumeY-Radius,16,2) + ' ' + STR(Z) + ', '
																		+ STR(VolumeX-Radius,16,2) + ' ' + STR(VolumeY,16,2) + ' ' + STR(Z) + ' ))' FROM Location WHERE Radius >= 0.1

		Update Location SET MosaicShape='POINT (' + STR(X,16,2) + ' ' + STR(Y,16,2)  +' ' + STR(Z)  + ')' FROM Location WHERE Radius < 0.1

		Update Location SET VolumeShape='POINT (' + STR(VolumeX,16,2) + ' ' + STR(VolumeY,16,2)  +' ' + STR(Z)  + ')' FROM Location WHERE Radius < 0.1
		  
		ALTER TABLE Location ALTER COLUMN [MosaicShape] geometry NOT NULL
		ALTER TABLE Location ALTER COLUMN [VolumeShape] geometry NOT NULL
		   
		ALTER TABLE Location DROP COLUMN X 
		ALTER TABLE Location ADD X as ISNULL(MosaicShape.STCentroid().STX, ISNULL(MosaicShape.STX,0)) PERSISTED
		ALTER TABLE Location DROP COLUMN Y
		ALTER TABLE Location ADD Y as ISNULL(MosaicShape.STCentroid().STY, ISNULL(MosaicShape.STY,0)) PERSISTED

		ALTER TABLE Location DROP COLUMN VolumeX 
		ALTER TABLE Location ADD VolumeX as ISNULL(VolumeShape.STCentroid().STX, ISNULL(VolumeShape.STX,0)) PERSISTED
		ALTER TABLE Location DROP COLUMN VolumeY
		ALTER TABLE Location ADD VolumeY as ISNULL(VolumeShape.STCentroid().STY, ISNULL(VolumeShape.STY,0)) PERSISTED

		--ALTER TABLE Location DROP COLUMN Radius
		--ALTER TABLE Location ADD Radius as ISNULL(VolumeShape.STEnvelope().STX, ISNULL(VolumeShape.STX,0)) PERSISTED
		 			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (25, 
		    N'Convert to spatial data types, remove old columns',getDate(),User_ID())

	 COMMIT TRANSACTION twentyfive
	end 
	go 

	if(not(exists(select (1) from DBVersion where DBVersionID = 26)))
	begin
     print N'Add stored procedure to fetch locations for section' 
	 BEGIN TRANSACTION twentysix
	   EXEC('
			CREATE FUNCTION SectionLocations(@Z float)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location where Z = @Z
				);
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		EXEC('
			CREATE FUNCTION SectionLocationsModifiedAfterDate(@Z float, @QueryDate datetime)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location 
					where Z = @Z AND LastModified >= @QueryDate
				);
			')

		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			CREATE FUNCTION SectionLocationLinks(@Z float)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from LocationLink where A in (select ID from SectionLocations(@Z)) or B in (select ID from SectionLocations(@Z))
				);
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			CREATE FUNCTION SectionLocationLinksModifiedAfterDate(@Z float, @QueryDate datetime)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from LocationLink where A in (select ID from SectionLocationsModifiedAfterDate(@Z, @QueryDate)) or B in (select ID from SectionLocationsModifiedAfterDate(@Z, @QueryDate))
				);
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	   INSERT INTO DBVersion values (26, 
		    N'Add stored procedure to fetch locations for section',getDate(),User_ID())
	 COMMIT TRANSACTION twentysix
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 27)))
	begin
     print N'Reset change data tracking for locations table to reflect schema change' 
	 BEGIN TRANSACTION twentyseven

	    EXEC sys.sp_cdc_enable_db
	    
		EXEC sys.sp_cdc_disable_table
			@source_schema = N'dbo',
			@source_name   = N'Location',
			@capture_instance = N'Location'

		EXEC sys.sp_cdc_enable_table
			@source_schema = N'dbo',
			@source_name = N'Location',
			@capture_instance = N'Location',
			@role_name = N'ChangeTracker',
			@supports_net_changes = 1

		EXECUTE sys.sp_cdc_drop_job 
			@job_type = N'cleanup'

	   INSERT INTO DBVersion values (27, 
		    N'Reset change data tracking for locations table to reflect schema change' ,getDate(),User_ID())
	 COMMIT TRANSACTION twentyseven
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 28)))
	begin
     print N'Create Spatial Indicies' 
	 BEGIN TRANSACTION twentyeight
	   
		CREATE SPATIAL INDEX [VolumeShape_Index] ON [dbo].[Location]
		(
			[VolumeShape]
		)USING  GEOMETRY_AUTO_GRID 
		WITH (BOUNDING_BOX =(0, 0, 150000, 150000), 
		CELLS_PER_OBJECT = 16, PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
		

		CREATE SPATIAL INDEX [MosaicShape_Index] ON [dbo].[Location]
		(
			[MosaicShape]
		)USING  GEOMETRY_AUTO_GRID 
		WITH (BOUNDING_BOX =(0, 0, 150000, 150000), 
		CELLS_PER_OBJECT = 16, PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]
		

	   INSERT INTO DBVersion values (28, 
		    N'Create Spatial Indicies' ,getDate(),User_ID())
	 COMMIT TRANSACTION twentyeight
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 29)))
	begin
     print N'Create Function for SelectStructureLinks for easy OData use' 
	 BEGIN TRANSACTION twentynine
	   
		EXEC('
			CREATE FUNCTION StructureLocationLinks(@StructureID bigint)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from LocationLink
						 WHERE (A in 
						(SELECT L.ID
						  FROM [$(DATABASE_NAME)].[dbo].[Location] L
						  INNER JOIN 
						   (SELECT ID, TYPEID
							FROM Structure
							WHERE ID = @StructureID) J
						  ON L.ParentID = J.ID))
						  OR
						  (B in 
						(SELECT L.ID
						  FROM [$(DATABASE_NAME)].[dbo].[Location] L
						  INNER JOIN 
						   (SELECT ID, TYPEID
							FROM Structure
							WHERE ID = @StructureID) J
						  ON L.ParentID = J.ID)))
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end


	   INSERT INTO DBVersion values (29, 
		    N'Create Function for SelectStructureLinks for easy OData use'  ,getDate(),User_ID())
	 COMMIT TRANSACTION twentynine
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 30)))
	begin
		
		print N'Add additional statistics'
		BEGIN TRANSACTION thirty

		  CREATE STATISTICS [_dta_stat_Location_ParentID_ID_Z] ON [dbo].[Location]([ParentID], [ID], [Z])
		  CREATE STATISTICS [_dta_stat_Location_Z_ID] ON [dbo].[Location]([Z], [ID])
		  CREATE STATISTICS [_dta_stat_Location_ID_ParentID] ON [dbo].[Location]([ID], [ParentID])
		  CREATE STATISTICS [_dta_stat_Structure_ParentID_ID] ON [dbo].[Structure]([ParentID], [ID])
		  CREATE STATISTICS [_dta_stat_Structure_ID_TypeID] ON [dbo].[Structure]([ID], [TypeID])

		  INSERT INTO DBVersion values (30, 
				N'Add additional statistics'  ,getDate(),User_ID())
		COMMIT TRANSACTION thirty
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 31)))
	begin
     print N'Create Functions for spatial queries' 
	 BEGIN TRANSACTION thirtyone
	    
		 EXEC('
			CREATE PROCEDURE [dbo].[SelectSectionLocationsAndLinksInBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds

				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				select * into #LocationsInBounds FROM Location where Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID
	 
				IF @QueryDate IS NOT NULL
					Select * from #LocationsInBounds where LastModified >= @QueryDate
				ELSE
					Select * from #LocationsInBounds
	 
				IF @QueryDate IS NOT NULL
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in 
					(select ID from #LocationsInBounds))
					  OR
					  (B in 
					(select ID from #LocationsInBounds)))
					 AND Created >= @QueryDate
				ELSE
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in (select ID from #LocationsInBounds))
							OR	
							(B in (select ID from #LocationsInBounds)))
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresInBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN 
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocationsInBounds'') IS NOT NULL DROP TABLE #SectionLocationsInBounds
					select * into #SectionLocationsInBounds from Location where (@bbox.STIntersects(VolumeShape) = 1) and Z = @Z AND Radius >= @MinRadius order by ParentID

					IF @QueryDate IS NOT NULL
						select * from Structure where ID in (
							select distinct ParentID from #SectionLocationsInBounds) AND LastModified >= @QueryDate
					ELSE
						select * from Structure where ID in (
							select distinct ParentID from #SectionLocationsInBounds)
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			CREATE PROCEDURE [dbo].[SelectSectionStructures]
				-- Add the parameters for the stored procedure here
				@Z float,
				@QueryDate datetime
			AS
			BEGIN 
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
					select * into #SectionLocationsInBounds from Location where Z = @Z order by ParentID

					IF @QueryDate IS NOT NULL
						select * from Structure where ID in (
							select distinct ParentID from #SectionLocations) AND LastModified >= @QueryDate
					ELSE
						select * from Structure where ID in (
							select distinct ParentID from #SectionLocations)
			END

			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinks]
				-- Add the parameters for the stored procedure here
				@Z float,
				@QueryDate datetime
			AS
			BEGIN 
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
					IF OBJECT_ID(''tempdb..#SectionStructures'') IS NOT NULL DROP TABLE #SectionStructures
					select * into #SectionLocations from Location where Z = @Z order by ParentID
					select * into #SectionStructures from Structure where ID in (
							select distinct ParentID from #SectionLocations)

					IF @QueryDate IS NOT NULL
						select * from #SectionStructures where LastModified >= @QueryDate
					ELSE
						select * from #SectionStructures

					Select * from StructureLink L
					where (L.TargetID in (Select ID from #SectionStructures))
						OR (L.SourceID in (Select ID from #SectionStructures)) 
			END  
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 

		 EXEC('
			ALTER PROCEDURE [dbo].[SelectSectionLocationsAndLinks]
				-- Add the parameters for the stored procedure here
				@Z float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
				select * into #SectionLocations from Location where Z = @Z ORDER BY ID
	
				IF @QueryDate IS NOT NULL
					Select * from #SectionLocations
					where LastModified >= @QueryDate
				ELSE
					Select * from #SectionLocations
		
				IF @QueryDate IS NOT NULL
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in 
					(SELECT ID
					  from #SectionLocations)
					 )
					  OR
					  (B in 
					(SELECT ID
					  from #SectionLocations)
					 ))
					 AND Created >= @QueryDate
				ELSE
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in 
					(SELECT ID
					  from #SectionLocations)
					 )
					  OR
					  (B in 
					(SELECT ID
					  from #SectionLocations)
					 )) 
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			ALTER PROCEDURE [dbo].[SelectSectionLocationLinks]
				-- Add the parameters for the stored procedure here
				@Z float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsAboveZ'') IS NOT NULL DROP TABLE #LocationsAboveZ
				IF OBJECT_ID(''tempdb..#LocationsBelowZ'') IS NOT NULL DROP TABLE #LocationsBelowZ

				--Looks slow, but tests indicate selecting a single column into the table is slower
				select * into #LocationsAboveZ from Location where Z >= @Z order by ID
				select * into #LocationsBelowZ from Location where Z <= @Z order by ID

	
				IF @QueryDate IS NOT NULL
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )))
					 AND Created >= @QueryDate
				ELSE
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 ))) 
	 
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			Create PROCEDURE [dbo].[SelectSectionLocationLinksInBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@bbox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				--This really needs to check if a line between the two location links intersects the bounding box.

				IF OBJECT_ID(''tempdb..#LocationsAboveZ'') IS NOT NULL DROP TABLE #LocationsAboveZ
				IF OBJECT_ID(''tempdb..#LocationsBelowZ'') IS NOT NULL DROP TABLE #LocationsBelowZ

				--Looks slow, but tests indicate selecting a single column into the table is slower
				select * into #LocationsAboveZ from Location where Z >= @Z AND (@bbox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID 
				select * into #LocationsBelowZ from Location where Z <= @Z AND (@bbox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID

	
				IF @QueryDate IS NOT NULL
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )))
					 AND Created >= @QueryDate
				ELSE
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 ))) 
	 
			END

			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		  
		  EXEC('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinksInBounds]
			-- Add the parameters for the stored procedure here
			@Z float,
			@BBox geometry,
			@MinRadius float,
			@QueryDate datetime
			AS
			BEGIN 
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocationsInBounds'') IS NOT NULL DROP TABLE #SectionLocationsInBounds
					IF OBJECT_ID(''tempdb..#SectionStructuresInBounds'') IS NOT NULL DROP TABLE #SectionStructuresInBounds
					select * into #SectionLocationsInBounds from Location where (@bbox.STIntersects(VolumeShape) = 1) and Z = @Z AND Radius >= @MinRadius order by ParentID
					select * into #SectionStructuresInBounds from Structure where ID in (select distinct ParentID from #SectionLocationsInBounds)

					IF @QueryDate IS NOT NULL
						select * from #SectionStructuresInBounds where LastModified >= @QueryDate
					ELSE
						select * from #SectionStructuresInBounds
			  
					Select * from StructureLink L
					where (L.TargetID in (Select ID from #SectionStructuresInBounds))
						OR (L.SourceID in (Select ID from #SectionStructuresInBounds)) 
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
			DROP PROCEDURE [dbo].[SelectStructuresForSection]
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 

	   INSERT INTO DBVersion values (31, 
		    N'Create Functions for spatial queries'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtyone
	end
	go

	if(not(exists(select (1) from DBVersion where DBVersionID = 32)))
	begin
     print N'Update spatial query functions'
	 BEGIN TRANSACTION thirtytwo
		 
		 EXEC('
			ALTER PROCEDURE [dbo].[SelectSectionLocationsAndLinksInBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@Radius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds

				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				select * into #LocationsInBounds FROM Location where Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @Radius order by ID
	 
				IF @QueryDate IS NOT NULL
					Select * from #LocationsInBounds where LastModified >= @QueryDate
				ELSE
					Select * from #LocationsInBounds
	 
				IF @QueryDate IS NOT NULL
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in 
					(select ID from #LocationsInBounds))
					  OR
					  (B in 
					(select ID from #LocationsInBounds)))
					 AND Created >= @QueryDate
				ELSE
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in (select ID from #LocationsInBounds))
							OR	
							(B in (select ID from #LocationsInBounds)))
	
	 
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (32, 
		    N'Update spatial query functions'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtytwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 33)))
	begin
     print N'Update spatial query functions'
	 BEGIN TRANSACTION thirtythree
		 
		 EXEC('
			ALTER PROCEDURE [dbo].[SelectSectionLocationsAndLinksInBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@Radius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds

				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				select * into #LocationsInBounds FROM Location where Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @Radius order by ID
	 
				IF @QueryDate IS NOT NULL
					Select * from #LocationsInBounds where LastModified >= @QueryDate
				ELSE
					Select * from #LocationsInBounds
	 
				IF @QueryDate IS NOT NULL
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in 
					(select ID from #LocationsInBounds))
					  OR
					  (B in 
					(select ID from #LocationsInBounds)))
					 AND Created >= @QueryDate
				ELSE
					-- Insert statements for procedure here
					Select * from LocationLink
					 WHERE ((A in (select ID from #LocationsInBounds))
							OR	
							(B in (select ID from #LocationsInBounds)))
	
	 
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (33, 
		    N'Update spatial query functions'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 34)))
	begin
     print N'Add recommended statistics'
	 BEGIN TRANSACTION thirtyfour
		 
		 EXEC('
			CREATE NONCLUSTERED INDEX [Structure_ParentID_ID] ON [dbo].[Structure]
			(
				[ParentID] ASC,
				[ID] ASC
			)WITH (SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF) ON [PRIMARY]
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (34, 
		    N'Add recommended statistics'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 35)))
	begin
     print N'Add optimized Stored procedure for Structure locations and links'
	 BEGIN TRANSACTION thirtyfive
		 
		 EXEC('
			CREATE PROCEDURE [dbo].[SelectStructureLocationsAndLinks]
				-- Add the parameters for the stored procedure here
				@StructureID bigint
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				select * from Location where ParentID = @StructureID 

				IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
				select ID into #SectionLocations from Location where ParentID = @StructureID ORDER BY ID
	
				-- Insert statements for procedure here
				Select ll.* from LocationLink ll JOIN #SectionLocations sl ON (sl.ID = ll.A)
				UNION
				Select ll.* from LocationLink ll JOIN #SectionLocations sl ON (sl.ID = ll.B)
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (35, 
		    N'Add optimized Stored procedure for Structure locations and links'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 36)))
	begin
     print N'Optimize stored procedure for SelectSectionStructuresAndLinks' 
	 BEGIN TRANSACTION thirtysix
	    
		 EXEC('
			ALTER PROCEDURE [dbo].[SelectSectionStructuresAndLinks]
				-- Add the parameters for the stored procedure here
				@Z float,
				@QueryDate datetime
			AS
			BEGIN 
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
					select distinct ParentID into #SectionLocations from Location where Z = @Z order by ParentID

					IF @QueryDate IS NOT NULL
						select s.* from Structure s JOIN #SectionLocations l ON (l.ParentID = s.ID) where s.LastModified >= @QueryDate
					ELSE
						select s.* from Structure s JOIN #SectionLocations l ON (l.ParentID = s.ID)

					Select * from StructureLink L
					where (L.TargetID in (Select ParentID from #SectionLocations))
						OR (L.SourceID in (Select ParentID from #SectionLocations)) 
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (36, 
		     N'Optimize stored procedure for SelectSectionStructuresAndLinks'  ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtysix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 37)))
	begin
     print N'Add check constraint to prevent reciprocal structure links' 
	 BEGIN TRANSACTION thirtyseven
		IF EXISTS(select * from sys.triggers where name = 'StructureLink_ReciprocalCheck')
		BEGIN
			DROP TRIGGER [dbo].[StructureLink_ReciprocalCheck];
		END
		 
		EXEC('CREATE TRIGGER [dbo].[StructureLink_ReciprocalCheck] 
		ON  [dbo].[StructureLink]
		AFTER INSERT, UPDATE
		AS 
			IF ((select count(SLA.SourceID)
				from inserted SLA 
				JOIN StructureLink SLB 
				ON (SLA.SourceID = SLB.TargetID AND SLA.TargetID = SLB.SourceID)) > 0)
				BEGIN
					RAISERROR(''Reciprocal structure links are not allowed'',14,1);
					ROLLBACK TRANSACTION;
					RETURN
				END
				')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (37, 
		     N'Add check constraint to prevent reciprocal structure links'   ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtyseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 38)))
	begin
     print N'Add User Defined Functions to help measure PSD and gap junction area' 
	 BEGIN TRANSACTION thirtyeight
		IF OBJECT_ID (N'dbo.ufnLineFromPoints', N'FN') IS NOT NULL
			DROP FUNCTION ufnLineFromPoints;
		IF OBJECT_ID (N'dbo.ufnLineFromAngleAndDistance', N'FN') IS NOT NULL
			DROP FUNCTION ufnLineFromAngleAndDistance;
		IF OBJECT_ID (N'dbo.ufnLineFromLinkedShapes', N'FN') IS NOT NULL
			DROP FUNCTION ufnLineFromLinkedShapes;
		
		Exec('
			CREATE FUNCTION dbo.ufnLineFromPoints(@P1 geometry, @P2 geometry)
			RETURNS geometry 
			AS 
			-- Returns a line where two circles intersect.  
			-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
			BEGIN
				DECLARE @ret geometry
				if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
					SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
															   STR(@P1.STY, 10,8) + '' '' +
															   STR(@P1.Z, 10,8) + '', '' +
															   STR(@P2.STX, 10,8) + '' '' +
															   STR(@P2.STY, 10,8) + '' '' +
															   STR(@P2.Z, 10,8) + '')'',0)
				ELSE
					SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
															   STR(@P1.STY, 10,8) + '', '' +
															   STR(@P2.STX, 10,8) + '' '' +
															   STR(@P2.STY, 10,8) + '')'',0)
				RETURN @ret
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		Exec('
			CREATE FUNCTION dbo.ufnLineFromAngleAndDistance(@angle float, @distance float, @offset geometry)
			RETURNS geometry
			AS 
			-- Returns a line centered on offset with @angle and total length = @distance
			BEGIN
				DECLARE @ret geometry
				DECLARE @P1X float
				DECLARE @P1Y float
				DECLARE @P2X float
				DECLARE @P2Y float
				DECLARE @Radius float
				DECLARE @Tau float
				set @Radius = @distance / 2.0 

				--Need to create a line centered on 0,0 so we can translate it to the center of S
				set @P1X = (COS(@Angle - PI()) * @Radius) + @offset.STX
				set @P1Y = (SIN(@Angle - PI()) * @Radius) + @offset.STY
				set @P2X = (COS(@Angle) * @Radius) + @offset.STX
				set @P2Y = (SIN(@Angle) * @Radius) + @offset.STY

				if @Offset.Z is NOT NULL
					set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
															STR(@P1Y, 10,8) + '' '' +
															STR(@offset.Z, 10, 8) + '', '' + 
															STR(@P2X, 10,8) + '' '' +
															STR(@P2Y, 10,8) + '' '' +
															STR(@offset.Z, 10, 8) + '')'',0)
				ELSE
					set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
															STR(@P1Y, 10,8) + '', '' + 
															STR(@P2X, 10,8) + '' '' +
															STR(@P2Y, 10,8) + '')'',0)
				  
				RETURN @ret
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE FUNCTION dbo.ufnLineFromLinkedShapes(@S geometry, @T geometry)
			RETURNS geometry 
			AS 
			-- Returns a line where two circles intersect.  
			-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
			BEGIN
				DECLARE @ret geometry
	
				IF @T.STIntersects(@S) = 1 AND @S.STContains(@T) = 0 AND @T.STContains(@S) = 0
				BEGIN
					DECLARE @Points geometry
					SET @Points = @S.STBoundary().STIntersection(@T.STBoundary())
					SET @ret = DBO.ufnLineFromPoints(@Points.STGeometryN(1), @Points.STGeometryN(2))
				END
				ELSE
				BEGIN
					DECLARE @SCenter geometry
					DECLARE @TCenter geometry
					DECLARE @Radius float
					DECLARE @Angle float
					set @SCenter = @S.STCentroid ( )
					set @TCenter = @T.STCentroid ( )
					set @Radius = SQRT(@T.STArea() / PI())
					set @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX) + (PI() / 2.0)
		
					set @ret = dbo.ufnLineFromAngleAndDistance( @Angle, @Radius * 2, @TCenter)
				END
			 
				RETURN @ret
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (38, 
		      N'Add User Defined Functions to help measure PSD and gap junction area' ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtyeight
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 39)))
	begin
     print N'Add User Defined Functions to define constants such as XY scale' 
	 BEGIN TRANSACTION thirtynine
		IF OBJECT_ID (N'dbo.XYScale', N'FN') IS NOT NULL
			DROP FUNCTION XYScale;
		IF OBJECT_ID (N'dbo.ZScale', N'FN') IS NOT NULL
			DROP FUNCTION ZScale;
		IF OBJECT_ID (N'dbo.XYScaleUnits', N'FN') IS NOT NULL
		    DROP FUNCTION XYScaleUnits;
		IF OBJECT_ID (N'dbo.ZScaleUnits', N'FN') IS NOT NULL
			DROP FUNCTION ZScaleUnits;

		Exec('
			CREATE FUNCTION dbo.XYScale()
			RETURNS float 
			AS 
			-- Returns the scale in the XY axis: nm per mosaic pixel (sqlcmd variable XY_SCALE_NM, checked at the top of this script)
			BEGIN
				RETURN $(XY_SCALE_NM)
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		 		
		Exec('
			CREATE FUNCTION dbo.ZScale()
			RETURNS float 
			AS 
			-- Returns the scale in the Z axis: section thickness in nm (sqlcmd variable Z_SCALE_NM, checked at the top of this script)
			BEGIN
				RETURN $(Z_SCALE_NM)
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE FUNCTION dbo.XYScaleUnits()
			RETURNS varchar 
			AS 
			-- Returns the scale in the Z axis
			BEGIN
				RETURN ''nm''
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE FUNCTION dbo.ZScaleUnits()
			RETURNS varchar 
			AS 
			-- Returns the scale in the Z axis
			BEGIN
				RETURN ''nm''
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (39, 
		      N'Add User Defined Functions to define constants such as XY scale' ,getDate(),User_ID())
	 COMMIT TRANSACTION thirtynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 40)))
	begin
     print N'Update StructureLocationLinks function' 
	 BEGIN TRANSACTION forty

		Exec('
			ALTER FUNCTION [dbo].[StructureLocationLinks](@StructureID bigint)
			RETURNS TABLE 
			AS
			RETURN(
 					Select LL.* from LocationLink LL
					 join Location L ON L.ID = A
					 where L.ParentID = @StructureID
					 )
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			ALTER PROCEDURE [dbo].[SelectStructureLocationLinks]
				-- Add the parameters for the stored procedure here
				@StructureID bigint
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				-- Insert statements for procedure here
				Select LL.* from LocationLink LL
					 join Location L ON L.ID = A
					 where L.ParentID = @StructureID
	 
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (40, 
		      N'Update StructureLocationLinks function' ,getDate(),User_ID())
	 COMMIT TRANSACTION forty
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 41)))
	begin
     print  N'Added integer_list type'
	 BEGIN TRANSACTION fortyone
		CREATE TYPE integer_list AS TABLE (ID bigint NOT NULL PRIMARY KEY)
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (41, 
		     N'Added integer_list type' ,getDate(),User_ID())
	 COMMIT TRANSACTION fortyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 42)))
	begin
     print  N'Add procedure for selecting network structure IDs'
	 BEGIN TRANSACTION fortytwo
		
		Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkStructureIDs]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN 

				DECLARE @HopSeedCells integer_list
				DECLARE @CellsInNetwork integer_list 

				insert into @HopSeedCells select ID from @IDs 
				insert into @CellsInNetwork select ID from @IDs 

				while @Hops > 0
				BEGIN
					DECLARE @HopSeedCellsChildStructures integer_list
					DECLARE @ChildStructurePartners integer_list
					DECLARE @HopCellsFound integer_list
		
					insert into @HopSeedCellsChildStructures
						select distinct Child.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @HopSeedCells Cells ON Cells.ID = Parent.ID
		
					insert into @ChildStructurePartners
						select distinct SL.TargetID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.SourceID
						UNION
						select distinct SL.SourceID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.TargetID
				 
					insert into @HopCellsFound 
						select distinct Parent.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @ChildStructurePartners Partners ON Partners.ID = Child.ID
						where Parent.ID not in (Select ID from @CellsInNetwork union select ID from @HopSeedCells)
		
					delete S from @HopSeedCells S
		
					insert into @HopSeedCells 
						select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)

					insert into @CellsInNetwork select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)
			 

					delete from @ChildStructurePartners
					delete from @HopCellsFound
			 
					set @Hops = @Hops - 1
				END

				select ID from @CellsInNetwork
			END
			')


		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkDetails]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				DECLARE @CellsInNetwork integer_list 
				DECLARE @ChildrenInNetwork integer_list 

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops

				select S.* from Structure S
					inner join @CellsInNetwork N ON N.ID = S.ID

				select C.* from Structure C
					inner join @CellsInNetwork N ON N.ID = C.ParentID
		
				insert into @ChildrenInNetwork 
					select ChildStruct.ID from Structure S
					inner join @CellsInNetwork N ON S.ID = N.ID
					inner join Structure ChildStruct ON ChildStruct.ParentID = N.ID

				select SL.* from StructureLink SL
					where SL.SourceID in (Select ID from @ChildrenInNetwork) OR
						  SL.TargetID in (Select ID from @ChildrenInNetwork)
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkStructureLinks]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				DECLARE @CellsInNetwork integer_list 
				DECLARE @ChildrenInNetwork integer_list 

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops

				insert into @ChildrenInNetwork 
					select ChildStruct.ID from Structure S
					inner join @CellsInNetwork N ON S.ID = N.ID
					inner join Structure ChildStruct ON ChildStruct.ParentID = N.ID

				select SL.* from StructureLink SL
					where SL.SourceID in (Select ID from @ChildrenInNetwork) OR
						  SL.TargetID in (Select ID from @ChildrenInNetwork)
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkStructures]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				DECLARE @CellsInNetwork integer_list 
				DECLARE @ChildrenInNetwork integer_list 

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops

				select S.* from Structure S 
					inner join @CellsInNetwork N ON N.ID = S.ID
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkChildStructureIDs]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				DECLARE @CellsInNetwork integer_list 
				DECLARE @ChildrenInNetwork integer_list 

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops
				
				insert into @ChildrenInNetwork 
					select ChildStruct.ID from Structure S
					inner join @CellsInNetwork N ON S.ID = N.ID
					inner join Structure ChildStruct ON ChildStruct.ParentID = N.ID

				select SL.SourceID from StructureLink SL
					where SL.SourceID in (Select ID from @ChildrenInNetwork)
					union
				select SL.TargetID from StructureLink SL
					where SL.TargetID in (Select ID from @ChildrenInNetwork)
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (42, 
		      N'Add procedure for selecting network structure IDs',getDate(),User_ID())
	 COMMIT TRANSACTION fortytwo
	end
	 
	if(not(exists(select (1) from DBVersion where DBVersionID = 43)))
	begin
     print  N'Update spatial queries to use mosaic or volume coordinates'
	 BEGIN TRANSACTION fortythree
		
		 IF OBJECT_ID('SelectSectionStructuresAndLinks') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresAndLinks]
		 
		 Exec('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinks]
			-- Add the parameters for the stored procedure here
			@Z float,
			@QueryDate datetime
			AS
			BEGIN 
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionLocations'') IS NOT NULL DROP TABLE #SectionLocations
					select distinct ParentID into #SectionLocations from Location where Z = @Z order by ParentID

					IF @QueryDate IS NOT NULL
						select s.* from Structure s 
							JOIN #SectionLocations l ON (l.ParentID = s.ID)
							where s.LastModified >= @QueryDate
					ELSE
						select s.* from Structure s JOIN #SectionLocations l ON (l.ParentID = s.ID)

					Select * from StructureLink L
					where (L.TargetID in (Select ParentID from #SectionLocations))
						OR (L.SourceID in (Select ParentID from #SectionLocations)) 

					DROP TABLE #SectionLocations
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionStructuresAndLinksInBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresAndLinksInBounds]
		 
		 IF OBJECT_ID('[SelectSectionStructuresAndLinksInMosaicBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresAndLinksInMosaicBounds]
		 
		 Exec('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinksInMosaicBounds]
			-- Add the parameters for the stored procedure here
			@Z float,
			@BBox geometry,
			@MinRadius float,
			@QueryDate datetime
			AS
			BEGIN 
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionIDsInBounds'') IS NOT NULL DROP TABLE #SectionIDsInBounds
					IF OBJECT_ID(''tempdb..#AllSectionStructuresInBounds'') IS NOT NULL DROP TABLE #AllSectionStructuresInBounds
					select S.* into #SectionStructuresInBounds from Structure S
						inner join (Select distinct ParentID from Location where (@bbox.STIntersects(MosaicShape) = 1 and Z = @Z AND Radius >= @MinRadius)) L ON L.ParentID = S.ID
						
					IF @QueryDate IS NOT NULL
						BEGIN
							select SIB.ID into #SectionIDsInBounds from (
								select S.ID as ID from #SectionStructuresInBounds S
									where S.LastModified >= @QueryDate
								union
								select S.ID as ID from #SectionStructuresInBounds S
									inner join StructureLink SLS ON SLS.SourceID = S.ID
									where SLS.LastModified >= @QueryDate
								union 
								select S.ID as ID from #SectionStructuresInBounds S
									inner join StructureLink SLT ON SLT.TargetID = S.ID
									where SLT.LastModified >= @QueryDate ) SIB

							select S.* from #SectionStructuresInBounds S
								inner join #SectionIDsInBounds Modified ON Modified.ID = S.ID

							Select * from StructureLink L
								where (L.TargetID in (Select ID from #SectionIDsInBounds))
									OR (L.SourceID in (Select ID from #SectionIDsInBounds)) 

							DROP TABLE #SectionIDsInBounds
						END
					ELSE
						BEGIN
							select * from #SectionStructuresInBounds

							Select * from StructureLink L
							where (L.TargetID in (Select ID from #SectionStructuresInBounds))
								OR (L.SourceID in (Select ID from #SectionStructuresInBounds)) 
						END
			  
					DROP TABLE #SectionStructuresInBounds
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionStructuresAndLinksInVolumeBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresAndLinksInVolumeBounds]
		 
		 Exec('
			CREATE PROCEDURE [dbo].[SelectSectionStructuresAndLinksInVolumeBounds]
			-- Add the parameters for the stored procedure here
			@Z float,
			@BBox geometry,
			@MinRadius float,
			@QueryDate datetime
			AS
			BEGIN 
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#SectionIDsInBounds'') IS NOT NULL DROP TABLE #SectionIDsInBounds
					IF OBJECT_ID(''tempdb..#AllSectionStructuresInBounds'') IS NOT NULL DROP TABLE #AllSectionStructuresInBounds
					select S.* into #SectionStructuresInBounds from Structure S
						inner join (Select distinct ParentID from Location where (@bbox.STIntersects(VolumeShape) = 1 and Z = @Z AND Radius >= @MinRadius)) L ON L.ParentID = S.ID
						
					IF @QueryDate IS NOT NULL
						BEGIN
							select SIB.ID into #SectionIDsInBounds from (
								select S.ID as ID from #SectionStructuresInBounds S
									where S.LastModified >= @QueryDate
								union
								select S.ID as ID from #SectionStructuresInBounds S
									inner join StructureLink SLS ON SLS.SourceID = S.ID
									where SLS.LastModified >= @QueryDate
								union 
								select S.ID as ID from #SectionStructuresInBounds S
									inner join StructureLink SLT ON SLT.TargetID = S.ID
									where SLT.LastModified >= @QueryDate ) SIB

							select S.* from #SectionStructuresInBounds S
								inner join #SectionIDsInBounds Modified ON Modified.ID = S.ID

							Select * from StructureLink L
								where (L.TargetID in (Select ID from #SectionIDsInBounds))
									OR (L.SourceID in (Select ID from #SectionIDsInBounds)) 

							DROP TABLE #SectionIDsInBounds
						END
					ELSE
						BEGIN
							select * from #SectionStructuresInBounds

							Select * from StructureLink L
							where (L.TargetID in (Select ID from #SectionStructuresInBounds))
								OR (L.SourceID in (Select ID from #SectionStructuresInBounds)) 
						END
			  
					DROP TABLE #SectionStructuresInBounds
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionLocationsAndLinksInBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationsAndLinksInBounds]
		 
		 IF OBJECT_ID('[SelectSectionLocationsAndLinksInMosaicBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationsAndLinksInMosaicBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionLocationsAndLinksInMosaicBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@Radius float,
					@QueryDate datetime
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds

					--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

					select * into #LocationsInBounds FROM Location where Z = @Z AND (@BBox.STIntersects(MosaicShape) = 1) AND Radius >= @Radius order by ID
	 
					IF @QueryDate IS NOT NULL
						Select * from #LocationsInBounds where LastModified >= @QueryDate
					ELSE
						Select * from #LocationsInBounds
	 
					IF @QueryDate IS NOT NULL
						-- Insert statements for procedure here
						Select * from LocationLink
						 WHERE ((A in 
						(select ID from #LocationsInBounds))
						  OR
						  (B in 
						(select ID from #LocationsInBounds)))
						 AND Created >= @QueryDate
					ELSE
						-- Insert statements for procedure here
						Select * from LocationLink
						 WHERE ((A in (select ID from #LocationsInBounds))
								OR	
								(B in (select ID from #LocationsInBounds)))
	
					DROP TABLE #LocationsInBounds
				END 
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionLocationsAndLinksInVolumeBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationsAndLinksInVolumeBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionLocationsAndLinksInVolumeBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@Radius float,
					@QueryDate datetime
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds

					--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

					select * into #LocationsInBounds FROM Location where Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @Radius order by ID
	 
					IF @QueryDate IS NOT NULL
						Select * from #LocationsInBounds where LastModified >= @QueryDate
					ELSE
						Select * from #LocationsInBounds
	 
					IF @QueryDate IS NOT NULL
						-- Insert statements for procedure here
						Select * from LocationLink
						 WHERE ((A in 
						(select ID from #LocationsInBounds))
						  OR
						  (B in 
						(select ID from #LocationsInBounds)))
						 AND Created >= @QueryDate
					ELSE
						-- Insert statements for procedure here
						Select * from LocationLink
						 WHERE ((A in (select ID from #LocationsInBounds))
								OR	
								(B in (select ID from #LocationsInBounds)))
	
					DROP TABLE #LocationsInBounds
				END 
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end


		 IF OBJECT_ID('[SelectSectionLocationLinksInBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationLinksInBounds]
		 
		 IF OBJECT_ID('[SelectSectionLocationLinksInMosaicBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationLinksInMosaicBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionLocationLinksInMosaicBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@bbox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				--This really needs to check if a line between the two location links intersects the bounding box.

				IF OBJECT_ID(''tempdb..#LocationsAboveZ'') IS NOT NULL DROP TABLE #LocationsAboveZ
				IF OBJECT_ID(''tempdb..#LocationsBelowZ'') IS NOT NULL DROP TABLE #LocationsBelowZ

				--Looks slow, but my tests indicate selecting a single column into the table is slower
				select * into #LocationsAboveZ from Location where Z >= @Z AND (@bbox.STIntersects(MosaicShape) = 1) AND Radius >= @MinRadius order by ID 
				select * into #LocationsBelowZ from Location where Z <= @Z AND (@bbox.STIntersects(MosaicShape) = 1) AND Radius >= @MinRadius order by ID

	
				IF @QueryDate IS NOT NULL
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )))
					 AND Created >= @QueryDate
				ELSE
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 ))) 

				DROP TABLE #LocationsAboveZ
				DROP TABLE #LocationsBelowZ
	 
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionLocationLinksInVolumeBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionLocationLinksInVolumeBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionLocationLinksInVolumeBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@bbox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				--This really needs to check if a line between the two location links intersects the bounding box.

				IF OBJECT_ID(''tempdb..#LocationsAboveZ'') IS NOT NULL DROP TABLE #LocationsAboveZ
				IF OBJECT_ID(''tempdb..#LocationsBelowZ'') IS NOT NULL DROP TABLE #LocationsBelowZ

				--Looks slow, but my tests indicate selecting a single column into the table is slower
				select * into #LocationsAboveZ from Location where Z >= @Z AND (@bbox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID 
				select * into #LocationsBelowZ from Location where Z <= @Z AND (@bbox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID

	
				IF @QueryDate IS NOT NULL
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )))
					 AND Created >= @QueryDate
				ELSE
					Select * from LocationLink
					 WHERE (((A in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsBelowZ)
						 ))
					 OR
						 ((A in
						 (SELECT ID
						  FROM #LocationsBelowZ)
						 )
						  AND
						  (B in 
						(SELECT ID
						  FROM #LocationsAboveZ)
						 ))) 

				DROP TABLE #LocationsAboveZ
				DROP TABLE #LocationsBelowZ
	 
			END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 
		 IF OBJECT_ID('[SelectSectionStructuresInBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresInBounds]
		 
		 IF OBJECT_ID('[SelectSectionStructuresInMosaicBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresInMosaicBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionStructuresInMosaicBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@MinRadius float,
					@QueryDate datetime
				AS
				BEGIN 
						-- SET NOCOUNT ON added to prevent extra result sets from
						-- interfering with SELECT statements.
						SET NOCOUNT ON;

						IF @QueryDate IS NOT NULL
							select S.* from Structure S
								inner join (Select distinct ParentID from Location 
									where (@bbox.STIntersects(MosaicShape) = 1) and Z = @Z AND Radius >= @MinRadius) L 
										ON L.ParentID = S.ID
							WHERE S.LastModified >= @QueryDate
						ELSE
							select S.* from Structure S
								inner join (Select distinct ParentID from Location 
									where (@bbox.STIntersects(MosaicShape) = 1) and Z = @Z AND Radius >= @MinRadius) L 
										ON L.ParentID = S.ID
				END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionStructuresInVolumeBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionStructuresInVolumeBounds]
		 
		 Exec('
				CREATE PROCEDURE [dbo].[SelectSectionStructuresInVolumeBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@MinRadius float,
					@QueryDate datetime
				AS
				BEGIN 
						-- SET NOCOUNT ON added to prevent extra result sets from
						-- interfering with SELECT statements.
						SET NOCOUNT ON;

						IF @QueryDate IS NOT NULL
							select S.* from Structure S
								inner join (Select distinct ParentID from Location 
									where (@bbox.STIntersects(VolumeShape) = 1) and Z = @Z AND Radius >= @MinRadius) L 
										ON L.ParentID = S.ID
							WHERE S.LastModified >= @QueryDate
						ELSE
							select S.* from Structure S
								inner join (Select distinct ParentID from Location 
									where (@bbox.STIntersects(VolumeShape) = 1) and Z = @Z AND Radius >= @MinRadius) L 
										ON L.ParentID = S.ID
				END
			')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionAnnotationsInVolumeBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionAnnotationsInVolumeBounds]
		 
		 Exec('

			 --Return all Structures, StructureLinks, Locations, and LocationLinks in a region
			--If a structure link is modified the host structures in the volume will also be returned
			--If a location link is created the host locations in the bounds will also be returned
			CREATE PROCEDURE [dbo].[SelectSectionAnnotationsInVolumeBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds
				IF OBJECT_ID(''tempdb..#SectionStructureIDsInBounds'') IS NOT NULL DROP TABLE #SectionStructureIDsInBounds
				IF OBJECT_ID(''tempdb..#ModifiedStructuresInBounds'') IS NOT NULL DROP TABLE #ModifiedStructuresInBounds
				IF OBJECT_ID(''tempdb..#ModifiedLocationsInBounds'') IS NOT NULL DROP TABLE #ModifiedLocationsInBounds

				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				select * into #LocationsInBounds FROM Location 
					WHERE Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID

				select distinct L.ParentID as ID into #SectionStructureIDsInBounds from #LocationsInBounds L
								 
				IF @QueryDate IS NOT NULL
					BEGIN
						--Grab all structures who have had a link or location in the region updated. 
						--This ensures each location in the region has a structure
						select SIB.ID into #ModifiedStructuresInBounds from (
							select S.ID as ID from Structure S
								inner join #SectionStructureIDsInBounds SIB ON SIB.ID  = S.ID
									where S.LastModified >= @QueryDate
							union
							select S.ID as ID from #SectionStructureIDsInBounds S
								inner join StructureLink SLS ON SLS.SourceID = S.ID
								where SLS.LastModified >= @QueryDate
							union 
							select S.ID as ID from #SectionStructureIDsInBounds S
								inner join StructureLink SLT ON SLT.TargetID = S.ID
								where SLT.LastModified >= @QueryDate ) SIB


						select * from Structure S
							inner join #ModifiedStructuresInBounds Modified ON Modified.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from #ModifiedStructuresInBounds))
								OR (L.SourceID in (Select ID from #ModifiedStructuresInBounds)) 

						select ML.ID into #ModifiedLocationsInBounds from (
							select L.ID from #LocationsInBounds L
								where L.LastModified >= @QueryDate
							UNION
							select L.ID from #LocationsInBounds L
								inner join LocationLink LL ON LL.A = L.ID
									where LL.Created >= @QueryDate
							UNION
							select L.ID from #LocationsInBounds L
								inner join LocationLink LL ON LL.B = L.ID
									where LL.Created >= @QueryDate
						) ML

						Select * from Location L	
							inner join #ModifiedLocationsInBounds MLIB ON MLIB.ID = L.ID 

						Select * from LocationLink
							WHERE ((A in (select ID from #ModifiedLocationsInBounds))
								OR	
								   (B in (select ID from #ModifiedLocationsInBounds)))

						DROP TABLE #ModifiedStructuresInBounds
						DROP TABLE #ModifiedLocationsInBounds
					END
				ELSE
					BEGIN
						select S.* from Structure S
							inner join #SectionStructureIDsInBounds SIB ON SIB.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from #SectionStructureIDsInBounds))
								OR (L.SourceID in (Select ID from #SectionStructureIDsInBounds)) 

						Select * from Location L 
							inner join #LocationsInBounds LIB ON LIB.ID = L.ID

						Select * from LocationLink
							WHERE ((A in (select ID from #LocationsInBounds))
								OR	
								   (B in (select ID from #LocationsInBounds)))
					END
	
				DROP TABLE #LocationsInBounds
				DROP TABLE #SectionStructureIDsInBounds
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 IF OBJECT_ID('[SelectSectionAnnotationsInMosaicBounds]') IS NOT NULL DROP PROCEDURE dbo.[SelectSectionAnnotationsInMosaicBounds]
		 
		 Exec('

			 --Return all Structures, StructureLinks, Locations, and LocationLinks in a region
			--If a structure link is modified the host structures in the volume will also be returned
			--If a location link is created the host locations in the bounds will also be returned
			CREATE PROCEDURE [dbo].[SelectSectionAnnotationsInMosaicBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#LocationsInBounds'') IS NOT NULL DROP TABLE #LocationsInBounds
				IF OBJECT_ID(''tempdb..#SectionStructureIDsInBounds'') IS NOT NULL DROP TABLE #SectionStructureIDsInBounds
				IF OBJECT_ID(''tempdb..#ModifiedStructuresInBounds'') IS NOT NULL DROP TABLE #ModifiedStructuresInBounds
				IF OBJECT_ID(''tempdb..#ModifiedLocationsInBounds'') IS NOT NULL DROP TABLE #ModifiedLocationsInBounds

				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				select * into #LocationsInBounds FROM Location 
					WHERE Z = @Z AND (@BBox.STIntersects(MosaicShape) = 1) AND Radius >= @MinRadius order by ID

				select distinct L.ParentID as ID into #SectionStructureIDsInBounds from #LocationsInBounds L
								 
				IF @QueryDate IS NOT NULL
					BEGIN
						--Grab all structures who have had a link or location in the region updated. 
						--This ensures each location in the region has a structure
						select SIB.ID into #ModifiedStructuresInBounds from (
							select S.ID as ID from Structure S
								inner join #SectionStructureIDsInBounds SIB ON SIB.ID  = S.ID
									where S.LastModified >= @QueryDate
							union
							select S.ID as ID from #SectionStructureIDsInBounds S
								inner join StructureLink SLS ON SLS.SourceID = S.ID
								where SLS.LastModified >= @QueryDate
							union 
							select S.ID as ID from #SectionStructureIDsInBounds S
								inner join StructureLink SLT ON SLT.TargetID = S.ID
								where SLT.LastModified >= @QueryDate ) SIB


						select * from Structure S
							inner join #ModifiedStructuresInBounds Modified ON Modified.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from #ModifiedStructuresInBounds))
								OR (L.SourceID in (Select ID from #ModifiedStructuresInBounds)) 

						select ML.ID into #ModifiedLocationsInBounds from (
							select L.ID from #LocationsInBounds L
								where L.LastModified >= @QueryDate
							UNION
							select L.ID from #LocationsInBounds L
								inner join LocationLink LL ON LL.A = L.ID
									where LL.Created >= @QueryDate
							UNION
							select L.ID from #LocationsInBounds L
								inner join LocationLink LL ON LL.B = L.ID
									where LL.Created >= @QueryDate
						) ML

						Select * from Location L	
							inner join #ModifiedLocationsInBounds MLIB ON MLIB.ID = L.ID 

						Select * from LocationLink
							WHERE ((A in (select ID from #ModifiedLocationsInBounds))
								OR	
								   (B in (select ID from #ModifiedLocationsInBounds)))

						DROP TABLE #ModifiedStructuresInBounds
						DROP TABLE #ModifiedLocationsInBounds
					END
				ELSE
					BEGIN
						select S.* from Structure S
							inner join #SectionStructureIDsInBounds SIB ON SIB.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from #SectionStructureIDsInBounds))
								OR (L.SourceID in (Select ID from #SectionStructureIDsInBounds)) 

						Select * from Location L 
							inner join #LocationsInBounds LIB ON LIB.ID = L.ID

						Select * from LocationLink
							WHERE ((A in (select ID from #LocationsInBounds))
								OR	
								   (B in (select ID from #LocationsInBounds)))
					END
	
				DROP TABLE #LocationsInBounds
				DROP TABLE #SectionStructureIDsInBounds
			END 
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end


	 INSERT INTO DBVersion values (43, 
		      N'Update spatial queries to use mosaic or volume coordinates',getDate(),User_ID())
	 COMMIT TRANSACTION fortythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 44)))
	begin
     print N'Create role for annotation power user'
     BEGIN TRANSACTION fortyfour

		IF DATABASE_PRINCIPAL_ID('role') IS NULL
		begin
			CREATE ROLE [AnnotationPowerUser]
		end

		GRANT EXECUTE ON UpdateStructureType TO [AnnotationPowerUser]
		GRANT VIEW DEFINITION ON UpdateStructureType TO [AnnotationPowerUser]

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (44, 
		   N'Create role for annotation power user',getDate(),User_ID())

	 COMMIT TRANSACTION fortyfour
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 45)))
	begin
     print N'Repeate update triggers to use more precise SYSUTCDATETIME() function.  This was repeated because two patches used #20.'
     BEGIN TRANSACTION fortyfive
		IF EXISTS(select * from sys.triggers where name = 'Location_update')
		BEGIN
			DROP TRIGGER [dbo].[Location_update];
		END
				
		IF EXISTS(select * from sys.triggers where name = 'Structure_LastModified')
		BEGIN
			DROP TRIGGER [dbo].[Structure_LastModified];
		END
		
		IF EXISTS(select * from sys.triggers where name = 'StructureType_LastModified')
		BEGIN
			DROP TRIGGER [dbo].[StructureType_LastModified];
		END
		
		EXEC('
			 CREATE TRIGGER [dbo].[Location_update] 
				ON  [dbo].[Location]
				FOR UPDATE
				AS 
					Update dbo.Location
					Set LastModified = (SYSUTCDATETIME())
					WHERE ID in (SELECT ID FROM inserted)
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;');
				
		EXEC('CREATE TRIGGER [dbo].[Structure_LastModified] 
			   ON  [dbo].[Structure]
			   FOR UPDATE
			AS 
				Update dbo.[Structure]
				Set LastModified = (SYSUTCDATETIME())
				WHERE ID in (SELECT ID FROM inserted)
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;');
				
		EXEC('CREATE TRIGGER [dbo].[StructureType_LastModified] 
			   ON  [dbo].[StructureType]
			   FOR UPDATE
			AS 
				Update dbo.[StructureType]
				Set LastModified = (SYSUTCDATETIME())
				WHERE ID in (SELECT ID FROM inserted)
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;');
			
		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (45, 
		   'Repeate update triggers to use more precise SYSUTCDATETIME() function.  This was repeated because two patches used #20.',getDate(),User_ID())

	 COMMIT TRANSACTION fortyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 46)))
	begin
     print N'Add geometry functions used for spatial migration'
     BEGIN TRANSACTION fortysix
		 
		 		IF OBJECT_ID (N'dbo.ufnTranslatePoint', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnTranslatePoint;
				
				EXEC('
				CREATE FUNCTION dbo.ufnTranslatePoint(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				--Return POINT S translated by values in Point T
				BEGIN
					DECLARE @XNudge float
					DECLARE @YNudge float
	
					return geometry::Point(@S.STX + @T.STX, @S.STY + @T.STY, @S.STSrid)
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end
				

				IF OBJECT_ID (N'dbo.ufnVector', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnVector;
				
				EXEC('
				CREATE FUNCTION dbo.ufnVector(@Angle float, @Magnitude float)
				RETURNS geometry 
				AS 
				--Return A vector from origin 0,0 at Angle with magnitude M
				BEGIN
					return geometry::Point(COS(@Angle) * @Magnitude,
										   SIN(@Angle) * @Magnitude, 0)
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnTriangleArea', N'FN') IS NOT NULL
					DROP FUNCTION ufnTriangleArea;
				
				EXEC('
				CREATE FUNCTION dbo.ufnTriangleArea(@P1 geometry, @P2 geometry, @P3 geometry)
				RETURNS float 
				AS 
				-- Returns the stock level for the product.
				BEGIN
					DECLARE @ret float
					DECLARE @S float
					DECLARE @A float
					DECLARE @B float
					DECLARE @C float
					set @A = @P1.STDistance(@P2)
					set @B = @P2.STDistance(@P3)
					set @C = @P3.STDistance(@P1)
					set @S = (@A + @B + @C) / 2.0
					set @ret = SQRT(@S * (@S - @A) * (@S - @B) * (@S - @C))
					RETURN @ret;
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnAngleBetweenShapes', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnAngleBetweenShapes;
				
				EXEC('
				CREATE FUNCTION [dbo].[ufnAngleBetweenShapes](@S geometry, @T geometry)
					RETURNS float 
					AS 
					-- Returns a line where two circles intersect.  
					-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
					BEGIN
						DECLARE @Angle float 

						DECLARE @SCenter geometry
						DECLARE @TCenter geometry
						set @SCenter = @S.STCentroid ( )
						set @TCenter = @T.STCentroid ( )
						set @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX)
						RETURN @Angle
					END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromPoints', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromPoints;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromPoints(@P1 geometry, @P2 geometry)
				RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
					if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '' '' +
																   STR(@P1.Z, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '' '' +
																   STR(@P2.Z, 10,8) + '')'',0)
					ELSE
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '')'',0)
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromThreePoints', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromThreePoints;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromThreePoints(@P1 geometry, @P2 geometry, @P3 geometry)
				RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
					if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '' '' +
																   STR(@P1.Z, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '' '' +
																   STR(@P2.Z, 10,8) + '', '' +
																   STR(@P3.STX, 10,8) + '' '' +
																   STR(@P3.STY, 10,8) + '' '' +
																   STR(@P3.Z, 10,8) + '')'',0)
					ELSE
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '', '' + 
																   STR(@P3.STX, 10,8) + '' '' +
																   STR(@P3.STY, 10,8) + '')'',0)
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromAngleAndDistance', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromAngleAndDistance;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromAngleAndDistance(@Angle float, @distance float, @offset geometry)
				RETURNS geometry
				AS 
				-- Returns a line centered on offset with @angle and total length = @distance
				BEGIN
					DECLARE @ret geometry
					DECLARE @P1X float
					DECLARE @P1Y float
					DECLARE @P2X float
					DECLARE @P2Y float
					DECLARE @Radius float
					DECLARE @Tau float
					set @Radius = @distance / 2.0 

					--Need to create a line centered on 0,0 so we can translate it to the center of S
					set @P1X = (COS(@Angle - PI()) * @Radius) + @offset.STX
					set @P1Y = (SIN(@Angle - PI()) * @Radius) + @offset.STY
					set @P2X = (COS(@Angle) * @Radius) + @offset.STX
					set @P2Y = (SIN(@Angle) * @Radius) + @offset.STY

					if @Offset.Z is NOT NULL
						set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
																STR(@P1Y, 10,8) + '' '' +
																STR(@offset.Z, 10, 8) + '', '' + 
																STR(@P2X, 10,8) + '' '' +
																STR(@P2Y, 10,8) + '' '' +
																STR(@offset.Z, 10, 8) + '')'',0)
					ELSE
						set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
																STR(@P1Y, 10,8) + '', '' + 
																STR(@P2X, 10,8) + '' '' +
																STR(@P2Y, 10,8) + '')'',0)
				  
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromLinkedShapes', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromLinkedShapes;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromLinkedShapes(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
	
					IF @T.STIntersects(@S) = 1 AND @S.STContains(@T) = 0 AND @T.STContains(@S) = 0
					BEGIN
						DECLARE @Points geometry
						SET @Points = @S.STBoundary().STIntersection(@T.STBoundary())
						SET @ret = DBO.ufnLineFromPoints(@Points.STGeometryN(1), @Points.STGeometryN(2))
					END
					ELSE
					BEGIN
						DECLARE @SCenter geometry
						DECLARE @TCenter geometry
						DECLARE @Radius float
						DECLARE @Angle float
						set @SCenter = @S.STCentroid ( )
						set @TCenter = @T.STCentroid ( )
						set @Radius = SQRT(@T.STArea() / PI())
						set @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX) + (PI() / 2.0)
		
						set @ret = dbo.ufnLineFromAngleAndDistance( @Angle, @Radius * 2, @TCenter)
					END
			 
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnCreateCircle', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnCreateCircle;
				
				EXEC('
				CREATE FUNCTION dbo.ufnCreateCircle(@C geometry, @Radius float)
				RETURNS geometry 
				AS 
				---Create a circle at point C with radius
				BEGIN
					declare @MinX float
					declare @MinY float
					declare @MaxX float
					declare @MaxY float

					set @MinX = @C.STX - @Radius
					set @MinY = @C.STY - @Radius
					set @MaxX = @C.STX + @Radius
					set @MaxY = @C.STY + @Radius

					RETURN geometry::STGeomFromText(''CURVEPOLYGON( CIRCULARSTRING(   ''+ STR(@MinX,16,2) + '' '' + STR(@C.STY,16,2) + '','' +
																		   + STR(@C.STX,16,2) + '' '' + STR(@MaxY,16,2) + '','' +
																		   + STR(@MaxX,16,2) + '' '' + STR(@C.STY,16,2) + '','' +
																		   + STR(@C.STX,16,2) + '' '' + STR(@MinY,16,2) + '','' +
																		   + STR(@MinX,16,2) + '' '' + STR(@C.STY,16,2) + '' ))'', 0);
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromThreePoints', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromThreePoints;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromThreePoints(@P1 geometry, @P2 geometry, @P3 geometry)
				RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
					if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '' '' +
																   STR(@P1.Z, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '' '' +
																   STR(@P2.Z, 10,8) + '', '' +
																   STR(@P3.STX, 10,8) + '' '' +
																   STR(@P3.STY, 10,8) + '' '' +
																   STR(@P3.Z, 10,8) + '')'',0)
					ELSE
						SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1.STX, 10,8) + '' '' +
																   STR(@P1.STY, 10,8) + '', '' +
																   STR(@P2.STX, 10,8) + '' '' +
																   STR(@P2.STY, 10,8) + '', '' + 
																   STR(@P3.STX, 10,8) + '' '' +
																   STR(@P3.STY, 10,8) + '')'',0)
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnWeightedMidpointBetweenCircles', N'FN') IS NOT NULL
					DROP FUNCTION ufnWeightedMidpointBetweenCircles;
				
				EXEC('
				CREATE FUNCTION dbo.ufnWeightedMidpointBetweenCircles(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
					--We are trying to find the point between two circles where the distances, normalized by ratio,
					-- from the centers to point P are equal.  We call this normalized value Z1 & Z2 for Circle 1 & 2
					-- Z should be from 0 to 1 for each circle.  If it is not we return NULL.  
					-- There are two possible Z values.  If both fall within 0 to 1 we take the one between the circles
				BEGIN
					DECLARE @ret geometry
					DECLARE @Distance float
					DECLARE @SCenter geometry
					DECLARE @TCenter geometry
					DECLARE @SRadius float
					DECLARE @TRadius float
					DECLARE @Angle float
					DECLARE @X1_MID float
					DECLARE @Y1_MID float

					DECLARE @X2_MID float
					DECLARE @Y2_MID float

					DECLARE @RadiusDiff float
					DECLARE @RadiusSum float
					DECLARE @RadiusRatio float

					DECLARE @Z1 float
					DECLARE @Z2 float

					DECLARE @S_MID_DIST1 float
					DECLARE @T_MID_DIST1 float
					DECLARE @S_MID_DIST2 float
					DECLARE @T_MID_DIST2 float

					set @SCenter = @S.STCentroid ( )
					set @TCenter = @T.STCentroid ( )
					set @SRadius = SQRT(@S.STArea() / PI())
					set @TRadius = SQRT(@T.STArea() / PI())

					set @RadiusDiff = @TRadius - @SRadius
					set @RadiusSum = @TRadius + @SRadius

					IF @RadiusDiff = 0 BEGIN
						return geometry::Point((@SCenter.STX + @TCenter.STX) / 2.0,
											   (@SCenter.STY + @TCenter.STY) / 2.0,
											   0)
					END

					--There are two possible midpoints
					set @X1_MID = ((-@SRadius * @TCenter.STX) / @RadiusDiff) + ((@TRadius * @SCenter.STX) / @RadiusDiff)
					set @X2_MID = ((@SRadius * @TCenter.STX) / @RadiusSum) + ((@TRadius * @SCenter.STX) / @RadiusSum)

					set @Y1_MID = ((-@SRadius * @TCenter.STY) / @RadiusDiff) + ((@TRadius * @SCenter.STY) / @RadiusDiff)
					set @Y2_MID = ((@SRadius * @TCenter.STY) / @RadiusSum) + ((@TRadius * @SCenter.STY) / @RadiusSum)


					set @S_MID_DIST1 = SQRT(POWER(@X1_MID - @SCenter.STX,2) + POWER(@Y1_MID - @SCenter.STY,2))
					set @S_MID_DIST2 = SQRT(POWER(@X2_MID - @SCenter.STX,2) + POWER(@Y2_MID - @SCenter.STY,2))

					--set @T_MID_DIST1 = SQRT(POWER(@X1_MID - @TCenter.STX,2) + POWER(@Y1_MID - @TCenter.STY,2))
					--set @T_MID_DIST2 = SQRT(POWER(@X2_MID - @TCenter.STX,2) + POWER(@Y2_MID - @TCenter.STY,2))

					set @Z1 = @S_MID_DIST1 / @SRadius
					set @Z2 = @S_MID_DIST2 / @SRadius

					IF(@Z1 > 1.0 AND @Z2 > 1.0)
						return NULL
	
					IF(@Z1 <= @Z2)
						return geometry::Point(@X1_MID, @Y1_MID, 0)
					ELSE
						return geometry::Point(@X2_MID, @Y2_MID, 0)
	
					--set @Angle = dbo.ufnAngleBetweenShapes(@S,@T)
					--set @Distance = @SCenter.STDistance(@TCenter)

					RETURN @ret
				END

				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnIntersectingCurveForCircles', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnIntersectingCurveForCircles;

				EXEC('
				CREATE FUNCTION dbo.ufnIntersectingCurveForCircles(@S geometry, @T geometry, @SeperateDistance float)
				RETURNS geometry 
				AS 
					--Returns a three part line that passes through the points where the two circles intersect and the weighted
					--midpoint between the circles
					--@SeperateDistance Nudges the line away from the target geometry by a set distance.  Used to prevent lines from 
					--perfectly overlapping when migrating linked source and target locations
				BEGIN
					DECLARE @ret geometry
					DECLARE @Points geometry
					DECLARE @Midpoint geometry
					DECLARE @SBounds geometry
					DECLARE @TBounds geometry

					IF(@S.STDimension() > 1)
						set @SBounds = @S.STBoundary() 
					ELSE
						set @SBounds = @S

					IF(@T.STDimension() > 1)
						set @TBounds = @T.STBoundary() 
					ELSE
						set @TBounds = @T

					SET @Points = @SBounds.STIntersection(@TBounds)
					SET @Midpoint = dbo.ufnWeightedMidpointBetweenCircles(@S, @T)

					DECLARE @Startpoint geometry
					DECLARE @Endpoint geometry
					set @Startpoint = @Points.STGeometryN(1)
					set @Endpoint = @Points.STGeometryN(2)
	
					IF @SeperateDistance IS NOT NULL
					BEGIN
						DECLARE @Angle float
						DECLARE @TranslateVector geometry
						set @Angle = dbo.ufnAngleBetweenShapes(@S,@T)
						set @TranslateVector = dbo.ufnVector(@Angle, @SeperateDistance)
						set @Startpoint = dbo.ufnTranslatePoint(@Startpoint, @TranslateVector)
						set @Endpoint = dbo.ufnTranslatePoint(@Endpoint, @TranslateVector)
						set @Midpoint = dbo.ufnTranslatePoint(@Midpoint, @TranslateVector)

					END

					SET @ret = dbo.ufnLineFromThreePoints(@Startpoint, @Midpoint, @Endpoint)
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineFromAngleAndDistance', N'FN') IS NOT NULL
					DROP FUNCTION ufnLineFromAngleAndDistance;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineFromAngleAndDistance(@Angle float, @distance float, @offset geometry)
				RETURNS geometry
				AS 
				-- Returns a line centered on offset with @angle and total length = @distance
				BEGIN
					DECLARE @ret geometry
					DECLARE @P1X float
					DECLARE @P1Y float
					DECLARE @P2X float
					DECLARE @P2Y float
					DECLARE @Radius float
					DECLARE @Tau float
					set @Radius = @distance / 2.0 

					--Need to create a line centered on 0,0 so we can translate it to the center of S
					set @P1X = (COS(@Angle - PI()) * @Radius) + @offset.STX
					set @P1Y = (SIN(@Angle - PI()) * @Radius) + @offset.STY
					set @P2X = (COS(@Angle) * @Radius) + @offset.STX
					set @P2Y = (SIN(@Angle) * @Radius) + @offset.STY

					if @Offset.Z is NOT NULL
						set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
																STR(@P1Y, 10,8) + '' '' +
																STR(@offset.Z, 10, 8) + '', '' + 
																STR(@P2X, 10,8) + '' '' +
																STR(@P2Y, 10,8) + '' '' +
																STR(@offset.Z, 10, 8) + '')'',0)
					ELSE
						set @ret = geometry::STLineFromText( ''LINESTRING ( '' + STR(@P1X, 10,8)  + '' '' +
																STR(@P1Y, 10,8) + '', '' + 
																STR(@P2X, 10,8) + '' '' +
																STR(@P2Y, 10,8) + '')'',0)
				  
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnLineThroughCircle', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnLineThroughCircle;
				
				EXEC('
				CREATE FUNCTION dbo.ufnLineThroughCircle(@S geometry, @T geometry, @Perpendicular bit)
				RETURNS geometry 
				AS 
				--Return a line passing through the center of circle S perpendicular to target point @T
				BEGIN
					DECLARE @SCenter geometry
					DECLARE @TCenter geometry
					DECLARE @ret geometry
					DECLARE @Radius float
					DECLARE @Angle float
					set @SCenter = @S.STCentroid ( )
					set @TCenter = @T.STCentroid ( )
					set @Radius = SQRT(@S.STArea() / PI())
					set @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX)
					IF @Perpendicular = 1
						set @Angle = @Angle + (PI() / 2.0)
		
					set @ret = dbo.ufnLineFromAngleAndDistance( @Angle, @Radius * 2, @SCenter)
					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end


				IF OBJECT_ID (N'dbo.ufnPerpendicularLineThroughCircle', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnPerpendicularLineThroughCircle;
				
				EXEC('
				CREATE FUNCTION dbo.ufnPerpendicularLineThroughCircle(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				--Return a line passing through the center of circle S perpendicular to target point @T
				BEGIN
					RETURN dbo.ufnLineThroughCircle(@S,@T,1)
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end


				IF OBJECT_ID (N'dbo.ufnParallelLineThroughCircle', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnParallelLineThroughCircle;
				
				EXEC('
				CREATE FUNCTION dbo.ufnParallelLineThroughCircle(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				--Return a line passing through the center of circle S towards target point @T
				BEGIN
					RETURN dbo.ufnLineThroughCircle(@S,@T,0)
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end

				IF OBJECT_ID (N'dbo.ufnPerpendicularLineToIntersectionPointOfCircles', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnPerpendicularLineToIntersectionPointOfCircles;
				
				EXEC('
				CREATE FUNCTION dbo.ufnPerpendicularLineToIntersectionPointOfCircles(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				-- Return a line that passes from the edge of circle S, through the center of S, and terminates at the midpoint between S AND T
				BEGIN
					DECLARE @ret geometry
					DECLARE @SCenter geometry
					DECLARE @TCenter geometry
					DECLARE @Midpoint geometry
					DECLARE @Edgepoint geometry
					DECLARE @Angle float
					DECLARE @SRadius float	
					SET @SCenter = @S.STCentroid()
					SET @TCenter = @T.STCentroid()
					SET @Midpoint = dbo.ufnWeightedMidpointBetweenCircles(@S, @T)
					SET @SRadius = SQRT(@S.STArea() / PI())

					if @SCenter.STX = @Midpoint.STX AND @SCenter.STY = @Midpoint.STY 
						return @SCenter

					SET @Angle = ATN2(@SCenter.STY - @TCenter.STY, @SCenter.STX - @TCenter.STX)

					--If Midpoint is NULL it means the circles do not overlap
					IF (@Midpoint IS NULL)
						return dbo.ufnLineFromAngleAndDistance(@Angle, @SRadius * 2, @SCenter)
	 
					SET @Edgepoint = dbo.ufnTranslatePoint(dbo.ufnVector(@Angle, @SRadius), @SCenter);
					SET @ret = dbo.ufnLineFromPoints(@Edgepoint, @Midpoint);
					return @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN
				end
		

				IF OBJECT_ID (N'dbo.ufnParallelLineForLinkedShapes', N'FN') IS NOT NULL
					DROP FUNCTION dbo.ufnParallelLineForLinkedShapes;
				
				EXEC('

				CREATE FUNCTION dbo.ufnParallelLineForLinkedShapes(@S geometry, @T geometry)
					RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
	
					IF @T.STIntersects(@S) = 1 AND @S.STContains(@T) = 0 AND @T.STContains(@S) = 0
					BEGIN
						set @ret = dbo.ufnIntersectingCurveForCircles(@S,@T, 8.0)
					END
					ELSE
					BEGIN
						set @ret = dbo.ufnParallelLineThroughCircle(@S, @T)
					END

					RETURN @ret
				END
				');

				if(@@error <> 0)
				begin
				ROLLBACK TRANSACTION 
				RETURN 
				end

				IF OBJECT_ID (N'dbo.ufnPerpendicularLineForLinkedShapes', N'FN') IS NOT NULL
					DROP FUNCTION ufnPerpendicularLineForLinkedShapes;
				
				EXEC('
				CREATE FUNCTION dbo.ufnPerpendicularLineForLinkedShapes(@S geometry, @T geometry)
				RETURNS geometry 
				AS 
				-- Returns a line where two circles intersect.  
				-- If they do not intersect returns a line that is perpendicular to a direct line between two shapes.  Centered on T.
				BEGIN
					DECLARE @ret geometry
	
					IF @T.STIntersects(@S) = 1 AND @S.STContains(@T) = 0 AND @T.STContains(@S) = 0
					BEGIN
						set @ret = dbo.ufnPerpendicularLineToIntersectionPointOfCircles(@S,@T)
					END
					ELSE
					BEGIN
						set @ret = dbo.ufnPerpendicularLineThroughCircle(@S,@T)
					END
			 
					RETURN @ret
				END
				');

		--any potential errors get reported, and the script is rolled back and terminated
		 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (46, 
		   N'Add geometry functions used for spatial migration',getDate(),User_ID())

	 COMMIT TRANSACTION fortysix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 47)))
	begin
     print N'Convert Z to integer from double'
     BEGIN TRANSACTION fortyseven

	 ------------------------------ Alter Z to an integer column --------------------------------------------------------

		DROP STATISTICS [Location].[_dta_stat_Location_ParentID_ID_Z], [Location].[_dta_stat_Location_Z_ID]
		DROP INDEX Z on dbo.Location

		ALTER TABLE dbo.Location ALTER COLUMN Z bigint NOT NULL
		

		CREATE NONCLUSTERED INDEX [Z] ON [dbo].[Location] 
			(
				[Z] ASC
			)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
		

		CREATE STATISTICS [_dta_stat_Location_ParentID_ID_Z] ON [dbo].[Location]([ParentID], [ID], [Z])
		CREATE STATISTICS [_dta_stat_Location_Z_ID] ON [dbo].[Location]([Z], [ID])
		 
	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (47, 
		   N'Convert Z to integer from double',getDate(),User_ID())

	 COMMIT TRANSACTION fortyseven
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 48)))
	begin
     print N'Grant permissions on integer_list'
     BEGIN TRANSACTION fortyeight

	 Grant EXECUTE on TYPE::integer_list to public  

	 exec('CREATE FUNCTION TypeIDToName
		(
			-- Add the parameters for the function here
			@ID bigint 
		)
		RETURNS nvarchar(128)
		BEGIN
			-- Declare the return variable here
			DECLARE @Retval nvarchar(128)

			-- Add the T-SQL statements to compute the return value here
			SELECT top 1 @Retval = Name from StructureType ST where ST.ID = @ID

			-- Return the result of the function
			RETURN @Retval

		END')

		Grant EXECUTE on TypeIDToName to public  

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (48, 
		   N'Grant permissions on integer_list',getDate(),User_ID())

	 COMMIT TRANSACTION fortyeight
	 end

	if(not(exists(select (1) from DBVersion where DBVersionID = 49)))
	begin
     print N'Calculate VolumeX/Y correctly for LineStrings'
     BEGIN TRANSACTION fortynine
	  
	  ALTER TABLE Location DROP COLUMN VolumeX 
	  ALTER TABLE Location ADD VolumeX as ISNULL(VolumeShape.STCentroid().STX, ISNULL(VolumeShape.STX, ISNULL(VolumeShape.STEnvelope().STCentroid().STX, 0))) PERSISTED
	  ALTER TABLE Location DROP COLUMN VolumeY
	  ALTER TABLE Location ADD VolumeY as ISNULL(VolumeShape.STCentroid().STY, ISNULL(VolumeShape.STY, ISNULL(VolumeShape.STEnvelope().STCentroid().STY, 0))) PERSISTED
	   
	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		  --insert the second version marker
		 INSERT INTO DBVersion values (49, 
		   N'Calculate VolumeX/Y correctly for LineStrings',getDate(),User_ID())

	 COMMIT TRANSACTION fortynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 50)))
	begin
     print N'Add width column'
     BEGIN TRANSACTION fifty
	   
	  -- ALTER TABLE Location DROP COLUMN Width 
	  ALTER TABLE Location ADD Width float NULL

	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		 
		  --insert the second version marker
		 INSERT INTO DBVersion values (50, 
		   N'Add width column',getDate(),User_ID())

	 COMMIT TRANSACTION fifty
	end
	
	if(not(exists(select (1) from DBVersion where DBVersionID = 51)))
	begin
     print N'Convert Radius to computed column and add a new width property for use with lines'
     BEGIN TRANSACTION fiftyone 

	 EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Width used for line annotation types' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Width'
	  
	 --ALTER TABLE Location DROP CONSTRAINT chk_Location_Width

	 EXEC('UPDATE Location SET Width = Radius FROM Location WHERE TypeCode != 1')
	 
	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
	 
	  EXEC('ALTER TABLE Location
		ADD CONSTRAINT chk_Location_Width CHECK (
			(TypeCode = 1 AND Width IS NULL) OR
			(TypeCode != 1 AND Width IS NOT NULL)
		) ')

	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

      EXEC(' ALTER TABLE Location DROP CONSTRAINT DF_Location_Radius ')

	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	  EXEC( ' ALTER TABLE Location DROP COLUMN Radius ')

	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
	  
	  EXEC(' ALTER TABLE Location ADD Radius as  
		CASE MosaicShape.STDimension()
			WHEN 0 THEN 0
			WHEN 1 THEN MosaicShape.STLength() / 2.0
			WHEN 2 THEN SQRT( MosaicShape.STArea() / PI() )
		END PERSISTED NOT NULL ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 EXEC sys.sp_addextendedproperty @name=N'MS_Description', @value=N'Radius, calculated column needed for backwards compatability' , @level0type=N'SCHEMA',@level0name=N'dbo', @level1type=N'TABLE',@level1name=N'Location', @level2type=N'COLUMN',@level2name=N'Radius'

		  --insert the second version marker
		 INSERT INTO DBVersion values (51, 
		   N'Convert Radius to computed column and add a new width property for use with lines',getDate(),User_ID())

	 COMMIT TRANSACTION fiftyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 52)))
	begin
     print N'Add table listing which structures are allowed to be linked'
     BEGIN TRANSACTION fiftytwo
	   
	   -- ALTER TABLE Location DROP COLUMN Width 
	  CREATE TABLE [dbo].[PermittedStructureLink](
		[SourceTypeID] [bigint] NOT NULL,
		[TargetTypeID] [bigint] NOT NULL,
		[Bidirectional] [BIT] NOT NULL,
		CONSTRAINT [PK_PermittedStructureLink] PRIMARY KEY CLUSTERED 
	(
		[SourceTypeID] ASC,
		[TargetTypeID] ASC
	)WITH (PAD_INDEX  = OFF, STATISTICS_NORECOMPUTE  = OFF, IGNORE_DUP_KEY = OFF, ALLOW_ROW_LOCKS  = ON, ALLOW_PAGE_LOCKS  = ON) ON [PRIMARY]
	) ON [PRIMARY]

	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	ALTER TABLE [dbo].[PermittedStructureLink]  WITH CHECK ADD  CONSTRAINT [FK_PermittedStructureLink_SourceType] FOREIGN KEY([SourceTypeID])
	REFERENCES [dbo].[StructureType] ([ID])

	ALTER TABLE [dbo].[PermittedStructureLink]  WITH CHECK ADD  CONSTRAINT [FK_PermittedStructureLink_TargetType] FOREIGN KEY([TargetTypeID])
	REFERENCES [dbo].[StructureType] ([ID])


		  --insert the second version marker
		 INSERT INTO DBVersion values (52, 
		   N'Add table listing which structures are allowed to be linked',getDate(),User_ID())

	 COMMIT TRANSACTION fiftytwo
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 53)))
	begin
     print N'Grant permissions on spatial user-defined-functions'
     BEGIN TRANSACTION fiftythree

	 Grant EXECUTE on ufnAngleBetweenShapes to public
	 Grant EXECUTE on ufnCreateCircle to public
	 Grant EXECUTE on ufnIntersectingCurveForCircles to public
	 Grant EXECUTE on ufnLineFromAngleAndDistance to public
	 Grant EXECUTE on ufnLineFromLinkedShapes to public
	 Grant EXECUTE on ufnLineFromPoints to public
	 Grant EXECUTE on ufnLineFromLinkedShapes to public
	 Grant EXECUTE on ufnLineFromThreePoints to public
	 Grant EXECUTE on ufnLineThroughCircle to public
	 Grant EXECUTE on ufnParallelLineForLinkedShapes to public
	 Grant EXECUTE on ufnParallelLineThroughCircle to public
	 Grant EXECUTE on ufnPerpendicularLineForLinkedShapes to public
	 Grant EXECUTE on ufnPerpendicularLineThroughCircle to public
	 Grant EXECUTE on ufnPerpendicularLineToIntersectionPointOfCircles to public
	 Grant EXECUTE on ufnTranslatePoint to public
	 Grant EXECUTE on ufnTriangleArea to public
	 Grant EXECUTE on ufnVector to public
	 Grant EXECUTE on ufnWeightedMidpointBetweenCircles to public
	 Grant EXECUTE on XYScale to public
	 Grant EXECUTE on XYScaleUnits to public
	 Grant EXECUTE on ZScale to public
	 Grant EXECUTE on ZScaleUnits to public

	 Grant EXECUTE on SelectStructure to public
	 Grant EXECUTE on SelectStructureLocations to public
	 Grant EXECUTE on SelectStructureLocationLinks to public
	 Grant EXECUTE on SelectAllStructures to public
	 Grant EXECUTE on SelectAllStructureLocations to public
	 Grant EXECUTE on SelectAllStructureLocationLinks to public
	 

	  INSERT INTO DBVersion values (53, 
		   N'Grant permissions on spatial user-defined-functions',getDate(),User_ID())

	 COMMIT TRANSACTION fiftythree
	end

	
	if(not(exists(select (1) from DBVersion where DBVersionID = 54)))
	begin
     print N'Create ufn for measuring structure area'
     BEGIN TRANSACTION fiftyfour

	 EXEC('
	 CREATE FUNCTION ufnStructureArea
	(
		-- Add the parameters for the function here
		@StructureID bigint
	)
	RETURNS float
	AS
	BEGIN
		declare @Area float
		declare @AreaScalar float
		--Measures the area of the PSD
		set @AreaScalar = dbo.XYScale() * dbo.ZScale()

	
		select top 1 @Area = sum(MosaicShape.STLength()) * @AreaScalar from Location 
		where ParentID = @StructureID
		group by ParentID
	  
		-- Return the result of the function
		RETURN @Area

	END
	')

	Grant EXECUTE on ufnStructureArea to public
	 

	  INSERT INTO DBVersion values (54, 
		   N'Create ufn for measuring structure area',getDate(),User_ID())

	 COMMIT TRANSACTION fiftyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 55)))
	begin
     print N'Create stored procedure for recursively selecting child IDs for a structure'
     BEGIN TRANSACTION fiftyfive

	 EXEC('
		CREATE PROCEDURE [dbo].[RecursiveSelectChildStructureIDs]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY
			AS
			BEGIN 	 
				DECLARE @NumSeedStructures int
				DECLARE @SeedStructures integer_list
				DECLARE @ChildStructures integer_list 

				insert into @SeedStructures select ID from @IDs 

				select @NumSeedStructures=count(ID) from @SeedStructures

				while @NumSeedStructures > 0
				BEGIN
					DECLARE @NewChildStructures integer_list 
					insert into @NewChildStructures
						select distinct Child.ID from Structure Child
							inner join @SeedStructures Parents on Parents.ID = Child.ParentID

					delete from @SeedStructures
					insert into @SeedStructures select ID from @NewChildStructures
					select @NumSeedStructures=count(ID) from @SeedStructures

					insert into @ChildStructures select ID from @NewChildStructures
					delete from @NewChildStructures
				END

				select ID from @ChildStructures
			END
	')

	Grant EXECUTE on RecursiveSelectChildStructureIDs to public
	  
	  INSERT INTO DBVersion values (55, 
		   N'Create stored procedure for recursively selecting child IDs for a structure',getDate(),User_ID())

	 COMMIT TRANSACTION fiftyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 56)))
	begin
     print N'Create ufn for measuring structure volume'
     BEGIN TRANSACTION fiftysix

	 EXEC('
		 CREATE FUNCTION ufnStructureVolume
		(
			-- Add the parameters for the function here
			@StructureID bigint
		)
		RETURNS float
		AS
		BEGIN
			declare @Area float
			declare @AreaScalar float
			--Measures the area of the PSD
			set @AreaScalar = dbo.XYScale() * dbo.ZScale()

			select top 1 @Area = sum(MosaicShape.STArea()) * @AreaScalar from Location 
			where ParentID = @StructureID
			group by ParentID
	  
			-- Return the result of the function
			RETURN @Area

		END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		Grant EXECUTE on ufnStructureVolume to public

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	  INSERT INTO DBVersion values (56, 
		   N'Create ufn for measuring structure volume',getDate(),User_ID())

	 COMMIT TRANSACTION fiftysix
	end
	 
	if(not(exists(select (1) from DBVersion where DBVersionID = 57)))
	begin
     print N'Update UDTs for Locations to include width column'
     BEGIN TRANSACTION fiftyseven

		EXEC('
		ALTER FUNCTION [dbo].[SectionLocations](@Z float)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location where Z = @Z
				);
		')
		
		EXEC('
			ALTER FUNCTION [dbo].[SectionLocationsModifiedAfterDate](@Z float, @QueryDate datetime)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location 
					where Z = @Z AND LastModified >= @QueryDate
				);
		')

	  INSERT INTO DBVersion values (57, 
		    N'Update UDTs for Locations to include width column',getDate(),User_ID())

	 COMMIT TRANSACTION fiftyseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 58)))
	begin
     print N'Add unique constraint to PermittedStructureLink table'
     BEGIN TRANSACTION fiftyeight
	   
	   --EXEC('ALTER TABLE [dbo].[PermittedStructureLink] DROP CONSTRAINT IF EXISTS [PermittedStructureLink_source_target_unique]')

       EXEC('ALTER TABLE [dbo].[PermittedStructureLink] ADD  CONSTRAINT [PermittedStructureLink_source_target_unique] UNIQUE NONCLUSTERED 
	 (
		[SourceTypeID] ASC,
		[TargetTypeID] ASC
	 )WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, IGNORE_DUP_KEY = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON)
	 ')
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (58, 
		    N'Add unique constraint to PermittedStructureLink table',getDate(),User_ID())

	 COMMIT TRANSACTION fiftyeight
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 59)))
	begin
     print N'Fixed bug in StructureLocationLinks where a specific database was named'
     BEGIN TRANSACTION fiftynine
	  
	  EXEC('
			ALTER FUNCTION [dbo].[StructureLocationLinks](@StructureID bigint)
				RETURNS TABLE 
				AS
				RETURN(
 						select LLA.* from  LocationLink LLA 
						inner join Location L ON LLA.A = L.ID
						where L.ParentID = @StructureID
						union
						select LLB.* from LocationLink LLB  
						inner join Location L ON LLB.B = L.ID
						where L.ParentID = @StructureID
						)
						')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		INSERT INTO DBVersion values (59, 
		    N'Fixed bug in StructureLocationLinks where a specific database was named' ,getDate(),User_ID())

	 COMMIT TRANSACTION fiftynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 60)))
	begin
     print N'Added Stored Procedure to return NetworkChildStructures'
     BEGIN TRANSACTION sixty
	 
	  EXEC('
			
			CREATE PROCEDURE [dbo].[SelectNetworkChildStructures]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				DECLARE @CellsInNetwork integer_list 
				DECLARE @ChildrenInNetwork integer_list 

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops

				select S.* from Structure S 
					inner join @CellsInNetwork N ON N.ID = S.ParentID
			END
			
						')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		INSERT INTO DBVersion values (60, 
		     N'Added Stored Procedure to return NetworkChildStructures' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixty
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 61)))
	begin
     print N'Fixed bugs in Network stored procedures'
     BEGIN TRANSACTION sixtyone
	  
	  /*Update the return value to use "ID" for the column name instead of "SourceID"*/
	  EXEC('DROP PROCEDURE SelectNetworkChildStructureIDs')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	  EXEC('DROP PROCEDURE SelectNetworkStructureIDs')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		 
		 /*Update the return value to use "ID" for the column name instead of "SourceID"*/
	  EXEC('CREATE FUNCTION NetworkStructureIDs
			(
				-- Add the parameters for the function here
				@IDs integer_list READONLY,
				@Hops int
			)
			RETURNS @CellsInNetwork TABLE 
			(
				-- Add the column definitions for the TABLE variable here
				ID bigint PRIMARY KEY
			)
			AS
			BEGIN
				-- Fill the table variable with the rows for your result set
	
				DECLARE @HopSeedCells integer_list 

				insert into @HopSeedCells select ID from @IDs 
				insert into @CellsInNetwork select ID from @IDs 

				while @Hops > 0
				BEGIN
					DECLARE @HopSeedCellsChildStructures integer_list
					DECLARE @ChildStructurePartners integer_list
					DECLARE @HopCellsFound integer_list
		
					insert into @HopSeedCellsChildStructures
						select distinct Child.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @HopSeedCells Cells ON Cells.ID = Parent.ID
		
					insert into @ChildStructurePartners
						select distinct SL.TargetID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.SourceID
						UNION
						select distinct SL.SourceID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.TargetID
				 
					insert into @HopCellsFound 
						select distinct Parent.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @ChildStructurePartners Partners ON Partners.ID = Child.ID
						where Parent.ID not in (Select ID from @CellsInNetwork union select ID from @HopSeedCells)
		
					delete S from @HopSeedCells S
		
					insert into @HopSeedCells 
						select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)

					insert into @CellsInNetwork select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)
			 

					delete from @ChildStructurePartners
					delete from @HopCellsFound
			 
					set @Hops = @Hops - 1
				END 

				RETURN 
			END')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
		    CREATE FUNCTION [dbo].[NetworkChildStructureIDs]
			(
				-- Add the parameters for the function here
				@IDs integer_list READONLY,
				@Hops int
			)
			RETURNS @ChildStructuresInNetwork TABLE 
			(
				-- Add the column definitions for the TABLE variable here
				ID bigint PRIMARY KEY
			)
			AS
			BEGIN
				-- Fill the table variable with the rows for your result set
				DECLARE @ChildIDsInNetwork integer_list 
	 
				insert into @ChildIDsInNetwork 
					select ChildStruct.ID from Structure S
					inner join NetworkStructureIDs(@IDs, @Hops) N ON S.ID = N.ID
					inner join Structure ChildStruct ON ChildStruct.ParentID = N.ID

				insert into @ChildStructuresInNetwork 
					select SL.SourceID as ID from StructureLink SL
						where SL.SourceID in (Select ID from @ChildIDsInNetwork)
					UNION
					select SL.TargetID as ID from StructureLink SL
						where SL.TargetID in (Select ID from @ChildIDsInNetwork)

				RETURN
			END')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 EXEC('
		    ALTER PROCEDURE [dbo].[SelectNetworkStructures]
				-- Add the parameters for the stored procedure here
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				select S.* from Structure S 
					inner join NetworkStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')
			
		  if(@@error <> 0)
			 begin
			   ROLLBACK TRANSACTION 
			   RETURN
			 end

		 EXEC('
		    ALTER PROCEDURE [dbo].[SelectNetworkChildStructures]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				select S.* from Structure S 
					inner join NetworkChildStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')
			
		  if(@@error <> 0)
			 begin
			   ROLLBACK TRANSACTION 
			   RETURN
			 end

		  EXEC('
			ALTER PROCEDURE [dbo].[SelectNetworkStructureLinks]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				select SL.* from StructureLink SL
					where SL.SourceID in (Select ID from NetworkChildStructureIDs( @IDs, @Hops)) OR
							SL.TargetID in (Select ID from NetworkChildStructureIDs( @IDs, @Hops))
			END')
			
		  if(@@error <> 0)
			 begin
			   ROLLBACK TRANSACTION 
			   RETURN
			 end

		

		INSERT INTO DBVersion values (61, 
		     N'Fixed bugs in Network stored procedures' ,getDate(),User_ID() )
		
	 COMMIT TRANSACTION sixtyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 62)))
	begin
     print N'Updated SectionLocations function to ensure they use the new width column'
     BEGIN TRANSACTION sixtytwo
	  
	  EXEC('
			ALTER FUNCTION [dbo].[SectionLocations](@Z float)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location where Z = @Z
				);
						')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	  EXEC('
			ALTER FUNCTION [dbo].[SectionLocationsModifiedAfterDate](@Z float, @QueryDate datetime)
			RETURNS TABLE 
			AS
			RETURN(
 					Select * from Location 
					where Z = @Z AND LastModified >= @QueryDate
				);
						')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		INSERT INTO DBVersion values (62, N'Fixed bug in StructureLocationLinks where a specific database was named' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtytwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 63)))
	begin
     print N'Re-add the select NetworkStructureID and NetworkChildStructureID procedures to work around entity framework issues with udt parameters'
     BEGIN TRANSACTION sixtythree
	  
	  EXEC('CREATE PROCEDURE [dbo].SelectNetworkStructureIDs
				-- Add the parameters for the stored procedure here
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				select N.ID as ID from NetworkStructureIDs(@IDs, @Hops) N
			END')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	  EXEC('CREATE PROCEDURE [dbo].SelectNetworkChildStructureIDs
				-- Add the parameters for the stored procedure here
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				select N.ID as ID from NetworkChildStructureIDs(@IDs, @Hops) N
			END')
			
	  if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		INSERT INTO DBVersion values (63, N'Re-add the select NetworkStructureID and NetworkChildStructureID procedures to work around entity framework issues with udt parameters' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 64)))
	begin
     print N'Update the location types required to have a width'
	 BEGIN TRANSACTION sixtyfour

		--ALTER TABLE Location DROP CONSTRAINT chk_Location_Width 
		EXEC(' ALTER TABLE Location DROP CONSTRAINT chk_Location_Width ')
      
		if(@@error <> 0)
		 begin
			ROLLBACK TRANSACTION 
			RETURN
		 end 

		 EXEC('UPDATE Location set Width = NULL WHERE (TypeCode = 6 OR TypeCode <= 2 OR TypeCode = 4) AND Width IS NOT NULL')
		 if(@@error <> 0)
		 begin
			ROLLBACK TRANSACTION 
			RETURN
		 end 
		 
		  EXEC('ALTER TABLE Location
				ADD CONSTRAINT chk_Location_Width CHECK (
				(0 = TypeCode AND Width IS NULL) OR 
				(1 = TypeCode AND Width IS NULL) OR
				(2 = TypeCode AND Width IS NULL) OR
				(3 = TypeCode AND Width IS NOT NULL) OR
				(4 = TypeCode AND Width IS NULL) OR
				(5 = TypeCode AND Width IS NOT NULL) OR
				(6 = TypeCode AND Width IS NULL) OR
				(7 = TypeCode AND Width IS NOT NULL)
			) ') 

		  if(@@error <> 0)
			 begin
			   ROLLBACK TRANSACTION 
			 RETURN
		  end

		  INSERT INTO DBVersion values (64, N'Update the location types required to have a width' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 65)))
	begin
     print N'Create view for spatial data of structures'
	 BEGIN TRANSACTION sixtyfive
		
		IF OBJECT_ID (N'dbo.StructureSpatialView', N'V') IS NOT NULL
			DROP VIEW dbo.StructureSpatialView; 
		EXEC(' CREATE VIEW dbo.StructureSpatialView
				AS
				SELECT        S.ID as ID,
							  S.TypeID as TypeID,
							  S.ParentID as ParentID,
							  dbo.ufnStructureArea(S.ID) as Area, 
							  dbo.ufnStructureVolume(S.ID) as Volume, 
							  L.ConvexHull as ConvexHull,
							  L.BoundingBox as BoundingBox,
							  L.MinZ as MinZ, 
							  L.MaxZ as MaxZ
				FROM            [dbo].[Structure] S
				INNER JOIN 
					(select L.ParentID, 
					   Geometry::ConvexHullAggregate(L.VolumeShape) as ConvexHull,
					   Geometry::EnvelopeAggregate(L.VolumeShape) as BoundingBox,
					   min(L.Z) as MinZ, 
					   max(L.Z) as MaxZ
				FROM Location L group by L.ParentID) L  ON L.ParentID = S.ID
				   ')

		if(@@error <> 0)
		 begin
			ROLLBACK TRANSACTION 
			RETURN
		 end 

		 INSERT INTO DBVersion values (65, N'Create view for spatial data of structures' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 66)))
	begin
     print N'Update Merge Structure procedure to remove structure links between merged structures'
	 BEGIN TRANSACTION sixtysix
		
		EXEC(' ALTER PROCEDURE [dbo].[MergeStructures]
					-- Add the parameters for the stored procedure here
					@KeepStructureID bigint,
					@MergeStructureID bigint
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					declare @MergeNotes nvarchar(max)
					set @MergeNotes = (select notes from Structure where ID = @MergeStructureID)

					update Location 
					set ParentID = @KeepStructureID 
					where ParentID = @MergeStructureID

					update Structure
					set ParentID = @KeepStructureID 
					where ParentID = @MergeStructureID

					IF NOT (@MergeNotes IS NULL OR @MergeNotes = '''')
					BEGIN
						declare @crlf nvarchar(2)
						set @crlf = CHAR(13) + CHAR(10)

						declare @MergeHeader nvarchar(80)
						declare @MergeFooter nvarchar(80)
						set @MergeHeader = ''*****BEGIN MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''
						set @MergeFooter = ''*****END MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''

						update Structure
						set Notes = Notes + @crlf + @MergeHeader + @crlf + @MergeNotes + @crlf + @MergeFooter + @crlf
						where ID = @KeepStructureID
					END

					-- Delete any structure links directly between the keep and merge structures, a rare occurrence from incorrect annotations
					delete StructureLink where SourceID = @KeepStructureID AND TargetID = @MergeStructureID
					delete StructureLink where TargetID = @KeepStructureID AND SourceID = @MergeStructureID

					update StructureLink
					set TargetID = @KeepStructureID
					where TargetID = @MergeStructureID
		
					update StructureLink
					set SourceID = @KeepStructureID
					where SourceID = @MergeStructureID

					update Structure
					set Notes = ''Merged into structure '' + CONVERT(nvarchar(80), @KeepStructureID)
					where ID = @MergeStructureID

					delete Structure
					where ID = @MergeStructureID
				END   ')

		if(@@error <> 0)
		 begin
			ROLLBACK TRANSACTION 
			RETURN
		 end 

		 INSERT INTO DBVersion values (66, N'Update Merge Structure procedure to remove structure links between merged structures' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtysix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 67)))
	begin
     print N'SplitStructure procedure'
	 BEGIN TRANSACTION sixtyseven
		
		IF OBJECT_ID (N'dbo.SplitStructure', N'P') IS NOT NULL
		begin
			DROP PROCEDURE dbo.SplitStructure
		end

		EXEC(' CREATE PROCEDURE SplitStructure
			-- Add the parameters for the stored procedure here
			@LocationIDOfSplitStructure bigint,
			@SplitStructureID bigint OUTPUT
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#ChildStructureLocations'') IS NOT NULL DROP TABLE #ChildStructureLocations
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			set @SplitStructureID = 0 
			DECLARE @KeepStructureID bigint 

			set @KeepStructureID = (select ParentID from Location where ID = @LocationIDOfSplitStructure)
	
			SELECT A,B into #LocationLinkPool from dbo.StructureLocationLinks(@KeepStructureID) order by A

			--select * from #LocationLinkPool where A = @LocationIDOfSplitStructure OR B = @LocationIDOfSplitStructure

			CREATE TABLE #LocationsInSplitSubGraph(ID bigint)
			insert into #LocationsInSplitSubGraph (ID) values (@LocationIDOfSplitStructure)
	  
			--Loop over the pool adding to the subgraph until we cannot find any more locations
			DECLARE @RowsAddedToSubgraph bigint
			set @RowsAddedToSubgraph = 1
			While @RowsAddedToSubgraph > 0
			BEGIN
			--insert into #GAggregate (SParentID, Shape) Select SParentID, TMosaicShape from #StructureLinks where TMosaicShape is NOT NULL

				insert into #LocationsInSplitSubGraph (ID) 
					Select B as ID from #LocationLinkPool where A in (select ID from #LocationsInSplitSubGraph)
					union 
					Select A as ID from #LocationLinkPool where B in (select ID from #LocationsInSplitSubGraph)

				set @RowsAddedToSubgraph = @@ROWCOUNT

				--select distinct(ID) from #LocationsInSplitSubGraph

				--Remove links we have already added
				delete LLP from #LocationLinkPool LLP
				join #LocationsInSplitSubGraph SA ON SA.ID = LLP.A
				join #LocationsInSplitSubGraph SB ON SB.ID = LLP.B
			END

			select ID into #LocationsInKeepSubGraph from Location where ParentID = @KeepStructureID AND ID not in (select ID from #LocationsInSplitSubGraph)

			IF ((select COUNT(ID) from #LocationsInKeepSubGraph) = 0)
				THROW 50000, N''The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again'', 1;

			--We have built the list of annotations to be used for the old and new structure.  Create a new structure for the split and capture the ID
			INSERT INTO Structure (TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified)
				SELECT TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified from Structure S where
					S.ID = @KeepStructureID
			set @SplitStructureID = SCOPE_IDENTITY()

			select VolumeShape, Z, KL.ID, @KeepStructureID as ParentID into  #StructureLocations
			FROM Location L 
			JOIN #LocationsInKeepSubGraph KL ON KL.ID = L.ID
			UNION ALL
			select VolumeShape, Z, SL.ID, @SplitStructureID as ParentID FROM Location L 
			JOIN #LocationsInSplitSubGraph SL ON SL.ID = L.ID

			select ParentID as StructureID, geometry::ConvexHullAggregate(VolumeShape) as Shape, AVG(Z) as Z 
				into #ChildStructureLocations from Location
				where ParentID in (select ID from Structure where ParentID = @KeepStructureID)
				group by ParentID

			--Find the nearest location in either the keep or split structure
			select CSL.StructureID as StructureID, SL.ParentID as NewParentID, MIN(SL.VolumeShape.STDistance(CSL.Shape)) as Distance
				INTO #DistanceToEachStructure from #ChildStructureLocations CSL
				join #StructureLocations SL ON SL.Z = CSL.Z
				Group By CSL.StructureID, SL.ParentID 
				order by CSL.StructureID

			select SL.StructureID as StructureID, MIN(SL.Distance) as Distance 
			INTO #DistanceToNearestStructure from #DistanceToEachStructure SL
			group by SL.StructureID 

			select SD.StructureID as StructureID, SD.NewParentID as NewParentID, SD.Distance as Distance
			into #ParentIDForChildStructure from #DistanceToEachStructure SD
			join #DistanceToNearestStructure SN ON SN.StructureID = SD.StructureID AND SN.Distance = SD.Distance

			update Location set ParentID = @SplitStructureID
			FROM Location L
				INNER JOIN #LocationsInSplitSubGraph LS ON LS.ID = L.ID

			update Structure set ParentID = PCS.NewParentID 
			FROM Structure S
				JOIN #ParentIDForChildStructure PCS ON S.ID = PCS.StructureID

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#ChildStructureLocations'') IS NOT NULL DROP TABLE #ChildStructureLocations
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure 

			RETURN 0
			END   ')

		if(@@error <> 0)
		 begin
			ROLLBACK TRANSACTION 
			RETURN
		 end 

		 
		IF OBJECT_ID (N'dbo.SplitStructureAtLocationLink', N'P') IS NOT NULL
		begin
			DROP PROCEDURE dbo.SplitStructureAtLocationLink
		end

		 EXEC('   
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
					THROW 50000, N''The Split and Keep Location IDs must be linked'', 1;

				BEGIN TRANSACTION split

					Delete LocationLink where (A = @LocationIDOfKeepStructure AND B = @LocationIDOfSplitStructure) OR 
												   (B = @LocationIDOfKeepStructure AND A = @LocationIDOfSplitStructure)
					Exec SplitStructure @LocationIDOfSplitStructure, @SplitStructureID

					if(@@error <> 0)
					 begin
						ROLLBACK TRANSACTION 
						RETURN
					 end 

				COMMIT TRANSACTION split

			END ')


		 INSERT INTO DBVersion values (67, N'SplitStructure procedure' ,getDate(),User_ID())

	 COMMIT TRANSACTION sixtyseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 68)))
	begin
     print N'Fix ScaleUnits functions to return multiple characters instead of one' 
	 BEGIN TRANSACTION sixtyeight
		IF OBJECT_ID (N'dbo.XYScaleUnits', N'FN') IS NOT NULL
		    DROP FUNCTION XYScaleUnits;
		IF OBJECT_ID (N'dbo.ZScaleUnits', N'FN') IS NOT NULL
			DROP FUNCTION ZScaleUnits;
		 		
		Exec('
			CREATE FUNCTION dbo.XYScaleUnits()
			RETURNS varchar(MAX)
			AS 
			-- Returns the scale in the Z axis
			BEGIN
				RETURN ''nm''
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE FUNCTION dbo.ZScaleUnits()
			RETURNS varchar(MAX)
			AS 
			-- Returns the scale in the Z axis
			BEGIN
				RETURN ''nm''
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (68, 
		       N'Fix ScaleUnits functions to return multiple characters instead of one'  ,getDate(),User_ID())
	 COMMIT TRANSACTION sixtyeight
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 69)))
	begin
     print N'Add user-defined functions to determine the last time a structure morphology was modified' 
	 BEGIN TRANSACTION sixtynine
		IF OBJECT_ID (N'dbo.ufnLastStructureModification', N'FN') IS NOT NULL
		    DROP FUNCTION ufnLastStructureModification;
		IF OBJECT_ID (N'dbo.ufnLastStructureModificationRecursive', N'FN') IS NOT NULL
			DROP FUNCTION ufnLastStructureModificationRecursive;
		 		
		Exec('
			CREATE FUNCTION [dbo].[ufnLastStructureMorphologyModification]
			(
				-- Add the parameters for the function here
				@ID bigint
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime

				-- Add the T-SQL statements to compute the return value here
				select @ResultVar = max(Q.LastModified) from (
					select L.LastModified as LastModified from Location L where L.ParentID = @ID
					union
					select LLA.Created as LastModified from Location L 
						inner join LocationLink LLA ON LLA.A = L.ID
						where L.ParentID = @ID
					union
					select S.LastModified as LastModified from Structure S where S.ID = @ID
					) Q
		
				RETURN @ResultVar
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE FUNCTION ufnLastStructureMorphologyModificationRecursive
			(
				-- Add the parameters for the function here
				@ID bigint
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime

				select @ResultVar = max(dbo.ufnLastStructureModification(S.ID)) from Structure S where S.ID = @ID or S.ParentID = @ID
	 
				RETURN @ResultVar
			END
		')
		
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE FUNCTION [dbo].[ufnLastNetworkModification]
			(
				-- Add the parameters for the function here
				@IDs integer_list READONLY,
				@Hops int
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime
				declare @Network_IDs integer_list

				insert into @Network_IDs 
				select ID from NetworkStructureIDs ( @IDs, @Hops )
				union 
				select ID from NetworkChildStructureIDs( @IDs, @Hops)
	    
				declare @Result DateTime
 
				select @ResultVar = MAX(S.LastModified) from Structure S
									inner join @Network_IDs N on N.ID = S.ID

				RETURN @ResultVar
			END

		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (69, 
		      N'Add user-defined functions to determine the last time a structure morphology was modified',getDate(),User_ID())
	 COMMIT TRANSACTION sixtynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 70)))
	begin
     print N'Modified Area and Volume calulations to account for geometry dimensionality' 
	 BEGIN TRANSACTION seventy
		IF OBJECT_ID (N'dbo.ufnLastStructureModification', N'FN') IS NOT NULL
		    DROP FUNCTION ufnLastStructureModification;
		IF OBJECT_ID (N'dbo.ufnLastStructureModificationRecursive', N'FN') IS NOT NULL
			DROP FUNCTION ufnLastStructureModificationRecursive;
		IF OBJECT_ID (N'dbo.ufnLastStructureMorphologyModification', N'FN') IS NOT NULL
			DROP FUNCTION ufnLastStructureMorphologyModification;
		IF OBJECT_ID (N'dbo.ufnLastStructureMorphologyModificationRecursive', N'FN') IS NOT NULL
			DROP FUNCTION ufnLastStructureMorphologyModificationRecursive;
		IF OBJECT_ID (N'dbo.ufnLastNetworkModification', N'FN') IS NOT NULL
			DROP FUNCTION ufnLastNetworkModification;
		 		
		 		
		Exec('
			CREATE FUNCTION [dbo].[ufnLastStructureMorphologyModification]
			(
				-- Add the parameters for the function here
				@ID bigint
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime

				-- Add the T-SQL statements to compute the return value here
				select @ResultVar = max(Q.LastModified) from (
					select L.LastModified as LastModified from Location L where L.ParentID = @ID
					union
					select LLA.Created as LastModified from Location L 
						inner join LocationLink LLA ON LLA.A = L.ID
						where L.ParentID = @ID
					union
					select S.LastModified as LastModified from Structure S where S.ID = @ID
					) Q
		
				RETURN @ResultVar
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE FUNCTION ufnLastStructureMorphologyModificationRecursive
			(
				-- Add the parameters for the function here
				@ID bigint
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime

				select @ResultVar = max(dbo.ufnLastStructureModification(S.ID)) from Structure S where S.ID = @ID or S.ParentID = @ID
	 
				RETURN @ResultVar
			END
		')
		
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE FUNCTION [dbo].[ufnLastNetworkModification]
			(
				-- Add the parameters for the function here
				@IDs integer_list READONLY,
				@Hops int
			)
			RETURNS DateTime
			AS
			BEGIN
				-- Declare the return variable here
				DECLARE @ResultVar DateTime
				declare @Network_IDs integer_list

				insert into @Network_IDs 
				select ID from NetworkStructureIDs ( @IDs, @Hops )
				union 
				select ID from NetworkChildStructureIDs( @IDs, @Hops)
	    
				declare @Result DateTime
 
				select @ResultVar = MAX(S.LastModified) from Structure S
									inner join @Network_IDs N on N.ID = S.ID

				RETURN @ResultVar
			END

		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (70, 
		      N'Modified Area and Volume calulations to account for geometry dimensionality' ,getDate(),User_ID())
	 COMMIT TRANSACTION seventy
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 71)))
	begin
     print N'Create StructureSpatialCache' 
	 BEGIN TRANSACTION seventyone
		 		
		Exec('
			CREATE TABLE StructureSpatialCache
			(
				ID bigint NOT NULL PRIMARY KEY CLUSTERED,
				BoundingRect Geometry NOT NULL,
				Area float NOT NULL CONSTRAINT StructureSpatialCache_Area_Default DEFAULT 0,
				Volume float NOT NULL CONSTRAINT StructureSpatialCache_Volume_Default DEFAULT 0,
				MaxDimension int NOT NULL CONSTRAINT StructureSpatialCache_MaxDimension_Default DEFAULT 0,
				MinZ float NOT NULL,
				MaxZ float NOT NULL,
				ConvexHull Geometry NOT NULL,
				LastModified DateTime NOT NULL
				FOREIGN KEY (ID) REFERENCES [Structure] (ID) ON UPDATE NO ACTION ON DELETE CASCADE
			)

		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('

			INSERT INTO StructureSpatialCache
			SELECT        S.ID as ID, 
						  L.BoundingRect as BoundingRect,
						  [dbo].ufnStructureArea(S.ID) as Area, 
						  [dbo].ufnStructureVolume(S.ID) as Volume, 
						  L.MaxDim as MaxDimension,
						  L.MinZ as MinZ, 
						  L.MaxZ as MaxZ,
						  L.ConvexHull as ConvexHull,
						  [dbo].ufnLastStructureMorphologyModification(S.ID) as LastModified

			FROM Structure S
			INNER JOIN 
				(select L.ParentID, 
				   --Geometry::UnionAggregate(L.VolumeShape) as AggregateShape,
				   Geometry::ConvexHullAggregate(L.VolumeShape) as ConvexHull,
				   Geometry::EnvelopeAggregate(L.VolumeShape) as BoundingRect,
				   max(L.VolumeShape.STDimension()) as MaxDim,
				   min(L.Z) as MinZ, 
				   max(L.Z) as MaxZ
			FROM Location L group by L.ParentID) L  ON L.ParentID = S.ID

		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 		
		Exec('
			CREATE TRIGGER UpdateStructureSpatialCache
			  ON Location
			  AFTER INSERT, UPDATE, DELETE
			as
			BEGIN
				if @@ROWCOUNT = 0
					return

				SET NOCOUNT ON

				DELETE SSC
				FROM StructureSpatialCache SSC
				inner join DELETED D on D.ParentID = SSC.ID

				DELETE SSC  
				FROM StructureSpatialCache SSC
				inner join INSERTED I on I.ParentID = SSC.ID 

				INSERT INTO StructureSpatialCache
				SELECT        S.ID as ID,  
							  L.BoundingRect as BoundingRect,
							  [dbo].ufnStructureArea(S.ID) as Area, 
							  [dbo].ufnStructureVolume(S.ID) as Volume, 
							  L.MaxDim as MaxDimension,
							  L.MinZ as MinZ, 
							  L.MaxZ as MaxZ,
							  L.ConvexHull as ConvexHull,
							  [dbo].ufnLastStructureMorphologyModification(S.ID) as LastModified

				FROM Structure S
				INNER JOIN 
					(select L.ParentID, 
					   --Geometry::UnionAggregate(L.VolumeShape) as AggregateShape,
					   Geometry::ConvexHullAggregate(L.VolumeShape) as ConvexHull,
					   Geometry::EnvelopeAggregate(L.VolumeShape) as BoundingRect,
					   max(L.VolumeShape.STDimension()) as MaxDim,
					   min(L.Z) as MinZ,
					   max(L.Z) as MaxZ
				FROM Location L group by L.ParentID) L  ON L.ParentID = S.ID
				INNER JOIN INSERTED I ON I.ParentID = S.ID
			END
		')
		
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			DROP VIEW STRUCTURESPATIALVIEW
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			  CREATE PROCEDURE [dbo].[SelectNetworkStructureSpatialData]
				-- Add the parameters for the stored procedure here
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				select S.* from StructureSpatialCache S 
					inner join NetworkStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			CREATE PROCEDURE [dbo].[SelectNetworkChildStructureSpatialData]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				select S.* from StructureSpatialCache S 
					inner join NetworkChildStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (71, 
		      N'Create StructureSpatialCache' ,getDate(),User_ID())
	 COMMIT TRANSACTION seventyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 72)))
	begin
     print N'Fix StructureSpatialCache performance problems' 
	 BEGIN TRANSACTION seventytwo
		
		Exec('
			ALTER TRIGGER UpdateStructureSpatialCache
			  ON Location
			  AFTER INSERT, UPDATE, DELETE
			as
			BEGIN
				IF TRIGGER_NESTLEVEL() > 1/*this update is coming from some other trigger*/
					return

				SET NOCOUNT ON

				DELETE SSC
				FROM StructureSpatialCache SSC
				inner join DELETED D on D.ParentID = SSC.ID

				DELETE SSC  
				FROM StructureSpatialCache SSC
				inner join INSERTED I on I.ParentID = SSC.ID 

				INSERT INTO StructureSpatialCache
				SELECT        S.ID as ID,  
							  L.BoundingRect as BoundingRect,
							  [dbo].ufnStructureArea(S.ID) as Area, 
							  [dbo].ufnStructureVolume(S.ID) as Volume, 
							  L.MaxDim as MaxDimension,
							  L.MinZ as MinZ, 
							  L.MaxZ as MaxZ,
							  L.ConvexHull as ConvexHull,
							  [dbo].ufnLastStructureMorphologyModification(S.ID) as LastModified

				FROM Structure S
				INNER JOIN 
					(select L.ParentID, 
					   --Geometry::UnionAggregate(L.VolumeShape) as AggregateShape,
					   Geometry::ConvexHullAggregate(L.VolumeShape) as ConvexHull,
					   Geometry::EnvelopeAggregate(L.VolumeShape) as BoundingRect,
					   max(L.VolumeShape.STDimension()) as MaxDim,
					   min(L.Z) as MinZ,
					   max(L.Z) as MaxZ
				FROM Location L group by L.ParentID) L  ON L.ParentID = S.ID
				INNER JOIN (Select ParentID from INSERTED I group by ParentID) I ON I.ParentID = S.ID /*Must use Group by in the inner join or we create many rows and re-run expensive functions calculating columns for all of them*/
			END
		')
		
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Exec('
			exec sp_settriggerorder @triggername= ''UpdateStructureSpatialCache'', @order=''Last'', @stmttype = ''UPDATE'';  
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 INSERT INTO DBVersion values (72, 
		      N'Fix StructureSpatialCache performance problems'  ,getDate(),User_ID())
	 COMMIT TRANSACTION seventytwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 73)))
	begin
     print N'Create helper functions for querying the existence of tags' 
	 BEGIN TRANSACTION seventythree
		
		Exec('
			CREATE FUNCTION LocationHasTag 
			(
				-- Add the parameters for the function here
				@ID bigint,
				@TagName nvarchar(128)
			)
			RETURNS bit
			AS
			BEGIN
				-- Add the T-SQL statements to compute the return value here
				RETURN
					(SELECT MAX( CASE 
							WHEN N.value(''.'',''nvarchar(128)'') LIKE @Tagname THEN 1
							ELSE 0
						END)
						FROM Location
							cross apply Tags.nodes(''Structure/Attrib/@Name'') as T(N)
							WHERE ID = @ID) 
			END
		')
		
		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Grant EXECUTE on LocationHasTag to public

		 Exec('
			CREATE FUNCTION StructureHasTag 
			(
				-- Add the parameters for the function here
				@StructureID bigint,
				@TagName nvarchar(128)
			)
			RETURNS bit
			AS
			BEGIN
				-- Add the T-SQL statements to compute the return value here
				RETURN
					(SELECT MAX( CASE 
						WHEN N.value(''.'',''nvarchar(128)'') LIKE @Tagname THEN 1
						ELSE 0
					END)
					FROM Structure
						cross apply Tags.nodes(''Structure/Attrib/@Name'') as T(N)
						WHERE ID = @StructureID)  
			END
		')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

		 Grant EXECUTE on StructureHasTag to public

	 INSERT INTO DBVersion values (73, 
		      N'Create helper functions for querying the existence of tags'   ,getDate(),User_ID())
	 COMMIT TRANSACTION seventythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 74)))
	begin
     print N'Create helper functions for querying the existence of tags' 
	 BEGIN TRANSACTION seventyfour
		
	 EXEC('
		CREATE PROCEDURE DeepDeleteStructure
		-- Add the parameters for the stored procedure here
		@DeleteID bigint
		AS
		BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
	
		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END

		select ID into #StructuresToDelete from (Select ID from Structure where ID = @DeleteID or ParentID = @DeleteID) as ID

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

		delete from Structure
		where ParentID=@DeleteID

		delete from Structure
		where ID=@DeleteID

		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END
	END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (74, 
		      N'Add stored procedure to delete structures'   ,getDate(),User_ID())
	 COMMIT TRANSACTION seventyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 75)))
	begin
     print N'Make username fields long enough to hold E-mail addresses' 
	 BEGIN TRANSACTION seventyfive
		
	--EXEC sp_fulltext_column
	--	@tabname =  'Location' , 
	--	@colname =  'Username' , 
	--@action =  'drop'

	 ALTER TABLE Location DROP CONSTRAINT [DF_Location_Username] 
	 ALTER TABLE Location ALTER COLUMN Username nvarchar(254) NOT NULL
	 ALTER TABLE [dbo].[Location] ADD  CONSTRAINT [DF_Location_Username]  DEFAULT (N'') FOR [Username]
	 
	 --EXEC sp_fulltext_column  
	--	@tabname =  'Location', 
	--	@colname =  'Username', 
	--	@action =  'add' 

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		
	 DROP INDEX IF EXISTS [LocationLink_A_B_Username_Created] ON [dbo].[LocationLink]
	 DROP INDEX IF EXISTS [LocationLink_B_A_Username_Created] ON [dbo].[LocationLink]
	 ALTER TABLE [dbo].[LocationLink] DROP CONSTRAINT [DF_LocationLink_Username]
	 ALTER TABLE LocationLink ALTER COLUMN Username nvarchar(254) NOT NULL
	 ALTER TABLE [dbo].[LocationLink] ADD  CONSTRAINT [DF_LocationLink_Username]  DEFAULT (N'') FOR [Username]

	 CREATE NONCLUSTERED INDEX [LocationLink_A_B_Username_Created] ON [dbo].[LocationLink]
	(
		[A] ASC,
		[B] ASC
		)
	 WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]

	 CREATE NONCLUSTERED INDEX [LocationLink_B_A_Username_Created] ON [dbo].[LocationLink]
	(
		[B] ASC,
		[A] ASC
		)
	 WITH (PAD_INDEX = OFF, STATISTICS_NORECOMPUTE = OFF, SORT_IN_TEMPDB = OFF, DROP_EXISTING = OFF, ONLINE = OFF, ALLOW_ROW_LOCKS = ON, ALLOW_PAGE_LOCKS = ON) ON [PRIMARY]


	if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	--EXEC sp_fulltext_column
	--	@tabname =  'Structure' , 
	--	@colname =  'Username' , 
	--	@action =  'drop'

	 ALTER TABLE Structure DROP CONSTRAINT [DF_Structure_Username] 
	 ALTER TABLE Structure ALTER COLUMN Username nvarchar(254) NOT NULL
	 ALTER TABLE [dbo].[Structure] ADD  CONSTRAINT [DF_Structure_Username]  DEFAULT (N'') FOR [Username]
	 
	 --EXEC sp_fulltext_column  
	--	@tabname =  'Structure', 
	--	@colname =  'Username', 
	--	@action =  'add' 

	if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		 
	 ALTER TABLE StructureLink DROP CONSTRAINT [DF_StructureLink_Username] 
	 ALTER TABLE StructureLink ALTER COLUMN Username nvarchar(254) NOT NULL
	 ALTER TABLE [dbo].[StructureLink] ADD  CONSTRAINT [DF_StructureLink_Username]  DEFAULT (N'') FOR [Username]
	 

	if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 ALTER TABLE StructureType DROP CONSTRAINT [DF_StructureType_Username] 
	 ALTER TABLE StructureType ALTER COLUMN Username nvarchar(254) NOT NULL
	 ALTER TABLE [dbo].[StructureType] ADD  CONSTRAINT [DF_StructureType_Username]  DEFAULT (N'') FOR [Username]
	 

	if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (75, 
		      N'Make username fields long enough to hold E-mail addresses'    ,getDate(),User_ID())
	 COMMIT TRANSACTION seventyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 76)))
	begin
     print N'Fix potential Azure Migration Issues' 
	 BEGIN TRANSACTION seventysix
		
	

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end
		

	INSERT INTO DBVersion values (76, 
		      N'Fix potential Azure Migration Issues' ,getDate(),User_ID())
	 COMMIT TRANSACTION seventysix
	end

  if(not(exists(select (1) from DBVersion where DBVersionID = 74)))
	begin
     print N'Add stored procedure to delete structures'  
	 BEGIN TRANSACTION seventyfour
		
	 EXEC('
		CREATE PROCEDURE DeepDeleteStructure
		-- Add the parameters for the stored procedure here
		@DeleteID bigint
		AS
		BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;
	
		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END

		select ID into #StructuresToDelete from (Select ID from Structure where ID = @DeleteID or ParentID = @DeleteID) as ID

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

		delete from Structure
		where ParentID=@DeleteID

		delete from Structure
		where ID=@DeleteID

		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END
	END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (76, 
		      N'Add stored procedure to delete structures'   ,getDate(),User_ID())
	 COMMIT TRANSACTION seventysix
	end

--Commit the transaction so we can adjust memory optmized table types
COMMIT TRANSACTION main
GO

	if(not(exists(select (1) from DBVersion where DBVersionID = 77)))
	begin
     print N'Create Memory Optimized UDTs'
	 --BEGIN TRANSACTION seventyseven  -- Cannot ALTER DROP or CREATE memory optimized tables in a transaction
	    
	 DECLARE @Q80 nvarchar(4000)
	 SET @Q80 =
	   ' DROP TYPE IF EXISTS [dbo].[udtParentChildIDMap]
	     CREATE TYPE [dbo].[udtParentChildIDMap] AS TABLE(
			[ID] [bigint] NOT NULL,
			[ParentID] [bigint] NOT NULL,
			INDEX [udtParentChildIDMap_idx1] NONCLUSTERED 
			(
				[ID] ASC
			),
			INDEX [udtParentChildIDMap_ParentID_idx] NONCLUSTERED 
			(
				[ParentID] ASC
			)
		)
		WITH (MEMORY_OPTIMIZED=ON)'
		  
	--Print @Q80
	EXEC(@Q80)

	if(@@error <> 0)
		 begin
		   DROP TYPE IF EXISTS [dbo].[udtParentChildIDMap]  
		   RETURN
		 end  
		  
	SET @Q80 = 'DROP TYPE IF EXISTS [dbo].[udtLinks]
				  CREATE TYPE [dbo].[udtLinks] AS TABLE(
					[SourceID] [bigint] NOT NULL,
					[TargetID] [bigint] NOT NULL,
					PRIMARY KEY NONCLUSTERED 
					(
						[SourceID] ASC,
						[TargetID] ASC
					),
					INDEX [SourceID_idx] NONCLUSTERED 
					(
						[SourceID] ASC
					),
					INDEX [TargetID_idx] NONCLUSTERED 
					(
						[TargetID] ASC
					)
				)
				WITH(MEMORY_OPTIMIZED=ON)'

	--Print @Q80
	EXEC(@Q80)
	 
	 if(@@error <> 0)
		 begin
		   DROP TYPE IF EXISTS [dbo].[udtParentChildIDMap]  
		   DROP TYPE IF EXISTS [dbo].[udtLinks] 
		   RETURN
		 end  

	SET @Q80 =
	
	   'DROP TYPE IF EXISTS [dbo].[mem_integer_list] 
	    CREATE TYPE [dbo].[mem_integer_list] AS TABLE(
			[ID] [bigint] NOT NULL,
			PRIMARY KEY NONCLUSTERED 
		(
			[ID] ASC
		)
		)WITH (MEMORY_OPTIMIZED = ON)'
	  
	--Print @Q80
	EXEC(@Q80)
	 
	 if(@@error <> 0)
		 begin
		   DROP TYPE IF EXISTS [dbo].[udtParentChildIDMap]  
		   DROP TYPE IF EXISTS [dbo].[udtLinks] 
		   DROP TYPE IF EXISTS [dbo].[udtLinks]
		   RETURN
		 end  

	INSERT INTO DBVersion values (77, 
		      N'Create Memory Optimized UDTs' ,getDate(),User_ID())
	 --COMMIT TRANSACTION seventyseven
	end
	 
GO

BEGIN TRANSACTION main

	if(not(exists(select (1) from DBVersion where DBVersionID = 78)))
	begin
     print N'Remove temporary tables from stored procedures to facilitate EF Core migration tools '
	 BEGIN TRANSACTION seventyeight
		 
	 EXEC('ALTER PROCEDURE [dbo].[SelectSectionAnnotationsInMosaicBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				DECLARE @LocationsInBounds [dbo].[udtParentChildIDMap]
				DECLARE @ModifiedStructuresInBounds mem_integer_list
				DECLARE @SectionStructureIDsInBounds mem_integer_list
				DECLARE @ModifiedLocationsInBounds mem_integer_list
				 
				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				INSERT into @LocationsInBounds (ParentID, ID) SELECT L.ParentID, L.ID FROM Location L
					WHERE Z = @Z AND (@BBox.STIntersects(MosaicShape) = 1) AND Radius >= @MinRadius order by ID

				INSERT INTO @SectionStructureIDsInBounds (ID) 
					select distinct L.ParentID as ID from @LocationsInBounds L
								 
				IF @QueryDate IS NOT NULL
					BEGIN
						--Grab all structures who have had a link or location in the region updated. 
						--This ensures each location in the region has a structure
						INSERT INTO @ModifiedStructuresInBounds (ID) 
	  					  select SIB.ID from (
							select S.ID as ID from Structure S
								inner join @SectionStructureIDsInBounds SIB ON SIB.ID  = S.ID
									where S.LastModified >= @QueryDate
							union
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLS ON SLS.SourceID = S.ID
								where SLS.LastModified >= @QueryDate
							union 
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLT ON SLT.TargetID = S.ID
								where SLT.LastModified >= @QueryDate ) SIB


						select S.* from Structure S
							inner join @ModifiedStructuresInBounds Modified ON Modified.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @ModifiedStructuresInBounds))
								OR (L.SourceID in (Select ID from @ModifiedStructuresInBounds)) 

						INSERT INTO @ModifiedLocationsInBounds (ID)
  						  select ML.ID from (
							select L.ID from @LocationsInBounds LIB
								inner join Location L ON L.ID = LIB.ID
								where L.LastModified >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.A = L.ID
									where LL.Created >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.B = L.ID
									where LL.Created >= @QueryDate
						) ML

						Select L.* from Location L	
							inner join @ModifiedLocationsInBounds MLIB ON MLIB.ID = L.ID 

						Select * from LocationLink
							WHERE ((A in (select ID from @ModifiedLocationsInBounds))
								OR	
								   (B in (select ID from @ModifiedLocationsInBounds)))
								    
					END
				ELSE
					BEGIN
						select S.* from Structure S
							inner join @SectionStructureIDsInBounds SIB ON SIB.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @SectionStructureIDsInBounds))
								OR (L.SourceID in (Select ID from @SectionStructureIDsInBounds)) 

						Select L.* from Location L 
							inner join @LocationsInBounds LIB ON LIB.ID = L.ID

						Select * from LocationLink
							WHERE ((A in (select ID from @LocationsInBounds))
								OR	
								   (B in (select ID from @LocationsInBounds)))
					END
	  
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 

    EXEC('ALTER PROCEDURE [dbo].[SelectSectionAnnotationsInVolumeBounds]
				-- Add the parameters for the stored procedure here
				@Z float,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				DECLARE @LocationsInBounds [dbo].[udtParentChildIDMap]
				DECLARE @ModifiedStructuresInBounds mem_integer_list
				DECLARE @SectionStructureIDsInBounds mem_integer_list
				DECLARE @ModifiedLocationsInBounds mem_integer_list
				 
				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				INSERT into @LocationsInBounds (ParentID, ID) SELECT L.ParentID, L.ID FROM Location L
					WHERE Z = @Z AND (@BBox.STIntersects(VolumeShape) = 1) AND Radius >= @MinRadius order by ID

				INSERT INTO @SectionStructureIDsInBounds (ID) 
					select distinct L.ParentID as ID from @LocationsInBounds L
								 
				IF @QueryDate IS NOT NULL
					BEGIN
						--Grab all structures who have had a link or location in the region updated. 
						--This ensures each location in the region has a structure
						INSERT INTO @ModifiedStructuresInBounds (ID) 
	  					  select SIB.ID from (
							select S.ID as ID from Structure S
								inner join @SectionStructureIDsInBounds SIB ON SIB.ID  = S.ID
									where S.LastModified >= @QueryDate
							union
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLS ON SLS.SourceID = S.ID
								where SLS.LastModified >= @QueryDate
							union 
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLT ON SLT.TargetID = S.ID
								where SLT.LastModified >= @QueryDate ) SIB


						select S.* from Structure S
							inner join @ModifiedStructuresInBounds Modified ON Modified.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @ModifiedStructuresInBounds))
								OR (L.SourceID in (Select ID from @ModifiedStructuresInBounds)) 

						INSERT INTO @ModifiedLocationsInBounds (ID)
  						  select ML.ID from (
							select L.ID from @LocationsInBounds LIB
								inner join Location L ON L.ID = LIB.ID
								where L.LastModified >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.A = L.ID
									where LL.Created >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.B = L.ID
									where LL.Created >= @QueryDate
						) ML

						Select L.* from Location L	
							inner join @ModifiedLocationsInBounds MLIB ON MLIB.ID = L.ID 

						Select * from LocationLink
							WHERE ((A in (select ID from @ModifiedLocationsInBounds))
								OR	
								   (B in (select ID from @ModifiedLocationsInBounds)))
								    
					END
				ELSE
					BEGIN
						select S.* from Structure S
							inner join @SectionStructureIDsInBounds SIB ON SIB.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @SectionStructureIDsInBounds))
								OR (L.SourceID in (Select ID from @SectionStructureIDsInBounds)) 

						Select L.* from Location L 
							inner join @LocationsInBounds LIB ON LIB.ID = L.ID

						Select * from LocationLink
							WHERE ((A in (select ID from @LocationsInBounds))
								OR	
								   (B in (select ID from @LocationsInBounds)))
					END
	  
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 
		   
	INSERT INTO DBVersion values (78, 
		      N'Remove temporary tables from stored procedures to facilitate EF Core migration tools ' ,getDate(),User_ID())
	 COMMIT TRANSACTION seventyeight
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 79)))
	begin
     print N'Move a subset of functions to mem_integer_list to get path finding to work'
	 BEGIN TRANSACTION seventynine

	EXEC('CREATE OR ALTER FUNCTION [dbo].[ufnLinkedToLocations] 
	(	
		-- Add the parameters for the function here
		 @SourceLocIDs mem_integer_list READONLY --The location IDs we are starting from
	)
	RETURNS @Links TABLE ( 
		SourceID bigint NOT NULL, --One of the Location IDs from @SourceLocIDs
		TargetID bigint NOT NULL,  --The ID of a linked location
		PRIMARY KEY CLUSTERED 
	(
		[SourceID] ASC,
		[TargetID] ASC
	) WITH (IGNORE_DUP_KEY = OFF),
		INDEX SourceID_idx NONCLUSTERED (SourceID asc), 
		INDEX TargetID_idx NONCLUSTERED (TargetID asc))
	AS
	BEGIN
		INSERT @Links
			select LL.B, LL.A from LocationLink LL
			inner join @SourceLocIDs B on B.ID = LL.B
			union
			select LL.A, LL.B from LocationLink LL
			inner join @SourceLocIDs A on A.ID = LL.A 
		RETURN
	END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 

	EXEC('CREATE OR ALTER FUNCTION [dbo].[MorphologyPaths]
	(
		-- Add the parameters for the function here
		@SourceID bigint,
		@TargetIDs mem_integer_list READONLY
	)
	RETURNS @Path TABLE
	(
		[StartID] [bigint] NOT NULL,				--First node of the path
		[Path] nvarchar(max) NOT NULL DEFAULT '''',	--csv of intermediate nodes along the path
		[PathLength] [bigint] NOT NULL DEFAULT 0,	--number of entries in the path so far
		[EndID] [bigint] NOT NULL,					-- where the path ends
		[Completed] bit NOT NULL DEFAULT 0,			-- true if the path connects from a node in @SourceIDs to a node in @TargetIDs
		PRIMARY KEY CLUSTERED						-- There could be N paths between start and end.  We only keep the shortest path.  This key ensures we do not have duplicate paths
			(
				[StartID] ASC,
				[EndID] ASC,
				[Completed] ASC
			) WITH (IGNORE_DUP_KEY = OFF)
	)
	AS BEGIN
		DECLARE @VisitedIDs mem_integer_list /*Nodes we have already visited and checked for a path*/
		DECLARE  @SourceIDs mem_integer_list
		insert into @SourceIDs VALUES (@SourceID)
		declare @TargetsRemaining mem_integer_list	--Lists the targets a path has not been located for
		insert into @TargetsRemaining select ID from @TargetIDs

		--Prepopulate the @Path Table
		insert into @Path (StartID, EndID)
			select ID as StartID, ID as EndID from @SourceIDs

		--insert into @Path Values (0, @SourceID)

		/*VisitedIDs is shared among all paths being searched.  If multiple sources are specified further development is required to make it specific for each path being explored*/
		insert into @VisitedIDs 
			select [EndID] from @Path P
			LEFT JOIN @VisitedIDs V ON P.[EndID] = V.ID
			WHERE V.ID IS NULL
	 
  
		  /*****************************************************************************************
		  --Search until we have no more remaining paths to check or we have no more targets to find
		  *****************************************************************************************/ 
 
		  while 0 = ANY ( Select Completed from @Path ) AND (Select COUNT(ID) from @TargetsRemaining) > 0
		  BEGIN
			  declare @Options mem_integer_list --Possible paths we can explore
			  declare @PathOptions udtLinks  
			  declare @NextStepOriginIDs mem_integer_list
	
			  DELETE FROM @NextStepOriginIDs

			  -- Determine which nodes need to be checked for edges during this pass
			  INSERT INTO @NextStepOriginIDs (ID)
				select EndID from @Path P
				where P.Completed = 0

			  DELETE FROM @PathOptions

			  -- List the edges
			  INSERT INTO @PathOptions (SourceID, TargetID)
				SELECT SourceID as SourceID, TargetID as TargetID 
				from [dbo].ufnLinkedToLocations(@NextStepOriginIDs) ll
				LEFT join @VisitedIDs VI ON ll.TargetID = VI.ID
				WHERE VI.ID IS NULL

			  --select COUNT(VI.ID) as [Count] from @VisitedIDs VI

			  --select * FROM @PathOptions
		 
			  /**************************************************
			  -- Count the number of edges available to each path
			  **************************************************/
			  declare @OptionCount TABLE (
				NumOptions bigint NOT NULL,
				OriginID bigint
			  ) 
			  delete from @OptionCount
	   
			  insert into @OptionCount
			  --Todo: Handle NULL value being removed by COUNT operation
				  select COUNT(TargetID) as NumOptions, OriginID as OriginID
					from (
						select PO.TargetID as TargetID, P.EndID as OriginID
						from @Path P
						LEFT JOIN @PathOptions PO ON  PO.SourceID = P.EndID
						WHERE P.Completed = 0
						) P
					WHERE TargetID IS NOT NULL
					group by P.OriginID
				   union 
				   select 0, EndID FROM @Path P
					WHERE P.EndID NOT IN (Select distinct SourceID from @PathOptions) AND
						  P.Completed = 0
 
			 /*******************************************************************
			 -- Identify which paths have reached a dead end because there are 
			 -- no more remaining nodes to check
			 *******************************************************************/
			 declare @DeadPathOriginIDs mem_integer_list
			 DELETE FROM @DeadPathOriginIDs --This line prevents listing  every dead end reached in the search, but commenting it is useful for debugging which paths were checked
			 insert into @DeadPathOriginIDs
				Select OriginID
				FROM @OptionCount OC
				where OC.NumOptions = 0

			 IF EXISTS (Select * FROM @DeadPathOriginIDs)
			 BEGIN 
				--select ID as DeletedIDs from @DeadPathOriginIDs
				--select * from @Path P 
				--	inner join @DeadPathOriginIDs DP ON DP.ID = P.EndID

				delete P from @Path P
					inner join @DeadPathOriginIDs DP ON DP.ID = P.EndID

				--select * from @Path
			 END

			 /*********************************************************************
			 -- If there is only one option for a path then update the existing row 
			 *********************************************************************/
	  
			  IF EXISTS (Select OriginID from @OptionCount OC where OC.NumOptions = 1)
			  BEGIN
				-- Trivial path with one option

				/*select * from @Path as P
					INNER JOIN @PathOptions PO ON PO.SourceID = P.EndID
					INNER JOIN @OptionCount PC ON PC.OriginID = P.EndID
					where PC.NumOptions = 1
				*/
				UPDATE @Path set [Path] = CASE WHEN [PATH] = '''' THEN STR(EndID) ELSE CONCAT([Path],'','',STR(EndID)) END,
								 [EndID] = PO.TargetID,
								 [PathLength] = [PathLength] + 1,
								 [Completed] = 0--CASE WHEN (EndID IN (Select * from @TargetIDs)) THEN 1 ELSE 0 END
					   from @Path P
					   inner join @PathOptions PO ON PO.SourceID = P.EndID
					   inner join @OptionCount PC ON PC.OriginID = P.EndID
					   where PC.NumOptions = 1 AND
							 PC.OriginID = P.EndID AND			 
							 P.Completed = 0
				/*
				select * from @Path as P
					INNER JOIN @PathOptions PO ON PO.SourceID = P.EndID
					INNER JOIN @OptionCount PC ON PC.OriginID = P.EndID
					where PC.NumOptions = 1
					*/

				DELETE FROM @PathOptions
					   WHERE SourceID IN (SELECT SourceID from @OptionCount OC WHERE OC.NumOptions = 1)
		
				--select * FROM @PathOptions

		 
			 END
	 
			 /******************************************************************
			 --If there are multiple paths then insert a new row for each option 
			 --and delete the original row
			 ******************************************************************/
			 IF EXISTS (Select OriginID from @OptionCount OC where OC.NumOptions > 1)
			 BEGIN
		 
				--Multiple options, insert a row into the path table for each option
				INSERT INTO @Path (StartID, [Path], EndID, PathLength, Completed )
					SELECT P.StartID as StartID,
						   CASE WHEN P.[PATH] = '''' THEN STR(EndID) ELSE CONCAT([Path],'','',STR(EndID)) END, --Path
						   PO.TargetID as EndID,
						   [PathLength] = [PathLength] + 1,
						   [Completed] = 0--CASE WHEN (EndID IN (Select * from @TargetIDs)) THEN 1 ELSE 0 END
					from @Path P
					INNER JOIN @PathOptions PO ON PO.SourceID = P.EndID
					INNER JOIN @OptionCount PC ON PC.OriginID = P.EndID
					where PC.NumOptions > 1 AND P.Completed = 0
		 
				DELETE P FROM @Path AS P
					INNER JOIN @PathOptions PO ON PO.SourceID = P.EndID
					INNER JOIN @OptionCount PC ON PC.OriginID = P.EndID
					where PC.NumOptions > 1
			  
				DELETE FROM @PathOptions
					   WHERE SourceID IN (SELECT OriginID from @OptionCount OC WHERE OC.NumOptions > 1)
			    
			 END

			 /**********************************************
			 Check for any completed paths.  Create a new row for the completed path with the completion flag set.
			 This allows testing for more targets along the same path
			 ***********************************************/
	   
			 INSERT INTO @Path (StartID, [Path], EndID, PathLength, Completed )
					SELECT P.StartID as StartID,
						   CASE WHEN P.[PATH] = '''' THEN STR(EndID) ELSE CONCAT([Path],'','',STR(EndID)) END, --Update Path to include EndID
						   P.EndID as EndID,
						   [PathLength] = [PathLength] + 1,
						   [Completed] = 1
					from @Path P
					inner join @TargetsRemaining TR ON TR.ID = P.EndID
					WHERE P.Completed = 0
			 
			 --Remove any target nodes we have located
			 delete T FROM @TargetsRemaining T
				inner join @Path P ON P.EndID = T.ID

			 /**********************************************
			 Record which nodes we have visited
			 **********************************************/
	  
			 insert into @VisitedIDs
				select distinct [EndID] from @Path P
				LEFT JOIN @VisitedIDs V ON P.[EndID] = V.ID
				WHERE V.ID IS NULL

			DELETE @NextStepOriginIDs

		  END

		  --Remove incomplete paths to handle the case where all targets were found
		  delete P from @Path P
			where P.Completed = 0

		  --Return all of the identified paths
		  RETURN  
	END')

	if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 

	 INSERT INTO DBVersion values (79, 
		      N'Added pathfinding function, altered a subset of functions to use mem_integer_list' ,getDate(),User_ID())
	 COMMIT TRANSACTION seventynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 80)))
	begin
     print N'Add functions to list all location links and calculate distance in 3D'  
	 BEGIN TRANSACTION eighty
		
	 EXEC('
		ALTER FUNCTION [dbo].[ufnLinkedToLocations] 
		(	
			-- Add the parameters for the function here
			 @SourceLocIDs mem_integer_list READONLY --The location IDs we are starting from
		)
		RETURNS @Links TABLE ( 
			SourceID bigint NOT NULL, --One of the Location IDs from @SourceLocIDs
			TargetID bigint NOT NULL,  --The ID of a linked location
			PRIMARY KEY CLUSTERED 
		(
			[SourceID] ASC,
			[TargetID] ASC
		) WITH (IGNORE_DUP_KEY = OFF),
			INDEX SourceID_idx NONCLUSTERED (SourceID asc), 
			INDEX TargetID_idx NONCLUSTERED (TargetID asc))
		AS
		BEGIN
			INSERT @Links
				select LL.B, LL.A from LocationLink LL
				inner join @SourceLocIDs B on B.ID = LL.B
				union
				select LL.A, LL.B from LocationLink LL
				inner join @SourceLocIDs A on A.ID = LL.A 
			RETURN
		END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 EXEC('
		CREATE OR ALTER FUNCTION [dbo].[ufnDistance3D] 
		(
			-- Add the parameters for the function here
			@AX float,
			@AY float,
			@AZ float,
			@BX float,
			@BY float,
			@BZ float
		)
		RETURNS FLOAT
		AS
		BEGIN
			DECLARE @XYDistanceSquared FLOAT
			DECLARE @ZDist FLOAT
			DECLARE @XYZ_Distance FLOAT
			set @ZDist = (@AZ - @BZ) * [dbo].ZScale()
			set @XYDistanceSquared = POWER((@AX - @BX) * [dbo].XYScale(), 2) + POWER((@AY - @BY) * [dbo].XYScale(), 2) 
	 
			set @XYZ_Distance = SQRT( POWER(@ZDist,2) + @XYDistanceSquared )

			return @XYZ_Distance
		END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (80, 
		      N'Add functions to list all location links and calculate distance in 3D',getDate(),User_ID())
	 COMMIT TRANSACTION eighty
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 81)))
	begin
     print N'Add functions to find weighted centroid for structures'  
	 BEGIN TRANSACTION eightyone
		
	 EXEC('CREATE OR ALTER FUNCTION [dbo].[WeightedStructureCenters3D](
				@StructureIDs mem_integer_list READONLY
			) --The Structure IDs we are calculating, NULL causes us to get all rows
			RETURNS @Result TABLE (
				ID bigint,
				XY geometry,
				Z float
			)
			AS
			BEGIN
				DECLARE @TotalArea TABLE(
					StructureID bigint NOT NULL PRIMARY KEY,
					TotalArea float NOT NULL
				)
    
				DECLARE @StructureLocations TABLE(
					StructureID bigint NOT NULL,
					Area float NOT NULL,
					X float NOT NULL,
					Y float NOT NULL,
					Z float NOT NULL
				);

				DECLARE @StructureLocationWeights TABLE(
					StructureID bigint NOT NULL,
					[Weight] float NOT NULL,
					X float NOT NULL,
					Y float NOT NULL,
					Z float NOT NULL
				);
	 
				INSERT INTO @StructureLocations 
				SELECT L.ParentID as StructureID, 
					CASE L.VolumeShape.STDimension()
						WHEN 0 THEN 0
						WHEN 1 THEN L.MosaicShape.STLength()
						WHEN 2 THEN L.MosaicShape.STArea()
						ELSE 0
					END as Area,
					L.VolumeX as X,
					L.VolumeY as Y,
					L.Z as Z 
				FROM Location L
				inner join @StructureIDs SIDs ON SIDs.ID = L.ParentID; 

				INSERT INTO @TotalArea 
				SELECT L.StructureID as StructureID, SUM(L.Area) as TotalArea 
				FROM @StructureLocations L
				GROUP BY L.StructureID;

				INSERT INTO @StructureLocationWeights
				SELECT SL.StructureID, 
					CASE 
						WHEN A.TotalArea > 0 THEN SL.Area / A.TotalArea
						ELSE 0
					END as [Weight],
					SL.X, SL.Y, SL.Z
				FROM @StructureLocations SL
				INNER JOIN @TotalArea A ON A.StructureID = SL.StructureID;

				INSERT INTO @Result
				SELECT SLW.StructureID as ID, 
					geometry::STPointFromText(
					  ''POINT('' + CAST(SUM(SLW.X * SLW.[Weight]) AS VARCHAR(20)) + '' '' +
					   CAST(SUM(SLW.Y * SLW.[Weight]) AS VARCHAR(20)) + '')'', 0
					) as XY,
					SUM(SLW.Z * SLW.[Weight]) as Z 
				FROM @StructureLocationWeights SLW
				GROUP BY SLW.StructureID;

				RETURN;
			END;
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 EXEC('
		CREATE OR ALTER FUNCTION [dbo].[ufnWeightedStructureCentroidXY]
	(
		@StructureID bigint
	)
	RETURNS geometry -- The center of the structure annotations in XY, weighted by either area of each location or the length of the location.
					 --This function cannot return the Z position because it is a scalar valued function
	AS
	BEGIN 
    
    DECLARE @StructureLocations TABLE(
        StructureID bigint NOT NULL,
        Area float NOT NULL,
        X float NOT NULL,
        Y float NOT NULL,
        Z float NOT NULL
    );

    DECLARE @StructureLocationWeights TABLE(
        StructureID bigint NOT NULL,
        [Weight] float NOT NULL,
        X float NOT NULL,
        Y float NOT NULL,
        Z float NOT NULL
    );

    INSERT INTO @StructureLocations 
    SELECT L.ParentID as StructureID, 
        CASE L.VolumeShape.STDimension()
            WHEN 0 THEN 0
            WHEN 1 THEN L.MosaicShape.STLength()
            WHEN 2 THEN L.MosaicShape.STArea()
            ELSE 0
        END as Area,
        L.VolumeX as X,
        L.VolumeY as Y,
        L.Z as Z 
    FROM Location L 
	WHERE L.ParentID = @StructureID
	;

	DECLARE @TotalArea FLOAT
	SELECT @TotalArea = SUM(L.Area) 
					 FROM @StructureLocations L
					 GROUP BY L.StructureID;

    INSERT INTO @StructureLocationWeights
    SELECT SL.StructureID, 
        CASE 
            WHEN @TotalArea > 0 THEN SL.Area / @TotalArea
            ELSE 0
        END as [Weight],
        SL.X, SL.Y, SL.Z
    FROM @StructureLocations SL 

	DECLARE @Result Geometry 
    SELECT @Result = geometry::STPointFromText(
        ''POINT('' + CAST(SUM(SLW.X * SLW.[Weight]) AS VARCHAR(20)) + '' '' +
        CAST(SUM(SLW.Y * SLW.[Weight]) AS VARCHAR(20)) + '')'', 0
    )
    FROM @StructureLocationWeights SLW
    GROUP BY SLW.StructureID;
	 
	-- Return the result of the function
	RETURN @Result

	END
	
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	EXEC('CREATE OR ALTER FUNCTION [dbo].[ufnWeightedStructureCentroidZ]
		(
			@StructureID bigint
		)
		RETURNS float /*
		The center of the structure annotations in Z, weighted by either area of each location or the length of the location.
		This function cannot return the XY position because it is a scalar valued function.  If you need
		XYZ, use the WeightedStructureCenters3D Table Valued Function instead. */
		AS
		BEGIN 
    
		DECLARE @StructureLocations TABLE(
			StructureID bigint NOT NULL,
			Area float NOT NULL, 
			Z float NOT NULL
		);

		DECLARE @StructureLocationWeights TABLE(
			StructureID bigint NOT NULL,
			[Weight] float NOT NULL, 
			Z float NOT NULL
		);

		INSERT INTO @StructureLocations 
		SELECT L.ParentID as StructureID, 
			CASE L.VolumeShape.STDimension()
				WHEN 0 THEN 0
				WHEN 1 THEN L.MosaicShape.STLength()
				WHEN 2 THEN L.MosaicShape.STArea()
				ELSE 0
			END as Area, 
			L.Z as Z 
		FROM Location L 
		WHERE L.ParentID = @StructureID
		;

		DECLARE @TotalArea FLOAT
		SELECT @TotalArea = SUM(L.Area) 
						 FROM @StructureLocations L
						 GROUP BY L.StructureID;

		INSERT INTO @StructureLocationWeights
		SELECT SL.StructureID, 
			CASE 
				WHEN @TotalArea > 0 THEN SL.Area / @TotalArea
				ELSE 0
			END as [Weight], 
			SL.Z
		FROM @StructureLocations SL 

		DECLARE @Result float 
		SELECT @Result = SUM(SLW.Z * SLW.[Weight])  
		FROM @StructureLocationWeights SLW
		GROUP BY SLW.StructureID;
	 
		-- Return the result of the function
		RETURN @Result

		END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (81, 
		      N'Add functions to find weighted centroid for structures',getDate(),User_ID())
	 COMMIT TRANSACTION eightyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 82)))
	begin
     print N'Enable Query Store'

	-- ALTER DATABASE is never allowed while @@TRANCOUNT > 0, even inside a
	-- nested/named transaction (naming BEGIN/COMMIT TRANSACTION does not create
	-- a real savepoint here, since SAVE TRANSACTION was never used). "main" must
	-- be fully committed before this statement runs, then reopened afterwards so
	-- the remaining version blocks stay wrapped exactly as before.
	COMMIT TRANSACTION main

	EXEC('
	-- Enable Query Store on your database
	ALTER DATABASE [$(DATABASE_NAME)] SET QUERY_STORE = ON;
	ALTER DATABASE [$(DATABASE_NAME)] SET QUERY_STORE (
		OPERATION_MODE = READ_WRITE,
		CLEANUP_POLICY = (STALE_QUERY_THRESHOLD_DAYS = 30),
		DATA_FLUSH_INTERVAL_SECONDS = 3000,
		MAX_STORAGE_SIZE_MB = 1000,
		INTERVAL_LENGTH_MINUTES = 10
);
	')

	DECLARE @QueryStoreError int = @@error

	BEGIN TRANSACTION main

	 if(@QueryStoreError <> 0)
		 begin
		   RETURN
		 end

	INSERT INTO DBVersion values (82, 
		      N'Enable Query Store',getDate(),User_ID())
	end


	if(not(exists(select (1) from DBVersion where DBVersionID = 83)))
	begin
     print N'Improve SelectSectionLocationsAndLinksInMosaicBounds'
	 BEGIN TRANSACTION eightythree

	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON

	EXEC('
	ALTER PROCEDURE [dbo].[SelectSectionLocationsAndLinksInMosaicBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@Radius float,
					@QueryDate datetime
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					DECLARE @LocationIDsInBounds mem_integer_list

					-- Get bounding box envelope
					DECLARE @BBoxEnvelope geometry = @BBox.STEnvelope();

					--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

					INSERT INTO @LocationIDsInBounds (ID)
					SELECT ID
					FROM Location 
					WHERE Z = @Z 
					AND Radius >= @Radius
					-- Use envelope filtering for better spatial index utilization
					AND MosaicShape.STEnvelope().STX >= @BBoxEnvelope.STX
					AND MosaicShape.STEnvelope().STY >= @BBoxEnvelope.STY
					AND MosaicShape.STEnvelope().STX <= @BBoxEnvelope.STX + @BBoxEnvelope.STLength() / 2
					AND MosaicShape.STEnvelope().STY <= @BBoxEnvelope.STY + @BBoxEnvelope.STLength() / 2
					-- Then apply precise spatial intersection
					AND MosaicShape.STIntersects(@BBox) = 1
					ORDER BY ID;
	 
					 -- Return locations with conditional filtering
					IF @QueryDate IS NOT NULL
						SELECT L.*
						FROM Location L
						INNER JOIN @LocationIDsInBounds IDs ON L.ID = IDs.ID
						WHERE L.LastModified >= @QueryDate
						ORDER BY L.ID;
					ELSE
						SELECT L.*
						FROM Location L
						INNER JOIN @LocationIDsInBounds IDs ON L.ID = IDs.ID
						ORDER BY L.ID;
	 
					-- Optimized LocationLink queries using EXISTS instead of IN
					IF @QueryDate IS NOT NULL
						SELECT LL.*
						FROM LocationLink LL
						WHERE EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.A)
						OR EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.B)
						AND LL.Created >= @QueryDate;
					ELSE
						SELECT LL.*
						FROM LocationLink LL
						WHERE EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.A)
						OR EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.B);
								END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	SET ANSI_NULLS ON
	SET QUOTED_IDENTIFIER ON

	EXEC('
				ALTER PROCEDURE [dbo].[SelectSectionLocationsAndLinksInVolumeBounds]
					-- Add the parameters for the stored procedure here
					@Z float,
					@BBox geometry,
					@Radius float,
					@QueryDate datetime
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					DECLARE @LocationIDsInBounds mem_integer_list

					-- Get bounding box envelope
					DECLARE @BBoxEnvelope geometry = @BBox.STEnvelope();

					--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

					INSERT INTO @LocationIDsInBounds (ID)
					SELECT ID
					FROM Location 
					WHERE Z = @Z 
					AND Radius >= @Radius
					-- Use envelope filtering for better spatial index utilization
					AND VolumeShape.STEnvelope().STX >= @BBoxEnvelope.STX
					AND VolumeShape.STEnvelope().STY >= @BBoxEnvelope.STY
					AND VolumeShape.STEnvelope().STX <= @BBoxEnvelope.STX + @BBoxEnvelope.STLength() / 2
					AND VolumeShape.STEnvelope().STY <= @BBoxEnvelope.STY + @BBoxEnvelope.STLength() / 2
					-- Then apply precise spatial intersection
					AND VolumeShape.STIntersects(@BBox) = 1
					ORDER BY ID;
	 
					 -- Return locations with conditional filtering
					IF @QueryDate IS NOT NULL
						SELECT L.*
						FROM Location L
						INNER JOIN @LocationIDsInBounds IDs ON L.ID = IDs.ID
						WHERE L.LastModified >= @QueryDate
						ORDER BY L.ID;
					ELSE
						SELECT L.*
						FROM Location L
						INNER JOIN @LocationIDsInBounds IDs ON L.ID = IDs.ID
						ORDER BY L.ID;
	 
					-- Optimized LocationLink queries using EXISTS instead of IN
					IF @QueryDate IS NOT NULL
						SELECT LL.*
						FROM LocationLink LL
						WHERE EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.A)
						OR EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.B)
						AND LL.Created >= @QueryDate;
					ELSE
						SELECT LL.*
						FROM LocationLink LL
						WHERE EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.A)
						OR EXISTS (SELECT 1 FROM @LocationIDsInBounds IDs WHERE IDs.ID = LL.B);
								END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (83, 
		      N'Improve SelectSectionLocationsAndLinksInMosaicBounds',getDate(),User_ID())
	 COMMIT TRANSACTION eightythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 84)))
	begin
     print N'Optimize SelectSectionAnnotationsInMosaicBounds with Z index hint'
	 BEGIN TRANSACTION eightyfour
		 
	 EXEC('ALTER PROCEDURE [dbo].[SelectSectionAnnotationsInMosaicBounds]
				-- Add the parameters for the stored procedure here
				@Z bigint,
				@BBox geometry,
				@MinRadius float,
				@QueryDate datetime
			AS
			BEGIN
				-- SET NOCOUNT ON added to prevent extra result sets from
				-- interfering with SELECT statements.
				SET NOCOUNT ON;

				DECLARE @LocationsInBounds [dbo].[udtParentChildIDMap]
				DECLARE @ModifiedStructuresInBounds mem_integer_list
				DECLARE @SectionStructureIDsInBounds mem_integer_list
				DECLARE @ModifiedLocationsInBounds mem_integer_list
				 
				--Selecting all columns once into LocationsInBounds and then selecting the temp table is a huge time saver.  3-4 seconds instead of 20.

				INSERT into @LocationsInBounds (ParentID, ID) SELECT L.ParentID, L.ID FROM Location AS L WITH (INDEX (Z))
					WHERE Z = @Z 
					AND Radius >= @MinRadius 
					AND (MosaicShape.STIntersects(@BBox) = 1) 
				order by ID
					

				INSERT INTO @SectionStructureIDsInBounds (ID) 
					select distinct L.ParentID as ID from @LocationsInBounds L
								 
				IF @QueryDate IS NOT NULL
					BEGIN
						--Grab all structures who have had a link or location in the region updated. 
						--This ensures each location in the region has a structure
						INSERT INTO @ModifiedStructuresInBounds (ID) 
	  					  select SIB.ID from (
							select S.ID as ID from Structure S
								inner join @SectionStructureIDsInBounds SIB ON SIB.ID  = S.ID
									where S.LastModified >= @QueryDate
							union
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLS ON SLS.SourceID = S.ID
								where SLS.LastModified >= @QueryDate
							union 
							select S.ID as ID from @SectionStructureIDsInBounds S
								inner join StructureLink SLT ON SLT.TargetID = S.ID
								where SLT.LastModified >= @QueryDate ) SIB


						select S.* from Structure S
							inner join @ModifiedStructuresInBounds Modified ON Modified.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @ModifiedStructuresInBounds))
								OR (L.SourceID in (Select ID from @ModifiedStructuresInBounds)) 

						INSERT INTO @ModifiedLocationsInBounds (ID)
  						  select ML.ID from (
							select L.ID from @LocationsInBounds LIB
								inner join Location L ON L.ID = LIB.ID
								where L.LastModified >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.A = L.ID
									where LL.Created >= @QueryDate
							UNION
							select L.ID from @LocationsInBounds L
								inner join LocationLink LL ON LL.B = L.ID
									where LL.Created >= @QueryDate
						) ML

						Select L.* from Location L	
							inner join @ModifiedLocationsInBounds MLIB ON MLIB.ID = L.ID 

						Select * from LocationLink
							WHERE ((A in (select ID from @ModifiedLocationsInBounds))
								OR	
								   (B in (select ID from @ModifiedLocationsInBounds)))
								    
					END
				ELSE
					BEGIN
						select S.* from Structure S
							inner join @SectionStructureIDsInBounds SIB ON SIB.ID = S.ID

						Select * from StructureLink L
							where (L.TargetID in (Select ID from @SectionStructureIDsInBounds))
								OR (L.SourceID in (Select ID from @SectionStructureIDsInBounds)) 

						Select L.* from Location L 
							inner join @LocationsInBounds LIB ON LIB.ID = L.ID

						Select * from LocationLink
							WHERE ((A in (select ID from @LocationsInBounds))
								OR	
								   (B in (select ID from @LocationsInBounds)))
					END
	  
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end 
		   
	INSERT INTO DBVersion values (84, 
		      N'Optimize SelectSectionAnnotationsInMosaicBounds with Z index hint' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 85)))
	begin
     print N'Add ResidualFieldCandidateLocations TVF for section residual-correction builder'
	 BEGIN TRANSACTION eightyfive

	 EXEC('
	 CREATE FUNCTION [dbo].[ResidualFieldCandidateLocations]
	 (
		@MinLocations int = 3
	 )
	 RETURNS TABLE
	 AS
	 RETURN
	 (
		SELECT L.*
		FROM dbo.Location AS L
		INNER JOIN
		(
			SELECT ParentID
			FROM dbo.Location
			GROUP BY ParentID
			HAVING COUNT(*) >= ISNULL(NULLIF(@MinLocations, 0), 3)
		) AS C ON C.ParentID = L.ParentID
	 )')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	 EXEC('
	 CREATE PROCEDURE [dbo].[SelectResidualFieldCandidateLocations]
		@MinLocations int = 3
	 AS
	 BEGIN
		SET NOCOUNT ON;
		SELECT * FROM dbo.ResidualFieldCandidateLocations(@MinLocations);
	 END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (85, 
		      N'Add ResidualFieldCandidateLocations TVF' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 86)))
	begin
     print N'Stop NetworkStructureIDs hop loop once a hop finds no new cells'
	 BEGIN TRANSACTION eightysix

	 /*Version 61 created NetworkStructureIDs with "while @Hops > 0", which runs every requested hop
	   even after the network is exhausted. @Hops comes from request input (up to Int32.MaxValue),
	   so one request could spin ~2e9 iterations. Same fix as dbo/Functions/NetworkStructureIDs.sql
	   in the AnnotationDatabase sqlproj; results are unchanged.*/
	 EXEC('ALTER FUNCTION [dbo].[NetworkStructureIDs]
			(
				-- Add the parameters for the function here
				@IDs integer_list READONLY,
				@Hops int
			)
			RETURNS @CellsInNetwork TABLE 
			(
				-- Add the column definitions for the TABLE variable here
				ID bigint PRIMARY KEY
			)
			AS
			-- NetworkStructureIDs: IDs of the structures (cells) reachable from @IDs within @Hops hops,
			-- where one hop goes seed -> child structure -> StructureLink partner -> that partner''s parent.
			-- @IDs are always included; @Hops <= 0 returns only @IDs.
			-- Callers: NetworkChildStructureIDs, SelectNetworkStructureIDs, SelectNetworkStructures,
			-- SelectNetworkStructureSpatialData, SelectNetworkDetails (DataExport, OData, gRPC StructureService).
			-- @Hops comes straight from request input (up to Int32.MaxValue), so the loop also stops once a
			-- hop finds no new cells: @HopSeedCellsChildStructures is never cleared, so an empty frontier
			-- re-scans only children whose partners'' parents are already in @CellsInNetwork.
			BEGIN
				DECLARE @HopSeedCells integer_list 

				insert into @HopSeedCells select ID from @IDs 
				insert into @CellsInNetwork select ID from @IDs 

				while @Hops > 0 AND EXISTS (SELECT 1 FROM @HopSeedCells)
				BEGIN
					DECLARE @HopSeedCellsChildStructures integer_list
					DECLARE @ChildStructurePartners integer_list
					DECLARE @HopCellsFound integer_list
		
					insert into @HopSeedCellsChildStructures
						select distinct Child.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @HopSeedCells Cells ON Cells.ID = Parent.ID
		
					insert into @ChildStructurePartners
						select distinct SL.TargetID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.SourceID
						UNION
						select distinct SL.SourceID from StructureLink SL
							inner join @HopSeedCellsChildStructures C ON C.ID = SL.TargetID
				 
					insert into @HopCellsFound 
						select distinct Parent.ID from Structure Parent
							inner join Structure Child ON Child.ParentID = Parent.ID
							inner join @ChildStructurePartners Partners ON Partners.ID = Child.ID
						where Parent.ID not in (Select ID from @CellsInNetwork union select ID from @HopSeedCells)
		
					delete S from @HopSeedCells S
		
					insert into @HopSeedCells 
						select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)

					insert into @CellsInNetwork select ID from @HopCellsFound 
						where ID not in (Select ID from @CellsInNetwork)

					delete from @ChildStructurePartners
					delete from @HopCellsFound
			 
					set @Hops = @Hops - 1
				END 

				RETURN 
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION 
		   RETURN
		 end

	INSERT INTO DBVersion values (86, 
		      N'Stop NetworkStructureIDs hop loop once a hop finds no new cells' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightysix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 87)))
	begin
     print N'SET NOCOUNT ON in RecursiveSelectChildStructureIDs and SelectNetworkDetails; MergeStructures keeps merged notes when the kept Notes is NULL'
	 BEGIN TRANSACTION eightyseven

	 /*Brings the AnnotationDatabase sqlproj fixes to databases built by this script. Each body is its
	   latest definition here (RecursiveSelectChildStructureIDs step 55, SelectNetworkDetails step 42,
	   MergeStructures step 66) with only these changes: a header comment, SET NOCOUNT ON in the first two
	   (their table-variable inserts and deletes sent a row-count message each), and ISNULL(Notes, N'')
	   in MergeStructures, whose "Notes + @crlf + ..." turned a NULL kept Notes into NULL and lost the
	   merged notes. CONCAT_NULL_YIELDS_NULL is a session setting, and SqlClient, ODBC and OLE DB
	   connections turn it ON, so the OFF database default set at creation does not hide that bug; a
	   session with it OFF cannot run MergeStructures at all (Msg 1934: its UPDATEs touch indexes that
	   need it ON).*/
	 EXEC('-- RecursiveSelectChildStructureIDs: IDs of every descendant (children, grandchildren, ...) of the
-- given structures, found one generation per loop pass. The seed IDs themselves are not returned.
-- Parameters: @IDs, the seed structure IDs.
-- Callers: AnnotationContextProcedures.RecursiveSelectChildStructureIDsAsync (EF Core).
-- SET NOCOUNT ON: the table-variable inserts and deletes send no row-count messages; only the
-- result sets reach the client.
		ALTER PROCEDURE [dbo].[RecursiveSelectChildStructureIDs]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY
			AS
			BEGIN
				SET NOCOUNT ON;

				DECLARE @NumSeedStructures int
				DECLARE @SeedStructures integer_list
				DECLARE @ChildStructures integer_list

				insert into @SeedStructures select ID from @IDs

				select @NumSeedStructures=count(ID) from @SeedStructures

				while @NumSeedStructures > 0
				BEGIN
					DECLARE @NewChildStructures integer_list
					insert into @NewChildStructures
						select distinct Child.ID from Structure Child
							inner join @SeedStructures Parents on Parents.ID = Child.ParentID

					delete from @SeedStructures
					insert into @SeedStructures select ID from @NewChildStructures
					select @NumSeedStructures=count(ID) from @SeedStructures

					insert into @ChildStructures select ID from @NewChildStructures
					delete from @NewChildStructures
				END

				select ID from @ChildStructures
			END
	')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkDetails: three result sets for the network within @Hops links of @IDs
-- (dbo.SelectNetworkStructureIDs): the network''s structures, their child structures, and the
-- StructureLinks whose source or target is one of those children.
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: WCF ConnectomeEntities.SelectNetworkDetails (EF6, reads the three sets with
-- NextResult); AnnotationContextProcedures.SelectNetworkDetailsAsync (EF Core, first set).
-- SET NOCOUNT ON: the table-variable inserts and deletes send no row-count messages; only the
-- result sets reach the client.
			ALTER PROCEDURE [dbo].[SelectNetworkDetails]
						-- Add the parameters for the stored procedure here
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				DECLARE @CellsInNetwork integer_list
				DECLARE @ChildrenInNetwork integer_list

				insert into @CellsInNetwork exec SelectNetworkStructureIDs @IDs, @Hops

				select S.* from Structure S
					inner join @CellsInNetwork N ON N.ID = S.ID

				select C.* from Structure C
					inner join @CellsInNetwork N ON N.ID = C.ParentID

				insert into @ChildrenInNetwork
					select ChildStruct.ID from Structure S
					inner join @CellsInNetwork N ON S.ID = N.ID
					inner join Structure ChildStruct ON ChildStruct.ParentID = N.ID

				select SL.* from StructureLink SL
					where SL.SourceID in (Select ID from @ChildrenInNetwork) OR
						  SL.TargetID in (Select ID from @ChildrenInNetwork)
			END
			')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- MergeStructures: merges structure @MergeStructureID into @KeepStructureID. Moves its locations,
-- child structures and structure links to the keep structure (links between the two are deleted),
-- appends its Notes to the keep structure''s Notes between BEGIN/END MERGE FROM markers (a NULL keep
-- Notes counts as empty), then deletes the merged structure.
-- Callers: gRPC StructureService.Merge (AnnotationContextProcedures.MergeStructuresAsync), WCF
-- AnnotateService.Merge (ConnectomeDataModel).
 ALTER PROCEDURE [dbo].[MergeStructures]
					-- Add the parameters for the stored procedure here
					@KeepStructureID bigint,
					@MergeStructureID bigint
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					declare @MergeNotes nvarchar(max)
					set @MergeNotes = (select notes from Structure where ID = @MergeStructureID)

					update Location
					set ParentID = @KeepStructureID
					where ParentID = @MergeStructureID

					update Structure
					set ParentID = @KeepStructureID
					where ParentID = @MergeStructureID

					IF NOT (@MergeNotes IS NULL OR @MergeNotes = '''')
					BEGIN
						declare @crlf nvarchar(2)
						set @crlf = CHAR(13) + CHAR(10)

						declare @MergeHeader nvarchar(80)
						declare @MergeFooter nvarchar(80)
						set @MergeHeader = ''*****BEGIN MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''
						set @MergeFooter = ''*****END MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''

						update Structure
						set Notes = ISNULL(Notes, N'''') + @crlf + @MergeHeader + @crlf + @MergeNotes + @crlf + @MergeFooter + @crlf
						where ID = @KeepStructureID
					END

					-- Delete any structure links directly between the keep and merge structures, a rare occurrence from incorrect annotations
					delete StructureLink where SourceID = @KeepStructureID AND TargetID = @MergeStructureID
					delete StructureLink where TargetID = @KeepStructureID AND SourceID = @MergeStructureID

					update StructureLink
					set TargetID = @KeepStructureID
					where TargetID = @MergeStructureID

					update StructureLink
					set SourceID = @KeepStructureID
					where SourceID = @MergeStructureID

					update Structure
					set Notes = ''Merged into structure '' + CONVERT(nvarchar(80), @KeepStructureID)
					where ID = @MergeStructureID

					delete Structure
					where ID = @MergeStructureID
				END   ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (87,
		      N'SET NOCOUNT ON in RecursiveSelectChildStructureIDs and SelectNetworkDetails; MergeStructures keeps merged notes when the kept Notes is NULL' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightyseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 88)))
	begin
     print N'Add DeletedStructures and the Structure_delete trigger that logs every structure delete'
	 BEGIN TRANSACTION eightyeight

	 /*The gRPC StructureService returns IDs from dbo.DeletedStructures as DeletedIds on every incremental
	   section or region structure sync (modified_after set), but no step created the table, so on a
	   script-built database that read failed. The table matches the EF model (ConnectomeDataModelCore
	   DeletedStructure, index DeletedStructures_DeletedOn) and DeletedLocations (DeletedOn defaults to
	   getutcdate()). The table and index are guarded because a hand fix may already have made them.

	   Structure_delete logs deletes the way Location_delete logs locations. A trigger catches every path:
	   DeepDeleteStructure (the structure and its children), MergeStructures (the merged structure), the
	   WCF AnnotateService and any plain DELETE. Neither procedure changes. The trigger skips IDs already
	   logged, so deleting a reused ID does not fail on the primary key. It only inserts into
	   DeletedStructures, which has no triggers, so it starts no nested trigger. Structure_LastModified
	   fires on UPDATE only, so the two never fire for the same statement. SET NOCOUNT ON comes first so
	   the logging row does not change the row count EF6 (WCF) checks after its DELETE. EF Core never
	   deletes Structure rows itself (it calls DeepDeleteStructure and MergeStructures), so its OUTPUT
	   clause never meets this trigger.*/
	 IF OBJECT_ID(N'dbo.DeletedStructures', N'U') IS NULL
	 BEGIN
		EXEC('CREATE TABLE [dbo].[DeletedStructures] (
				[ID]        BIGINT   NOT NULL,
				[DeletedOn] DATETIME CONSTRAINT [DF_DeletedStructures_DeletedOn] DEFAULT (getutcdate()) NOT NULL,
				CONSTRAINT [PK_DeletedStructures] PRIMARY KEY CLUSTERED ([ID] ASC) WITH (FILLFACTOR = 90)
			)')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF NOT EXISTS(select * from sys.indexes where name = 'DeletedStructures_DeletedOn' AND object_id = OBJECT_ID(N'dbo.DeletedStructures'))
	 BEGIN
		EXEC('CREATE NONCLUSTERED INDEX [DeletedStructures_DeletedOn]
				ON [dbo].[DeletedStructures]([DeletedOn] ASC) WITH (FILLFACTOR = 90)')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF EXISTS(select * from sys.triggers where name = 'Structure_delete')
	 BEGIN
		DROP TRIGGER [dbo].[Structure_delete];
	 END

	 EXEC('-- Structure_delete: records the ID of every deleted structure in dbo.DeletedStructures, which
-- the gRPC StructureService returns as DeletedIds on incremental structure syncs. IDs already logged
-- are skipped. Fires for DeepDeleteStructure, MergeStructures, WCF AnnotateService and plain DELETEs.
		CREATE TRIGGER [dbo].[Structure_delete]
			ON  [dbo].[Structure]
			FOR DELETE
		AS
		BEGIN
			SET NOCOUNT ON;

			INSERT INTO [dbo].[DeletedStructures] (ID)
			SELECT deleted.ID FROM deleted
			WHERE NOT EXISTS (SELECT 1 FROM [dbo].[DeletedStructures] DS WHERE DS.ID = deleted.ID)
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (88,
		      N'Add DeletedStructures and the Structure_delete trigger that logs every structure delete' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightyeight
	end
		   
	if(not(exists(select (1) from DBVersion where DBVersionID = 89)))
	begin
     print N'Prepopulate PermittedStructureLink from the existing structure links and add the glial adjacency (267) links'
	 BEGIN TRANSACTION eightynine

	 /*PermittedStructureLink was created empty at version 52, so a database has only the permitted links someone added by
	   hand, and the client refuses any link whose type pair is not listed. First, list every type pair already joined by
	   a StructureLink, so no existing link is left unpermitted (Bidirectional is set if any link of that pair is
	   bidirectional). Second, permit Conventional (34), Ribbon (73) and BCS (189) structures to link to Glial Adjacency
	   (267), as requested in #ai-requests 1793299387.994199. Pairs already listed are skipped, and the second insert is
	   skipped on a database that lacks any of those structure types.*/
	 EXEC('INSERT INTO [dbo].[PermittedStructureLink] (SourceTypeID, TargetTypeID, Bidirectional)
			SELECT S.TypeID, T.TypeID, MAX(CAST(L.Bidirectional AS INT))
			FROM [dbo].[StructureLink] L
			INNER JOIN [dbo].[Structure] S ON S.ID = L.SourceID
			INNER JOIN [dbo].[Structure] T ON T.ID = L.TargetID
			WHERE NOT EXISTS (SELECT 1 FROM [dbo].[PermittedStructureLink] P
							  WHERE P.SourceTypeID = S.TypeID AND P.TargetTypeID = T.TypeID)
			GROUP BY S.TypeID, T.TypeID')

	 if(@@error <> 0)
	 begin
	   ROLLBACK TRANSACTION
	   RETURN
	 end

	 EXEC('INSERT INTO [dbo].[PermittedStructureLink] (SourceTypeID, TargetTypeID, Bidirectional)
			SELECT Src.ID, Tgt.ID, 0
			FROM [dbo].[StructureType] Src
			INNER JOIN [dbo].[StructureType] Tgt ON Tgt.ID = 267
			WHERE Src.ID IN (34, 73, 189)
			AND NOT EXISTS (SELECT 1 FROM [dbo].[PermittedStructureLink] P
							WHERE P.SourceTypeID = Src.ID AND P.TargetTypeID = Tgt.ID)')

	 if(@@error <> 0)
	 begin
	   ROLLBACK TRANSACTION
	   RETURN
	 end

	INSERT INTO DBVersion values (89,
		      N'Prepopulate PermittedStructureLink from existing structure links; permit types 34, 73 and 189 to link to 267' ,getDate(),User_ID())
	 COMMIT TRANSACTION eightynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 90)))
	begin
     print N'Add DeletedLocations.Z and DeletedLocationLinks; Location_delete logs each deleted location once with its section'
	 BEGIN TRANSACTION ninety

	 /*The gRPC LocationService returns DeletedLocations rows whose Z is the section asked for (or NULL) as DeletedIds,
	   and DeletedLocationLinks rows as deleted links, on incremental syncs (modified_after set). No step added
	   DeletedLocations.Z or created DeletedLocationLinks, so on a script-built database those reads failed, and deleting a
	   location through the service failed (Msg 207 on Z, Msg 208 on DeletedLocationLinks). The column, table and index
	   match the EF model and the sqlproj, and are guarded because a hand fix may already have made them.

	   Location_delete becomes the only writer of DeletedLocations, as Structure_delete is of DeletedStructures (step 88):
	   it now records Z and skips IDs already logged, so a reused ID or a procedure that logged the ID first does not fail
	   on the primary key. LocationService no longer writes DeletedLocations itself; both inserting the same ID was the
	   Msg 2627 on PK_DeletedLocations. SET NOCOUNT ON comes first so the logging row does not change the row count EF6
	   (WCF) checks after its DELETE. Whoever removes LocationLink rows logs them in DeletedLocationLinks (the service
	   does); FK_LocationLink_Location and FK_LocationLink_Location1 refuse a location delete while links remain, so the
	   LocationLink cleanup in the trigger is kept unchanged and has nothing to log.*/
	 IF COL_LENGTH(N'dbo.DeletedLocations', N'Z') IS NULL
	 BEGIN
		EXEC('ALTER TABLE [dbo].[DeletedLocations] ADD [Z] BIGINT NULL')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF OBJECT_ID(N'dbo.DeletedLocationLinks', N'U') IS NULL
	 BEGIN
		EXEC('CREATE TABLE [dbo].[DeletedLocationLinks] (
				[A]         BIGINT   NOT NULL,
				[B]         BIGINT   NOT NULL,
				[AZ]        BIGINT   NULL,
				[BZ]        BIGINT   NULL,
				[DeletedOn] DATETIME CONSTRAINT [DF_DeletedLocationLinks_DeletedOn] DEFAULT (getutcdate()) NOT NULL,
				CONSTRAINT [PK_DeletedLocationLinks] PRIMARY KEY CLUSTERED ([A] ASC, [B] ASC) WITH (FILLFACTOR = 90)
			)')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF NOT EXISTS(select * from sys.indexes where name = 'DeletedLocationLinks_DeletedOn' AND object_id = OBJECT_ID(N'dbo.DeletedLocationLinks'))
	 BEGIN
		EXEC('CREATE NONCLUSTERED INDEX [DeletedLocationLinks_DeletedOn]
				ON [dbo].[DeletedLocationLinks]([DeletedOn] ASC) WITH (FILLFACTOR = 90)')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF EXISTS(select * from sys.triggers where name = 'Location_delete')
	 BEGIN
		DROP TRIGGER [dbo].[Location_delete];
	 END

	 EXEC('-- Location_delete: records the ID and section (Z) of every deleted location in dbo.DeletedLocations, which
-- the gRPC LocationService returns as DeletedIds on incremental location syncs. IDs already logged are skipped.
		CREATE TRIGGER [dbo].[Location_delete]
			ON  [dbo].[Location]
			FOR DELETE
		AS
		BEGIN
			SET NOCOUNT ON;

			INSERT INTO [dbo].[DeletedLocations] (ID, Z)
			SELECT deleted.ID, deleted.Z FROM deleted
			WHERE NOT EXISTS (SELECT 1 FROM [dbo].[DeletedLocations] DL WHERE DL.ID = deleted.ID)

			DELETE FROM [dbo].[LocationLink]
				WHERE A IN (SELECT deleted.ID FROM deleted)
				   OR B IN (SELECT deleted.ID FROM deleted)
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (90,
		      N'Add DeletedLocations.Z and DeletedLocationLinks; Location_delete logs each deleted location once with its section' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninety
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 91)))
	begin
     print N'StructureType.HotKey defaults to CHAR(0)'
	 BEGIN TRANSACTION ninetyone

	 /*DF_StructureType_HotKey was DEFAULT ('\0'): a backslash and a zero, two characters for a CHAR(1) column, so an
	   INSERT into StructureType that omits HotKey failed with Msg 2628 (truncation) when ANSI_WARNINGS is ON, as
	   SqlClient sets it, or stored a backslash when it is OFF. The intended value is the NUL character the clients
	   write for "no hotkey". A default on HotKey that is already CHAR(0), under any name, is left alone; any other
	   default on the column is replaced. Existing rows are not changed.*/
	 DECLARE @HotKeyDefault nvarchar(300)
	 SELECT @HotKeyDefault = QUOTENAME(dc.name) FROM sys.default_constraints dc
		INNER JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
		WHERE dc.parent_object_id = OBJECT_ID(N'dbo.StructureType') AND c.name = N'HotKey'
		  AND dc.definition <> N'(char((0)))'

	 IF @HotKeyDefault IS NOT NULL
	 BEGIN
		EXEC(N'ALTER TABLE [dbo].[StructureType] DROP CONSTRAINT ' + @HotKeyDefault)

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 IF NOT EXISTS(select * from sys.default_constraints dc
		INNER JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
		WHERE dc.parent_object_id = OBJECT_ID(N'dbo.StructureType') AND c.name = N'HotKey')
	 BEGIN
		EXEC('ALTER TABLE [dbo].[StructureType] ADD CONSTRAINT [DF_StructureType_HotKey] DEFAULT (CHAR(0)) FOR [HotKey]')

		if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	INSERT INTO DBVersion values (91,
		      N'StructureType.HotKey defaults to CHAR(0)' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetyone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 92)))
	begin
     print N'SET NOCOUNT ON and header comments in the network procedures and SelectNumConnectionsPerStructure'
	 BEGIN TRANSACTION ninetytwo

	 /*Finishes what step 87 began for RecursiveSelectChildStructureIDs and SelectNetworkDetails. Each body is
	   its latest definition here (SelectNumConnectionsPerStructure step 7, SelectNetworkStructures,
	   SelectNetworkChildStructures and SelectNetworkStructureLinks step 61, SelectNetworkStructureIDs and
	   SelectNetworkChildStructureIDs step 63, the two spatial-data procedures step 71) with only a header
	   comment and SET NOCOUNT ON added; SelectNumConnectionsPerStructure also gains the BEGIN/END that
	   SET NOCOUNT ON needs. Every caller reads result sets, none reads a row count.*/
	 EXEC('-- SelectNumConnectionsPerStructure: for each parent structure, the number of its child structures
-- that are the source or target of a StructureLink. Returns StructureID (the parent), Label (the
-- parent label) and NumConnections, ordered by NumConnections descending.
-- Parameters: none.
-- Callers: WCF AnnotateService.getTopConnectedStructures through EF6
-- ConnectomeEntities.SelectNumConnectionsPerStructure; AnnotationContextProcedures wrapper.
			 ALTER PROCEDURE [dbo].[SelectNumConnectionsPerStructure]
			 AS
			 BEGIN
			 SET NOCOUNT ON;
			 (
				 select CS.ParentID as StructureID, ParentStructure.Label as Label, COUNT(CS.ParentID) as NumConnections
				 from Structure CS
					INNER JOIN Structure ParentStructure
					ON CS.ParentID = ParentStructure.ID
				 WHERE
				 (
						CS.ID in
						(
							Select SourceID from StructureLink
								WHERE
								(SourceID in
									(
									SELECT S.ID
										FROM [dbo].[Structure] S
									)
								)
						)
				 )
				 OR
				 (
						CS.ID in
						(
							Select TargetID from StructureLink
								WHERE
								(TargetID in
									(
										SELECT S.ID
										FROM [dbo].[Structure] S
									)
								)
						)
			     )
				group by CS.ParentID, ParentStructure.Label

			)
			order by NumConnections DESC
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkStructureIDs: IDs of the structures within @Hops links of @IDs (dbo.NetworkStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: dbo.SelectNetworkDetails (INSERT ... EXEC); gRPC StructureService through
-- AnnotationContextProcedures.SelectNetworkStructureIDsAsync; EF6 ConnectomeEntities.SelectNetworkStructureIDs.
			ALTER PROCEDURE [dbo].SelectNetworkStructureIDs
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select N.ID as ID from NetworkStructureIDs(@IDs, @Hops) N
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkChildStructureIDs: IDs of the linked child structures of the network within @Hops
-- links of @IDs (dbo.NetworkChildStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: AnnotationContextProcedures.SelectNetworkChildStructureIDsAsync (EF Core).
			ALTER PROCEDURE [dbo].SelectNetworkChildStructureIDs
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select N.ID as ID from NetworkChildStructureIDs(@IDs, @Hops) N
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkStructures: Structure rows of the network within @Hops links of @IDs
-- (dbo.NetworkStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: OData Structures and StructureSpatialCaches controllers through EF6
-- ConnectomeEntities.SelectNetworkStructures; AnnotationContextProcedures.SelectNetworkStructuresAsync.
		    ALTER PROCEDURE [dbo].[SelectNetworkStructures]
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select S.* from Structure S
					inner join NetworkStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkChildStructures: Structure rows of the linked child structures of the network within
-- @Hops links of @IDs (dbo.NetworkChildStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: gRPC StructureService through AnnotationContextProcedures.SelectNetworkChildStructuresAsync;
-- OData Structures controller through EF6 ConnectomeEntities.SelectNetworkChildStructures.
		    ALTER PROCEDURE [dbo].[SelectNetworkChildStructures]
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select S.* from Structure S
					inner join NetworkChildStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkStructureLinks: StructureLinks whose source or target is a linked child structure of
-- the network within @Hops links of @IDs (dbo.NetworkChildStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: gRPC StructureService through AnnotationContextProcedures.SelectNetworkStructureLinksAsync;
-- OData StructureLinks controller through EF6 ConnectomeEntities.SelectNetworkStructureLinks.
			ALTER PROCEDURE [dbo].[SelectNetworkStructureLinks]
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select SL.* from StructureLink SL
					where SL.SourceID in (Select ID from NetworkChildStructureIDs( @IDs, @Hops)) OR
							SL.TargetID in (Select ID from NetworkChildStructureIDs( @IDs, @Hops))
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkStructureSpatialData: StructureSpatialCache rows of the network within @Hops links
-- of @IDs (dbo.NetworkStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: OData StructureSpatialCaches controller through EF6
-- ConnectomeEntities.SelectNetworkStructureSpatialData; AnnotationContextProcedures wrapper.
			  ALTER PROCEDURE [dbo].[SelectNetworkStructureSpatialData]
				@IDs integer_list READONLY,
				@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select S.* from StructureSpatialCache S
					inner join NetworkStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNetworkChildStructureSpatialData: StructureSpatialCache rows of the linked child structures
-- of the network within @Hops links of @IDs (dbo.NetworkChildStructureIDs).
-- Parameters: @IDs, the seed structure IDs; @Hops, the number of link hops to follow.
-- Callers: OData StructureSpatialCaches controller through EF6
-- ConnectomeEntities.SelectNetworkChildStructureSpatialData; AnnotationContextProcedures wrapper.
			ALTER PROCEDURE [dbo].[SelectNetworkChildStructureSpatialData]
						@IDs integer_list READONLY,
						@Hops int
			AS
			BEGIN
				SET NOCOUNT ON;

				select S.* from StructureSpatialCache S
					inner join NetworkChildStructureIDs(@IDs, @Hops) N ON N.ID = S.ID
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (92,
		      N'SET NOCOUNT ON and header comments in the network procedures and SelectNumConnectionsPerStructure' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetytwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 93)))
	begin
     print N'SET NOCOUNT ON and a header comment in SelectStructuresLinkedViaChildren'
	 BEGIN TRANSACTION ninetythree

	 /*The body is its latest definition here (step 23) with only a header comment and SET NOCOUNT ON added; the
	   parameter keeps the name @StructureID that deployed databases have.*/
	 EXEC('-- SelectStructuresLinkedViaChildren: the distinct ParentIDs of the structures whose children are the
-- source or target of a StructureLink with a child of @StructureID.
-- Parameters: @StructureID, the parent structure whose child links are followed.
-- Callers: none in code; generated wrappers exist in EF6 ConnectomeEntities and EF Core
-- AnnotationContextProcedures.SelectStructuresLinkedViaChildrenAsync.
			ALTER PROCEDURE [dbo].[SelectStructuresLinkedViaChildren]
			@StructureID bigint
			AS
			BEGIN
				SET NOCOUNT ON;

				IF OBJECT_ID(''tempdb..#ChildStructure'') IS NOT NULL DROP TABLE #ChildStructure
				IF OBJECT_ID(''tempdb..#LinkedStructures'') IS NOT NULL DROP TABLE #LinkedStructures

				select ID into #ChildStructure from structure where ParentID = @StructureID
				select * into #LinkedStructures from StructureLink where SourceID in (Select ID from #ChildStructure) or TargetID in (Select ID from #CHildStructure)

				select Distinct ParentID from Structure where ID in (select SourceID from #LinkedStructures) or ID in (select TargetID from #LinkedStructures)

				DROP TABLE #ChildStructure
				DROP TABLE #LinkedStructures
			END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (93,
		      N'SET NOCOUNT ON and a header comment in SelectStructuresLinkedViaChildren' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetythree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 94)))
	begin
     print N'MergeStructures refuses to merge a structure into itself or into one of its own descendants'
	 BEGIN TRANSACTION ninetyfour

	 /*MergeStructures moves the merged structure's children to the keep structure. When the keep structure was
	   one of those children it became its own parent, and when it lay deeper below the merged structure the
	   move closed a parent cycle (Merge -> A -> Keep left A <-> Keep). A self-merge rewrote the structure's
	   Notes and then deleted it, or failed on the Location foreign key. The body is its latest definition here (step 87) with only the header comment
	   and the walk up from @KeepStructureID added: it THROWs 50000 before anything changes when it meets
	   @MergeStructureID, and stops at a root, a missing structure or a cycle already stored.*/
	 EXEC('-- MergeStructures: merges structure @MergeStructureID into @KeepStructureID. Moves its locations,
-- child structures and structure links to the keep structure (links between the two are deleted),
-- appends its Notes to the keep structure''s Notes between BEGIN/END MERGE FROM markers (a NULL keep
-- Notes counts as empty), then deletes the merged structure.
-- Refuses, with error 50000 and nothing changed, when the keep structure is the merged structure or lies
-- below it: moving the merged structure''s children to the keep structure would make the keep structure its
-- own parent or close a cycle of parents.
-- Callers: gRPC StructureService.Merge (AnnotationContextProcedures.MergeStructuresAsync), WCF
-- AnnotateService.Merge (ConnectomeDataModel).
 ALTER PROCEDURE [dbo].[MergeStructures]
					-- Add the parameters for the stored procedure here
					@KeepStructureID bigint,
					@MergeStructureID bigint
				AS
				BEGIN
					-- SET NOCOUNT ON added to prevent extra result sets from
					-- interfering with SELECT statements.
					SET NOCOUNT ON;

					-- The visited set ends the walk at a cycle already stored that does not pass through the merged structure.
					declare @Ancestor bigint = @KeepStructureID;
					declare @Visited table (ID bigint PRIMARY KEY);
					declare @Refusal nvarchar(400);
					while @Ancestor IS NOT NULL
					BEGIN
						IF @Ancestor = @MergeStructureID
						BEGIN
							set @Refusal = CONCAT(N''MergeStructures: cannot merge structure '', @MergeStructureID,
								N'' into structure '', @KeepStructureID, N'', which is the same structure or one of its descendants'');
							THROW 50000, @Refusal, 1;
						END

						insert into @Visited (ID) values (@Ancestor);
						set @Ancestor = (select S.ParentID from Structure S
										 where S.ID = @Ancestor
										   and not exists (select 1 from @Visited V where V.ID = S.ParentID));
					END

					declare @MergeNotes nvarchar(max)
					set @MergeNotes = (select notes from Structure where ID = @MergeStructureID)

					update Location
					set ParentID = @KeepStructureID
					where ParentID = @MergeStructureID

					update Structure
					set ParentID = @KeepStructureID
					where ParentID = @MergeStructureID

					IF NOT (@MergeNotes IS NULL OR @MergeNotes = '''')
					BEGIN
						declare @crlf nvarchar(2)
						set @crlf = CHAR(13) + CHAR(10)

						declare @MergeHeader nvarchar(80)
						declare @MergeFooter nvarchar(80)
						set @MergeHeader = ''*****BEGIN MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''
						set @MergeFooter = ''*****END MERGE FROM '' + CONVERT(nvarchar(80), @MergeStructureID) + ''*****''

						update Structure
						set Notes = ISNULL(Notes, N'''') + @crlf + @MergeHeader + @crlf + @MergeNotes + @crlf + @MergeFooter + @crlf
						where ID = @KeepStructureID
					END

					-- Delete any structure links directly between the keep and merge structures, a rare occurrence from incorrect annotations
					delete StructureLink where SourceID = @KeepStructureID AND TargetID = @MergeStructureID
					delete StructureLink where TargetID = @KeepStructureID AND SourceID = @MergeStructureID

					update StructureLink
					set TargetID = @KeepStructureID
					where TargetID = @MergeStructureID

					update StructureLink
					set SourceID = @KeepStructureID
					where SourceID = @MergeStructureID

					update Structure
					set Notes = ''Merged into structure '' + CONVERT(nvarchar(80), @KeepStructureID)
					where ID = @MergeStructureID

					delete Structure
					where ID = @MergeStructureID
				END   ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (94,
		      N'MergeStructures refuses to merge a structure into itself or into one of its own descendants' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetyfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 95)))
	begin
     print N'SplitStructureAtLocationLink returns the new structure''s ID'
	 BEGIN TRANSACTION ninetyfive

	 /*SplitStructureAtLocationLink (step 67) called SplitStructure without OUTPUT, so @SplitStructureID stayed 0 and
	   callers (gRPC StructureService.SplitAtLocationLink) got no ID for the structure the split created, although
	   the split itself happened. The body is its definition from step 67 with only OUTPUT added.*/
	 EXEC('ALTER PROCEDURE [dbo].[SplitStructureAtLocationLink]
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
					THROW 50000, N''The Split and Keep Location IDs must be linked'', 1;

				BEGIN TRANSACTION split

					Delete LocationLink where (A = @LocationIDOfKeepStructure AND B = @LocationIDOfSplitStructure) OR 
												   (B = @LocationIDOfKeepStructure AND A = @LocationIDOfSplitStructure)
					Exec SplitStructure @LocationIDOfSplitStructure, @SplitStructureID OUTPUT

					if(@@error <> 0)
					 begin
						ROLLBACK TRANSACTION 
						RETURN
					 end 

				COMMIT TRANSACTION split

			END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (95,
		      N'SplitStructureAtLocationLink returns the new structure''s ID' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetyfive
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 96)))
	begin
     print N'Add ufnCenterToCenterIntersectionPoint and ufnShapeDistance3D'
	 BEGIN TRANSACTION ninetysix

	 /*Both functions were defined only in the SSDT project (Servers/AnnotationDatabase/dbo/Functions) and mapped by
	   the EF model, so a database built or upgraded by this script lacked them. The bodies are the SSDT project's.
	   CREATE OR ALTER keeps the step safe on a database that already has them from an SSDT deploy or a hand fix.*/
	 EXEC('-- ufnCenterToCenterIntersectionPoint: where the segment from the centroid of @AShape to the centroid of @BShape
-- meets @BShape. Returns the centroid of @AShape when @BShape contains it; otherwise the part of that segment
-- inside @BShape (for a convex @BShape, a line from where the segment crosses its boundary to its centroid).
-- NULL when @AShape has no centroid (points and lines), or when @BShape has none and does not contain the centroid
-- of @AShape.
-- Parameters: @AShape, @BShape, geometries in the same space; @BShape should be a closed shape.
-- Callers: none in this script; mapped by the EF model (AnnotationContext.ufnCenterToCenterIntersectionPoint).
CREATE OR ALTER FUNCTION [dbo].[ufnCenterToCenterIntersectionPoint]
(
	@AShape geometry,
	@BShape geometry
)
RETURNS geometry
AS
BEGIN
	DECLARE @ACenter geometry
	DECLARE @BCenter geometry
	DECLARE @line    geometry
	DECLARE @intersections    geometry

	set @ACenter = @AShape.STCentroid()
	set @BCenter = @BShape.STCentroid()

	if( 1 = @BShape.STContains(@ACenter)  )
	BEGIN
		return @ACenter
	END
	
	set @line = dbo.ufnLineFromPoints(@ACenter, @BCenter)

	set @intersections = @BShape.STIntersection(@Line)
	return @intersections
END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- ufnShapeDistance3D: 3D distance between the nearest points of two shapes on two sections, in the units of
-- XYScaleUnits() and ZScaleUnits(): the XY distance (STDistance) times XYScale() and the section difference times
-- ZScale(), combined by Pythagoras.
-- Parameters: @AShape, @BShape, volume-space geometries; @AZ, @BZ, their section numbers.
-- Callers: none in this script; mapped by the EF model (AnnotationContext.ufnShapeDistance3D).
CREATE OR ALTER FUNCTION [dbo].[ufnShapeDistance3D]
(
	@AShape geometry,
	@AZ float,
	@BShape geometry,
	@BZ float
)
RETURNS FLOAT
AS
BEGIN
	DECLARE @XYDistance FLOAT
	DECLARE @ZDist FLOAT
	DECLARE @XYZ_Distance FLOAT
	set @ZDist = (@AZ - @BZ) * [dbo].ZScale()
	set @XYDistance = @AShape.STDistance( @BShape ) * [dbo].XYScale()
	 
	set @XYZ_Distance = SQRT( POWER(@ZDist,2) + POWER(@XYDistance, 2) )

	return @XYZ_Distance
END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (96,
		      N'Add ufnCenterToCenterIntersectionPoint and ufnShapeDistance3D' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetysix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 97)))
	begin
     print N'Weighted structure centroids keep full precision'
	 BEGIN TRANSACTION ninetyseven

	 /*Step 81 built the centroid point from text, CAST(float AS VARCHAR(20)), which keeps six significant digits:
	   a volume X of 123457.98 came back as 123458, and from 1e6 the text is scientific notation (1.23457e+006).
	   geometry::Point takes the two floats as they are. The bodies are step 81's with only the point changed.*/
	 EXEC('-- WeightedStructureCenters3D: for each structure in @StructureIDs, the volume-space XY centroid and the Z of its
-- locations, each location weighted by its share of the structure''s total MosaicShape area (polygons) or length
-- (lines); points weigh 0. A structure with no locations has no row; one whose weights are all 0 gets POINT(0 0), Z 0.
-- @StructureIDs: Structure.IDs whose locations (Location.ParentID) are averaged.
-- Callers: none in this script or the services.
CREATE OR ALTER FUNCTION [dbo].[WeightedStructureCenters3D](
				@StructureIDs mem_integer_list READONLY
			)
			RETURNS @Result TABLE (
				ID bigint,
				XY geometry,
				Z float
			)
			AS
			BEGIN
				DECLARE @TotalArea TABLE(
					StructureID bigint NOT NULL PRIMARY KEY,
					TotalArea float NOT NULL
				)
    
				DECLARE @StructureLocations TABLE(
					StructureID bigint NOT NULL,
					Area float NOT NULL,
					X float NOT NULL,
					Y float NOT NULL,
					Z float NOT NULL
				);

				DECLARE @StructureLocationWeights TABLE(
					StructureID bigint NOT NULL,
					[Weight] float NOT NULL,
					X float NOT NULL,
					Y float NOT NULL,
					Z float NOT NULL
				);
	 
				INSERT INTO @StructureLocations 
				SELECT L.ParentID as StructureID, 
					CASE L.VolumeShape.STDimension()
						WHEN 0 THEN 0
						WHEN 1 THEN L.MosaicShape.STLength()
						WHEN 2 THEN L.MosaicShape.STArea()
						ELSE 0
					END as Area,
					L.VolumeX as X,
					L.VolumeY as Y,
					L.Z as Z 
				FROM Location L
				inner join @StructureIDs SIDs ON SIDs.ID = L.ParentID; 

				INSERT INTO @TotalArea 
				SELECT L.StructureID as StructureID, SUM(L.Area) as TotalArea 
				FROM @StructureLocations L
				GROUP BY L.StructureID;

				INSERT INTO @StructureLocationWeights
				SELECT SL.StructureID, 
					CASE 
						WHEN A.TotalArea > 0 THEN SL.Area / A.TotalArea
						ELSE 0
					END as [Weight],
					SL.X, SL.Y, SL.Z
				FROM @StructureLocations SL
				INNER JOIN @TotalArea A ON A.StructureID = SL.StructureID;

				INSERT INTO @Result
				SELECT SLW.StructureID as ID, 
					geometry::Point(SUM(SLW.X * SLW.[Weight]), SUM(SLW.Y * SLW.[Weight]), 0) as XY,
					SUM(SLW.Z * SLW.[Weight]) as Z 
				FROM @StructureLocationWeights SLW
				GROUP BY SLW.StructureID;

				RETURN;
			END;
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- ufnWeightedStructureCentroidXY: volume-space XY centroid of structure @StructureID''s locations, each location
-- weighted by its share of the structure''s total MosaicShape area (polygons) or length (lines); points weigh 0.
-- Returns NULL when the structure has no locations, and POINT(0 0) when every weight is 0.
-- @StructureID: Structure.ID whose locations (Location.ParentID) are averaged.
-- Callers: Servers/SQL/UtilityScripts/SelectChildStructureCentroids.sql; no service calls it.
CREATE OR ALTER FUNCTION [dbo].[ufnWeightedStructureCentroidXY]
	(
		@StructureID bigint
	)
	RETURNS geometry -- The center of the structure annotations in XY, weighted by either area of each location or the length of the location.
					 --This function cannot return the Z position because it is a scalar valued function
	AS
	BEGIN 
    
    DECLARE @StructureLocations TABLE(
        StructureID bigint NOT NULL,
        Area float NOT NULL,
        X float NOT NULL,
        Y float NOT NULL,
        Z float NOT NULL
    );

    DECLARE @StructureLocationWeights TABLE(
        StructureID bigint NOT NULL,
        [Weight] float NOT NULL,
        X float NOT NULL,
        Y float NOT NULL,
        Z float NOT NULL
    );

    INSERT INTO @StructureLocations 
    SELECT L.ParentID as StructureID, 
        CASE L.VolumeShape.STDimension()
            WHEN 0 THEN 0
            WHEN 1 THEN L.MosaicShape.STLength()
            WHEN 2 THEN L.MosaicShape.STArea()
            ELSE 0
        END as Area,
        L.VolumeX as X,
        L.VolumeY as Y,
        L.Z as Z 
    FROM Location L 
	WHERE L.ParentID = @StructureID
	;

	DECLARE @TotalArea FLOAT
	SELECT @TotalArea = SUM(L.Area) 
					 FROM @StructureLocations L
					 GROUP BY L.StructureID;

    INSERT INTO @StructureLocationWeights
    SELECT SL.StructureID, 
        CASE 
            WHEN @TotalArea > 0 THEN SL.Area / @TotalArea
            ELSE 0
        END as [Weight],
        SL.X, SL.Y, SL.Z
    FROM @StructureLocations SL 

	DECLARE @Result Geometry 
    SELECT @Result = geometry::Point(SUM(SLW.X * SLW.[Weight]), SUM(SLW.Y * SLW.[Weight]), 0)
    FROM @StructureLocationWeights SLW
    GROUP BY SLW.StructureID;
	 
	-- Return the result of the function
	RETURN @Result

	END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (97,
		      N'Weighted structure centroids keep full precision' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetyseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 98)))
	begin
     print N'ufnLineFromPoints keeps full precision'
	 BEGIN TRANSACTION ninetyeight

	 /*The earlier definition wrote each coordinate with STR(x, 10, 8), ten characters in all, so a volume X of
	   120003.3333 became 120003.333 and -120003.3333 became -120003.33. CONVERT(varchar(30), x, 3) writes the 17
	   significant digits that read back as the same float. A line has no constructor that takes numbers, so the
	   text stays; the rest of the body is unchanged.*/
	 EXEC('-- ufnLineFromPoints: the line from point @P1 to point @P2, SRID 0. It is 3D when both points have Z, otherwise 2D.
-- NULL when either point is NULL.
-- Parameters: @P1, @P2, points in the same space.
-- Callers: ufnLineFromLinkedShapes, ufnPerpendicularLineToIntersectionPointOfCircles,
-- ufnCenterToCenterIntersectionPoint; mapped by the EF model (AnnotationContext.ufnLineFromPoints).
CREATE OR ALTER FUNCTION dbo.ufnLineFromPoints(@P1 geometry, @P2 geometry)
RETURNS geometry 
AS 
BEGIN
	DECLARE @ret geometry
	if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
		SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P1.STY, 3) + '' '' +
												   CONVERT(varchar(30), @P1.Z, 3) + '', '' +
												   CONVERT(varchar(30), @P2.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P2.STY, 3) + '' '' +
												   CONVERT(varchar(30), @P2.Z, 3) + '')'',0)
	ELSE
		SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P1.STY, 3) + '', '' +
												   CONVERT(varchar(30), @P2.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P2.STY, 3) + '')'',0)
	RETURN @ret
END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (98,
		      N'ufnLineFromPoints keeps full precision' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetyeight
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 99)))
	begin
     print N'Add ApproximateStructureLocations'
	 BEGIN TRANSACTION ninetynine

	 /*The procedure was defined only in the SSDT project (Servers/AnnotationDatabase/dbo/Stored Procedures), mapped by
	   both EF models and called by the WCF annotation service, so a database built or upgraded by this script lacked it.
	   The body is the SSDT project's except that NULLIF turns the divide by zero, which a structure whose locations all
	   have Radius 0 (points) raised for the whole result, into NULL centres for that structure only. CREATE OR ALTER
	   keeps the step safe on a database that already has it from an SSDT deploy or a hand fix.*/
	 EXEC('-- ApproximateStructureLocations: one row per structure that has locations, ParentID first. X, Y and Z are the
-- VolumeX, VolumeY and Z of its locations averaged with each location weighted by Radius squared; Radius is the mean
-- Radius. X, Y and Z are NULL when every location of the structure has Radius 0 (points only).
-- Parameters: none; reads every row of dbo.Location.
-- Callers: the WCF annotation service (getGraph); mapped by the EF model
-- (AnnotationContextProcedures.ApproximateStructureLocationsAsync).
CREATE OR ALTER PROCEDURE [dbo].[ApproximateStructureLocations]
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SET NOCOUNT ON;

	select ParentID,
		SUM(VolumeX*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as X,
		SUM(VolumeY*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Y,
		SUM(Z*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Z,
		AVG(Radius) as Radius
	from dbo.Location
	group by ParentID
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 IF DATABASE_PRINCIPAL_ID('AnnotationPowerUser') IS NOT NULL
	 begin
		GRANT EXECUTE ON [dbo].[ApproximateStructureLocations] TO [AnnotationPowerUser]
		GRANT VIEW DEFINITION ON [dbo].[ApproximateStructureLocations] TO [AnnotationPowerUser]
	 end

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (99,
		      N'Add ApproximateStructureLocations' ,getDate(),User_ID())
	 COMMIT TRANSACTION ninetynine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 100)))
	begin
     print N'Add SelectChildStructureCenters3D'
	 BEGIN TRANSACTION onehundred

	 /*The procedure was defined only in the SSDT project (Servers/AnnotationDatabase/dbo/Stored Procedures) and mapped
	   by the EF model, so a database built or upgraded by this script lacked it and the EF call failed there. The body
	   is the SSDT project's; its only division already tests the total, as WeightedStructureCenters3D (step 97) does.
	   The SSDT project grants nothing on it, so neither does this step. CREATE OR ALTER keeps the step safe on a
	   database that already has it from an SSDT deploy or a hand fix.*/
	 EXEC('-- SelectChildStructureCenters3D: one row per structure that has a parent structure and locations. X, Y and Z
-- are the VolumeX, VolumeY and Z of its locations averaged with each location weighted by its share of the
-- structure''s total MosaicShape area (polygons) or length (lines); points weigh 0. A structure whose weights are
-- all 0 gets X, Y and Z 0, as WeightedStructureCenters3D does.
-- Parameters: none; reads every location of every structure with a ParentID.
-- Callers: AnnotationContextProcedures.SelectChildStructureCenters3DAsync (EF Core); no service calls it.
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set reaches the client.
CREATE OR ALTER PROCEDURE [dbo].[SelectChildStructureCenters3D]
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
		inner join Structure S ON S.ID = L.ParentID
		where S.ParentID is not NULL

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
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (100,
		      N'Add SelectChildStructureCenters3D' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundred
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 101)))
	begin
     print N'ApproximateStructureLocation gives NULL centres for a structure of points'
	 BEGIN TRANSACTION onehundredone

	 /*Step 4's body divided by SUM(Radius*Radius), which is 0 when every location of the structure has Radius 0
	   (points), so the call raised "Divide by zero error encountered". NULLIF gives NULL X, Y and Z instead, as
	   ApproximateStructureLocations does since step 99. CREATE OR ALTER keeps the grants a database already has.*/
	 EXEC('-- ApproximateStructureLocation: one row for the structure. X, Y and Z are the VolumeX, VolumeY and Z of its
-- locations averaged with each location weighted by Radius squared; Radius is the mean Radius. X, Y and Z are NULL
-- when every location has Radius 0 (points only); every column is NULL when the structure has no locations.
-- Parameters: @StructureID, the structure whose locations are averaged.
-- Callers: the WCF annotation service (ApproximateStructureLocation); mapped by the EF model
-- (AnnotationContextProcedures.ApproximateStructureLocationAsync).
CREATE OR ALTER PROCEDURE [dbo].[ApproximateStructureLocation]
	@StructureID int
AS
BEGIN
	-- SET NOCOUNT ON added to prevent extra result sets from
	-- interfering with SELECT statements.
	SET NOCOUNT ON;

	select SUM(VolumeX*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as X,
		SUM(VolumeY*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Y,
		SUM(Z*Radius*Radius)/NULLIF(SUM(Radius*Radius), 0) as Z,
		AVG(Radius) as Radius
	from dbo.Location
	where ParentID=@StructureID
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (101,
		      N'ApproximateStructureLocation gives NULL centres for a structure of points' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredone
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 102)))
	begin
     print N'ufnLineFromThreePoints and ufnLineFromAngleAndDistance keep full precision'
	 BEGIN TRANSACTION onehundredtwo

	 /*Both functions wrote each coordinate with STR(x, 10, 8), ten characters in all, so a volume X of 120003.3333
	   became 120003.333, as ufnLineFromPoints did before step 98. CONVERT(varchar(30), x, 3) writes the 17 significant
	   digits that read back as the same float. A line has no constructor that takes numbers, so the text stays; the rest
	   of each body is unchanged. CREATE OR ALTER keeps the EXECUTE grant to public.*/
	 EXEC('-- ufnLineFromThreePoints: the line @P1 to @P2 to @P3, SRID 0. It is 3D when @P1 and @P2 have Z (NULL if @P3 then
-- has none), otherwise 2D. NULL when any point is NULL.
-- Parameters: @P1, @P2, @P3, points in the same space.
-- Callers: ufnIntersectingCurveForCircles; mapped by the EF model (AnnotationContext.ufnLineFromThreePoints).
CREATE OR ALTER FUNCTION dbo.ufnLineFromThreePoints(@P1 geometry, @P2 geometry, @P3 geometry)
RETURNS geometry 
AS 
BEGIN
	DECLARE @ret geometry
	if @P1.Z IS NOT NULL AND @P2.Z IS NOT NULL
		SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P1.STY, 3) + '' '' +
												   CONVERT(varchar(30), @P1.Z, 3) + '', '' +
												   CONVERT(varchar(30), @P2.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P2.STY, 3) + '' '' +
												   CONVERT(varchar(30), @P2.Z, 3) + '', '' +
												   CONVERT(varchar(30), @P3.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P3.STY, 3) + '' '' +
												   CONVERT(varchar(30), @P3.Z, 3) + '')'',0)
	ELSE
		SET @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P1.STY, 3) + '', '' +
												   CONVERT(varchar(30), @P2.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P2.STY, 3) + '', '' +
												   CONVERT(varchar(30), @P3.STX, 3) + '' '' +
												   CONVERT(varchar(30), @P3.STY, 3) + '')'',0)
	RETURN @ret
END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- ufnLineFromAngleAndDistance: the line of length @distance centred on @offset at @Angle radians, SRID 0. It runs
-- from @offset - (cos @Angle, sin @Angle) * @distance / 2 to @offset + (cos @Angle, sin @Angle) * @distance / 2, at
-- @offset''s Z when @offset has one, otherwise in 2D. NULL when any argument is NULL.
-- Parameters: @Angle in radians; @distance, the line''s length; @offset, the centre point.
-- Callers: ufnLineFromLinkedShapes, ufnLineThroughCircle, ufnPerpendicularLineToIntersectionPointOfCircles; mapped by
-- the EF model (AnnotationContext.ufnLineFromAngleAndDistance).
CREATE OR ALTER FUNCTION dbo.ufnLineFromAngleAndDistance(@Angle float, @distance float, @offset geometry)
RETURNS geometry
AS 
BEGIN
	DECLARE @ret geometry
	DECLARE @P1X float
	DECLARE @P1Y float
	DECLARE @P2X float
	DECLARE @P2Y float
	DECLARE @Radius float
	DECLARE @Tau float
	set @Radius = @distance / 2.0 

	--Need to create a line centered on 0,0 so we can translate it to the center of S
	set @P1X = (COS(@Angle - PI()) * @Radius) + @offset.STX
	set @P1Y = (SIN(@Angle - PI()) * @Radius) + @offset.STY
	set @P2X = (COS(@Angle) * @Radius) + @offset.STX
	set @P2Y = (SIN(@Angle) * @Radius) + @offset.STY

	if @Offset.Z is NOT NULL
		set @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1X, 3) + '' '' +
												CONVERT(varchar(30), @P1Y, 3) + '' '' +
												CONVERT(varchar(30), @offset.Z, 3) + '', '' +
												CONVERT(varchar(30), @P2X, 3) + '' '' +
												CONVERT(varchar(30), @P2Y, 3) + '' '' +
												CONVERT(varchar(30), @offset.Z, 3) + '')'',0)
	ELSE
		set @ret = geometry::STLineFromText( ''LINESTRING ( '' + CONVERT(varchar(30), @P1X, 3) + '' '' +
												CONVERT(varchar(30), @P1Y, 3) + '', '' +
												CONVERT(varchar(30), @P2X, 3) + '' '' +
												CONVERT(varchar(30), @P2Y, 3) + '')'',0)
	RETURN @ret
END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (102,
		      N'ufnLineFromThreePoints and ufnLineFromAngleAndDistance keep full precision' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredtwo
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 103)))
	begin
     print N'Add SelectStructureCenter3D and SelectStructureCenters3D'
	 BEGIN TRANSACTION onehundredthree

	 /*Both procedures were defined only in the SSDT project (Servers/AnnotationDatabase/dbo/Stored Procedures), so a
	   database built or upgraded by this script lacked them. The bodies are the SSDT project's; their only division
	   already tests the total, as SelectChildStructureCenters3D (step 100) does. SelectStructureCenter3D takes the
	   integer_list type, which step 41 creates. The SSDT project grants nothing on them, so neither does this step.
	   CREATE OR ALTER keeps the step safe on a database that already has them from an SSDT deploy or a hand fix.*/
	 EXEC('-- SelectStructureCenter3D: one row per given structure that has locations. X, Y and Z are the
-- VolumeX, VolumeY and Z of its locations averaged with each location weighted by its share of
-- the structure''s total MosaicShape length (lines) or area (polygons); points weigh 0. A
-- structure whose total is 0 gets X = Y = Z = 0. An ID with no locations gets no row.
-- Parameters: @IDs (integer_list), the structure IDs.
-- Callers: none in the services; Servers/SQL/InDevelopment scripts (INSERT ... EXECUTE).
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set
-- reaches the client.
CREATE OR ALTER PROCEDURE [dbo].[SelectStructureCenter3D](
	@IDs integer_list READONLY
	)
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
		inner join @IDs id_set on id_set.ID = L.ParentID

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
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectStructureCenters3D: SelectStructureCenter3D for every structure that has locations, one
-- row each.
-- Parameters: none; reads every row of dbo.Location.
-- Callers: none in the services.
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set
-- reaches the client.
CREATE OR ALTER PROCEDURE [dbo].[SelectStructureCenters3D]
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
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (103,
		      N'Add SelectStructureCenter3D and SelectStructureCenters3D' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredthree
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 104)))
	begin
     print N'Add udtParentChildLocationPairs and the nearest parent attach candidate procedures'
	 BEGIN TRANSACTION onehundredfour

	 /*The type and the four procedures were defined only in the SSDT project (Servers/AnnotationDatabase), so a
	   database built or upgraded by this script lacked them. The procedures declare a table variable of the type, which
	   must exist before they compile, so it comes first; an earlier hand fix may have created it, hence the guard.
	   The bodies are the SSDT project's except one join: SelectNearestParentAttachCandidatesForLocations picked the
	   child locations with no parent location within one section through a RIGHT JOIN that kept only the pairs found,
	   so its nearest-section fallback never ran; a LEFT JOIN keeps the child locations, as its description says.
	   The SSDT project grants nothing on them, so neither does this step. CREATE OR ALTER keeps the step safe on a
	   database that already has them from an SSDT deploy or a hand fix.*/
	 IF TYPE_ID(N'dbo.udtParentChildLocationPairs') IS NULL
		EXEC('CREATE TYPE [dbo].[udtParentChildLocationPairs] AS TABLE (
    [ChildLocationID]   BIGINT NOT NULL,
    [ChildStructureID]  BIGINT NOT NULL,
    [ParentLocationID]  BIGINT NOT NULL,
    [ParentStructureID] BIGINT NOT NULL,
    PRIMARY KEY CLUSTERED ([ChildLocationID] ASC, [ParentLocationID] ASC),
    INDEX [ChildLocationID_idx] ([ChildLocationID]),
    INDEX [ChildStructureID_idx] ([ChildStructureID]),
    INDEX [ParentLocationID_idx] ([ParentLocationID]),
    INDEX [ParentStructureID_idx] ([ParentStructureID]))')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNearestParentAttachCandidatesForLocations: for each given child location, the locations of the
-- parent structure of its structure on the nearest sections: every parent location within one section in Z, or,
-- when there is none, every parent location at the smallest Z distance. One row per (child location, parent
-- location) pair: ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID. A location whose structure
-- has no parent, or whose parent structure has no locations, gets no row; so does an ID that is not a location.
-- Parameters: @ChildLocIDs (integer_list), the child location IDs.
-- Callers: SelectNearestChildAttachLocationCandidates, SelectNearestParentAttachLocationCandidates; mapped by the EF
-- model (AnnotationContextProcedures), which no service calls.
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set reaches the client.
CREATE OR ALTER PROCEDURE [dbo].[SelectNearestParentAttachCandidatesForLocations]
	@ChildLocIDs integer_list READONLY -- child location IDs we want to find the attachment candidates for
AS
BEGIN 
	SET NOCOUNT ON;

    declare @ParentChildPairs [dbo].[udtParentChildLocationPairs]
	declare @AllowedZRange float
	
	set @AllowedZRange = 1
	 
	--Start by finding shapes on the same Z level +/-  as the origin location
	insert into @ParentChildPairs (ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID)
		select L.ID as ChildLocationID, Child.ID as ChildStructureID, PL.ID as ParentLocationID, Child.ParentID as ParentStructureID
			 --MIN( [dbo].[ufnShapeDistance3D](L.VolumeShape, L.Z, PL.VolumeShape, PL.Z) ) as Distance
		 
		from @ChildLocIDs Missing
		inner join Location L      on L.ID        = Missing.ID
		inner join Structure Child on Child.ID    = L.ParentID 
		inner join Location PL     on PL.ParentID = Child.ParentID
		where Child.ParentID is not NULL
			  AND ABS(L.Z - PL.Z) <= @AllowedZRange

	--select * from #ChildLocParentLocPairingCandidates

	declare @MissingLocIDs integer_list
	INSERT INTO @MissingLocIDs select distinct ChLoc.ID 
			from @ChildLocIDs ChLoc
			left join @ParentChildPairs Ca on Ca.ChildLocationID = ChLoc.ID
			--inner join Structure S	on S.ID = L.ParentID
			where Ca.ChildLocationID IS NULL --AND
			      --S.ParentID is not NULL AND 
				  --L.ID NOT IN (Select ChildLocationID from @ParentChildPairs) AND
				  --EXISTS (SELECT ID from Location PL where PL.ParentID = S.ID) --Ensure parent structure has at least one location

    --select ID from @MissingLocIDs
	--select COUNT(ID) as NumRemaining from @MissingLocIDs 

	DECLARE @NearestLocationZ TABLE
	(
		ID bigint , --Location ID,
		ZDelta bigint  --Distance in Z

		PRIMARY KEY(
		ID
		)
	)
	
	insert into @NearestLocationZ
		select Missing.ID as ID, MIN(ABS(L.Z - PL.Z)) as ZDelta 
		from @MissingLocIDs Missing
		  inner join Location L ON Missing.ID = L.ID
		  inner join Structure Child on Child.ID = L.ParentID 
		  inner join Location PL on PL.ParentID = Child.ParentID
		group by Missing.ID
  
	insert into @ParentChildPairs (ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID)
		SELECT L.ID as ChildLocationID, Child.ID as ChildStructureID, PL.ID as ParentLocationID, Child.ParentID as ParentStructureID
			--MIN( [dbo].[ufnShapeDistance3D](L.VolumeShape, L.Z, PL.VolumeShape, PL.Z) ) as Distance
			from @MissingLocIDs Missing
			inner join Location L on L.ID = Missing.ID
			inner join Structure Child on Child.ID = L.ParentID 
			inner join Location PL on PL.ParentID = Child.ParentID
			inner join @NearestLocationZ NearestL on NearestL.ID = Missing.ID
			where	Child.ParentID is not NULL 
					AND ABS(L.Z - PL.Z) <= NearestL.ZDelta
		 
	select * from @ParentChildPairs
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNearestChildAttachLocationCandidates: SelectNearestParentAttachCandidatesForLocations for every
-- location of the child structures of the given structures, skipping a given structure that has no locations.
-- Parameters: @ParentStructureIDs (integer_list), the parent structure IDs.
-- Callers: none in the services; mapped by the EF model (AnnotationContextProcedures).
CREATE OR ALTER PROCEDURE [dbo].[SelectNearestChildAttachLocationCandidates]
	@ParentStructureIDs integer_list READONLY -- Parent StructureIDs who we want to find children of
AS
BEGIN 
	SET NOCOUNT ON;

    declare @ParentChildPairs [dbo].[udtParentChildLocationPairs]
	declare @AllowedZRange float
	Declare @MissingLocIDs integer_list
	set @AllowedZRange = 1

	INSERT INTO @MissingLocIDs select L.ID 
		from @ParentStructureIDs Parent
		inner join Structure Child on Child.ParentID = Parent.ID
		inner join Location L      on L.ParentID = Child.ID
		where EXISTS (SELECT ID from Location PL where PL.ParentID = Parent.ID) --Ensure parent structure has at least one location
		 
	EXEC SelectNearestParentAttachCandidatesForLocations @MissingLocIDs
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectNearestParentAttachLocationCandidates: SelectNearestParentAttachCandidatesForLocations for every
-- location of the given structures, skipping a structure with no parent or whose parent has no locations.
-- Parameters: @ChildStructureIDs (integer_list), the child structure IDs.
-- Callers: none in the services; mapped by the EF model (AnnotationContextProcedures).
CREATE OR ALTER PROCEDURE [dbo].[SelectNearestParentAttachLocationCandidates]
	@ChildStructureIDs integer_list READONLY -- Parent StructureIDs who we want to find children of
AS
BEGIN 
	SET NOCOUNT ON;

    declare @ParentChildPairs [dbo].[udtParentChildLocationPairs]
	declare @AllowedZRange float
	declare @MissingLocIDs integer_list
	set @AllowedZRange = 1

	INSERT INTO @MissingLocIDs select L.ID 
		from @ChildStructureIDs ChildID
		inner join Structure Child  on Child.ID = ChildID.ID
		inner join Structure Parent on Child.ParentID = Parent.ID
		inner join Location L      on L.ParentID = Child.ID
		where EXISTS (SELECT ID from Location PL where PL.ParentID = Parent.ID) --Ensure parent structure has at least one location
		 
	EXEC SelectNearestParentAttachCandidatesForLocations @MissingLocIDs
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SelectAllNearestParentChildAttachLocationCandidates: SelectNearestParentAttachCandidatesForLocations for
-- every location in the database whose structure has a parent, in one result set.
-- Parameters: none; reads every row of dbo.Location.
-- Callers: none in the services; Servers/SQL/InDevelopment/GraphDatabasePopulateStructureAttachTable.sql.
-- SET NOCOUNT ON: the table-variable inserts send no row-count messages; only the result set reaches the client.
CREATE OR ALTER PROCEDURE [dbo].[SelectAllNearestParentChildAttachLocationCandidates]
AS
BEGIN
	SET NOCOUNT ON;

	declare @ParentChildPairs udtParentChildLocationPairs
	declare @AllowedZRange float
	set @AllowedZRange = 1 --Include locations that are this distance away from parent annotations on the same section

	--Start by finding shapes on the same Z level +/-  as the origin location
	insert into @ParentChildPairs (ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID)
		select L.ID as ChildLocationID, Child.ID as ChildStructureID, PL.ID as ParentLocationID, Child.ParentID as ParentStructureID
			 --MIN( [dbo].[ufnShapeDistance3D](L.VolumeShape, L.Z, PL.VolumeShape, PL.Z) ) as Distance
		 
		from Location L
		inner join Structure Child on Child.ID = L.ParentID 
		inner join Location PL on PL.ParentID = Child.ParentID
		where Child.ParentID is not NULL
			  AND ABS(L.Z - PL.Z) <= @AllowedZRange  

	--select * from #ChildLocParentLocPairingCandidates

	Declare @MissingLocIDs integer_list
	INSERT INTO @MissingLocIDs select L.ID 
			from Location L
			inner join Structure S on S.ID = L.ParentID
			where S.ParentID is not NULL AND 
				  L.ID NOT IN (Select ChildLocationID from @ParentChildPairs) AND
				  EXISTS (SELECT ID from Location PL where PL.ParentID = S.ID) --Ensure parent structure has at least one location

    --select ID from @MissingLocIDs
	--select COUNT(ID) as NumRemaining from @MissingLocIDs 

	DECLARE @NearestLocationZ TABLE
	(
		ID bigint , --Location ID,
		ZDelta bigint  --Distance in Z

		PRIMARY KEY(
		ID
		)
	)

	insert into @NearestLocationZ
		select Missing.ID as ID, MIN(ABS(L.Z - PL.Z)) as ZDelta 
		from @MissingLocIDs Missing
		  inner join Location L ON Missing.ID = L.ID
		  inner join Structure Child on Child.ID = L.ParentID 
		  inner join Location PL on PL.ParentID = Child.ParentID
		group by Missing.ID
  
	insert into @ParentChildPairs (ChildLocationID, ChildStructureID, ParentLocationID, ParentStructureID)
		SELECT L.ID as ChildLocationID, Child.ID as ChildStructureID, PL.ID as ParentLocationID, Child.ParentID as ParentStructureID
			--MIN( [dbo].[ufnShapeDistance3D](L.VolumeShape, L.Z, PL.VolumeShape, PL.Z) ) as Distance
			from @MissingLocIDs Missing
			inner join Location L on L.ID = Missing.ID
			inner join Structure Child on Child.ID = L.ParentID 
			inner join Location PL on PL.ParentID = Child.ParentID
			inner join @NearestLocationZ NearestL on NearestL.ID = Missing.ID
			where	Child.ParentID is not NULL 
					AND ABS(L.Z - PL.Z) <= NearestL.ZDelta
		 
	select * from @ParentChildPairs
END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (104,
		      N'Add udtParentChildLocationPairs and the nearest parent attach candidate procedures' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredfour
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 105)))
	begin
     print N'Fix ufnStructureVolume units to nm^3 and recompute StructureSpatialCache.Volume'
	 BEGIN TRANSACTION onehundredfive

	 /*ufnStructureVolume (DBVersion 56) multiplied the summed MosaicShape areas, which are in pixels^2, by
	   XYScale() * ZScale() once, so StructureSpatialCache.Volume was XYScale() (2.176 on RC1) times too small to be
	   nm^3. Pixels^2 to nm^2 takes XYScale() twice; the section thickness ZScale() then gives nm^3. The space stays
	   MosaicShape, the same as ufnStructureArea. ufnStructureArea needs no change: STLength is in pixels, so
	   XYScale() * ZScale() gives nm^2.
	   The cache has no lazy rebuild: the UpdateStructureSpatialCache trigger refills a row only when one of the
	   structure's locations changes. So the step recomputes Volume for every cache row with the fixed function, the
	   same call the trigger makes; the other cache columns are untouched. A row with no locations left (the trigger
	   leaves none, but a hand edit could) gets the column default 0 instead of NULL.*/
	 EXEC('ALTER FUNCTION [dbo].[ufnStructureVolume]
	(
		@StructureID bigint
	)
	RETURNS float
	AS
	BEGIN
		-- Volume of the structure in nm^3: the summed areas of its location shapes in mosaic space (pixels^2), times
		-- the pixel area in nm^2 (XYScale squared), times the section thickness in nm (ZScale).
		-- NULL when the structure has no locations.
		declare @Volume float
		declare @VolumeScalar float
		set @VolumeScalar = dbo.XYScale() * dbo.XYScale() * dbo.ZScale()

		select top 1 @Volume = sum(MosaicShape.STArea()) * @VolumeScalar from Location
		where ParentID = @StructureID
		group by ParentID

		RETURN @Volume
	END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('UPDATE StructureSpatialCache SET Volume = ISNULL([dbo].ufnStructureVolume(ID), 0)')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (105,
		      N'Fix ufnStructureVolume units to nm^3 and recompute StructureSpatialCache.Volume' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredfive
	end
	if(not(exists(select (1) from DBVersion where DBVersionID = 106)))
	begin
     print N'DeepDeleteStructure deletes every structure below the deleted one, not only its children'
	 BEGIN TRANSACTION onehundredsix

	 /*DeepDeleteStructure (DBVersion 74) collected the structure and its direct children only, so deleting a
	   structure whose child had a child of its own failed on FK_Structure_Structure and deleted nothing. RC1 and
	   RC2 hold such chains. The procedure now collects every structure below the deleted one, one level per pass,
	   skipping IDs it already holds so a ParentID cycle ends, and deletes them in one statement.*/
	 EXEC('ALTER PROCEDURE [dbo].[DeepDeleteStructure]
		@DeleteID bigint
		AS
		BEGIN
		-- SET NOCOUNT ON added to prevent extra result sets from
		-- interfering with SELECT statements.
		SET NOCOUNT ON;

		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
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

		if OBJECT_ID(''tempdb..#StructuresToDelete'') is not null
		BEGIN
			DROP Table #StructuresToDelete
		END
	END
	 ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (106,
		      N'DeepDeleteStructure deletes every structure below the deleted one, not only its children' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredsix
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 107)))
	begin
     print N'SplitStructure: the new structure does not copy the status tags Done and In Progress'
	 BEGIN TRANSACTION onehundredseven

	 /*SplitStructure (DBVersion 67) copies the kept structure's label, notes and tags to the new structure. A status
	   tag (Done, In Progress) describes the tracing of the original cell, not of the piece split off, so the new
	   structure drops those Attribs; every other tag, the label and the notes are still copied. Names compare
	   without case. Tags stored as plain text instead of <Structure><Attrib .../></Structure> are copied unchanged.
	   The body is DBVersion 67's with only the Tags.modify after SCOPE_IDENTITY added.*/
	 EXEC('ALTER PROCEDURE [dbo].[SplitStructure]
			-- Add the parameters for the stored procedure here
			@LocationIDOfSplitStructure bigint,
			@SplitStructureID bigint OUTPUT
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#ChildStructureLocations'') IS NOT NULL DROP TABLE #ChildStructureLocations
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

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
				THROW 50000, N''The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again'', 1;

			--We have built the list of annotations to be used for the old and new structure.  Create a new structure for the split and capture the ID
			INSERT INTO Structure (TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified)
				SELECT TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified from Structure S where
					S.ID = @KeepStructureID
			set @SplitStructureID = SCOPE_IDENTITY()

			--Status tags describe the original cell''s tracing, not the piece split off.
			update Structure set Tags.modify(''delete /Structure/Attrib[lower-case(string(@Name)) = "done" or lower-case(string(@Name)) = "in progress"]'')
				where ID = @SplitStructureID AND Tags is not NULL

			select VolumeShape, Z, KL.ID, @KeepStructureID as ParentID into  #StructureLocations
			FROM Location L
			JOIN #LocationsInKeepSubGraph KL ON KL.ID = L.ID
			UNION ALL
			select VolumeShape, Z, SL.ID, @SplitStructureID as ParentID FROM Location L
			JOIN #LocationsInSplitSubGraph SL ON SL.ID = L.ID

			select ParentID as StructureID, geometry::ConvexHullAggregate(VolumeShape) as Shape, AVG(Z) as Z
				into #ChildStructureLocations from Location
				where ParentID in (select ID from Structure where ParentID = @KeepStructureID)
				group by ParentID

			--Find the nearest location in either the keep or split structure
			select CSL.StructureID as StructureID, SL.ParentID as NewParentID, MIN(SL.VolumeShape.STDistance(CSL.Shape)) as Distance
				INTO #DistanceToEachStructure from #ChildStructureLocations CSL
				join #StructureLocations SL ON SL.Z = CSL.Z
				Group By CSL.StructureID, SL.ParentID
				order by CSL.StructureID

			select SL.StructureID as StructureID, MIN(SL.Distance) as Distance
			INTO #DistanceToNearestStructure from #DistanceToEachStructure SL
			group by SL.StructureID

			select SD.StructureID as StructureID, SD.NewParentID as NewParentID, SD.Distance as Distance
			into #ParentIDForChildStructure from #DistanceToEachStructure SD
			join #DistanceToNearestStructure SN ON SN.StructureID = SD.StructureID AND SN.Distance = SD.Distance

			update Location set ParentID = @SplitStructureID
			FROM Location L
				INNER JOIN #LocationsInSplitSubGraph LS ON LS.ID = L.ID

			update Structure set ParentID = PCS.NewParentID
			FROM Structure S
				JOIN #ParentIDForChildStructure PCS ON S.ID = PCS.StructureID

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#ChildStructureLocations'') IS NOT NULL DROP TABLE #ChildStructureLocations
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			RETURN 0
		END   ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (107,
		      N'SplitStructure: the new structure does not copy the status tags Done and In Progress' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredseven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 108)))
	begin
     print N'SplitStructure: each child structure goes to the part with the nearest location in 3D'
	 BEGIN TRANSACTION onehundredeight

	 /*Until now a child structure (synapse, gap junction, ...) went to the part with the nearest location on one section
	   only: the child's average section, truncated to a whole number. A child with no part location on that section
	   stayed with the kept structure whatever the distance. James Anderson, 2026-12-07 (q000968): "nearest-location".
	   Now the distance between a child location and a part location is
	     SQRT(STDistance(VolumeShapes)^2 + (section difference * ZScale() / XYScale())^2)
	   in volume pixels, the section difference converted with the volume's own scale (RC1: 70 / 2.176, about 32 pixels
	   per section). The child goes to the part holding the location nearest any of its own locations; a tie goes to
	   the kept structure. A child with no location that has a VolumeShape stays with the kept structure.
	   To avoid measuring every child location against every part location, each child location first takes a bound:
	   its nearest distance to the part locations on the nearest section that has any. Part locations further away in Z
	   than that bound cannot be nearer, so only sections within it are measured.
	   The body is DBVersion 107's with the child assignment replaced.*/
	 EXEC('ALTER PROCEDURE [dbo].[SplitStructure]
			-- Add the parameters for the stored procedure here
			@LocationIDOfSplitStructure bigint,
			@SplitStructureID bigint OUTPUT
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#ChildLocations'') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID(''tempdb..#NearestSection'') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID(''tempdb..#DistanceBound'') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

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
				THROW 50000, N''The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again'', 1;

			--We have built the list of annotations to be used for the old and new structure.  Create a new structure for the split and capture the ID
			INSERT INTO Structure (TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified)
				SELECT TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified from Structure S where
					S.ID = @KeepStructureID
			set @SplitStructureID = SCOPE_IDENTITY()

			--Status tags describe the original cell''s tracing, not the piece split off.
			update Structure set Tags.modify(''delete /Structure/Attrib[lower-case(string(@Name)) = "done" or lower-case(string(@Name)) = "in progress"]'')
				where ID = @SplitStructureID AND Tags is not NULL

			--Volume pixels per section, so section differences and XY distances can be combined.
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

			--An upper bound on each child location''s nearest distance: the nearest part location on that section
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

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#ChildLocations'') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID(''tempdb..#NearestSection'') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID(''tempdb..#DistanceBound'') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			RETURN 0
		END   ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (108,
		      N'SplitStructure: each child structure goes to the part with the nearest location in 3D' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredeight
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 109)))
	begin
     print N'SplitStructureAtLocationLink refuses a split whose keep and split locations are still joined by other links'
	 BEGIN TRANSACTION onehundrednine

	 /*After the link between the keep and split locations is deleted, SplitStructure moves every location still
	   linked to the split location. When another chain of links joins the two (a loop through other sections), that
	   includes the keep location, and the whole cell took the new ID with no error (RC2 74315, 2026-12-07: 8,373 of its
	   8,723 locations; the "keep side is empty" check did not fire because unlinked fragments stayed behind).
	   Now the split is refused with error 50000 and rolled back, the deleted link included. Errors from SplitStructure
	   also roll back the link deletion now, instead of leaving the transaction open.
	   The body is step 95's with the check and the TRY/CATCH added.*/
	 EXEC('ALTER PROCEDURE SplitStructureAtLocationLink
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
					THROW 50000, N''The Split and Keep Location IDs must be linked'', 1;

				BEGIN TRY
					BEGIN TRANSACTION split

						Delete LocationLink where (A = @LocationIDOfKeepStructure AND B = @LocationIDOfSplitStructure) OR 
													   (B = @LocationIDOfKeepStructure AND A = @LocationIDOfSplitStructure)
						Exec SplitStructure @LocationIDOfSplitStructure, @SplitStructureID OUTPUT

						--Another chain of links can still join the two locations (a loop through other sections). SplitStructure
						--then moves the keep location as well, and the whole cell would take the new ID.
						IF ((select ParentID from Location where ID = @LocationIDOfKeepStructure) = @SplitStructureID)
							THROW 50000, N''The keep and split locations are still joined by another chain of location links. Remove a link in that chain as well, then split again'', 1;

					COMMIT TRANSACTION split
				END TRY
				BEGIN CATCH
					--Undo the deleted link and any partial split, then report the error to the caller.
					IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
					set @SplitStructureID = 0;
					THROW;
				END CATCH

			END ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (109,
		      N'SplitStructureAtLocationLink refuses a split whose keep and split locations are still joined by other links' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundrednine
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 110)))
	begin
     print N'SplitStructure: the new structure''s Notes record the split'
	 BEGIN TRANSACTION onehundredten

	 /*James Anderson, 2026-12-07 (q001110): a split appends a line to the new structure's Notes, in the style of the
	   merge lines (*****BEGIN MERGE FROM <id>*****):
	     *****SPLIT FROM <kept structure ID> at <yyyy-mm-dd hh:mi:ss> UTC by SQL login <login>*****
	   SplitStructureAtLocationLink calls SplitStructure, so every split path writes it once, and a split it refuses
	   (DBVersion 109) rolls it back with the rest. Neither procedure gets the caller's user name, so the line names
	   the SQL login (SUSER_SNAME()). The line is set in the INSERT, so Created, LastModified and Username are still
	   copied from the kept structure. The kept structure's Notes do not change.
	   The body is DBVersion 108's with the Notes column of the INSERT replaced.*/
	 EXEC('ALTER PROCEDURE [dbo].[SplitStructure]
			-- Add the parameters for the stored procedure here
			@LocationIDOfSplitStructure bigint,
			@SplitStructureID bigint OUTPUT
		AS
		BEGIN
			-- SET NOCOUNT ON added to prevent extra result sets from
			-- interfering with SELECT statements.
			SET NOCOUNT ON;

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#ChildLocations'') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID(''tempdb..#NearestSection'') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID(''tempdb..#DistanceBound'') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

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
				THROW 50000, N''The split structure is connected to the entire keep cell.  Break a location link to create two subgraphs and try again'', 1;

			--We have built the list of annotations to be used for the old and new structure.  Create a new structure for the split and capture the ID
			--The new structure''s Notes record the split, after any notes copied from the kept structure. SplitStructure
			--gets no user name from its callers, so the line names the SQL login that ran it.
			DECLARE @SplitLine nvarchar(400) = ''*****SPLIT FROM '' + CONVERT(nvarchar(80), @KeepStructureID)
				+ '' at '' + CONVERT(nvarchar(19), getutcdate(), 120) + '' UTC by SQL login '' + ISNULL(SUSER_SNAME(), N''unknown'') + ''*****''

			INSERT INTO Structure (TypeID, Notes, Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified)
				SELECT TypeID,
					CASE WHEN Notes IS NULL OR Notes = N'''' THEN @SplitLine ELSE Notes + CHAR(13) + CHAR(10) + @SplitLine END,
					Verified, Tags, Confidence, ParentID, Created, Label, Username, LastModified from Structure S where
					S.ID = @KeepStructureID
			set @SplitStructureID = SCOPE_IDENTITY()

			--Status tags describe the original cell''s tracing, not the piece split off.
			update Structure set Tags.modify(''delete /Structure/Attrib[lower-case(string(@Name)) = "done" or lower-case(string(@Name)) = "in progress"]'')
				where ID = @SplitStructureID AND Tags is not NULL

			--Volume pixels per section, so section differences and XY distances can be combined.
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

			--An upper bound on each child location''s nearest distance: the nearest part location on that section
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

			IF OBJECT_ID(''tempdb..#LocationLinkPool'') IS NOT NULL DROP TABLE #LocationLinkPool
			IF OBJECT_ID(''tempdb..#LocationsInKeepSubGraph'') IS NOT NULL DROP TABLE #LocationsInKeepSubGraph
			IF OBJECT_ID(''tempdb..#LocationsInSplitSubGraph'') IS NOT NULL DROP TABLE #LocationsInSplitSubGraph
			IF OBJECT_ID(''tempdb..#StructureLocations'') IS NOT NULL DROP TABLE #StructureLocations
			IF OBJECT_ID(''tempdb..#ChildLocations'') IS NOT NULL DROP TABLE #ChildLocations
			IF OBJECT_ID(''tempdb..#NearestSection'') IS NOT NULL DROP TABLE #NearestSection
			IF OBJECT_ID(''tempdb..#DistanceBound'') IS NOT NULL DROP TABLE #DistanceBound
			IF OBJECT_ID(''tempdb..#DistanceToEachStructure'') IS NOT NULL DROP TABLE #DistanceToEachStructure
			IF OBJECT_ID(''tempdb..#DistanceToNearestStructure'') IS NOT NULL DROP TABLE #DistanceToNearestStructure
			IF OBJECT_ID(''tempdb..#ParentIDForChildStructure'') IS NOT NULL DROP TABLE #ParentIDForChildStructure

			RETURN 0
		END   ')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (110,
		      N'SplitStructure: the new structure''s Notes record the split' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredten
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 111)))
	begin
     print N'StructureType Name, MarkupType and Code are nvarchar, without padding'
	 BEGIN TRANSACTION onehundredeleven

		--nchar pads every value with spaces to the full width, and every reader (OData, Export, gRPC, the WCF client)
		--got the padding. The lengths stay the same. Converting keeps the spaces, so the update trims them; the
		--LastModified trigger then marks each type changed, so clients that sync types fetch the trimmed names.
		--A column with a default cannot change type, so the defaults are saved, dropped, and put back afterwards with
		--their own names and definitions (the script gives Code and MarkupType one; a hand fix may have named them
		--differently).
		CREATE TABLE #StructureTypeDefaults111 (ColumnName sysname NOT NULL, DefaultName sysname NOT NULL, Definition nvarchar(max) NOT NULL)
		INSERT INTO #StructureTypeDefaults111 (ColumnName, DefaultName, Definition)
			SELECT c.name, dc.name, dc.definition
			FROM sys.default_constraints dc
			JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
			WHERE dc.parent_object_id = OBJECT_ID(N'dbo.StructureType') AND c.name IN (N'Name', N'MarkupType', N'Code')

		EXEC('DECLARE @Sql nvarchar(max) = N''''
			SELECT @Sql = @Sql + N''ALTER TABLE [dbo].[StructureType] DROP CONSTRAINT '' + QUOTENAME(DefaultName) + N'';''
				FROM #StructureTypeDefaults111
			EXEC sp_executesql @Sql')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		EXEC('ALTER TABLE [dbo].[StructureType] ALTER COLUMN [Name] nvarchar(128) NOT NULL')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		EXEC('ALTER TABLE [dbo].[StructureType] ALTER COLUMN [MarkupType] nvarchar(16) NOT NULL')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		EXEC('ALTER TABLE [dbo].[StructureType] ALTER COLUMN [Code] nvarchar(16) NOT NULL')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		EXEC('DECLARE @Sql nvarchar(max) = N''''
			SELECT @Sql = @Sql + N''ALTER TABLE [dbo].[StructureType] ADD CONSTRAINT '' + QUOTENAME(DefaultName)
				+ N'' DEFAULT '' + Definition + N'' FOR '' + QUOTENAME(ColumnName) + N'';''
				FROM #StructureTypeDefaults111
			EXEC sp_executesql @Sql')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		DROP TABLE #StructureTypeDefaults111

		--DATALENGTH counts trailing spaces where = does not, so only padded rows are updated.
		EXEC('UPDATE [dbo].[StructureType] SET Name = RTRIM(Name), MarkupType = RTRIM(MarkupType), Code = RTRIM(Code)
			WHERE DATALENGTH(Name) <> DATALENGTH(RTRIM(Name))
			   OR DATALENGTH(MarkupType) <> DATALENGTH(RTRIM(MarkupType))
			   OR DATALENGTH(Code) <> DATALENGTH(RTRIM(Code))')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	INSERT INTO DBVersion values (111,
		      N'StructureType Name, MarkupType and Code are nvarchar, without padding' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredeleven
	end

	if(not(exists(select (1) from DBVersion where DBVersionID = 112)))
	begin
     print N'StructureType, PermittedStructureLink and StructureTemplates are copies of the shared VikingShared catalog'

	 /*James, 2026-12-15 (review q002045, q002048): one structure type ID means one type in every annotation database,
	   and the permitted structure links and structure templates are shared too. The VikingShared catalog
	   (Servers/SQL/SharedCatalog/CreateUpdateSharedCatalog.sql, run first) allocates the IDs; this step makes the local
	   tables copies of it:
	   - The table is rebuilt without IDENTITY, with the new column Obsolete (types are never deleted, review
	     q002050). Its foreign keys, defaults and permissions are saved and put back under their own names.
	   - In a member database (listed in VikingShared.dbo.MemberDatabase; review q002049 makes every database one) the
	     rows of all three tables become the catalog's rows. A local type whose ID the catalog lacks stops the step,
	     and so does a type whose ID names a different type in the catalog while something here uses it. Such a type
	     that nothing uses is replaced (review q002047). No ID that a structure uses changes meaning. Templates keep
	     their IDENTITY column: nothing writes them but this step, which copies the catalog's IDs.
	   - A database that is not a member keeps its rows; the catalog refuses its writes.
	   - The triggers StructureType_SharedOnly, PermittedStructureLink_SharedOnly and StructureTemplates_SharedOnly
	     refuse any write that does not come from the catalog's procedures, and StructureType_LastModified is not
	     recreated (the catalog sets LastModified).
	   - Writes go through dbo.SharedStructureType_Create, _Update and _SetObsolete and
	     dbo.SharedPermittedStructureLink_Insert, _Update and _Delete, which call the catalog through synonyms
	     (dbo.SharedCatalog_*), so a renamed catalog is one synonym change.
	   Without the catalog on this server the step waits, recording nothing, and runs when the script runs again.*/
	 IF DB_ID(N'VikingShared') IS NULL
		print N'DBVersion 112 waits: the VikingShared catalog does not exist on this server. Run Servers/SQL/SharedCatalog/CreateUpdateSharedCatalog.sql, then this script again.'
	 ELSE
	 BEGIN
	 BEGIN TRANSACTION onehundredtwelve

	 DECLARE @Member112 int = 0
	 EXEC sp_executesql N'SELECT @m = COUNT(*) FROM [VikingShared].dbo.MemberDatabase WHERE Name = DB_NAME()',
		N'@m int OUTPUT', @m = @Member112 OUTPUT

	 CREATE TABLE #Catalog112 (ID bigint NOT NULL PRIMARY KEY, ParentID bigint NULL,
		Name nvarchar(128) COLLATE DATABASE_DEFAULT NOT NULL, Notes nvarchar(max) NULL,
		MarkupType nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL, Tags xml NULL, StructureTags xml NULL, Abstract bit NOT NULL,
		Color int NOT NULL, Code nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL, HotKey char(1) COLLATE DATABASE_DEFAULT NOT NULL,
		Username nvarchar(254) COLLATE DATABASE_DEFAULT NOT NULL, LastModified datetime NOT NULL, Created datetime NOT NULL,
		Obsolete bit NOT NULL)
	 IF @Member112 = 1
		INSERT INTO #Catalog112 EXEC(N'SELECT ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color,
			Code, HotKey, Username, LastModified, Created, Obsolete FROM [VikingShared].dbo.StructureType')

	 DECLARE @Stop112 nvarchar(2000) = NULL
	 IF @Member112 = 1
	 BEGIN
		SELECT @Stop112 = ISNULL(@Stop112 + N', ', N'') + CAST(t.ID AS nvarchar(20)) + N' ' + RTRIM(t.Name)
			FROM dbo.StructureType t WHERE NOT EXISTS (SELECT 1 FROM #Catalog112 c WHERE c.ID = t.ID)
		IF @Stop112 IS NOT NULL
		 begin
		   RAISERROR(N'DBVersion 112 stopped: these structure types exist only in this database, not in VikingShared: %s. Add them to the catalog (or remove them here) and run the script again.', 16, 1, @Stop112)
		   ROLLBACK TRANSACTION
		   RETURN
		 end

		SELECT @Stop112 = ISNULL(@Stop112 + N', ', N'') + CAST(t.ID AS nvarchar(20)) + N' ' + RTRIM(t.Name) + N' (catalog: ' + c.Name + N')'
			FROM dbo.StructureType t JOIN #Catalog112 c ON c.ID = t.ID
			WHERE RTRIM(t.Name) <> c.Name
			  AND (EXISTS (SELECT 1 FROM dbo.Structure s WHERE s.TypeID = t.ID)
				OR EXISTS (SELECT 1 FROM dbo.StructureTemplates st WHERE st.StructureTypeID = t.ID)
				OR EXISTS (SELECT 1 FROM dbo.PermittedStructureLink p WHERE p.SourceTypeID = t.ID OR p.TargetTypeID = t.ID)
				OR EXISTS (SELECT 1 FROM dbo.StructureType child WHERE child.ParentID = t.ID))
		IF @Stop112 IS NOT NULL
		 begin
		   RAISERROR(N'DBVersion 112 stopped: these structure types are in use here, but their IDs name other types in VikingShared: %s.', 16, 1, @Stop112)
		   ROLLBACK TRANSACTION
		   RETURN
		 end
	 END

	 --What the rebuild must put back: foreign keys into StructureType, its defaults, and its object permissions.
	 SELECT fk.name AS FkName, OBJECT_SCHEMA_NAME(fk.parent_object_id) AS SchemaName, OBJECT_NAME(fk.parent_object_id) AS TableName,
			pc.name AS ColumnName, REPLACE(fk.delete_referential_action_desc, N'_', N' ') AS OnDelete,
			REPLACE(fk.update_referential_action_desc, N'_', N' ') AS OnUpdate
		INTO #Fk112
		FROM sys.foreign_keys fk
		JOIN sys.foreign_key_columns fkc ON fkc.constraint_object_id = fk.object_id
		JOIN sys.columns pc ON pc.object_id = fkc.parent_object_id AND pc.column_id = fkc.parent_column_id
		WHERE fk.referenced_object_id = OBJECT_ID(N'dbo.StructureType')
	 SELECT c.name AS ColumnName, dc.name AS DefaultName, dc.definition AS Definition
		INTO #Default112
		FROM sys.default_constraints dc
		JOIN sys.columns c ON c.object_id = dc.parent_object_id AND c.column_id = dc.parent_column_id
		WHERE dc.parent_object_id = OBJECT_ID(N'dbo.StructureType')
	 SELECT p.state_desc AS StateDesc, p.permission_name AS PermissionName, USER_NAME(p.grantee_principal_id) AS Grantee
		INTO #Permission112
		FROM sys.database_permissions p
		WHERE p.class = 1 AND p.major_id = OBJECT_ID(N'dbo.StructureType') AND p.minor_id = 0

	 --Off for the rebuild: the foreign keys into StructureType, its LastModified trigger (not recreated: the catalog
	 --sets LastModified), its ParentID index and its defaults. The old table is renamed aside so the new one can take
	 --the name, the primary key name and the default names, then dropped once its rows are copied.
	 DECLARE @Sql112 nvarchar(max) = N''
	 SELECT @Sql112 = @Sql112 + N'ALTER TABLE ' + QUOTENAME(SchemaName) + N'.' + QUOTENAME(TableName) + N' DROP CONSTRAINT ' + QUOTENAME(FkName) + N';'
		FROM #Fk112
	 SELECT @Sql112 = @Sql112 + N'ALTER TABLE [dbo].[StructureType] DROP CONSTRAINT ' + QUOTENAME(DefaultName) + N';'
		FROM #Default112
	 EXEC sp_executesql @Sql112

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 IF EXISTS(select * from sys.triggers where name = 'StructureType_LastModified')
		EXEC('DROP TRIGGER [dbo].[StructureType_LastModified]')
	 IF EXISTS(select * from sys.indexes where name = 'ParentID' AND object_id = OBJECT_ID(N'dbo.StructureType'))
		EXEC('DROP INDEX [ParentID] ON [dbo].[StructureType]')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 DECLARE @OldKey112 sysname = (SELECT name FROM sys.key_constraints WHERE parent_object_id = OBJECT_ID(N'dbo.StructureType') AND type = 'PK')
	 SET @OldKey112 = N'dbo.' + QUOTENAME(@OldKey112)
	 EXEC sp_rename @OldKey112, N'PK_StructureType_Old112', N'OBJECT'
	 EXEC sp_rename N'dbo.StructureType', N'StructureType_Old112', N'OBJECT'

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('CREATE TABLE [dbo].[StructureType](
		[ID] [bigint] NOT NULL CONSTRAINT [PK_StructureType] PRIMARY KEY CLUSTERED,
		[ParentID] [bigint] NULL,
		[Name] [nvarchar](128) NOT NULL,
		[Notes] [nvarchar](max) NULL,
		[MarkupType] [nvarchar](16) NOT NULL,
		[Tags] [xml] NULL,
		[StructureTags] [xml] NULL,
		[Abstract] [bit] NOT NULL,
		[Color] [int] NOT NULL,
		[Version] [timestamp] NOT NULL,
		[Code] [nvarchar](16) NOT NULL,
		[HotKey] [char](1) NOT NULL,
		[Username] [nvarchar](254) NOT NULL,
		[LastModified] [datetime] NOT NULL,
		[Created] [datetime] NOT NULL,
		[Obsolete] [bit] NOT NULL CONSTRAINT [DF_StructureType_Obsolete] DEFAULT ((0))) ON [PRIMARY] TEXTIMAGE_ON [PRIMARY]')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 IF @Member112 = 1
		EXEC('INSERT INTO [dbo].[StructureType] (ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color,
				Code, HotKey, Username, LastModified, Created, Obsolete)
			SELECT ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code, HotKey, Username,
				LastModified, Created, Obsolete FROM #Catalog112')
	 ELSE
		EXEC('INSERT INTO [dbo].[StructureType] (ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color,
				Code, HotKey, Username, LastModified, Created, Obsolete)
			SELECT ID, ParentID, RTRIM(Name), Notes, RTRIM(MarkupType), Tags, StructureTags, Abstract, Color, RTRIM(Code), HotKey,
				Username, LastModified, Created, 0 FROM [dbo].[StructureType_Old112]')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('DROP TABLE [dbo].[StructureType_Old112]')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 --The foreign keys into StructureType are still off, so the rules and templates can be replaced in any order.
	 IF @Member112 = 1
		EXEC('DELETE FROM [dbo].[PermittedStructureLink];
			INSERT INTO [dbo].[PermittedStructureLink] (SourceTypeID, TargetTypeID, Bidirectional)
				SELECT SourceTypeID, TargetTypeID, Bidirectional FROM [VikingShared].[dbo].[PermittedStructureLink];
			DELETE FROM [dbo].[StructureTemplates];
			SET IDENTITY_INSERT [dbo].[StructureTemplates] ON;
			INSERT INTO [dbo].[StructureTemplates] (ID, Name, StructureTypeID, StructureTags)
				SELECT ID, Name, StructureTypeID, StructureTags FROM [VikingShared].[dbo].[StructureTemplates];
			SET IDENTITY_INSERT [dbo].[StructureTemplates] OFF;')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 SET @Sql112 = N''
	 SELECT @Sql112 = @Sql112 + N'ALTER TABLE [dbo].[StructureType] ADD CONSTRAINT ' + QUOTENAME(DefaultName)
			+ N' DEFAULT ' + Definition + N' FOR ' + QUOTENAME(ColumnName) + N';'
		FROM #Default112
	 SELECT @Sql112 = @Sql112 + N'ALTER TABLE ' + QUOTENAME(SchemaName) + N'.' + QUOTENAME(TableName) + N' WITH CHECK ADD CONSTRAINT '
			+ QUOTENAME(FkName) + N' FOREIGN KEY(' + QUOTENAME(ColumnName) + N') REFERENCES [dbo].[StructureType] ([ID])'
			+ N' ON DELETE ' + OnDelete + N' ON UPDATE ' + OnUpdate + N';'
		FROM #Fk112
	 SELECT @Sql112 = @Sql112 + CASE StateDesc WHEN N'GRANT_WITH_GRANT_OPTION' THEN N'GRANT' ELSE StateDesc END + N' '
			+ PermissionName + N' ON [dbo].[StructureType] TO ' + QUOTENAME(Grantee)
			+ CASE StateDesc WHEN N'GRANT_WITH_GRANT_OPTION' THEN N' WITH GRANT OPTION' ELSE N'' END + N';'
		FROM #Permission112
	 EXEC sp_executesql @Sql112

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('CREATE NONCLUSTERED INDEX [ParentID] ON [dbo].[StructureType] ([ParentID] ASC)')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- StructureType_SharedOnly: refuses every insert, update and delete of StructureType that does not come from
-- the VikingShared catalog procedures, which set the session flag Viking.StructureTypeSync while they copy a change
-- into each member (DBVersion 112). Use dbo.SharedStructureType_Create, _Update or _SetObsolete instead.
		CREATE TRIGGER [dbo].[StructureType_SharedOnly]
		   ON [dbo].[StructureType]
		   AFTER INSERT, UPDATE, DELETE
		AS
		BEGIN
			SET NOCOUNT ON;
			IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
				RETURN;
			IF ISNULL(CAST(SESSION_CONTEXT(N''Viking.StructureTypeSync'') AS int), 0) <> 1
				THROW 50007, N''StructureType is shared by every annotation database: change it with dbo.SharedStructureType_Create, _Update or _SetObsolete'', 1;
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- PermittedStructureLink_SharedOnly: refuses every change of PermittedStructureLink that does not come from the
-- VikingShared catalog procedures (DBVersion 112). Use dbo.SharedPermittedStructureLink_Insert, _Update or _Delete.
		CREATE TRIGGER [dbo].[PermittedStructureLink_SharedOnly]
		   ON [dbo].[PermittedStructureLink]
		   AFTER INSERT, UPDATE, DELETE
		AS
		BEGIN
			SET NOCOUNT ON;
			IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
				RETURN;
			IF ISNULL(CAST(SESSION_CONTEXT(N''Viking.StructureTypeSync'') AS int), 0) <> 1
				THROW 50007, N''PermittedStructureLink is shared by every annotation database: change it with dbo.SharedPermittedStructureLink_Insert, _Update or _Delete'', 1;
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- StructureTemplates_SharedOnly: refuses every change of StructureTemplates that does not come from the
-- VikingShared catalog (DBVersion 112). The templates are shared, and the catalog has no procedure that edits them yet.
		CREATE TRIGGER [dbo].[StructureTemplates_SharedOnly]
		   ON [dbo].[StructureTemplates]
		   AFTER INSERT, UPDATE, DELETE
		AS
		BEGIN
			SET NOCOUNT ON;
			IF NOT EXISTS (SELECT 1 FROM inserted) AND NOT EXISTS (SELECT 1 FROM deleted)
				RETURN;
			IF ISNULL(CAST(SESSION_CONTEXT(N''Viking.StructureTypeSync'') AS int), 0) <> 1
				THROW 50007, N''StructureTemplates is shared by every annotation database through the VikingShared catalog'', 1;
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('IF OBJECT_ID(N''dbo.SharedCatalog_Create'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_Create];
		IF OBJECT_ID(N''dbo.SharedCatalog_Update'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_Update];
		IF OBJECT_ID(N''dbo.SharedCatalog_SetObsolete'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_SetObsolete];
		CREATE SYNONYM [dbo].[SharedCatalog_Create] FOR [VikingShared].[dbo].[StructureType_Create];
		CREATE SYNONYM [dbo].[SharedCatalog_Update] FOR [VikingShared].[dbo].[StructureType_Update];
		CREATE SYNONYM [dbo].[SharedCatalog_SetObsolete] FOR [VikingShared].[dbo].[StructureType_SetObsolete];
		IF OBJECT_ID(N''dbo.SharedCatalog_LinkInsert'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_LinkInsert];
		IF OBJECT_ID(N''dbo.SharedCatalog_LinkUpdate'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_LinkUpdate];
		IF OBJECT_ID(N''dbo.SharedCatalog_LinkDelete'', N''SN'') IS NOT NULL DROP SYNONYM [dbo].[SharedCatalog_LinkDelete];
		CREATE SYNONYM [dbo].[SharedCatalog_LinkInsert] FOR [VikingShared].[dbo].[PermittedStructureLink_Insert];
		CREATE SYNONYM [dbo].[SharedCatalog_LinkUpdate] FOR [VikingShared].[dbo].[PermittedStructureLink_Update];
		CREATE SYNONYM [dbo].[SharedCatalog_LinkDelete] FOR [VikingShared].[dbo].[PermittedStructureLink_Delete];')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SharedStructureType_Create: adds a structure type to every annotation database that shares types; @ID returns
-- its new ID. Calls VikingShared.dbo.StructureType_Create (DBVersion 112). Errors (THROW): 50001 parent type does not
-- exist, 50002 name already used, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.CreateStructureType and Update; WCF AnnotateService.CreateStructureType and Update.
		CREATE PROCEDURE [dbo].[SharedStructureType_Create]
			@ParentID bigint, @Name nvarchar(128), @Notes nvarchar(max), @MarkupType nvarchar(16), @Tags xml,
			@StructureTags xml, @Abstract bit, @Color int, @Code nvarchar(16), @HotKey char(1), @Username nvarchar(254),
			@ID bigint OUTPUT
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_Create] @CallerDatabase = @Caller, @ParentID = @ParentID, @Name = @Name,
				@Notes = @Notes, @MarkupType = @MarkupType, @Tags = @Tags, @StructureTags = @StructureTags,
				@Abstract = @Abstract, @Color = @Color, @Code = @Code, @HotKey = @HotKey, @Username = @Username,
				@ID = @ID OUTPUT;
		END')

	 EXEC('-- SharedStructureType_Update: replaces the editable fields of structure type @ID in every annotation database
-- that shares types. Calls VikingShared.dbo.StructureType_Update (DBVersion 112). Errors (THROW): 50001 parent type
-- does not exist, 50002 name already used, 50003 type does not exist, 50004 the parent is the type or one of its
-- descendants, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.Update; WCF AnnotateService.Update.
		CREATE PROCEDURE [dbo].[SharedStructureType_Update]
			@ID bigint, @ParentID bigint, @Name nvarchar(128), @Notes nvarchar(max), @MarkupType nvarchar(16), @Tags xml,
			@StructureTags xml, @Abstract bit, @Color int, @Code nvarchar(16), @HotKey char(1), @Username nvarchar(254)
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_Update] @CallerDatabase = @Caller, @ID = @ID, @ParentID = @ParentID, @Name = @Name,
				@Notes = @Notes, @MarkupType = @MarkupType, @Tags = @Tags, @StructureTags = @StructureTags,
				@Abstract = @Abstract, @Color = @Color, @Code = @Code, @HotKey = @HotKey, @Username = @Username;
		END')

	 EXEC('-- SharedStructureType_SetObsolete: marks structure type @ID obsolete (@Obsolete = 1) or current (0) in every
-- annotation database that shares types; types are never deleted. Calls VikingShared.dbo.StructureType_SetObsolete
-- (DBVersion 112). Errors (THROW): 50003 type does not exist, 50006 this database does not share types.
-- Callers: gRPC StructureTypeService.Update (delete rows); WCF AnnotateService.Update (delete rows).
		CREATE PROCEDURE [dbo].[SharedStructureType_SetObsolete]
			@ID bigint, @Obsolete bit, @Username nvarchar(254)
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_SetObsolete] @CallerDatabase = @Caller, @ID = @ID, @Obsolete = @Obsolete,
				@Username = @Username;
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 EXEC('-- SharedPermittedStructureLink_Insert: permits links from type @SourceTypeID to type @TargetTypeID in every
-- annotation database that shares types. Calls VikingShared.dbo.PermittedStructureLink_Insert (DBVersion 112). Errors
-- (THROW): 50003 a type does not exist, 50006 this database does not share types, 50008 the rule exists.
-- Callers: gRPC PermittedStructureLinksService.CreatePermittedStructureLink and UpdatePermittedStructureLinks.
		CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Insert]
			@SourceTypeID bigint, @TargetTypeID bigint, @Bidirectional bit
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_LinkInsert] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
				@TargetTypeID = @TargetTypeID, @Bidirectional = @Bidirectional;
		END')

	 EXEC('-- SharedPermittedStructureLink_Update: sets Bidirectional on a permitted link in every annotation database that
-- shares types. Calls VikingShared.dbo.PermittedStructureLink_Update (DBVersion 112). Errors (THROW): 50006 this
-- database does not share types, 50009 the rule does not exist.
-- Callers: gRPC PermittedStructureLinksService.UpdatePermittedStructureLinks.
		CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Update]
			@SourceTypeID bigint, @TargetTypeID bigint, @Bidirectional bit
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_LinkUpdate] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
				@TargetTypeID = @TargetTypeID, @Bidirectional = @Bidirectional;
		END')

	 EXEC('-- SharedPermittedStructureLink_Delete: removes a permitted link from every annotation database that shares
-- types. Calls VikingShared.dbo.PermittedStructureLink_Delete (DBVersion 112). Errors (THROW): 50006 this database does
-- not share types, 50009 the rule does not exist.
-- Callers: gRPC PermittedStructureLinksService.UpdatePermittedStructureLinks.
		CREATE PROCEDURE [dbo].[SharedPermittedStructureLink_Delete]
			@SourceTypeID bigint, @TargetTypeID bigint
		AS
		BEGIN
			SET NOCOUNT ON;
			DECLARE @Caller sysname = DB_NAME();
			EXEC [dbo].[SharedCatalog_LinkDelete] @CallerDatabase = @Caller, @SourceTypeID = @SourceTypeID,
				@TargetTypeID = @TargetTypeID;
		END')

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 --Whoever could write StructureType directly may call the procedures instead.
	 CREATE TABLE #Procedure112 (Name sysname NOT NULL)
	 INSERT INTO #Procedure112 VALUES (N'SharedStructureType_Create'), (N'SharedStructureType_Update'), (N'SharedStructureType_SetObsolete'),
		(N'SharedPermittedStructureLink_Insert'), (N'SharedPermittedStructureLink_Update'), (N'SharedPermittedStructureLink_Delete')
	 SET @Sql112 = N''
	 SELECT @Sql112 = @Sql112 + N'GRANT EXECUTE ON [dbo].' + QUOTENAME(p.Name) + N' TO ' + QUOTENAME(g.Grantee) + N';'
		FROM #Procedure112 p
		CROSS JOIN (SELECT N'AnnotationPowerUser' AS Grantee
			UNION SELECT Grantee FROM #Permission112
				WHERE StateDesc LIKE N'GRANT%' AND PermissionName IN (N'INSERT', N'UPDATE', N'DELETE')
			UNION SELECT m.name FROM sys.database_role_members rm
				JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id AND r.name = N'db_datawriter'
				JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id) g
		WHERE USER_ID(g.Grantee) IS NOT NULL
	 EXEC sp_executesql @Sql112

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 IF @Member112 = 1
		EXEC sp_executesql N'UPDATE [VikingShared].dbo.MemberDatabase SET Ready = 1, Joined = getdate() WHERE Name = DB_NAME()'

	 if(@@error <> 0)
		 begin
		   ROLLBACK TRANSACTION
		   RETURN
		 end

	 DROP TABLE #Catalog112
	 DROP TABLE #Fk112
	 DROP TABLE #Default112
	 DROP TABLE #Permission112
	 DROP TABLE #Procedure112

	INSERT INTO DBVersion values (112,
		      N'StructureType, PermittedStructureLink and StructureTemplates are copies of the shared VikingShared catalog: IDs allocated there, writes through the SharedStructureType and SharedPermittedStructureLink procedures; StructureType.Obsolete' ,getDate(),User_ID())
	 COMMIT TRANSACTION onehundredtwelve
	 END
	end
		   
COMMIT TRANSACTION main