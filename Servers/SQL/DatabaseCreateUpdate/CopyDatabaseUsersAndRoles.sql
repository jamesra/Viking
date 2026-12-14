/**** Gives a new volume database the same users, roles, role memberships and permissions as an existing volume's
**** database on the same SQL Server, so the services that use the existing volume can use the new one. Run it after
**** CreateUpdateDatabase.sql has made the new database. It is run unedited; it takes two sqlcmd variables
**** (sqlcmd -v NAME=value, or in SSMS Query > SQLCMD Mode with :setvar NAME value at the very top):
****   $(SOURCE_DATABASE_NAME) = the existing volume's database, only read (e.g. RC1)
****   $(DATABASE_NAME)        = the new database, written (e.g. RC3), the same name CreateUpdateDatabase.sql was given
**** Example: sqlcmd -S <server> -E -I -b -i CopyDatabaseUsersAndRoles.sql -v SOURCE_DATABASE_NAME=RC1 DATABASE_NAME=RC3
**** It needs a login that may create users and grant permissions in the new database (sysadmin, or db_owner there).
****
**** What it copies into the new database:
****   - database roles (CREATE ROLE) that the new database lacks;
****   - users mapped to a SQL login, Windows login or Windows group on this server (CREATE USER ... FOR LOGIN), with
****     their default schema; a user whose login is not on this server is skipped and listed;
****   - role memberships, fixed roles (db_datareader, db_datawriter, db_owner, ...) included;
****   - GRANT, GRANT WITH GRANT OPTION and DENY on the database, on schemas, on objects and on types, for every user and
****     role, public included, when the new database has the securable. Column permissions and other classes are
****     skipped and listed.
**** What it already finds in the new database (the users and roles CreateUpdateDatabase.sql made, permissions it
**** granted) it leaves alone.
****
**** It refuses, changing nothing, when a variable is missing, either database is missing, both names are the same, the
**** new database has no dbo.DBVersion (not made by CreateUpdateDatabase.sql), or the new database already has users
**** other than the ones CreateUpdateDatabase.sql makes (security, Matlab, Network Service, and cdc from change data
**** capture). The last check stops it
**** writing into an existing volume when the two names are swapped.
**** Everything it changes is in one transaction: an error rolls all of it back. It prints each statement it runs, then
**** what it skipped and why.
*/
SET NOCOUNT ON;
SET XACT_ABORT ON;

DECLARE @Source sysname = N'$(SOURCE_DATABASE_NAME)';
DECLARE @Target sysname = N'$(DATABASE_NAME)';

/* An unset sqlcmd variable stays as its reference text, a name starting with a dollar sign and a bracket. */
IF LEFT(@Source, 2) = N'$' + N'(' OR LEFT(@Target, 2) = N'$' + N'('
    THROW 50000, N'Set the sqlcmd variables SOURCE_DATABASE_NAME and DATABASE_NAME (sqlcmd -v, or :setvar in SQLCMD mode). Nothing was changed.', 1;
IF DB_ID(@Source) IS NULL
    THROW 50001, N'The SOURCE_DATABASE_NAME database does not exist. Nothing was changed.', 1;
IF DB_ID(@Target) IS NULL
    THROW 50002, N'The DATABASE_NAME database does not exist; make it with CreateUpdateDatabase.sql first. Nothing was changed.', 1;
IF DB_ID(@Source) = DB_ID(@Target)
    THROW 50003, N'SOURCE_DATABASE_NAME and DATABASE_NAME are the same database. Nothing was changed.', 1;
IF OBJECT_ID(QUOTENAME(@Target) + N'.dbo.DBVersion', N'U') IS NULL
    THROW 50004, N'The DATABASE_NAME database has no dbo.DBVersion, so CreateUpdateDatabase.sql did not make it. Nothing was changed.', 1;

/* sp_executesql called through a database's name runs in that database, so the catalog views and OBJECT_NAME,
   SCHEMA_NAME, ... below read the database the statement is run in. */
DECLARE @SourceExec nvarchar(300) = QUOTENAME(@Source) + N'.sys.sp_executesql';
DECLARE @TargetExec nvarchar(300) = QUOTENAME(@Target) + N'.sys.sp_executesql';

