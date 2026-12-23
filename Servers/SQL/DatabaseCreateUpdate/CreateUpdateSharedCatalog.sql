/**** VikingShared: the structure types, permitted structure links and structure templates every annotation database
**** shares (James, 2026-12-15, review q002045 and q002048).
****
**** One catalog database on the same SQL Server instance as the volume databases holds the authoritative tables. Its
**** IDENTITY columns are the only place a structure type or template ID is allocated. Each member volume keeps a copy
**** of the three tables with the same IDs (its foreign keys and backups stay whole). Every change goes through the
**** procedures below. Each one changes the catalog and every member's copy in one transaction, so one ID means one
**** type in every database. Types are never deleted, only marked obsolete (review q002050).
****
**** Run order:
****   1. This script (it is safe to run again; it only adds what is missing):
****        sqlcmd -S <server> -i CreateUpdateSharedCatalog.sql -v SEED_DATABASE=RC1
****           MEMBERS="RC1,RC2,RPC1,RPC2,RPC3,RC1Test,Test" EDITOR_LOGINS="<login the annotation servers use>[,<another>]"
****      SEED_DATABASE  = the volume preferred when the members disagree about a type, IDs kept (review q002046);
****                       none = start empty (test containers).
****      MEMBERS        = the databases that share the tables (review q002049: all of them, test databases too).
****                       An empty catalog is seeded from all of them (see the seed below). Listing a database only
****                       registers it; it starts receiving changes once its own DBVersion step 112 has run. Until
****                       then every run of this script collects the permitted links it needs (see below).
****      EDITOR_LOGINS  = the SQL logins of the annotation servers (WCF and gRPC). Each gets a user here in the role
****                       StructureTypeEditor, which may run the procedures. The procedures write each member's copy as
****                       that login, which already writes these tables in the volumes.
****                       none = no login (a test container whose server connects as sa).
****   2. CreateUpdateDatabase.sql on each member: DBVersion step 112 turns its tables into copies of the catalog.
****   3. The annotation servers built to call the volume procedures dbo.SharedStructureType_Create, _Update and
****      _SetObsolete, and dbo.SharedPermittedStructureLink_Insert, _Update and _Delete.
****
**** Error numbers the procedures THROW (callers map them; the WCF and gRPC servers use the same table):
****   50001 parent type does not exist           50002 type name already used (case-insensitive)
****   50003 type does not exist                  50004 the new parent is the type itself or one of its descendants
****   50006 the calling database is not a ready member
****   50008 permitted link already exists        50009 permitted link does not exist
*/
SET NOCOUNT ON
SET XACT_ABORT ON
-- Plain sqlcmd starts with QUOTED_IDENTIFIER OFF; the xml columns and the procedures need it ON.
SET QUOTED_IDENTIFIER ON
SET ANSI_NULLS ON

/* An unset sqlcmd variable stays as its reference text; SET NOEXEC ON then skips every later batch. */
IF LEFT(N'$(SEED_DATABASE)', 2) = N'$' + N'(' OR LEFT(N'$(MEMBERS)', 2) = N'$' + N'(' OR LEFT(N'$(EDITOR_LOGINS)', 2) = N'$' + N'('
BEGIN
	RAISERROR(N'Set the sqlcmd variables SEED_DATABASE, MEMBERS and EDITOR_LOGINS (sqlcmd -v, or :setvar in SQLCMD mode). Nothing was run.', 16, 1)
	SET NOEXEC ON
END
GO

USE [master]
IF DB_ID(N'VikingShared') IS NULL
	CREATE DATABASE [VikingShared]
GO

USE [VikingShared]
GO

IF OBJECT_ID(N'dbo.DBVersion', N'U') IS NULL
	CREATE TABLE [dbo].[DBVersion](
		[DBVersionID] [int] NOT NULL CONSTRAINT [PK_DBVersion] PRIMARY KEY,
		[Description] [nvarchar](max) NOT NULL,
		[DateApplied] [datetime] NOT NULL,
		[UserID] [int] NULL)
GO

