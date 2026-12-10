using Microsoft.Data.SqlClient;

namespace BuildingOperations.Shared;

internal static class SqlConnectionSettings
{
    public static string GetOperationsConnectionString(IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Operations");
        if (string.IsNullOrWhiteSpace(connectionString))
            throw new InvalidOperationException("ConnectionStrings:Operations is required.");
        if (!configuration.GetValue<bool>("Database:UseAzureSqlManagedIdentity"))
        {
            if (configuration["Database:ApplicationPasswordFile"] is not { Length: > 0 })
                return connectionString;
            var application = new SqlConnectionStringBuilder(connectionString);
            if (application.UserID != "buildingops_app") return connectionString;
            application.Password = DatabaseInitialization.ReadSecret(configuration, "Database:ApplicationPassword");
            return application.ConnectionString;
        }

        SqlConnectionStringBuilder settings;
        try
        {
            settings = new SqlConnectionStringBuilder(connectionString);
        }
        catch (ArgumentException)
        {
            throw new InvalidOperationException("ConnectionStrings:Operations is not a valid SQL Server connection string.");
        }

        if (string.IsNullOrWhiteSpace(settings.DataSource) || string.IsNullOrWhiteSpace(settings.InitialCatalog))
            throw new InvalidOperationException("The Azure SQL profile requires a server and database in ConnectionStrings:Operations.");
        if (settings.UserID.Length > 0 || settings.Password.Length > 0 || settings.IntegratedSecurity ||
            settings.Authentication is not (SqlAuthenticationMethod.NotSpecified or SqlAuthenticationMethod.ActiveDirectoryManagedIdentity))
            throw new InvalidOperationException("The Azure SQL profile requires system-assigned managed identity without a user ID, password, or alternate authentication mode.");
        if (settings.ConnectTimeout == 0 || settings.CommandTimeout == 0)
            throw new InvalidOperationException("The Azure SQL profile requires finite connection and command timeouts.");

        settings.Authentication = SqlAuthenticationMethod.ActiveDirectoryManagedIdentity;
        if (settings.Encrypt != SqlConnectionEncryptOption.Strict)
            settings.Encrypt = SqlConnectionEncryptOption.Mandatory;
        settings.TrustServerCertificate = false;
        settings.Pooling = true;
        settings.MinPoolSize = 0;
        if (!settings.ShouldSerialize("Max Pool Size"))
            settings.MaxPoolSize = 20;
        settings.ConnectRetryCount = 0;
        settings.MultiSubnetFailover = true;
        return settings.ConnectionString;
    }
}
