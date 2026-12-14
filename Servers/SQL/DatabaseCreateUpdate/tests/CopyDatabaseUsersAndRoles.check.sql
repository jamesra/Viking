-- Checks for Test-CopyDatabaseUsersAndRoles.ps1, run in CopyTarget after the copy. Each failure raises an error.
SET NOCOUNT ON;
IF DB_NAME() <> N'CopyTarget' THROW 50000, N'Run the checks in CopyTarget.', 1;

DECLARE @Errors nvarchar(max) = N'';

-- Users and their logins and default schemas (reports does not exist in the target, so dbo).
IF NOT EXISTS (SELECT 1 FROM sys.database_principals p JOIN sys.server_principals s ON s.sid = p.sid
               WHERE p.name = N'svc_reader' AND s.name = N'svc_reader' AND p.default_schema_name = N'dbo')
    SET @Errors += N'svc_reader missing, on the wrong login, or not on schema dbo; ';
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'svc_writer') SET @Errors += N'svc_writer missing; ';
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'svc_disabled') SET @Errors += N'svc_disabled missing; ';
IF EXISTS (SELECT 1 FROM sys.database_principals WHERE name IN (N'svc_gone', N'nologin_user'))
    SET @Errors += N'an orphaned or login-less user was copied; ';

-- Roles and memberships, nested role and fixed roles included.
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'VolumeReaders' AND type = 'R') SET @Errors += N'VolumeReaders missing; ';
IF NOT EXISTS (SELECT 1 FROM sys.database_principals WHERE name = N'NestedRole' AND type = 'R') SET @Errors += N'NestedRole missing; ';
IF (SELECT COUNT(*) FROM sys.database_role_members rm
    JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
    JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id
    WHERE (r.name = N'db_datareader' AND m.name IN (N'svc_reader', N'svc_writer'))
       OR (r.name = N'db_datawriter' AND m.name = N'svc_writer')
       OR (r.name = N'VolumeReaders' AND m.name IN (N'svc_reader', N'NestedRole'))
       OR (r.name = N'AnnotationPowerUser' AND m.name = N'svc_writer')) <> 6
    SET @Errors += N'role memberships differ; ';

-- Permissions: database, schema (with grant option), object DENY, type, and CONNECT taken back from the disabled user.
DECLARE @Perm TABLE (Txt nvarchar(400));
INSERT @Perm
SELECT dp.state + N' ' + dp.permission_name + N' ' + CONVERT(nvarchar(5), dp.class) + N' '
       + ISNULL(CASE dp.class WHEN 1 THEN OBJECT_NAME(dp.major_id) WHEN 3 THEN SCHEMA_NAME(dp.major_id)
                              WHEN 6 THEN TYPE_NAME(dp.major_id) END, N'-') + N' ' + g.name
FROM sys.database_permissions dp JOIN sys.database_principals g ON g.principal_id = dp.grantee_principal_id
WHERE dp.minor_id = 0;

SELECT @Errors += N'missing permission ' + e.Txt + N'; '
FROM (VALUES (N'G EXECUTE 0 - svc_writer'), (N'G EXECUTE 0 - AnnotationPowerUser'), (N'G SELECT 0 - AnnotationPowerUser'),
             (N'W SELECT 3 dbo VolumeReaders'), (N'D DELETE 1 Location svc_reader'), (N'G EXECUTE 6 integer_list VolumeReaders'),
             (N'G CONNECT 0 - svc_reader'), (N'G CONNECT 0 - svc_writer')) e(Txt)
WHERE NOT EXISTS (SELECT 1 FROM @Perm p WHERE p.Txt = e.Txt);

IF EXISTS (SELECT 1 FROM @Perm WHERE Txt = N'G CONNECT 0 - svc_disabled')
    SET @Errors += N'svc_disabled can connect; ';
IF EXISTS (SELECT 1 FROM sys.database_permissions WHERE minor_id <> 0)
    SET @Errors += N'a column permission was copied; ';
IF EXISTS (SELECT 1 FROM sys.schemas WHERE name = N'reports')
    SET @Errors += N'schema reports was created; ';

IF @Errors <> N''
BEGIN
    DECLARE @Msg nvarchar(2048) = LEFT(N'CopyDatabaseUsersAndRoles check failed: ' + @Errors, 2048);
    THROW 50001, @Msg, 1;
END
PRINT N'CopyDatabaseUsersAndRoles checks passed.';