CREATE TABLE #Principal (Side char(1) NOT NULL, name sysname NOT NULL, type char(1) NOT NULL,
    authentication_type int NULL, default_schema_name sysname NULL, is_fixed_role bit NOT NULL, login_name sysname NULL);
CREATE TABLE #Member (Side char(1) NOT NULL, role_name sysname NOT NULL, member_name sysname NOT NULL);
CREATE TABLE #Perm (Side char(1) NOT NULL, class int NOT NULL, minor_id int NOT NULL, state char(1) NOT NULL,
    permission_name nvarchar(128) NOT NULL, grantee sysname NOT NULL, schema_name sysname NULL, securable_name sysname NULL);
CREATE TABLE #Securable (Side char(1) NOT NULL, class int NOT NULL, schema_name sysname NOT NULL, securable_name sysname NULL);
CREATE TABLE #Plan (Seq int IDENTITY(1, 1) NOT NULL, Step int NOT NULL, Statement nvarchar(max) NOT NULL);
CREATE TABLE #Skipped (Kind nvarchar(20) NOT NULL, Name nvarchar(600) NOT NULL, Reason nvarchar(200) NOT NULL);

/* The same reads in each database; Side is S for the source and T for the target. */
DECLARE @Collect nvarchar(max) = N'
INSERT #Principal (Side, name, type, authentication_type, default_schema_name, is_fixed_role, login_name)
SELECT @Side, p.name, p.type, p.authentication_type, p.default_schema_name, p.is_fixed_role, sp.name
FROM sys.database_principals p
LEFT JOIN sys.server_principals sp ON p.type IN (''S'', ''U'', ''G'') AND sp.sid = p.sid;

INSERT #Member (Side, role_name, member_name)
SELECT @Side, r.name, m.name
FROM sys.database_role_members rm
JOIN sys.database_principals r ON r.principal_id = rm.role_principal_id
JOIN sys.database_principals m ON m.principal_id = rm.member_principal_id;

INSERT #Perm (Side, class, minor_id, state, permission_name, grantee, schema_name, securable_name)
SELECT @Side, dp.class, dp.minor_id, dp.state, dp.permission_name, g.name,
    CASE dp.class WHEN 1 THEN OBJECT_SCHEMA_NAME(dp.major_id) WHEN 3 THEN SCHEMA_NAME(dp.major_id)
                  WHEN 6 THEN (SELECT SCHEMA_NAME(t.schema_id) FROM sys.types t WHERE t.user_type_id = dp.major_id) END,
    CASE dp.class WHEN 1 THEN OBJECT_NAME(dp.major_id)
                  WHEN 6 THEN (SELECT t.name FROM sys.types t WHERE t.user_type_id = dp.major_id) END
FROM sys.database_permissions dp
JOIN sys.database_principals g ON g.principal_id = dp.grantee_principal_id;

INSERT #Securable (Side, class, schema_name, securable_name)
SELECT @Side, 1, SCHEMA_NAME(o.schema_id), o.name FROM sys.objects o
UNION ALL SELECT @Side, 3, s.name, NULL FROM sys.schemas s
UNION ALL SELECT @Side, 6, SCHEMA_NAME(t.schema_id), t.name FROM sys.types t WHERE t.is_user_defined = 1;';

EXEC @SourceExec @Collect, N'@Side char(1)', @Side = 'S';
EXEC @TargetExec @Collect, N'@Side char(1)', @Side = 'T';

/* Built-in principals every database has, and cdc, which change data capture makes; never created, and their
   permissions are left as they are. */
DECLARE @BuiltIn TABLE (name sysname PRIMARY KEY);
INSERT @BuiltIn VALUES (N'dbo'), (N'guest'), (N'INFORMATION_SCHEMA'), (N'sys'), (N'cdc');

/* Refuse a target that already has users of its own: it is not a new database, or the names are swapped. */
DECLARE @Existing nvarchar(max) = (
    SELECT STRING_AGG(CONVERT(nvarchar(max), QUOTENAME(p.name)), N', ')
    FROM #Principal p
    WHERE p.Side = 'T' AND p.type NOT IN ('R', 'A')
      AND p.name NOT IN (SELECT name FROM @BuiltIn)
      AND p.name NOT IN (N'security', N'Matlab', N'Network Service'));
