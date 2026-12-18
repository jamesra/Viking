/*
    Install the nightly backups of every Viking volume database on this SQL Server.

    Run once in SSMS on the database host, as sysadmin (SQL Server 2016 SP1 or later). Running it again replaces
    the procedures and the job. It creates:
      - master.dbo.VikingVolumeBackup, which backs up every volume database and deletes expired files;
      - master.dbo.VikingVolumeBackupPrune, the deletion step;
      - the SQL Agent job "Viking volume backups", which runs VikingVolumeBackup every night at 23:45.

    A volume database is an online, read-write user database with dbo.Structure and dbo.Location tables. System
    databases are not included; the System weekly maintenance plan keeps backing them up.

    Each night, per volume database, into <@Root>\<Kind>\<database>\<database>_<Kind>_<yyyyMMdd_HHmm>.bak:
      - first Sunday of the month: Monthly, a full backup, kept @MonthlyMonths months (NULL keeps all);
      - other Sundays:             Weekly, a full backup, kept @WeeklyDays days (a 30-day-old differential can rest on a full 36 days old);
      - Monday to Saturday:        Daily, a differential backup, kept @DailyDays days.
    A differential holds the pages changed since the last full backup, so a restore is the Weekly or Monthly full
    of that week followed by the chosen day's differential. Weeklies are kept longer than dailies so every kept
    differential still has its full. When the last full backup of a database was not taken by this job (none
    yet, or the old maintenance plan's), the Daily run takes a full backup into Weekly instead, so the next
    differentials have a base this job keeps.
    Every backup uses COMPRESSION and CHECKSUM and is checked with RESTORE VERIFYONLY.

    Only files this job wrote (found through msdb backup history) are deleted, only after that database's new
    backup verified, and never the newest file of a kind. A database whose backup fails, or that does not fit in
    the free space (its last backup's size plus 10%), is skipped; the job then fails at the end, which the Agent
    job history and the Windows event log show.

    One-off full backups outside this job must use WITH COPY_ONLY. A plain full becomes the base of the next
    differentials, which then cannot be restored without that file.

    Before running:
      1. Set @Root at the bottom of this script to the folder on the backup drive.
      2. Disable the Daily, Weekly and Monthly maintenance plans' user-database jobs, so the databases are not
         backed up twice. Leave the System plan.
*/
USE master;
GO

-- Deletes this database's files under @prefix that finished before @cutoff, keeping the newest one.
CREATE OR ALTER PROCEDURE dbo.VikingVolumeBackupPrune
    @db     sysname,
    @prefix nvarchar(500),
    @cutoff datetime
AS
BEGIN
    SET NOCOUNT ON;
    DECLARE @old TABLE (path nvarchar(260));
    INSERT @old
    SELECT path FROM (
        SELECT mf.physical_device_name AS path,
               MAX(bs.backup_finish_date) AS finished,
               ROW_NUMBER() OVER (ORDER BY MAX(bs.backup_finish_date) DESC) AS rn
        FROM msdb.dbo.backupset bs
        JOIN msdb.dbo.backupmediafamily mf ON mf.media_set_id = bs.media_set_id
        WHERE bs.database_name = @db AND LEFT(mf.physical_device_name, LEN(@prefix)) = @prefix
        GROUP BY mf.physical_device_name) files
    WHERE rn > 1 AND finished < @cutoff;

    DECLARE @path nvarchar(260);
    DECLARE old CURSOR LOCAL FAST_FORWARD FOR SELECT path FROM @old;
    OPEN old;
    FETCH NEXT FROM old INTO @path;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        -- History keeps files deleted on earlier nights; delete only files still on disk (type 0 = backup file).
        DECLARE @exists int = 0;
        EXEC master.dbo.xp_fileexist @path, @exists OUTPUT;
        IF @exists = 1
            EXEC master.sys.xp_delete_file 0, @path;
        FETCH NEXT FROM old INTO @path;
    END
    CLOSE old; DEALLOCATE old;
