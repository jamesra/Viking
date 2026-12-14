-- Setup for Test-CopyDatabaseUsersAndRoles.ps1: gives the throwaway source database CopySource the kinds of users,
-- roles and permissions a volume database has. Runs only in the test's own container, never on a real server.
SET NOCOUNT ON;
SET XACT_ABORT ON;

IF DB_ID(N'CopySource') IS NULL OR DB_ID(N'CopyTarget') IS NULL
    THROW 50000, N'Build CopySource and CopyTarget with CreateUpdateDatabase.sql first.', 1;

-- Logins with random passwords nobody keeps; nothing signs in with them.
DECLARE @Sql nvarchar(max) = N'';
SELECT @Sql += N'CREATE LOGIN ' + QUOTENAME(n) + N' WITH PASSWORD = N''' + CONVERT(nvarchar(36), NEWID()) + N'aA1!'';'
FROM (VALUES (N'svc_reader'), (N'svc_writer'), (N'svc_disabled'), (N'svc_gone')) v(n);
EXEC (@Sql);
GO

USE CopySource;
GO
CREATE SCHEMA reports;
GO
CREATE USER svc_reader FOR LOGIN svc_reader WITH DEFAULT_SCHEMA = reports;
CREATE USER svc_writer FOR LOGIN svc_writer;
CREATE USER svc_disabled FOR LOGIN svc_disabled;
CREATE USER svc_gone FOR LOGIN svc_gone;
CREATE USER nologin_user WITHOUT LOGIN;
CREATE ROLE VolumeReaders;
CREATE ROLE NestedRole;

ALTER ROLE db_datareader ADD MEMBER svc_reader;
ALTER ROLE db_datareader ADD MEMBER svc_writer;
ALTER ROLE db_datawriter ADD MEMBER svc_writer;
ALTER ROLE VolumeReaders ADD MEMBER svc_reader;
ALTER ROLE VolumeReaders ADD MEMBER NestedRole;
ALTER ROLE AnnotationPowerUser ADD MEMBER svc_writer;

GRANT EXECUTE TO svc_writer;
GRANT EXECUTE TO AnnotationPowerUser;
GRANT SELECT TO AnnotationPowerUser;
GRANT SELECT ON SCHEMA::dbo TO VolumeReaders WITH GRANT OPTION;
DENY DELETE ON OBJECT::dbo.Location TO svc_reader;
GRANT SELECT ON OBJECT::dbo.Structure (ID) TO svc_disabled;
GRANT SELECT ON SCHEMA::reports TO svc_reader;
GRANT EXECUTE ON TYPE::dbo.integer_list TO VolumeReaders;
REVOKE CONNECT FROM svc_disabled;
GO

-- svc_gone's login goes away, leaving an orphaned user the copy must skip.
USE master;
DROP LOGIN svc_gone;
GO
PRINT N'Setup done.';