/********************************************************************************************************************
 Version 1: the shared tables and MemberDatabase.
********************************************************************************************************************/
IF NOT EXISTS (SELECT 1 FROM dbo.DBVersion WHERE DBVersionID = 1)
BEGIN
	PRINT N'VikingShared 1: StructureType, PermittedStructureLink, StructureTemplates, MemberDatabase'

	/* The same columns as a volume's tables after its DBVersion 112. LastModified is set by the procedures, so the
	   copies carry the catalog's value. */
	CREATE TABLE [dbo].[StructureType](
		[ID] [bigint] IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StructureType] PRIMARY KEY CLUSTERED,
		[ParentID] [bigint] NULL CONSTRAINT [FK_StructureType_StructureType] REFERENCES [dbo].[StructureType]([ID]),
		[Name] [nvarchar](128) NOT NULL,
		[Notes] [nvarchar](max) NULL,
		[MarkupType] [nvarchar](16) NOT NULL CONSTRAINT [DF_StructureType_MarkupType] DEFAULT (N'Point'),
		[Tags] [xml] NULL,
		[StructureTags] [xml] NULL,
		[Abstract] [bit] NOT NULL CONSTRAINT [DF_StructureType_Abstract] DEFAULT ((0)),
		[Color] [int] NOT NULL CONSTRAINT [DF_StructureType_Color] DEFAULT (0xFFFFFF),
		[Version] [timestamp] NOT NULL,
		[Code] [nvarchar](16) NOT NULL CONSTRAINT [DF_StructureType_Code] DEFAULT (N'No Code'),
		[HotKey] [char](1) NOT NULL CONSTRAINT [DF_StructureType_HotKey] DEFAULT (CHAR(0)),
		[Username] [nvarchar](254) NOT NULL CONSTRAINT [DF_StructureType_Username] DEFAULT (N''),
		[LastModified] [datetime] NOT NULL CONSTRAINT [DF_StructureType_LastModified] DEFAULT (getutcdate()),
		[Created] [datetime] NOT NULL CONSTRAINT [DF_StructureType_Created] DEFAULT (getutcdate()),
		[Obsolete] [bit] NOT NULL CONSTRAINT [DF_StructureType_Obsolete] DEFAULT ((0)))

	/* Names are unique, case-insensitively (the column collation; trailing spaces never count). */
	EXEC(N'CREATE UNIQUE NONCLUSTERED INDEX [UX_StructureType_Name] ON [dbo].[StructureType]([Name]) INCLUDE ([ID])')
	EXEC(N'CREATE NONCLUSTERED INDEX [ParentID] ON [dbo].[StructureType]([ParentID])')

	CREATE TABLE [dbo].[PermittedStructureLink](
		[SourceTypeID] [bigint] NOT NULL CONSTRAINT [FK_PermittedStructureLink_SourceType] REFERENCES [dbo].[StructureType]([ID]),
		[TargetTypeID] [bigint] NOT NULL CONSTRAINT [FK_PermittedStructureLink_TargetType] REFERENCES [dbo].[StructureType]([ID]),
		[Bidirectional] [bit] NOT NULL,
		CONSTRAINT [PK_PermittedStructureLink] PRIMARY KEY CLUSTERED ([SourceTypeID], [TargetTypeID]))

	CREATE TABLE [dbo].[StructureTemplates](
		[ID] [bigint] IDENTITY(1,1) NOT NULL CONSTRAINT [PK_StructureTemplates] PRIMARY KEY CLUSTERED,
		[Name] [char](64) NOT NULL,
		[StructureTypeID] [bigint] NOT NULL CONSTRAINT [FK_StructureTemplates_StructureType] REFERENCES [dbo].[StructureType]([ID]),
		[StructureTags] [nvarchar](max) NOT NULL CONSTRAINT [DF_StructureTemplates_Tags] DEFAULT (''),
		[Version] [timestamp] NOT NULL)

	/* Ready = 1 once the member's DBVersion step 112 has made its tables copies of these; only ready members
	   receive changes or may make them. */
	CREATE TABLE [dbo].[MemberDatabase](
		[Name] [sysname] NOT NULL CONSTRAINT [PK_MemberDatabase] PRIMARY KEY,
		[Ready] [bit] NOT NULL CONSTRAINT [DF_MemberDatabase_Ready] DEFAULT ((0)),
		[Joined] [datetime] NULL)

	IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'StructureTypeEditor' AND type = N'R')
		EXEC(N'CREATE ROLE [StructureTypeEditor]')

	INSERT INTO dbo.DBVersion VALUES (1, N'StructureType, PermittedStructureLink, StructureTemplates, MemberDatabase', getdate(), USER_ID())
END
GO

/* The procedures are (re)created on every run, so a fix here reaches the catalog by running the script again. */

/* dbo.Shared_Fanout: copies one catalog row to every ready member, inserting it where it is missing and updating it
   where it exists, or with @Delete = 1 removing it. @Table is StructureType (key @ID) or PermittedStructureLink (key
   @SourceTypeID, @TargetTypeID). Runs inside the caller's transaction with the session flag Viking.StructureTypeSync
   set, which each member's guard triggers require. Internal; called by the procedures below. */
CREATE OR ALTER PROCEDURE [dbo].[Shared_Fanout]
	@Table sysname,
	@ID bigint = NULL,
	@SourceTypeID bigint = NULL,
	@TargetTypeID bigint = NULL,
	@Delete bit = 0
AS
BEGIN
	SET NOCOUNT ON;
	DECLARE @db sysname, @sql nvarchar(max)
	DECLARE members CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM dbo.MemberDatabase WHERE Ready = 1
	OPEN members
	FETCH NEXT FROM members INTO @db
	WHILE @@FETCH_STATUS = 0
	BEGIN
		IF @Table = N'StructureType'
			SET @sql = N'
MERGE ' + QUOTENAME(@db) + N'.dbo.StructureType AS t
USING (SELECT ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code, HotKey, Username,
              LastModified, Created, Obsolete FROM [VikingShared].dbo.StructureType WHERE ID = @ID) AS c
ON t.ID = c.ID
WHEN MATCHED THEN UPDATE SET ParentID = c.ParentID, Name = c.Name, Notes = c.Notes, MarkupType = c.MarkupType,
    Tags = c.Tags, StructureTags = c.StructureTags, Abstract = c.Abstract, Color = c.Color, Code = c.Code,
    HotKey = c.HotKey, Username = c.Username, LastModified = c.LastModified, Created = c.Created, Obsolete = c.Obsolete
