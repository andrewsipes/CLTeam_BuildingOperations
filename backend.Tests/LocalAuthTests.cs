using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class LocalAuthTests : IAsyncLifetime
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
    public async Task CorsPreflightAllowsOnlyConfiguredOrigins()
    {
        using var client = Client();

        async Task<HttpResponseMessage> PreflightAsync(string origin)
        {
            using var request = new HttpRequestMessage(HttpMethod.Options, "/api/v1/auth/logout");
            request.Headers.Add("Origin", origin);
            request.Headers.Add("Access-Control-Request-Method", "POST");
            request.Headers.Add("Access-Control-Request-Headers", "content-type,x-csrf-token");
            return await client.SendAsync(request);
        }

        using var allowed = await PreflightAsync("https://localhost:8090");
        Assert.Equal(HttpStatusCode.NoContent, allowed.StatusCode);
        Assert.Equal("https://localhost:8090",
            Assert.Single(allowed.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.False(allowed.Headers.Contains("Access-Control-Allow-Credentials"));

        using var denied = await PreflightAsync("https://untrusted.example");
        Assert.Equal(HttpStatusCode.NoContent, denied.StatusCode);
        Assert.False(denied.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(denied.Headers.Contains("Access-Control-Allow-Credentials"));
    }

    [Theory]
    [InlineData("https://localhost:8090", HttpStatusCode.NoContent)]
    [InlineData("HTTPS://LOCALHOST:8090", HttpStatusCode.NoContent)]
    [InlineData("https://untrusted.example", HttpStatusCode.BadRequest)]
    public async Task UnsafeRequestsValidateSuppliedOriginWithCsrfToken(string origin, HttpStatusCode expectedStatus)
    {
        await BootstrapAsync();
        using var client = Client();
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.OK, (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password })).StatusCode);
        await CsrfAsync(client);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/auth/logout");
        request.Headers.Add("Origin", origin);
        using var response = await client.SendAsync(request);
        Assert.Equal(expectedStatus, response.StatusCode);

        if (expectedStatus == HttpStatusCode.BadRequest)
        {
            Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
            var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
            var correlationId = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            Assert.Equal(correlationId, problem.GetProperty("traceId").GetString());
            Assert.Equal("urn:building-operations:problem:invalid_csrf", problem.GetProperty("type").GetString());
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);
        }
        else
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        }
    }

    [Theory]
    [InlineData(true, null)]
    [InlineData(true, "http")]
    [InlineData(false, "https")]
    public async Task SecureCsrfUsesAppServiceIngressOptInNotForwardedHeaders(bool appServiceHttpsOnly, string? proto)
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await using var proxied = new LocalFactory(db.Database.GetConnectionString()!, password,
            appServiceHttpsOnly: appServiceHttpsOnly, authMode: appServiceHttpsOnly ? "Entra" : "Local");
        var context = await proxied.Server.SendAsync(request =>
        {
            request.Request.Scheme = "http";
            request.Request.Host = new HostString("backend.example.test");
            request.Request.Path = "/api/v1/auth/csrf";
            if (proto is not null) request.Request.Headers["X-Forwarded-Proto"] = proto;
        });

        Assert.Equal("nosniff", context.Response.Headers["X-Content-Type-Options"].ToString());
        Assert.Equal("no-referrer", context.Response.Headers["Referrer-Policy"].ToString());
        if (appServiceHttpsOnly)
        {
            Assert.Equal(StatusCodes.Status200OK, context.Response.StatusCode);
            Assert.Equal("max-age=2592000", Assert.Single(context.Response.Headers["Strict-Transport-Security"]));
            var cookie = Assert.Single(context.Response.Headers.SetCookie)!;
            Assert.StartsWith("__Host-buildingops.csrf=", cookie, StringComparison.Ordinal);
            Assert.Contains("; secure", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
            Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        }
        else
        {
            Assert.Equal(StatusCodes.Status500InternalServerError, context.Response.StatusCode);
            Assert.False(context.Response.Headers.ContainsKey("Strict-Transport-Security"));
            Assert.False(context.Response.Headers.ContainsKey("Set-Cookie"));
        }
    }

    [Theory]
    [InlineData(null, "Entra")]
    [InlineData("test-worker", "Local")]
    public void AppServiceHttpsOptInRequiresAnAppServiceInstanceAndEntra(string? appServiceInstanceId, string authMode)
    {
        using var invalid = new LocalFactory("Server=localhost;Database=Unused", password,
            appServiceHttpsOnly: true, appServiceInstanceId: appServiceInstanceId, authMode: authMode);
        var failure = Assert.Throws<InvalidOperationException>(() => invalid.CreateClient());
        Assert.Contains("Hosting:AppServiceHttpsOnly requires Azure App Service", failure.Message);
    }

    [Theory]
    [InlineData("Hosting:TrustedProxyAddresses:0", false)]
    [InlineData("Hosting:TrustedProxyAddresses", true)]
    public void ObsoleteTrustedProxyConfigurationIsRejectedAtStartup(string key, bool appServiceHttpsOnly)
    {
        using var invalid = new LocalFactory("Server=localhost;Database=Unused", password,
            appServiceHttpsOnly: appServiceHttpsOnly, authMode: "Entra",
            legacyProxySetting: new KeyValuePair<string, string>(key, "192.0.2.1"));
        var failure = Assert.Throws<InvalidOperationException>(() => invalid.CreateClient());
        Assert.Contains("Hosting:TrustedProxyAddresses has been removed", failure.Message);
    }

    [Fact]
    public async Task LoopbackHttpIssuesLocalCsrfCookieWithoutWeakeningSessionCookie()
    {
        await BootstrapAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await using var development = new LocalFactory(db.Database.GetConnectionString()!, password, localHttp: true);
        using var client = development.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("http://localhost:8090") });
        var credentials = new { userName = "admin", password };
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/v1/auth/login", credentials)).StatusCode);
        var csrf = await client.GetAsync("/api/v1/auth/csrf");
        Assert.Equal(HttpStatusCode.OK, csrf.StatusCode);
        var cookie = Assert.Single(csrf.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith("buildingops.local.csrf=", cookie, StringComparison.Ordinal);
        Assert.Contains("httponly", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("; secure", cookie, StringComparison.OrdinalIgnoreCase);
        var body = await csrf.Content.ReadFromJsonAsync<JsonElement>();
        client.DefaultRequestHeaders.Add(SessionAuthentication.CsrfHeader, body.GetProperty("token").GetString());
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", credentials);
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        var session = Assert.Single(login.Headers.GetValues("Set-Cookie"));
        Assert.StartsWith(SessionAuthentication.CookieName + "=", session, StringComparison.Ordinal);
        Assert.Contains("; secure", session, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task FailedLocalSignInLogsOnlySafeMetadataAndReusesTheExistingAudit()
    {
        using var client = Client();
        await CsrfAsync(client);
        var logs = new ApiTests.FailureLogCapture(LogLevel.Trace);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        const string personal = "synthetic-private-user@example.invalid";
        const string sensitive = "synthetic-private-payload";
        client.DefaultRequestHeaders.Add("Authorization", "Bearer " + sensitive);
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login?token=" + sensitive,
            new { userName = personal, password = sensitive, fileContents = sensitive });
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
        var problem = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("invalid_credentials", problem.GetProperty("title").GetString());
        Assert.Equal(correlation, problem.GetProperty("traceId").GetString());
        var log = Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", correlation)) &&
            entry.State.Contains(new("SecurityEvent", "sign_in.failed")));
        Assert.False(log.HasException);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var audit = await db.Audit.SingleAsync(a => a.CorrelationId == correlation);
        Assert.Equal("session.signed_in", audit.Action);
        Assert.Equal("Anonymous", audit.ActorType);
        Assert.Null(audit.ActorId);
        Assert.Equal("Failure", audit.Outcome);
        var captured = logs.Serialized + audit.ChangesJson;
        Assert.DoesNotContain(personal, captured);
        Assert.DoesNotContain(sensitive, captured);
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
            value.StartsWith(SessionAuthentication.CookieName + "=", StringComparison.Ordinal) && value.Contains("httponly", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("secure", StringComparison.OrdinalIgnoreCase) &&
            value.Contains("samesite=strict", StringComparison.OrdinalIgnoreCase));
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal("Administrator", me.GetProperty("roles")[0].GetProperty("role").GetString());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/buildings")).StatusCode);
        var savedCookie = login.Headers.GetValues("Set-Cookie").Single(value =>
            value.StartsWith(SessionAuthentication.CookieName + "=", StringComparison.Ordinal)).Split(';')[0];
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            Assert.NotEqual(password, (await db.LocalCredentials.SingleAsync()).PasswordHash);
            var signIns = await db.Audit.Where(a => a.Action == "session.signed_in").ToListAsync();
            var success = Assert.Single(signIns, a => a.Outcome == "Success");
            Assert.Equal("Account", success.ActorType);
            Assert.Equal(nameof(UserAccount), success.EntityType);
            Assert.Equal(Assert.Single(login.Headers.GetValues("X-Correlation-ID")), success.CorrelationId);
            Assert.Equal(2, signIns.Count(a => a.Outcome == "Failure"));
            Assert.All(signIns.Where(a => a.Outcome == "Failure"), failure =>
            {
                Assert.Equal("Anonymous", failure.ActorType);
                Assert.Null(failure.ActorId);
            });
            Assert.All(signIns, entry => Assert.DoesNotContain(password, entry.ChangesJson));
        }
        await CsrfAsync(client);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        using var replay = factory.CreateClient(new WebApplicationFactoryClientOptions
        { BaseAddress = new Uri("https://localhost"), HandleCookies = false });
        replay.DefaultRequestHeaders.Add("Cookie", savedCookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/v1/me")).StatusCode);
        await using var revokedScope = factory.Services.CreateAsyncScope();
        Assert.NotNull((await revokedScope.ServiceProvider.GetRequiredService<OperationsDbContext>().Sessions.SingleAsync()).RevokedAt);
    }

    [Fact]
    public async Task LocalLoginAllowsSignInAndThrottlesTheEleventhRequest()
    {
        await BootstrapAsync();
        using var client = Client();
        await CsrfAsync(client);

        var successfulLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password });
        Assert.Equal(HttpStatusCode.OK, successfulLogin.StatusCode);

        await CsrfAsync(client);
        for (var attempt = 0; attempt < 9; attempt++)
        {
            using var rejectedLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
                new { userName = "admin", password = "incorrect" });
            Assert.Equal(HttpStatusCode.Unauthorized, rejectedLogin.StatusCode);
        }

        using var throttledLogin = await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "admin", password = "incorrect" });
        Assert.Equal(HttpStatusCode.TooManyRequests, throttledLogin.StatusCode);
        Assert.Single(throttledLogin.Headers.GetValues("X-Correlation-ID"));
    }

    [Fact]
    public async Task FailureAfterLocalSignInCommitPreservesTheCommittedSessionAndAudit()
    {
        await BootstrapAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<OperationsDbContext>();
        using var body = new MemoryStream();
        var context = new DefaultHttpContext
        {
            RequestServices = services,
            TraceIdentifier = $"local-after-commit-{Guid.NewGuid():N}"
        };
        context.Request.Scheme = "https";
        context.Response.Body = body;
        context.SetEndpoint(new Endpoint(_ => Task.CompletedTask,
            new EndpointMetadataCollection(new AuditOperationAttribute("session.signed_in", nameof(UserAccount))),
            "Synthetic local sign-in response failure"));
        var controller = new BuildingOperations.Modules.Identity.LocalAuthController(db,
            services.GetRequiredService<IConfiguration>(), services.GetRequiredService<IHostEnvironment>(),
            services.GetRequiredService<SessionService>(), services.GetRequiredService<TimeProvider>(),
            services.GetRequiredService<IPasswordHasher<LocalCredential>>())
        {
            ControllerContext = new Microsoft.AspNetCore.Mvc.ControllerContext { HttpContext = context }
        };
        var middleware = new AuditFailureMiddleware(async _ =>
        {
            await controller.Login(new("admin", password), default);
            throw new DomainException(500, "synthetic_after_commit", "Synthetic response failure after local sign-in.");
        });
        await Assert.ThrowsAsync<DomainException>(() =>
            middleware.InvokeAsync(context, services.GetRequiredService<AuditFailureWriter>()));
        Assert.Single(await db.Sessions.AsNoTracking().ToListAsync());
        var audit = await db.Audit.AsNoTracking().Where(a => a.CorrelationId == context.TraceIdentifier).ToListAsync();
        Assert.Single(audit, a => a.Outcome == "Success");
        Assert.Contains("\"committed\":true", Assert.Single(audit, a => a.Outcome == "Failure").ChangesJson);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task SessionsExpireAtIdleOrAbsoluteLimitAndCannotBeRevived(bool active)
    {
        await BootstrapAsync();
        using var client = Client();
        await CsrfAsync(client);
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "admin", password });
        login.EnsureSuccessStatusCode();
        var start = factory.Clock.GetUtcNow();
        Assert.Equal(start.AddMinutes(30), DateTimeOffset.Parse(login.Headers.GetValues(SessionAuthentication.ExpiryHeader).Single()));
        if (active)
        {
            factory.Clock.Advance(TimeSpan.FromMinutes(29));
            Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);
            factory.Clock.Advance(TimeSpan.FromMinutes(29));
            var response = await client.GetAsync("/api/v1/me");
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            Assert.Equal(start.AddHours(1), DateTimeOffset.Parse(response.Headers.GetValues(SessionAuthentication.ExpiryHeader).Single()));
            factory.Clock.Advance(TimeSpan.FromMinutes(2));
        }
        else factory.Clock.Advance(TimeSpan.FromMinutes(30));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        factory.Clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        await CsrfAsync(client);
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName = "admin", password })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);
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

    [Theory]
    [InlineData(Role.Administrator)]
    [InlineData(Role.BuildingManager)]
    [InlineData(Role.Resident)]
    [InlineData(Role.Technician)]
    public async Task DevelopmentRoleFixturesSupportRealLocalLoginWithExactlyOneScopedRole(Role role)
    {
        await SeedRoleTestsAsync();
        using var client = Client();
        await CsrfAsync(client);
        (await client.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = $"test{role.ToString().ToLowerInvariant()}", password })).EnsureSuccessStatusCode();
        var me = await client.GetFromJsonAsync<JsonElement>("/api/v1/me");
        var assignment = Assert.Single(me.GetProperty("roles").EnumerateArray());
        Assert.Equal(role.ToString(), assignment.GetProperty("role").GetString());
        Assert.Equal(RoleTestData.AccountId(role), me.GetProperty("id").GetGuid());
        if (role == Role.Administrator) Assert.Equal(JsonValueKind.Null, assignment.GetProperty("buildingId").ValueKind);
        else Assert.Equal(RoleTestData.BuildingId, assignment.GetProperty("buildingId").GetGuid());
        var buildings = await client.GetFromJsonAsync<JsonElement>("/api/v1/buildings");
        if (role != Role.Administrator) Assert.Single(buildings.GetProperty("items").EnumerateArray());
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync($"/api/v1/buildings/{RoleTestData.BuildingId}/map")).StatusCode);
        var work = await client.GetFromJsonAsync<JsonElement>($"/api/v1/work-orders?buildingId={RoleTestData.BuildingId}");
        Assert.Equal(role == Role.Technician ? 4 : 6, work.GetProperty("items").GetArrayLength());
        if (role == Role.Resident)
        {
            var statements = await client.GetFromJsonAsync<JsonElement>("/api/v1/statements");
            Assert.Single(statements.GetProperty("items").EnumerateArray());
            var meters = await client.GetFromJsonAsync<JsonElement>($"/api/v1/meters?buildingId={RoleTestData.BuildingId}");
            Assert.Single(meters.GetProperty("items").EnumerateArray());
        }
    }

    [Fact]
    public async Task AdministratorCanDisableAndEnableAccountsWithImmediateAccessEnforcementAndVersionProtection()
    {
        await SeedRoleTestsAsync();
        using var admin = Client();
        using var technician = Client();
        foreach (var (client, userName) in new[] { (admin, "testadministrator"), (technician, "testtechnician") })
        {
            await CsrfAsync(client);
            (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password })).EnsureSuccessStatusCode();
            await CsrfAsync(client);
        }
        var target = RoleTestData.AccountId(Role.Technician);
        var path = $"/api/v1/accounts/{target}/status";
        async Task<JsonElement> AccountAsync(Guid id) =>
            (await admin.GetFromJsonAsync<JsonElement>("/api/v1/accounts?pageSize=100"))
                .GetProperty("items").EnumerateArray().Single(a => a.GetProperty("id").GetGuid() == id);
        var account = await AccountAsync(target);
        var version = account.GetProperty("version").GetString();
        var roles = await admin.GetStringAsync($"/api/v1/accounts/{target}/roles");
        Assert.Equal(HttpStatusCode.Forbidden, (await technician.PutAsJsonAsync(path, new { enabled = false, version })).StatusCode);
        var own = await AccountAsync(RoleTestData.AccountId(Role.Administrator));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync($"/api/v1/accounts/{RoleTestData.AccountId(Role.Administrator)}/status",
            new { enabled = false, version = own.GetProperty("version").GetString() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await admin.PutAsJsonAsync(path, new { version })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.PutAsJsonAsync($"/api/v1/accounts/{Guid.NewGuid()}/status",
            new { enabled = false, version })).StatusCode);
        (await admin.PutAsJsonAsync(path, new { enabled = false, version })).EnsureSuccessStatusCode();
        Assert.False((await AccountAsync(target)).GetProperty("enabled").GetBoolean());
        Assert.Equal(HttpStatusCode.Unauthorized, (await technician.GetAsync("/api/v1/me")).StatusCode);
        using var newSession = Client();
        await CsrfAsync(newSession);
        Assert.Equal(HttpStatusCode.Unauthorized, (await newSession.PostAsJsonAsync("/api/v1/auth/login",
            new { userName = "testtechnician", password })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PutAsJsonAsync(path, new { enabled = true, version })).StatusCode);
        account = await AccountAsync(target);
        Assert.False(account.GetProperty("enabled").GetBoolean());
        (await admin.PutAsJsonAsync(path, new { enabled = true, version = account.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        Assert.True((await AccountAsync(target)).GetProperty("enabled").GetBoolean());
        (await newSession.PostAsJsonAsync("/api/v1/auth/login", new { userName = "testtechnician", password })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.OK, (await newSession.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await technician.GetAsync("/api/v1/me")).StatusCode);
        Assert.Equal(roles, await admin.GetStringAsync($"/api/v1/accounts/{target}/roles"));
        var audit = await admin.GetFromJsonAsync<JsonElement>($"/api/v1/audit?entityId={target}");
        var actions = audit.GetProperty("items").EnumerateArray()
            .Where(a => a.GetProperty("resourceId").GetGuid() == target)
            .Select(a => a.GetProperty("action").GetString()).ToArray();
        Assert.Contains("account.disabled", actions);
        Assert.Contains("account.enabled", actions);
    }

    [Fact]
    public async Task DevelopmentRoleFixturesAreIdempotentAndDoNotResetChangedCredentials()
    {
        await BootstrapAsync();
        await SeedRoleTestsAsync();
        await SeedRoleTestsAsync();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Equal(5, await db.LocalCredentials.CountAsync());
        Assert.Equal(6, await db.WorkOrders.CountAsync(w => w.BuildingId == RoleTestData.BuildingId));
        Assert.Equal(2, await db.Statements.CountAsync());
        var person = await db.People.FirstAsync(p => p.BuildingId == RoleTestData.BuildingId);
        person.Email = "edited-role@example.invalid";
        person.Phone = "+1 202-555-0199";
        await db.SaveChangesAsync();
        await SeedRoleTestsAsync();
        await db.Entry(person).ReloadAsync();
        Assert.Equal("edited-role@example.invalid", person.Email);
        Assert.Equal("+1 202-555-0199", person.Phone);
        var credential = await db.LocalCredentials.SingleAsync(c => c.UserAccountId == RoleTestData.AccountId(Role.Technician));
        credential.PasswordHash = new Microsoft.AspNetCore.Identity.PasswordHasher<LocalCredential>()
            .HashPassword(credential, Guid.NewGuid().ToString());
        await db.SaveChangesAsync();
        await Assert.ThrowsAsync<InvalidOperationException>(SeedRoleTestsAsync);
    }

    [Fact]
    public async Task AdministratorCanProvisionAHashedLocalLoginWithoutOverwritingOrReenablingAccounts()
    {
        await BootstrapAsync();
        using var admin = Client();
        await LoginForProvisioning(admin, "admin", password);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("localAccountsEnabled").GetBoolean());
        var personResponse = await admin.PostAsJsonAsync("/api/v1/people", new
        {
            displayName = "Local login test",
            email = "local-login@example.invalid",
            phone = SyntheticContacts.Phone
        });
        personResponse.EnsureSuccessStatusCode();
        var personId = (await personResponse.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        var body = new { personId, userName = "newlocal", password = "password" };
        var created = await admin.PostAsJsonAsync("/api/v1/accounts/local", body);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var accountId = (await created.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("id").GetGuid();
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var credential = await db.LocalCredentials.SingleAsync(c => c.UserAccountId == accountId);
        Assert.NotEqual("password", credential.PasswordHash);
        Assert.NotEqual(PasswordVerificationResult.Failed, new PasswordHasher<LocalCredential>()
            .VerifyHashedPassword(credential, credential.PasswordHash, "password"));
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/accounts/local", body)).StatusCode);
        using var user = Client();
        await LoginForProvisioning(user, "NEWLOCAL", "password");
        var me = await user.GetFromJsonAsync<JsonElement>("/api/v1/me");
        Assert.Equal(accountId, me.GetProperty("id").GetGuid());
        Assert.Empty(me.GetProperty("roles").EnumerateArray());
        var account = (await admin.GetFromJsonAsync<JsonElement>("/api/v1/accounts")).GetProperty("items").EnumerateArray()
            .Single(a => a.GetProperty("id").GetGuid() == accountId);
        (await admin.PutAsJsonAsync($"/api/v1/accounts/{accountId}/status",
            new { enabled = false, version = account.GetProperty("version").GetString() })).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Conflict, (await admin.PostAsJsonAsync("/api/v1/accounts/local",
            new { personId, userName = "replacement", password = "password" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task DeletedContactsRejectExistingCookiesNewSignInsAndLocalProvisioning()
    {
        await BootstrapAsync();
        using var admin = Client();
        await LoginForProvisioning(admin, "admin", password);
        Assert.True((await admin.GetFromJsonAsync<JsonElement>("/api/v1/me")).GetProperty("localAccountsEnabled").GetBoolean());
        foreach (var withLogin in new[] { true, false })
        {
            using var created = await admin.PostAsJsonAsync("/api/v1/people", new
            {
                displayName = "Deleted local contact",
                email = "deleted-local@example.invalid",
                phone = SyntheticContacts.Phone
            });
            created.EnsureSuccessStatusCode();
            var person = await created.Content.ReadFromJsonAsync<JsonElement>();
            var personId = person.GetProperty("id").GetGuid();
            using var user = Client();
            if (withLogin)
            {
                (await admin.PostAsJsonAsync("/api/v1/accounts/local",
                    new { personId, userName = "deletedlocal", password })).EnsureSuccessStatusCode();
                await LoginForProvisioning(user, "deletedlocal", password);
                (await user.GetAsync("/api/v1/me")).EnsureSuccessStatusCode();
            }
            using var deleted = await admin.SendAsync(new HttpRequestMessage(HttpMethod.Delete, $"/api/v1/people/{personId}")
            { Content = JsonContent.Create(new { version = person.GetProperty("version").GetString() }) });
            Assert.Equal(HttpStatusCode.NoContent, deleted.StatusCode);
            Assert.Equal(HttpStatusCode.NotFound, (await admin.PostAsJsonAsync("/api/v1/accounts/local",
                new { personId, userName = "replacementlocal", password })).StatusCode);
            if (withLogin)
            {
                Assert.Equal(HttpStatusCode.Unauthorized, (await user.GetAsync("/api/v1/me")).StatusCode);
                await CsrfAsync(user);
                Assert.Equal(HttpStatusCode.Unauthorized, (await user.PostAsJsonAsync("/api/v1/auth/login",
                    new { userName = "deletedlocal", password })).StatusCode);
            }
        }
    }

    [Fact]
    public async Task ManagerLocalInvitationCreatesOnlyScopedResidentAccessAndCannotTakeOverExistingAccounts()
    {
        await SeedRoleTestsAsync();
        using var manager = Client();
        await LoginForProvisioning(manager, "testbuildingmanager", password);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var personId = await db.People.Where(p => p.DisplayName == "Test resident awaiting invitation").Select(p => p.Id).SingleAsync();
        var path = $"/api/v1/buildings/{RoleTestData.BuildingId}/resident-invitations/local";
        var created = await manager.PostAsJsonAsync(path, new { personId, userName = "invitedlocal", password = "password" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var result = await created.Content.ReadFromJsonAsync<JsonElement>();
        Assert.False(result.GetProperty("emailSent").GetBoolean());
        var accountId = result.GetProperty("id").GetGuid();
        var role = await db.Roles.SingleAsync(r => r.UserAccountId == accountId);
        Assert.Equal(Role.Resident, role.Role);
        Assert.Equal(RoleTestData.BuildingId, role.BuildingId);
        var existingId = await db.Accounts.Where(a => a.Id == RoleTestData.AccountId(Role.Resident)).Select(a => a.PersonId).SingleAsync();
        Assert.Equal(HttpStatusCode.Conflict, (await manager.PostAsJsonAsync(path,
            new { personId = existingId, userName = "takeover", password = "password" })).StatusCode);
        using var resident = Client();
        await LoginForProvisioning(resident, "invitedlocal", "password");
        Assert.Equal(HttpStatusCode.Forbidden, (await resident.PostAsJsonAsync(path,
            new { personId, userName = "forbidden", password = "password" })).StatusCode);
        var otherBuilding = await db.Buildings.Where(b => b.Id != RoleTestData.BuildingId).Select(b => b.Id).FirstAsync();
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync($"/api/v1/buildings/{otherBuilding}/resident-invitations/local",
            new { personId, userName = "wrongbuilding", password = "password" })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await manager.PostAsJsonAsync("/api/v1/accounts/local",
            new { personId, userName = "globalaccess", password = "password" })).StatusCode);
    }

    private async Task LoginForProvisioning(HttpClient client, string userName, string secret)
    {
        await CsrfAsync(client);
        (await client.PostAsJsonAsync("/api/v1/auth/login", new { userName, password = secret })).EnsureSuccessStatusCode();
        await CsrfAsync(client);
    }

    private async Task SeedRoleTestsAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Auth:Mode"] = "Local", ["RoleTests:Password"] = password }).Build();
        var environment = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development" }).Environment;
        await RoleTestData.SeedAsync(scope.ServiceProvider.GetRequiredService<OperationsDbContext>(),
            configuration, environment, TimeProvider.System);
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

    private sealed class LocalFactory(string connection, string password, bool localHttp = false,
        bool appServiceHttpsOnly = false, string? appServiceInstanceId = "test-worker", string authMode = "Local",
        KeyValuePair<string, string>? legacyProxySetting = null)
        : WebApplicationFactory<Program>
    {
        public TestClock Clock { get; } = new();
        public Exception? LastFailure { get; private set; }
        protected override IHost CreateHost(IHostBuilder builder)
        {
            var settings = new Dictionary<string, string?>
            {
                ["Auth:Mode"] = authMode,
                ["Auth:AllowLocalHttp"] = localHttp.ToString(),
                ["Auth:PublicOrigin"] = localHttp ? "http://localhost:8090" : null,
                [HostDefaults.EnvironmentKey] = localHttp ? Environments.Development : "Testing",
            };
            settings["Hosting:AppServiceHttpsOnly"] = appServiceHttpsOnly.ToString();
            settings["WEBSITE_INSTANCE_ID"] = appServiceHttpsOnly ? appServiceInstanceId : null;
            if (legacyProxySetting is { } legacy) settings[legacy.Key] = legacy.Value;
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(settings));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(localHttp ? Environments.Development : "Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Mode"] = authMode,
                ["LocalAdmin:UserName"] = "admin",
                ["LocalAdmin:Password"] = password,
                ["ConnectionStrings:Operations"] = connection,
                ["Jobs:Enabled"] = "false",
                ["Logging:LogLevel:Default"] = "Warning"
            }));
            builder.ConfigureServices(services =>
            {
                services.AddSingleton<TimeProvider>(Clock);
                services.Insert(0, ServiceDescriptor.Singleton<IExceptionHandler>(new FailureObserver(error => LastFailure = error)));
            });
        }
    }

    private sealed class TestClock : TimeProvider
    {
        private DateTimeOffset now = DateTimeOffset.UtcNow;
        public override DateTimeOffset GetUtcNow() => now;
        public void Advance(TimeSpan amount) => now += amount;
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

    [Theory]
    [InlineData("Production", "Local")]
    [InlineData("Development", "Entra")]
    public async Task RoleFixturesRejectNonDevelopmentOrNonLocalModesBeforeDatabaseAccess(string environmentName, string mode)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        { ["Auth:Mode"] = mode }).Build();
        var environment = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = environmentName }).Environment;
        await using var db = new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>().Options);
        await Assert.ThrowsAsync<InvalidOperationException>(() => RoleTestData.SeedAsync(db, configuration, environment, TimeProvider.System));
    }
}
