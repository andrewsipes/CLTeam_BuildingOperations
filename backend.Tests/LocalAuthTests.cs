using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class LocalAuthTests : IAsyncLifetime
{
    private readonly string password = $"Synthetic!{Guid.NewGuid():N}";
    private LocalFactory factory = null!;

    public async Task InitializeAsync()
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION") ?? throw new InvalidOperationException("TEST_SQL_CONNECTION required."))
        { InitialCatalog = $"BuildingOpsTest_{Guid.NewGuid():N}" };
        factory = new LocalFactory(connection.ConnectionString, password);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await db.Database.MigrateAsync();
        await SeedData.SeedAsync(db);
    }

    public async Task DisposeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await factory.DisposeAsync();
    }

    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });

    private async Task BootstrapAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        await SeedData.BootstrapAsync(scope.ServiceProvider.GetRequiredService<OperationsDbContext>(),
            scope.ServiceProvider.GetRequiredService<IConfiguration>());
    }

    private async Task CsrfAsync(HttpClient client)
    {
        var response = await client.GetAsync("/api/v1/auth/csrf");
        Assert.True(response.IsSuccessStatusCode, factory.LastFailure?.ToString() ?? $"CSRF endpoint returned {response.StatusCode}.");
        var csrf = await response.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Remove("X-CSRF-TOKEN");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
    }

    [Fact]
    public async Task LocalAdminRequiresPasswordAndCsrfAndCanLogOut()
    {
        await BootstrapAsync();
        using var client = Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password })).StatusCode);
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password = "incorrect" })).StatusCode);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "ADMIN", password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        Assert.Contains(login.Headers.GetValues("Set-Cookie"), value =>
            value.StartsWith("buildingops.local=", StringComparison.Ordinal) && value.Contains("httponly", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal("Administrator", me.GetProperty("roles")[0].GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/buildings")).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            Assert.NotEqual(password, (await db.LocalCredentials.SingleAsync()).PasswordHash);
        }
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task FailedPasswordsLockTheAccountAndDisabledAccountsRejectExistingCookies()
    {
        await BootstrapAsync();
        using var client = Client();
        await CsrfAsync(client);
        for (var i = 0; i < 5; i++)
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login",
                new { userName = "admin", password = "incorrect" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "admin", password })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var credential = await db.LocalCredentials.SingleAsync();
            Assert.True(credential.LockedUntil > DateTimeOffset.UtcNow);
            credential.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(-1);
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "admin", password })).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            (await db.Accounts.SingleAsync()).Enabled = false;
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task EnsureLocalAdminCreatesMissingAccountAndPreservesItOnRepeat()
    {
        using var client = Client();
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password })).StatusCode);

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var development = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        Assert.True(await SeedData.EnsureLocalAdminAsync(db, configuration, development));
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password })).StatusCode);

        var original = await db.LocalCredentials.SingleAsync();
        original.FailedAttempts = 5;
        original.LockedUntil = DateTimeOffset.UtcNow.AddMinutes(5);
        await db.SaveChangesAsync();
        var changed = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "Local",
            ["LocalAdmin:UserName"] = "different-admin"
        }).Build();

        Assert.False(await SeedData.EnsureLocalAdminAsync(db, changed, development));
        var persisted = await db.LocalCredentials.AsNoTracking().SingleAsync();
        Assert.Equal(original.Id, persisted.Id);
        Assert.Equal(original.UserName, persisted.UserName);
        Assert.Equal(original.PasswordHash, persisted.PasswordHash);
        Assert.Equal(original.FailedAttempts, persisted.FailedAttempts);
        Assert.Equal(original.LockedUntil, persisted.LockedUntil);
        Assert.Single(await db.Audit.Where(a => a.Action == "administrator.bootstrapped").ToListAsync());
    }

    [Fact]
    public async Task EnsureLocalAdminDoesNotAddAnAdministratorToAnEntraDatabase()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var configuration = scope.ServiceProvider.GetRequiredService<IConfiguration>();
        var development = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        var entra = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:Mode"] = "Entra",
            ["Bootstrap:AdminObjectId"] = Guid.NewGuid().ToString()
        }).Build();
        await SeedData.BootstrapAsync(db, entra);

        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            SeedData.EnsureLocalAdminAsync(db, configuration, development));
        Assert.Contains("none has an enabled local account", error.Message);
        Assert.Empty(await db.LocalCredentials.ToListAsync());
        Assert.Single(await db.Roles.Where(r => r.Role == Role.Administrator).ToListAsync());
    }

    private sealed class LocalFactory(string connection, string password) : WebApplicationFactory<Program>
    {
        public Exception? LastFailure { get; private set; }
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(
                new Dictionary<string, string?> { ["Auth:Mode"] = "Local" }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Local",
                ["LocalAdmin:UserName"] = "admin",
                ["LocalAdmin:Password"] = password,
                ["ConnectionStrings:Operations"] = connection,
                ["Jobs:Enabled"] = "false",
                ["Logging:LogLevel:Default"] = "Warning"
            }));
            builder.ConfigureServices(services => services.Insert(0,
                ServiceDescriptor.Singleton<IExceptionHandler>(new FailureObserver(error => LastFailure = error))));
        }
    }

    private sealed class FailureObserver(Action<Exception> record) : IExceptionHandler
    {
        public ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken cancellationToken)
        {
            record(exception);
            return ValueTask.FromResult(false);
        }
    }
}

public sealed class LocalAuthConfigurationTests
{
    [Fact]
    public void LocalAuthenticationCannotBeEnabledInProduction()
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Production" });
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?> { ["Auth:Mode"] = "Local" });
        Assert.Throws<InvalidOperationException>(() => LocalAuthentication.Enabled(builder.Configuration, builder.Environment));
    }
}