WHEN NOT MATCHED THEN INSERT (ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code,
    HotKey, Username, LastModified, Created, Obsolete)
  VALUES (c.ID, c.ParentID, c.Name, c.Notes, c.MarkupType, c.Tags, c.StructureTags, c.Abstract, c.Color, c.Code,
    c.HotKey, c.Username, c.LastModified, c.Created, c.Obsolete);'
		ELSE IF @Table = N'PermittedStructureLink' AND @Delete = 1
			SET @sql = N'DELETE FROM ' + QUOTENAME(@db) + N'.dbo.PermittedStructureLink
WHERE SourceTypeID = @SourceTypeID AND TargetTypeID = @TargetTypeID;'
		ELSE IF @Table = N'PermittedStructureLink'
			SET @sql = N'
MERGE ' + QUOTENAME(@db) + N'.dbo.PermittedStructureLink AS t
USING (SELECT SourceTypeID, TargetTypeID, Bidirectional FROM [VikingShared].dbo.PermittedStructureLink
       WHERE SourceTypeID = @SourceTypeID AND TargetTypeID = @TargetTypeID) AS c
ON t.SourceTypeID = c.SourceTypeID AND t.TargetTypeID = c.TargetTypeID
WHEN MATCHED THEN UPDATE SET Bidirectional = c.Bidirectional
WHEN NOT MATCHED THEN INSERT (SourceTypeID, TargetTypeID, Bidirectional) VALUES (c.SourceTypeID, c.TargetTypeID, c.Bidirectional);'
		ELSE
			THROW 50000, N'Shared_Fanout: unknown table', 1;
		EXEC sp_executesql @sql, N'@ID bigint, @SourceTypeID bigint, @TargetTypeID bigint',
			@ID = @ID, @SourceTypeID = @SourceTypeID, @TargetTypeID = @TargetTypeID
		FETCH NEXT FROM members INTO @db
	END
	CLOSE members
	DEALLOCATE members
END
GO

/* dbo.Shared_RequireMember: THROWs 50006 unless @CallerDatabase is a ready member. */
CREATE OR ALTER PROCEDURE [dbo].[Shared_RequireMember]
	@CallerDatabase sysname
AS
BEGIN
	SET NOCOUNT ON;
	IF NOT EXISTS (SELECT 1 FROM dbo.MemberDatabase WHERE Name = @CallerDatabase AND Ready = 1)
	BEGIN
		DECLARE @msg nvarchar(400) = N'Database ' + ISNULL(@CallerDatabase, N'(null)') + N' does not share structure types (not a ready member of VikingShared)';
		THROW 50006, @msg, 1;
	END
END
GO

/* dbo.StructureType_Create: adds a type to the catalog and every ready member; @ID returns its new ID.
   Created and LastModified are the server's UTC time. Errors: 50001, 50002, 50006. */
CREATE OR ALTER PROCEDURE [dbo].[StructureType_Create]
	@CallerDatabase sysname,
	@ParentID bigint,
	@Name nvarchar(128),
	@Notes nvarchar(max),
	@MarkupType nvarchar(16),
	@Tags xml,
	@StructureTags xml,
	@Abstract bit,
	@Color int,
	@Code nvarchar(16),
	@HotKey char(1),
	@Username nvarchar(254),
	@ID bigint OUTPUT
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		IF @ParentID IS NOT NULL AND NOT EXISTS (SELECT 1 FROM dbo.StructureType WITH (UPDLOCK, HOLDLOCK) WHERE ID = @ParentID)
		BEGIN
			DECLARE @noParent nvarchar(200) = N'Structure Type ID ' + CAST(@ParentID AS nvarchar(20)) + N' not found';
			THROW 50001, @noParent, 1;
		END
		DECLARE @existing bigint = (SELECT ID FROM dbo.StructureType WITH (UPDLOCK, HOLDLOCK) WHERE Name = @Name)
		IF @existing IS NOT NULL
		BEGIN
			DECLARE @dup nvarchar(400) = N'A structure type named ' + RTRIM(@Name) + N' already exists (ID ' + CAST(@existing AS nvarchar(20)) + N')';
			THROW 50002, @dup, 1;
		END
		DECLARE @now datetime = getutcdate()
		INSERT INTO dbo.StructureType (ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code,
			HotKey, Username, LastModified, Created)
		VALUES (@ParentID, RTRIM(@Name), @Notes, ISNULL(@MarkupType, N'Point'), @Tags, @StructureTags, ISNULL(@Abstract, 0),
			ISNULL(@Color, 0xFFFFFF), ISNULL(@Code, N'No Code'), ISNULL(@HotKey, CHAR(0)), ISNULL(@Username, N''), @now, @now)
		SET @ID = SCOPE_IDENTITY()
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'StructureType', @ID = @ID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

/* dbo.StructureType_Update: replaces every editable field of type @ID (ParentID, Name, Notes, MarkupType, Tags,
   StructureTags, Abstract, Color, Code, HotKey, Username) in the catalog and every ready member. LastModified is the
   server's UTC time; Obsolete is left as it is. Errors: 50001, 50002, 50003, 50004, 50006. */
