SET NOCOUNT ON;

SELECT
    DB_NAME() AS DatabaseName,
    CONNECTIONPROPERTY('auth_scheme') AS AuthenticationScheme,
    compatibility_level AS CompatibilityLevel,
    is_read_committed_snapshot_on AS ReadCommittedSnapshotEnabled
FROM sys.databases
WHERE database_id = DB_ID();

IF COALESCE(HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'VIEW DEFINITION'), 0) <> 1
    THROW 50001, 'VIEW DEFINITION is required to distinguish missing migration history from hidden metadata.', 1;

SELECT COUNT_BIG(*) AS UserTableCount FROM sys.tables WHERE is_ms_shipped = 0;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL
    SELECT N'No EF migration history table' AS MigrationHistoryState;
ELSE
    EXEC sp_executesql N'SELECT MigrationId FROM dbo.__EFMigrationsHistory ORDER BY MigrationId;';
