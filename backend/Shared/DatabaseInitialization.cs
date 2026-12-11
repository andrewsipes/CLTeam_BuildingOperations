using Microsoft.Data.SqlClient;

namespace BuildingOperations.Shared;

public static class DatabaseInitialization
{
    public static string ReadSecret(IConfiguration config, string key)
    {
        var path = config[$"{key}File"];
        return !string.IsNullOrEmpty(path) ? File.ReadAllText(path).TrimEnd('\r', '\n') :
            config[key] ?? throw new InvalidOperationException($"Supply {key} or {key}File from a secret store.");
    }

    public static async Task ProvisionApplicationAsync(IConfiguration config)
    {
        var password = ReadSecret(config, "Database:ApplicationPassword");
        if (password.Length is < 16 or > 128)
            throw new InvalidOperationException("The application database password must contain 16-128 characters.");
        var connectionString = config.GetConnectionString("Operations")
            ?? throw new InvalidOperationException("ConnectionStrings:Operations is required.");
        var settings = new SqlConnectionStringBuilder(connectionString);
        if (string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidOperationException("Provisioning requires an explicit database.");
        await using var connection = new SqlConnection(connectionString);
        await connection.OpenAsync();
        await using var command = connection.CreateCommand();
        command.CommandText = """
            IF NOT EXISTS (SELECT 1 FROM sys.server_principals WHERE name = N'buildingops_app')
            BEGIN
                DECLARE @sql nvarchar(max) = N'CREATE LOGIN [buildingops_app] WITH PASSWORD = ' +
                    QUOTENAME(@password, '''') + N', CHECK_POLICY = ON';
                EXEC sys.sp_executesql @sql;
            END;
            IF DATABASE_PRINCIPAL_ID(N'buildingops_app') IS NULL
                CREATE USER [buildingops_app] FOR LOGIN [buildingops_app];
            GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::dbo TO [buildingops_app];
            DENY INSERT, UPDATE, DELETE ON OBJECT::dbo.[__EFMigrationsHistory] TO [buildingops_app];
            """;
        command.Parameters.Add(new SqlParameter("@password", System.Data.SqlDbType.NVarChar, 128) { Value = password });
        await command.ExecuteNonQueryAsync();
        settings.UserID = "buildingops_app";
        settings.Password = password;
        await using var application = new SqlConnection(settings.ConnectionString);
        await application.OpenAsync();
        await using var verify = application.CreateCommand();
        verify.CommandText = """
            SELECT CASE WHEN IS_SRVROLEMEMBER('sysadmin') = 1 OR
                IS_ROLEMEMBER('db_owner') = 1 OR
                HAS_PERMS_BY_NAME(DB_NAME(), 'DATABASE', 'CREATE TABLE') = 1 OR
                HAS_PERMS_BY_NAME('dbo', 'SCHEMA', 'ALTER') = 1
                THEN 1 ELSE 0 END
            """;
        if (Convert.ToInt32(await verify.ExecuteScalarAsync()) != 0)
            throw new InvalidOperationException("The application identity has administrative or schema permissions. Remove them before starting the API.");
    }
}