CREATE OR ALTER PROCEDURE [dbo].[StructureType_Update]
	@CallerDatabase sysname,
	@ID bigint,
	@ParentID bigint,
	@Name nvarchar(128),
	@Notes nvarchar(max),
	@MarkupType nvarchar(16),
	@Tags xml,
	@StructureTags xml,
	@Abstract bit,
	@Color int,
	@Code nvarchar(16),
	@HotKey char(1),
	@Username nvarchar(254)
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		IF NOT EXISTS (SELECT 1 FROM dbo.StructureType WITH (UPDLOCK, HOLDLOCK) WHERE ID = @ID)
		BEGIN
			DECLARE @missing nvarchar(200) = N'Structure Type ID ' + CAST(@ID AS nvarchar(20)) + N' not found';
			THROW 50003, @missing, 1;
		END
		IF @ParentID IS NOT NULL
		BEGIN
			IF NOT EXISTS (SELECT 1 FROM dbo.StructureType WHERE ID = @ParentID)
			BEGIN
				DECLARE @noParent nvarchar(200) = N'Structure Type ID ' + CAST(@ParentID AS nvarchar(20)) + N' not found';
				THROW 50001, @noParent, 1;
			END
			/* Walk up from the new parent; reaching @ID would close a cycle. The step count bounds a cycle already
			   stored elsewhere. */
			DECLARE @cur bigint = @ParentID, @steps int = 0
			WHILE @cur IS NOT NULL AND @steps < 10000
			BEGIN
				IF @cur = @ID
					THROW 50004, N'A structure type cannot be moved under itself or one of its descendants', 1;
				SELECT @cur = ParentID FROM dbo.StructureType WHERE ID = @cur
				SET @steps += 1
			END
		END
		DECLARE @existing bigint = (SELECT ID FROM dbo.StructureType WITH (UPDLOCK, HOLDLOCK) WHERE Name = @Name AND ID <> @ID)
		IF @existing IS NOT NULL
		BEGIN
			DECLARE @dup nvarchar(400) = N'A structure type named ' + RTRIM(@Name) + N' already exists (ID ' + CAST(@existing AS nvarchar(20)) + N')';
			THROW 50002, @dup, 1;
		END
		UPDATE dbo.StructureType SET ParentID = @ParentID, Name = RTRIM(@Name), Notes = @Notes,
			MarkupType = ISNULL(@MarkupType, N'Point'), Tags = @Tags, StructureTags = @StructureTags,
			Abstract = ISNULL(@Abstract, 0), Color = ISNULL(@Color, 0xFFFFFF), Code = ISNULL(@Code, N'No Code'),
			HotKey = ISNULL(@HotKey, CHAR(0)), Username = ISNULL(@Username, N''), LastModified = getutcdate()
		WHERE ID = @ID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'StructureType', @ID = @ID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

/* dbo.StructureType_SetObsolete: marks type @ID obsolete (@Obsolete = 1) or current again (0) in the catalog and every
   ready member. Types are never deleted (review q002050), so an ID always keeps its meaning; clients hide obsolete
   types when a new structure's type is chosen, and existing structures keep theirs. Errors: 50003, 50006. */
CREATE OR ALTER PROCEDURE [dbo].[StructureType_SetObsolete]
	@CallerDatabase sysname,
	@ID bigint,
	@Obsolete bit,
	@Username nvarchar(254)
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		IF NOT EXISTS (SELECT 1 FROM dbo.StructureType WITH (UPDLOCK, HOLDLOCK) WHERE ID = @ID)
		BEGIN
			DECLARE @missing nvarchar(200) = N'Structure Type ID ' + CAST(@ID AS nvarchar(20)) + N' not found';
			THROW 50003, @missing, 1;
		END
		UPDATE dbo.StructureType SET Obsolete = ISNULL(@Obsolete, 1), Username = ISNULL(@Username, Username),
			LastModified = getutcdate()
		WHERE ID = @ID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'StructureType', @ID = @ID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

/* dbo.PermittedStructureLink_Insert: permits links from type @SourceTypeID to type @TargetTypeID (directional; the
   reverse pair is a different rule) in the catalog and every ready member. Errors: 50003 (naming the missing type
   IDs), 50006, 50008. */
CREATE OR ALTER PROCEDURE [dbo].[PermittedStructureLink_Insert]
	@CallerDatabase sysname,
	@SourceTypeID bigint,
	@TargetTypeID bigint,
	@Bidirectional bit
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		DECLARE @missing nvarchar(200) = NULL
		IF NOT EXISTS (SELECT 1 FROM dbo.StructureType WHERE ID = @SourceTypeID)
			SET @missing = CAST(@SourceTypeID AS nvarchar(20))
		IF @TargetTypeID <> @SourceTypeID AND NOT EXISTS (SELECT 1 FROM dbo.StructureType WHERE ID = @TargetTypeID)
			SET @missing = ISNULL(@missing + N', ', N'') + CAST(@TargetTypeID AS nvarchar(20))
		IF @missing IS NOT NULL
		BEGIN
			SET @missing = N'Structure types not found: ' + @missing;
			THROW 50003, @missing, 1;
		END
		IF EXISTS (SELECT 1 FROM dbo.PermittedStructureLink WITH (UPDLOCK, HOLDLOCK)
				   WHERE SourceTypeID = @SourceTypeID AND TargetTypeID = @TargetTypeID)
		BEGIN
			DECLARE @dup nvarchar(200) = N'Permitted structure link already exists: ' + CAST(@SourceTypeID AS nvarchar(20)) + N' -> ' + CAST(@TargetTypeID AS nvarchar(20));
			THROW 50008, @dup, 1;
		END
		INSERT INTO dbo.PermittedStructureLink (SourceTypeID, TargetTypeID, Bidirectional)
		VALUES (@SourceTypeID, @TargetTypeID, ISNULL(@Bidirectional, 0))
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'PermittedStructureLink', @SourceTypeID = @SourceTypeID, @TargetTypeID = @TargetTypeID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