IF @Existing IS NOT NULL
BEGIN
    DECLARE @Refusal nvarchar(2048) = LEFT(N'The DATABASE_NAME database already has users that CreateUpdateDatabase.sql does not make ('
        + @Existing + N'), so it is not a new database, or SOURCE_DATABASE_NAME and DATABASE_NAME are swapped. Nothing was changed.', 2048);
    THROW 50005, @Refusal, 1;
END

/* Step 1: roles the target lacks. Application roles need a password, so they are listed instead. */
INSERT #Plan (Step, Statement)
SELECT 1, N'CREATE ROLE ' + QUOTENAME(s.name)
FROM #Principal s
WHERE s.Side = 'S' AND s.type = 'R' AND s.is_fixed_role = 0 AND s.name <> N'public'
  AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
ORDER BY s.name;

INSERT #Skipped (Kind, Name, Reason)
SELECT N'role', s.name, N'application role: create it by hand, it needs a password'
FROM #Principal s
WHERE s.Side = 'S' AND s.type = 'A' AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name);

/* Step 2: users the target lacks, for a login on this server. The default schema is kept when the target has it. */
INSERT #Plan (Step, Statement)
SELECT 2, N'CREATE USER ' + QUOTENAME(s.name) + N' FOR LOGIN ' + QUOTENAME(s.login_name)
    + CASE WHEN s.default_schema_name IS NOT NULL
                AND EXISTS (SELECT 1 FROM #Securable x WHERE x.Side = 'T' AND x.class = 3 AND x.schema_name = s.default_schema_name)
           THEN N' WITH DEFAULT_SCHEMA = ' + QUOTENAME(s.default_schema_name) ELSE N'' END
FROM #Principal s
WHERE s.Side = 'S' AND s.type IN ('S', 'U', 'G') AND s.authentication_type IN (1, 3) AND s.login_name IS NOT NULL
  AND s.name NOT IN (SELECT name FROM @BuiltIn)
  AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
ORDER BY s.name;

INSERT #Skipped (Kind, Name, Reason)
SELECT N'default schema', s.name + N' ' + QUOTENAME(s.default_schema_name),
    N'the new database has no such schema, so the user gets dbo'
FROM #Principal s
WHERE s.Side = 'S' AND s.type IN ('S', 'U', 'G') AND s.authentication_type IN (1, 3) AND s.login_name IS NOT NULL
  AND s.name NOT IN (SELECT name FROM @BuiltIn) AND s.default_schema_name IS NOT NULL
  AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
  AND NOT EXISTS (SELECT 1 FROM #Securable x WHERE x.Side = 'T' AND x.class = 3 AND x.schema_name = s.default_schema_name);

INSERT #Skipped (Kind, Name, Reason)
SELECT N'user', s.name,
    CASE WHEN s.type NOT IN ('S', 'U', 'G') THEN N'user type ' + s.type + N' (certificate, key, contained or external): create it by hand'
         WHEN s.authentication_type NOT IN (1, 3) THEN N'user without a server login: create it by hand'
         ELSE N'its login is not on this server' END
FROM #Principal s
WHERE s.Side = 'S' AND s.type NOT IN ('R', 'A')
  AND s.name NOT IN (SELECT name FROM @BuiltIn)
  AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
  AND NOT (s.type IN ('S', 'U', 'G') AND s.authentication_type IN (1, 3) AND s.login_name IS NOT NULL);

/* The principals the target will have once the plan has run. */
DECLARE @Final TABLE (name sysname PRIMARY KEY);
INSERT @Final SELECT name FROM #Principal WHERE Side = 'T';
INSERT @Final
SELECT s.name FROM #Principal s
WHERE s.Side = 'S' AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
  AND ((s.type = 'R' AND s.is_fixed_role = 0 AND s.name <> N'public')
       OR (s.type IN ('S', 'U', 'G') AND s.authentication_type IN (1, 3) AND s.login_name IS NOT NULL
           AND s.name NOT IN (SELECT name FROM @BuiltIn)));

/* Step 3: CREATE USER grants CONNECT; take it back from a new user that has no CONNECT in the source (a disabled
   account). A DENY CONNECT in the source is copied with the other permissions in step 5. */
INSERT #Plan (Step, Statement)
SELECT 3, N'REVOKE CONNECT FROM ' + QUOTENAME(s.name)
FROM #Principal s
WHERE s.Side = 'S' AND s.type IN ('S', 'U', 'G') AND s.authentication_type IN (1, 3) AND s.login_name IS NOT NULL
  AND s.name NOT IN (SELECT name FROM @BuiltIn)
  AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = s.name)
  AND NOT EXISTS (SELECT 1 FROM #Perm p WHERE p.Side = 'S' AND p.class = 0 AND p.grantee = s.name
                  AND p.permission_name = N'CONNECT' AND p.state IN ('G', 'W'))
ORDER BY s.name;

/* Step 4: role memberships the target lacks, when it will have both the role and the member. */
INSERT #Plan (Step, Statement)
SELECT 4, N'ALTER ROLE ' + QUOTENAME(m.role_name) + N' ADD MEMBER ' + QUOTENAME(m.member_name)
FROM #Member m
WHERE m.Side = 'S' AND m.member_name NOT IN (SELECT name FROM @BuiltIn)
  AND m.role_name IN (SELECT name FROM @Final) AND m.member_name IN (SELECT name FROM @Final)
  AND NOT EXISTS (SELECT 1 FROM #Member t WHERE t.Side = 'T' AND t.role_name = m.role_name AND t.member_name = m.member_name)
ORDER BY m.role_name, m.member_name;

/* Step 5: permissions the target lacks, for the principals it will have and the securables it has. public's grants
   on the system views (schemas sys and INFORMATION_SCHEMA) are in every database and are not catalogued objects, so
   they are left out. */
INSERT #Plan (Step, Statement)
SELECT 5, CASE p.state WHEN 'D' THEN N'DENY ' ELSE N'GRANT ' END + p.permission_name
    + CASE p.class WHEN 0 THEN N''
                   WHEN 1 THEN N' ON OBJECT::' + QUOTENAME(p.schema_name) + N'.' + QUOTENAME(p.securable_name)
                   WHEN 3 THEN N' ON SCHEMA::' + QUOTENAME(p.schema_name)
                   WHEN 6 THEN N' ON TYPE::' + QUOTENAME(p.schema_name) + N'.' + QUOTENAME(p.securable_name) END
    + N' TO ' + QUOTENAME(p.grantee)
    + CASE p.state WHEN 'W' THEN N' WITH GRANT OPTION' ELSE N'' END
FROM #Perm p
WHERE p.Side = 'S' AND p.state IN ('G', 'W', 'D') AND p.class IN (0, 1, 3, 6) AND p.minor_id = 0
  AND ISNULL(p.schema_name, N'') NOT IN (N'sys', N'INFORMATION_SCHEMA')
  AND p.grantee IN (SELECT name FROM @Final) AND p.grantee NOT IN (SELECT name FROM @BuiltIn)
  -- CREATE USER already grants CONNECT to the users step 2 makes.
  AND NOT (p.class = 0 AND p.permission_name = N'CONNECT' AND p.state = 'G'
           AND NOT EXISTS (SELECT 1 FROM #Principal t WHERE t.Side = 'T' AND t.name = p.grantee))
  AND (p.class = 0 OR EXISTS (SELECT 1 FROM #Securable x WHERE x.Side = 'T' AND x.class = p.class
                              AND x.schema_name = p.schema_name AND ISNULL(x.securable_name, N'') = ISNULL(p.securable_name, N'')))
  AND NOT EXISTS (SELECT 1 FROM #Perm t WHERE t.Side = 'T' AND t.class = p.class AND t.minor_id = 0 AND t.state = p.state
                  AND t.permission_name = p.permission_name AND t.grantee = p.grantee
                  AND ISNULL(t.schema_name, N'') = ISNULL(p.schema_name, N'')
                  AND ISNULL(t.securable_name, N'') = ISNULL(p.securable_name, N''))
ORDER BY p.grantee, p.class, p.schema_name, p.securable_name, p.permission_name;

INSERT #Skipped (Kind, Name, Reason)
SELECT N'permission',
    p.state + N' ' + p.permission_name + N' class ' + CONVERT(nvarchar(10), p.class)
        + ISNULL(N' ' + QUOTENAME(p.schema_name), N'') + ISNULL(N'.' + QUOTENAME(p.securable_name), N'')
        + N' TO ' + QUOTENAME(p.grantee),
    CASE WHEN p.class NOT IN (0, 1, 3, 6) THEN N'permission class not copied: grant it by hand'
         WHEN p.minor_id <> 0 THEN N'column permission: grant it by hand'
         ELSE N'the new database has no such securable' END
FROM #Perm p
WHERE p.Side = 'S' AND p.state IN ('G', 'W', 'D')
  AND ISNULL(p.schema_name, N'') NOT IN (N'sys', N'INFORMATION_SCHEMA')
  AND p.grantee IN (SELECT name FROM @Final) AND p.grantee NOT IN (SELECT name FROM @BuiltIn)
  AND (p.class NOT IN (0, 1, 3, 6) OR p.minor_id <> 0
       OR (p.class <> 0 AND NOT EXISTS (SELECT 1 FROM #Securable x WHERE x.Side = 'T' AND x.class = p.class
                                        AND x.schema_name = p.schema_name AND ISNULL(x.securable_name, N'') = ISNULL(p.securable_name, N''))));

/* Run the plan in the target, all or nothing. */
DECLARE @Statement nvarchar(max), @Count int = (SELECT COUNT(*) FROM #Plan);
PRINT N'Copying users and roles from ' + QUOTENAME(@Source) + N' to ' + QUOTENAME(@Target) + N': '
    + CONVERT(nvarchar(10), @Count) + N' statements.';

BEGIN TRY
    BEGIN TRANSACTION;
    DECLARE PlanCursor CURSOR LOCAL FAST_FORWARD FOR SELECT Statement FROM #Plan ORDER BY Step, Seq;
    OPEN PlanCursor;
    FETCH NEXT FROM PlanCursor INTO @Statement;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        PRINT @Statement;
        EXEC @TargetExec @Statement;
        FETCH NEXT FROM PlanCursor INTO @Statement;
    END
    CLOSE PlanCursor;
    DEALLOCATE PlanCursor;
    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    PRINT N'Failed at: ' + ISNULL(@Statement, N'(before the first statement)');
    PRINT N'Everything was rolled back; nothing was changed.';
    THROW;
END CATCH

DECLARE @Done nvarchar(400) = (
    SELECT N'Done: ' + CONVERT(nvarchar(10), SUM(CASE WHEN Step = 1 THEN 1 ELSE 0 END)) + N' roles, '
        + CONVERT(nvarchar(10), SUM(CASE WHEN Step = 2 THEN 1 ELSE 0 END)) + N' users, '
        + CONVERT(nvarchar(10), SUM(CASE WHEN Step = 4 THEN 1 ELSE 0 END)) + N' role memberships, '
        + CONVERT(nvarchar(10), SUM(CASE WHEN Step IN (3, 5) THEN 1 ELSE 0 END)) + N' permission changes.'
    FROM #Plan);
PRINT ISNULL(@Done, N'Done: nothing to copy.');

DECLARE @Skip nvarchar(max);
IF EXISTS (SELECT 1 FROM #Skipped)
BEGIN
    PRINT N'Not copied:';
    DECLARE SkipCursor CURSOR LOCAL FAST_FORWARD FOR
        SELECT N'  ' + Kind + N' ' + Name + N': ' + Reason FROM #Skipped ORDER BY Kind, Name;
    OPEN SkipCursor;
    FETCH NEXT FROM SkipCursor INTO @Skip;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        PRINT @Skip;
        FETCH NEXT FROM SkipCursor INTO @Skip;
    END
    CLOSE SkipCursor;
    DEALLOCATE SkipCursor;
END
ELSE
    PRINT N'Nothing was skipped.';

DROP TABLE #Principal, #Member, #Perm, #Securable, #Plan, #Skipped;