END
GO

CREATE OR ALTER PROCEDURE dbo.VikingVolumeBackup
    @Root          nvarchar(260),
    @DailyDays     int = 30,
    @WeeklyDays    int = 37,
    @MonthlyMonths int = 12,
    @Kind          nvarchar(16) = NULL   -- Daily, Weekly or Monthly; NULL picks it from today's date
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @now datetime = GETDATE();
    DECLARE @tonight nvarchar(16) = COALESCE(@Kind, CASE
        WHEN DATENAME(weekday, @now) = N'Sunday' AND DAY(@now) <= 7 THEN N'Monthly'
        WHEN DATENAME(weekday, @now) = N'Sunday' THEN N'Weekly'
        ELSE N'Daily' END);
    DECLARE @stamp nvarchar(13) = FORMAT(@now, N'yyyyMMdd_HHmm');
    DECLARE @failures nvarchar(max) = N'';

    DECLARE @databases TABLE (name sysname PRIMARY KEY);
    DECLARE @db sysname, @sql nvarchar(max), @isVolume bit;
    DECLARE dbs CURSOR LOCAL FAST_FORWARD FOR
        SELECT name FROM sys.databases
        WHERE database_id > 4 AND state_desc = N'ONLINE' AND is_read_only = 0 AND source_database_id IS NULL;
    OPEN dbs;
    FETCH NEXT FROM dbs INTO @db;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        SET @sql = N'SELECT @v = CASE WHEN OBJECT_ID(@s, N''U'') IS NOT NULL AND OBJECT_ID(@l, N''U'') IS NOT NULL THEN 1 ELSE 0 END;';
        DECLARE @structure nvarchar(400) = QUOTENAME(@db) + N'.dbo.Structure';
        DECLARE @location nvarchar(400) = QUOTENAME(@db) + N'.dbo.Location';
        EXEC sp_executesql @sql, N'@s nvarchar(400), @l nvarchar(400), @v bit OUTPUT',
            @s = @structure, @l = @location, @v = @isVolume OUTPUT;
        IF @isVolume = 1 INSERT @databases VALUES (@db);
        FETCH NEXT FROM dbs INTO @db;
    END
    CLOSE dbs; DEALLOCATE dbs;

    DECLARE @drives TABLE (drive nchar(1), mb_free bigint);
    DECLARE work CURSOR LOCAL FAST_FORWARD FOR SELECT name FROM @databases ORDER BY name;
    OPEN work;
    FETCH NEXT FROM work INTO @db;
    WHILE @@FETCH_STATUS = 0
    BEGIN
        DECLARE @thisKind nvarchar(16) = @tonight;

        -- A differential needs a full backup from this job as its base.
        IF @thisKind = N'Daily' AND NOT EXISTS (
            SELECT 1 FROM msdb.dbo.backupset bs
            JOIN msdb.dbo.backupmediafamily mf ON mf.media_set_id = bs.media_set_id
            WHERE bs.backup_set_id = (SELECT MAX(backup_set_id) FROM msdb.dbo.backupset
                                      WHERE database_name = @db AND type = 'D' AND is_copy_only = 0)
              AND (LEFT(mf.physical_device_name, LEN(@Root) + 8) = @Root + N'\Weekly\'
                   OR LEFT(mf.physical_device_name, LEN(@Root) + 9) = @Root + N'\Monthly\'))
            SET @thisKind = N'Weekly';

        DECLARE @folder nvarchar(400) = @Root + N'\' + @thisKind + N'\' + @db;
        DECLARE @prefix nvarchar(500) = @folder + N'\' + @db + N'_' + @thisKind + N'_';
        DECLARE @file nvarchar(500) = @prefix + @stamp + N'.bak';

        BEGIN TRY
            EXEC master.dbo.xp_create_subdir @folder;

            -- Room for the backup: this database's last backup of the same type plus 10%.
            DECLARE @need bigint = (SELECT TOP (1) compressed_backup_size * 11 / 10 FROM msdb.dbo.backupset
                                    WHERE database_name = @db AND type = CASE @thisKind WHEN N'Daily' THEN 'I' ELSE 'D' END
                                    ORDER BY backup_finish_date DESC);
            DELETE @drives;
            INSERT @drives EXEC master.dbo.xp_fixeddrives;
            DECLARE @free bigint = (SELECT mb_free * 1048576 FROM @drives WHERE drive = LEFT(@Root, 1));
            IF @need IS NOT NULL AND @free IS NOT NULL AND @free < @need
                THROW 50001, N'Not enough free space on the backup drive.', 1;

            IF @thisKind = N'Daily'
                BACKUP DATABASE @db TO DISK = @file
                    WITH DIFFERENTIAL, INIT, COMPRESSION, CHECKSUM, NAME = @file, STATS = 10;
            ELSE
                BACKUP DATABASE @db TO DISK = @file
                    WITH INIT, COMPRESSION, CHECKSUM, NAME = @file, STATS = 10;
            RESTORE VERIFYONLY FROM DISK = @file WITH CHECKSUM;

            DECLARE @cutoff datetime = CASE @thisKind
                WHEN N'Daily'  THEN DATEADD(day, -@DailyDays, @now)
                WHEN N'Weekly' THEN DATEADD(day, -@WeeklyDays, @now)
                ELSE DATEADD(month, -@MonthlyMonths, @now) END;
            IF @cutoff IS NOT NULL
                EXEC dbo.VikingVolumeBackupPrune @db, @prefix, @cutoff;
        END TRY
        BEGIN CATCH
            SET @failures += @db + N' (' + @thisKind + N'): ' + ERROR_MESSAGE() + NCHAR(13) + NCHAR(10);
            DECLARE @error nvarchar(2048) = ERROR_MESSAGE();
            RAISERROR(N'%s backup failed: %s', 10, 1, @db, @error) WITH LOG;
        END CATCH

        FETCH NEXT FROM work INTO @db;
    END
    CLOSE work; DEALLOCATE work;

    IF @failures <> N''
    BEGIN
        DECLARE @msg nvarchar(2048) = LEFT(N'Viking volume backups failed: ' + @failures, 2048);
        THROW 50000, @msg, 1;
    END
END
GO

-- The Agent job. Set @Root to the folder on the backup drive before running this script.
DECLARE @Root nvarchar(260) = N'B:\Backups\User';
DECLARE @command nvarchar(max) = N'EXEC master.dbo.VikingVolumeBackup @Root = N''' + REPLACE(@Root, N'''', N'''''') + N''';';

IF EXISTS (SELECT 1 FROM msdb.dbo.sysjobs WHERE name = N'Viking volume backups')
    EXEC msdb.dbo.sp_delete_job @job_name = N'Viking volume backups', @delete_unused_schedule = 1;

EXEC msdb.dbo.sp_add_job
    @job_name = N'Viking volume backups',
    @description = N'Every Viking volume database: daily differential (30 days), weekly full (37 days), monthly full on the first Sunday (12 months). Installed by Viking Servers/SQL/BackupScripts/InstallVikingVolumeBackups.sql.',
    @notify_level_eventlog = 2;   -- write failures to the Windows event log
EXEC msdb.dbo.sp_add_jobstep
    @job_name = N'Viking volume backups',
    @step_name = N'Back up and prune',
    @subsystem = N'TSQL',
    @database_name = N'master',
    @command = @command;
EXEC msdb.dbo.sp_add_jobschedule
    @job_name = N'Viking volume backups',
    @name = N'Nightly 23:45',
    @freq_type = 4, @freq_interval = 1,
    @active_start_time = 234500;
EXEC msdb.dbo.sp_add_jobserver @job_name = N'Viking volume backups';
GO