/* dbo.PermittedStructureLink_Update: sets Bidirectional, the only field a rule has besides its key, in the catalog and
   every ready member. Errors: 50006, 50009. */
CREATE OR ALTER PROCEDURE [dbo].[PermittedStructureLink_Update]
	@CallerDatabase sysname,
	@SourceTypeID bigint,
	@TargetTypeID bigint,
	@Bidirectional bit
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		UPDATE dbo.PermittedStructureLink SET Bidirectional = ISNULL(@Bidirectional, 0)
		WHERE SourceTypeID = @SourceTypeID AND TargetTypeID = @TargetTypeID
		IF @@ROWCOUNT = 0
		BEGIN
			DECLARE @missing nvarchar(200) = N'Permitted structure link not found: ' + CAST(@SourceTypeID AS nvarchar(20)) + N' -> ' + CAST(@TargetTypeID AS nvarchar(20));
			THROW 50009, @missing, 1;
		END
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'PermittedStructureLink', @SourceTypeID = @SourceTypeID, @TargetTypeID = @TargetTypeID
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

/* dbo.PermittedStructureLink_Delete: removes the rule from the catalog and every ready member. Existing structure links
   are not checked or changed; the rule only governs new links. Errors: 50006, 50009. */
CREATE OR ALTER PROCEDURE [dbo].[PermittedStructureLink_Delete]
	@CallerDatabase sysname,
	@SourceTypeID bigint,
	@TargetTypeID bigint
AS
BEGIN
	SET NOCOUNT ON;
	SET XACT_ABORT ON;
	EXEC dbo.Shared_RequireMember @CallerDatabase
	BEGIN TRY
		BEGIN TRANSACTION
		DELETE FROM dbo.PermittedStructureLink WHERE SourceTypeID = @SourceTypeID AND TargetTypeID = @TargetTypeID
		IF @@ROWCOUNT = 0
		BEGIN
			DECLARE @missing nvarchar(200) = N'Permitted structure link not found: ' + CAST(@SourceTypeID AS nvarchar(20)) + N' -> ' + CAST(@TargetTypeID AS nvarchar(20));
			THROW 50009, @missing, 1;
		END
		EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
		EXEC dbo.Shared_Fanout N'PermittedStructureLink', @SourceTypeID = @SourceTypeID, @TargetTypeID = @TargetTypeID, @Delete = 1
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
		COMMIT TRANSACTION
	END TRY
	BEGIN CATCH
		IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
		EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL;
		THROW;
	END CATCH
END
GO

GRANT EXECUTE ON [dbo].[StructureType_Create] TO [StructureTypeEditor]
GRANT EXECUTE ON [dbo].[StructureType_Update] TO [StructureTypeEditor]
GRANT EXECUTE ON [dbo].[StructureType_SetObsolete] TO [StructureTypeEditor]
GRANT EXECUTE ON [dbo].[PermittedStructureLink_Insert] TO [StructureTypeEditor]
GRANT EXECUTE ON [dbo].[PermittedStructureLink_Update] TO [StructureTypeEditor]
GRANT EXECUTE ON [dbo].[PermittedStructureLink_Delete] TO [StructureTypeEditor]
GRANT SELECT ON [dbo].[StructureType] TO [StructureTypeEditor]
GRANT SELECT ON [dbo].[PermittedStructureLink] TO [StructureTypeEditor]
GRANT SELECT ON [dbo].[StructureTemplates] TO [StructureTypeEditor]
GRANT SELECT ON [dbo].[MemberDatabase] TO [StructureTypeEditor]
GO

/* Members: add each listed name that is missing. Removing a member is a manual decision; the script never does it. */
INSERT INTO dbo.MemberDatabase (Name)
SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(N'$(MEMBERS)', N',')
WHERE LTRIM(RTRIM(value)) <> N'' AND LTRIM(RTRIM(value)) NOT IN (SELECT Name FROM dbo.MemberDatabase)
GO

/* Editors: a user for each listed login, in StructureTypeEditor. */
DECLARE @login sysname, @sql nvarchar(max)
DECLARE logins CURSOR LOCAL FAST_FORWARD FOR
	SELECT LTRIM(RTRIM(value)) FROM STRING_SPLIT(N'$(EDITOR_LOGINS)', N',') WHERE LTRIM(RTRIM(value)) NOT IN (N'', N'none')
OPEN logins
FETCH NEXT FROM logins INTO @login
WHILE @@FETCH_STATUS = 0
BEGIN
	IF SUSER_ID(@login) IS NULL
		PRINT N'Login ' + @login + N' does not exist on this server; skipped'
	ELSE
	BEGIN
		IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE sid = SUSER_SID(@login))
		BEGIN
			SET @sql = N'CREATE USER ' + QUOTENAME(@login) + N' FOR LOGIN ' + QUOTENAME(@login)
			EXEC(@sql)
		END
		DECLARE @user sysname = (SELECT name FROM sys.database_principals WHERE sid = SUSER_SID(@login))
		IF IS_ROLEMEMBER(N'StructureTypeEditor', @user) = 0
		BEGIN
			SET @sql = N'ALTER ROLE [StructureTypeEditor] ADD MEMBER ' + QUOTENAME(@user)
			EXEC(@sql)
		END
	END
	FETCH NEXT FROM logins INTO @login
END
CLOSE logins
DEALLOCATE logins
GO

/********************************************************************************************************************
 Seed an empty catalog from every listed member that exists, IDs kept (review q002046, James 2026-12-15):
 - Each type ID takes its row from SEED_DATABASE, or from the first member (by name) that has it.
 - Parent: a type whose parent is missing or a top-level type (a type with no parent) in that row takes the deeper
   parent another member gives it, when exactly one such parent exists ("Any type with a parent, preserve the parent
   in other volumes").
 - Notes: every distinct non-empty text across the members is kept, the chosen row's first, one per line ("Any notes
   are preserved as well, regardless of which volume they are in"); 263 GJ Endo takes the text James chose instead
   (review q002052).
 - Code, colour and every other field: the chosen row's (RC1's colours win, review q002051).
 - A member's row whose name differs from the chosen row's is reported; DBVersion 112 replaces it in that member if
   nothing there uses it (review q002047), and stops otherwise.
 - Structure templates: one row per distinct name, type and tags among the members, with new IDs.
 Then the IDENTITY columns move past the highest ID any member uses, so a new type never takes an ID some volume
 already has.
********************************************************************************************************************/
IF NOT EXISTS (SELECT 1 FROM dbo.StructureType)
BEGIN
	DECLARE @seed sysname = N'$(SEED_DATABASE)', @db sysname, @sql nvarchar(max), @order int = 0
	IF @seed <> N'none' AND DB_ID(@seed) IS NULL
		RAISERROR(N'SEED_DATABASE %s does not exist on this server; the members are seeded without a preferred one.', 10, 1, @seed)

	CREATE TABLE #Rows (Db sysname NOT NULL, Pref int NOT NULL, ID bigint NOT NULL, ParentID bigint NULL,
		Name nvarchar(128) COLLATE DATABASE_DEFAULT NOT NULL, Notes nvarchar(max) NULL,
		MarkupType nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL, Tags xml NULL, StructureTags xml NULL, Abstract bit NOT NULL,
		Color int NOT NULL, Code nvarchar(16) COLLATE DATABASE_DEFAULT NOT NULL, HotKey char(1) COLLATE DATABASE_DEFAULT NOT NULL,
		Username nvarchar(254) COLLATE DATABASE_DEFAULT NOT NULL, LastModified datetime NOT NULL, Created datetime NOT NULL)
	CREATE TABLE #Templates (Db sysname NOT NULL, Pref int NOT NULL, ID bigint NOT NULL, Name char(64) COLLATE DATABASE_DEFAULT NOT NULL,
		StructureTypeID bigint NOT NULL, StructureTags nvarchar(max) COLLATE DATABASE_DEFAULT NOT NULL)

	DECLARE members CURSOR LOCAL FAST_FORWARD FOR
		SELECT Name FROM dbo.MemberDatabase WHERE DB_ID(Name) IS NOT NULL ORDER BY CASE WHEN Name = @seed THEN 0 ELSE 1 END, Name
	OPEN members
	FETCH NEXT FROM members INTO @db
	WHILE @@FETCH_STATUS = 0
	BEGIN
		SET @sql = N'INSERT INTO #Rows SELECT @db, @order, ID, ParentID, RTRIM(Name), CAST(Notes AS nvarchar(max)), RTRIM(MarkupType),
			Tags, StructureTags, Abstract, Color, RTRIM(Code), HotKey, Username, LastModified, Created FROM ' + QUOTENAME(@db) + N'.dbo.StructureType;
		INSERT INTO #Templates SELECT @db, @order, ID, Name, StructureTypeID, CAST(StructureTags AS nvarchar(max)) FROM ' + QUOTENAME(@db) + N'.dbo.StructureTemplates;'
		EXEC sp_executesql @sql, N'@db sysname, @order int', @db = @db, @order = @order
		SET @order += 1
		FETCH NEXT FROM members INTO @db
	END
	CLOSE members
	DEALLOCATE members

	;WITH chosen AS (SELECT *, ROW_NUMBER() OVER (PARTITION BY ID ORDER BY Pref) AS rn FROM #Rows)
	SELECT ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code, HotKey, Username, LastModified, Created, Db
	INTO #Chosen FROM chosen WHERE rn = 1

	SET IDENTITY_INSERT dbo.StructureType ON
	INSERT INTO dbo.StructureType (ID, ParentID, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code,
		HotKey, Username, LastModified, Created)
	SELECT ID, NULL, Name, Notes, MarkupType, Tags, StructureTags, Abstract, Color, Code, HotKey, Username, LastModified, Created
	FROM #Chosen
	SET IDENTITY_INSERT dbo.StructureType OFF

	UPDATE c SET ParentID = ch.ParentID FROM dbo.StructureType c JOIN #Chosen ch ON ch.ID = c.ID
	WHERE ch.ParentID IS NOT NULL AND EXISTS (SELECT 1 FROM dbo.StructureType p WHERE p.ID = ch.ParentID)

	/* Deeper parents from the other members, for types whose chosen parent is missing or top-level. */
	;WITH deeper AS (
		SELECT r.ID, r.ParentID FROM #Rows r
		JOIN dbo.StructureType c ON c.ID = r.ID
		JOIN dbo.StructureType p ON p.ID = r.ParentID AND p.ParentID IS NOT NULL
		LEFT JOIN dbo.StructureType cp ON cp.ID = c.ParentID
		WHERE r.Name = c.Name AND r.ParentID <> ISNULL(c.ParentID, -1) AND (c.ParentID IS NULL OR cp.ParentID IS NULL)
		GROUP BY r.ID, r.ParentID),
	single AS (SELECT ID, MIN(ParentID) AS ParentID FROM deeper GROUP BY ID HAVING COUNT(*) = 1)
	UPDATE c SET ParentID = s.ParentID FROM dbo.StructureType c JOIN single s ON s.ID = c.ID
	PRINT N'Parents taken from another member: ' + CAST(@@ROWCOUNT AS nvarchar(20))

	/* Notes: the chosen row's text first, then each other distinct non-empty text. */
	;WITH texts AS (
		SELECT r.ID, LTRIM(RTRIM(REPLACE(r.Notes, NCHAR(13), N''))) AS Text, MIN(r.Pref) AS Pref FROM #Rows r JOIN dbo.StructureType c ON c.ID = r.ID
		WHERE r.Name = c.Name AND LTRIM(RTRIM(ISNULL(r.Notes, N''))) <> N''
		GROUP BY r.ID, LTRIM(RTRIM(REPLACE(r.Notes, NCHAR(13), N'')))),
	merged AS (
		SELECT ID, STUFF((SELECT NCHAR(13) + NCHAR(10) + t2.Text FROM texts t2 WHERE t2.ID = t.ID ORDER BY t2.Pref, t2.Text
			FOR XML PATH(''), TYPE).value('.', 'nvarchar(max)'), 1, 2, N'') AS Notes
		FROM texts t GROUP BY ID)
	UPDATE c SET Notes = m.Notes FROM dbo.StructureType c JOIN merged m ON m.ID = c.ID
	WHERE ISNULL(c.Notes, N'') <> m.Notes

	/* 263 GJ Endo: the members' two notes are replaced by the text James chose (review q002052, 2026-12-16). */
	UPDATE dbo.StructureType SET Notes = N'Use for scar, bleb, and bud stages' WHERE ID = 263 AND Name = N'GJ Endo'

	DECLARE @renamed nvarchar(max) = NULL
	SELECT @renamed = ISNULL(@renamed + N', ', N'') + r.Db + N' ' + CAST(r.ID AS nvarchar(20)) + N' ' + r.Name + N' (catalog: ' + c.Name + N')'
	FROM #Rows r JOIN dbo.StructureType c ON c.ID = r.ID WHERE r.Name <> c.Name
	IF @renamed IS NOT NULL
		PRINT N'Member rows whose ID names another type in the catalog (DBVersion 112 replaces them if unused): ' + @renamed

	INSERT INTO dbo.StructureTemplates (Name, StructureTypeID, StructureTags)
	SELECT t.Name, t.StructureTypeID, t.StructureTags
	FROM #Templates t
	JOIN #Rows r ON r.Db = t.Db AND r.ID = t.StructureTypeID
	JOIN dbo.StructureType c ON c.ID = t.StructureTypeID AND c.Name = r.Name
	GROUP BY t.Name, t.StructureTypeID, t.StructureTags
	ORDER BY MIN(t.Pref), MIN(t.ID)

	DECLARE @types int = (SELECT COUNT(*) FROM dbo.StructureType), @templates int = (SELECT COUNT(*) FROM dbo.StructureTemplates)
	PRINT N'Seeded ' + CAST(@types AS nvarchar(20)) + N' types, ' + CAST(@templates AS nvarchar(20)) + N' templates'
END
GO

/********************************************************************************************************************
 Permitted structure links, on every run, whether the catalog is new or already in use. DBVersion 112 replaces a
 member's rules with the catalog's, and the gRPC server refuses a new link whose type pair has no rule. So the catalog
 takes, from each member that has not joined yet (Ready = 0):
 - the rules someone added there, and
 - every type pair its stored structure links already use, so no pair in use is left unpermitted.
 Both only where the two types carry the catalog's names there. A new rule is Bidirectional if any of these members
 says so. A rule the catalog already has is never changed or removed. A new rule is also copied to the members that
 have joined. A member that has joined is not read: its rules are the catalog's.
********************************************************************************************************************/
DROP TABLE IF EXISTS #Rule
CREATE TABLE #Rule (SourceTypeID bigint NOT NULL, TargetTypeID bigint NOT NULL, Bidirectional bit NOT NULL)
DECLARE @db sysname, @sql nvarchar(max)
DECLARE waiting CURSOR LOCAL FAST_FORWARD FOR
	SELECT Name FROM dbo.MemberDatabase WHERE Ready = 0 AND HAS_DBACCESS(Name) = 1 ORDER BY Name
OPEN waiting
FETCH NEXT FROM waiting INTO @db
WHILE @@FETCH_STATUS = 0
BEGIN
	SET @sql = REPLACE(N'
WITH used AS (
	SELECT S.TypeID AS SourceTypeID, T.TypeID AS TargetTypeID, MAX(CAST(L.Bidirectional AS int)) AS Bidirectional
	FROM {db}.dbo.StructureLink L
	JOIN {db}.dbo.Structure S ON S.ID = L.SourceID
	JOIN {db}.dbo.Structure T ON T.ID = L.TargetID
	GROUP BY S.TypeID, T.TypeID),
rules AS (
	SELECT SourceTypeID, TargetTypeID, CAST(Bidirectional AS int) AS Bidirectional FROM {db}.dbo.PermittedStructureLink
	UNION ALL
	SELECT SourceTypeID, TargetTypeID, Bidirectional FROM used u
	WHERE NOT EXISTS (SELECT 1 FROM {db}.dbo.PermittedStructureLink p
					  WHERE p.SourceTypeID = u.SourceTypeID AND p.TargetTypeID = u.TargetTypeID))
INSERT INTO #Rule (SourceTypeID, TargetTypeID, Bidirectional)
SELECT r.SourceTypeID, r.TargetTypeID, r.Bidirectional
FROM rules r
JOIN {db}.dbo.StructureType ms ON ms.ID = r.SourceTypeID
JOIN {db}.dbo.StructureType mt ON mt.ID = r.TargetTypeID
JOIN dbo.StructureType cs ON cs.ID = ms.ID AND cs.Name = RTRIM(ms.Name) COLLATE DATABASE_DEFAULT
JOIN dbo.StructureType ct ON ct.ID = mt.ID AND ct.Name = RTRIM(mt.Name) COLLATE DATABASE_DEFAULT', N'{db}', QUOTENAME(@db))
	EXEC sp_executesql @sql
	FETCH NEXT FROM waiting INTO @db
END
CLOSE waiting
DEALLOCATE waiting

/* Once only, so removing one of these rules later is not undone: Conventional (34), Ribbon (73) and BC Conventional
   (189) synapses may link to Glial Adjacency (267), as requested in #ai-requests 1793299387.994199. It waits for a
   catalog that has the types. */
DECLARE @glial bit = 0
IF NOT EXISTS (SELECT 1 FROM dbo.DBVersion WHERE DBVersionID = 2) AND EXISTS (SELECT 1 FROM dbo.StructureType WHERE ID = 267 AND Name = N'Glial Adjacency')
BEGIN
	SET @glial = 1
	PRINT N'VikingShared 2: Conventional, Ribbon and BC Conventional synapses may link to Glial Adjacency'
	INSERT INTO #Rule (SourceTypeID, TargetTypeID, Bidirectional)
	SELECT ID, 267, 0 FROM dbo.StructureType WHERE ID IN (34, 73, 189)
END

DECLARE @source bigint, @target bigint, @bidirectional bit, @added int = 0
DECLARE additions CURSOR LOCAL STATIC FOR
	SELECT r.SourceTypeID, r.TargetTypeID, CAST(MAX(CAST(r.Bidirectional AS int)) AS bit) FROM #Rule r
	WHERE NOT EXISTS (SELECT 1 FROM dbo.PermittedStructureLink p WHERE p.SourceTypeID = r.SourceTypeID AND p.TargetTypeID = r.TargetTypeID)
	GROUP BY r.SourceTypeID, r.TargetTypeID
	ORDER BY r.SourceTypeID, r.TargetTypeID
OPEN additions
FETCH NEXT FROM additions INTO @source, @target, @bidirectional
WHILE @@FETCH_STATUS = 0
BEGIN
	BEGIN TRANSACTION
	INSERT INTO dbo.PermittedStructureLink (SourceTypeID, TargetTypeID, Bidirectional) VALUES (@source, @target, @bidirectional)
	EXEC sp_set_session_context N'Viking.StructureTypeSync', 1
	EXEC dbo.Shared_Fanout N'PermittedStructureLink', @SourceTypeID = @source, @TargetTypeID = @target
	EXEC sp_set_session_context N'Viking.StructureTypeSync', NULL
	COMMIT TRANSACTION
	SET @added += 1
	FETCH NEXT FROM additions INTO @source, @target, @bidirectional
END
CLOSE additions
DEALLOCATE additions
IF @glial = 1
	INSERT INTO dbo.DBVersion VALUES (2, N'Synapse types 34, 73 and 189 may link to Glial Adjacency (267)', getdate(), USER_ID())
DROP TABLE #Rule
DECLARE @links int = (SELECT COUNT(*) FROM dbo.PermittedStructureLink)
PRINT N'Permitted structure links: ' + CAST(@added AS nvarchar(20)) + N' added, ' + CAST(@links AS nvarchar(20)) + N' in the catalog'
GO

DECLARE @max bigint = ISNULL((SELECT MAX(ID) FROM dbo.StructureType), 0), @n bigint, @db sysname, @sql nvarchar(max)
DECLARE members CURSOR LOCAL FAST_FORWARD FOR SELECT Name FROM dbo.MemberDatabase WHERE DB_ID(Name) IS NOT NULL
OPEN members
FETCH NEXT FROM members INTO @db
WHILE @@FETCH_STATUS = 0
BEGIN
	SET @sql = N'SELECT @n = MAX(ID) FROM ' + QUOTENAME(@db) + N'.dbo.StructureType'
	EXEC sp_executesql @sql, N'@n bigint OUTPUT', @n = @n OUTPUT
	IF @n > @max SET @max = @n
	FETCH NEXT FROM members INTO @db
END
CLOSE members
DEALLOCATE members
IF @max > ISNULL(CAST(IDENT_CURRENT(N'dbo.StructureType') AS bigint), 0)
	DBCC CHECKIDENT (N'dbo.StructureType', RESEED, @max) WITH NO_INFOMSGS
GO
