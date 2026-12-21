using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.Mvc.Testing.Handlers;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class MicrosoftSignInTests : IAsyncLifetime
{
    private const string Tenant = "20000000-0000-0000-0000-000000000001";
    private const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";
    private const string ClientId = "20000000-0000-0000-0000-000000000002";
    private const string PublicOrigin = "https://localhost";
    private readonly RSA rsa = RSA.Create(2048);
    private SignInFactory factory = null!;

    public async Task InitializeAsync()
    {
        var connection = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(
            Environment.GetEnvironmentVariable("TEST_SQL_CONNECTION") ?? throw new InvalidOperationException("TEST_SQL_CONNECTION required."))
        { InitialCatalog = $"BuildingOpsTest_{Guid.NewGuid():N}" };
        factory = new SignInFactory(connection.ConnectionString, new RsaSecurityKey(rsa) { KeyId = "synthetic-validation-key" });
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await db.Database.MigrateAsync();
        var person = new Person
        {
            DisplayName = "Synthetic Microsoft user",
            Email = "synthetic-microsoft@example.invalid",
            Phone = SyntheticContacts.Phone
        };
        var account = new UserAccount { PersonId = person.Id, ObjectId = ApiFactory.AdminOid };
        db.People.Add(person);
        db.Accounts.Add(account);
        db.Roles.Add(new RoleAssignment { UserAccountId = account.Id, Role = Role.Administrator });
        await db.SaveChangesAsync();
    }

    public async Task DisposeAsync()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        if (!db.Database.GetDbConnection().Database.StartsWith("BuildingOpsTest_", StringComparison.Ordinal))
            throw new InvalidOperationException("Refusing to delete a non-test database.");
        await db.Database.EnsureDeletedAsync();
        await factory.DisposeAsync();
        rsa.Dispose();
    }

    private HttpClient Client() => factory.CreateClient(new WebApplicationFactoryClientOptions
    { BaseAddress = new Uri(PublicOrigin), AllowAutoRedirect = false });

    [Theory]
    [InlineData("wrong-audience")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-tenant")]
    [InlineData("missing-user")]
    [InlineData("expired")]
    [InlineData("bad-signature")]
    [InlineData("wrong-nonce")]
    [InlineData("disabled-account")]
    [InlineData("unknown-account")]
    public async Task ServerSignInRejectsInvalidProviderIdentityWithoutIssuingSession(string defect)
    {
        factory.Defect = defect;
        if (defect == "disabled-account")
        {
            await using var disabledScope = factory.Services.CreateAsyncScope();
            var disabledDb = disabledScope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            (await disabledDb.Accounts.SingleAsync()).Enabled = false;
            await disabledDb.SaveChangesAsync();
        }
        var logs = new ApiTests.FailureLogCapture(LogLevel.Trace);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var client = Client();
        var result = await factory.SignInAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.Equal("application/problem+json", result.Content.Headers.ContentType?.MediaType);
        Assert.True(result.Headers.CacheControl?.NoStore);
        var problem = await result.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal(401, problem.GetProperty("status").GetInt32());
        Assert.Equal("microsoft_sign_in_failed", problem.GetProperty("title").GetString());
        Assert.Equal("urn:building-operations:problem:microsoft_sign_in_failed", problem.GetProperty("type").GetString());
        Assert.Equal("Sign in again or ask an administrator to verify your enabled account and sign-in configuration.",
            problem.GetProperty("detail").GetString());
        Assert.Equal(result.Headers.GetValues("X-Correlation-ID").Single(), problem.GetProperty("traceId").GetString());
        Assert.DoesNotContain("synthetic-", problem.GetRawText());
        Assert.DoesNotContain("Exception", problem.GetRawText());
        Assert.DoesNotContain("stack", problem.GetRawText(), StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain(result.Headers.TryGetValues("Set-Cookie", out var cookies) ? cookies : [],
            cookie => cookie.StartsWith(SessionAuthentication.CookieName + "=", StringComparison.Ordinal));
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        Assert.Empty(await db.Sessions.ToListAsync());
        var failure = Assert.Single(await db.Audit.Where(a => a.Action == "session.signed_in").ToListAsync());
        Assert.Equal("Failure", failure.Outcome);
        Assert.Equal("Anonymous", failure.ActorType);
        Assert.Null(failure.ActorId);
        Assert.Equal(result.Headers.GetValues("X-Correlation-ID").Single(), failure.CorrelationId);
        Assert.DoesNotContain("synthetic-authorization-code", failure.ChangesJson);
        Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", failure.CorrelationId)) &&
            entry.State.Contains(new("SecurityEvent", "sign_in.failed")));
        Assert.Single(await db.Audit.Where(a => a.CorrelationId == failure.CorrelationId).ToListAsync());
        var captured = logs.Serialized;
        foreach (var sensitive in new[] { "synthetic-authorization-code", "synthetic-unused-access-token",
            "synthetic-server-secret", "synthetic-subject", "synthetic-validation-key" })
            Assert.DoesNotContain(sensitive, captured);
    }

    [Theory]
    [InlineData("bad-signature")]
    [InlineData("unknown-account")]
    public async Task SignInFailurePreservesUnauthorizedWhenProblemDetailsAreNotAccepted(string defect)
    {
        factory.Defect = defect;
        using var client = Client();
        client.DefaultRequestHeaders.Accept.ParseAdd("text/plain");
        using var result = await factory.SignInAsync(client);
        Assert.Equal(HttpStatusCode.Unauthorized, result.StatusCode);
        Assert.Empty(await result.Content.ReadAsStringAsync());
        Assert.False(string.IsNullOrWhiteSpace(result.Headers.GetValues("X-Correlation-ID").Single()));
        Assert.True(result.Headers.CacheControl?.NoStore);
    }

    [Fact]
    public async Task ValidServerSideCodeFlowIssuesTokenFreeCookieAndRequiresCsrfAndLogoutRevocation()
    {
        using var client = Client();
        var result = await factory.SignInAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Equal("/", result.Headers.Location!.ToString());
        var cookieHeader = result.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(SessionAuthentication.CookieName + "=", StringComparison.Ordinal));
        Assert.Contains("secure", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("httponly", cookieHeader, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("samesite=strict", cookieHeader, StringComparison.OrdinalIgnoreCase);
        var cookie = cookieHeader.Split(';')[0];
        var options = factory.Services.GetRequiredService<IOptionsMonitor<CookieAuthenticationOptions>>().Get(SessionAuthentication.Scheme);
        var ticket = options.TicketDataFormat.Unprotect(cookie[(cookie.IndexOf('=') + 1)..]);
        Assert.NotNull(ticket);
        Assert.Empty(ticket.Properties.GetTokens());
        Assert.DoesNotContain(ticket.Principal.Claims, c => c.Type is "access_token" or "id_token" or "refresh_token");
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/me")).StatusCode);
        await using (var scope = factory.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            var signIn = Assert.Single(await db.Audit.Where(a => a.Action == "session.signed_in").ToListAsync());
            Assert.Equal("Success", signIn.Outcome);
            Assert.Equal("Account", signIn.ActorType);
            Assert.Equal((await db.Accounts.SingleAsync()).Id, signIn.ActorId);
            Assert.Equal(result.Headers.GetValues("X-Correlation-ID").Single(), signIn.CorrelationId);
            Assert.DoesNotContain("synthetic-authorization-code", signIn.ChangesJson);
        }
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        client.DefaultRequestHeaders.Add("X-CSRF-TOKEN", csrf.GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsync("/api/v1/auth/logout", null)).StatusCode);
        using var replay = Client();
        replay.DefaultRequestHeaders.Add("Cookie", cookie);
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/api/v1/me")).StatusCode);
        replay.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-unused-access-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await replay.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task AppServiceEntraWriteRequiresCsrfTokenAndAllowedOriginOverContainerHttp()
    {
        const string hostedOrigin = "https://frontend.example.test";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        await using var hosted = new SignInFactory(db.Database.GetConnectionString()!,
            new RsaSecurityKey(rsa) { KeyId = "synthetic-validation-key" },
            appServiceHttpsOnly: true, publicOrigin: hostedOrigin);
        // The cookie jar sees public HTTPS, while TestServer sends HTTP to the application.
        using var client = new HttpClient(new CookieContainerHandler
        {
            InnerHandler = hosted.Server.CreateHandler(context => context.Request.Scheme = Uri.UriSchemeHttp)
        })
        { BaseAddress = new Uri(hostedOrigin) };

        using var signIn = await hosted.SignInAsync(client);
        Assert.Equal(HttpStatusCode.Redirect, signIn.StatusCode);
        using var session = await client.GetAsync("/api/v1/me");
        Assert.Equal(HttpStatusCode.OK, session.StatusCode);
        Assert.Equal("max-age=2592000", Assert.Single(session.Headers.GetValues("Strict-Transport-Security")));
        var csrf = await client.GetFromJsonAsync<JsonElement>("/api/v1/auth/csrf");
        var token = csrf.GetProperty("token").GetString();
        Assert.False(string.IsNullOrWhiteSpace(token));

        using var missingToken = await CreatePersonAsync(hostedOrigin, token: null);
        using var untrustedOrigin = await CreatePersonAsync("https://untrusted.example", token);
        foreach (var rejected in new[] { missingToken, untrustedOrigin })
        {
            Assert.Equal(HttpStatusCode.BadRequest, rejected.StatusCode);
            Assert.True(rejected.Headers.Contains("Strict-Transport-Security"), "Hosted HTTPS errors must retain HSTS.");
            Assert.Equal("max-age=2592000", Assert.Single(rejected.Headers.GetValues("Strict-Transport-Security")));
            var problem = await rejected.Content.ReadFromJsonAsync<JsonElement>();
            Assert.Equal("urn:building-operations:problem:invalid_csrf", problem.GetProperty("type").GetString());
        }

        using var created = await CreatePersonAsync(hostedOrigin, token);
        Assert.True(created.StatusCode == HttpStatusCode.Created,
            $"Expected 201 Created, got {(int)created.StatusCode}: {await created.Content.ReadAsStringAsync()}");
        Assert.Single(await db.People.Where(p => p.Email == "appservice-write@example.invalid").ToListAsync());

        async Task<HttpResponseMessage> CreatePersonAsync(string origin, string? token)
        {
            using var request = new HttpRequestMessage(HttpMethod.Post, "/api/v1/people")
            {
                Content = JsonContent.Create(new
                {
                    displayName = "Synthetic App Service write",
                    email = "appservice-write@example.invalid",
                    phone = SyntheticContacts.Phone
                })
            };
            request.Headers.Add("Origin", origin);
            if (token is not null) request.Headers.Add("X-CSRF-TOKEN", token);
            return await client.SendAsync(request);
        }
    }

    [Theory]
    [InlineData("?next=notifications", "/notifications")]
    [InlineData("?next=work-orders&repair=20000000-0000-0000-0000-000000000001&buildingId=20000000-0000-0000-0000-000000000002",
        "/work-orders/20000000-0000-0000-0000-000000000001?buildingId=20000000-0000-0000-0000-000000000002")]
    [InlineData("?next=%2F%2Fexample.test", "/")]
    [InlineData("?next=work-orders&repair=invalid&buildingId=invalid", "/work-orders")]
    [InlineData("?next=residents&leaseId=20000000-0000-0000-0000-000000000001",
        "/residents?leaseId=20000000-0000-0000-0000-000000000001")]
    [InlineData("?next=residents&leaseId=%2F%2Fexample.test", "/residents")]
    [InlineData("?next=billing&leaseId=20000000-0000-0000-0000-000000000001", "/billing")]
    [InlineData("?next=map&unit=20000000-0000-0000-0000-000000000001&buildingId=20000000-0000-0000-0000-000000000002",
        "/map/20000000-0000-0000-0000-000000000001?buildingId=20000000-0000-0000-0000-000000000002")]
    [InlineData("?next=map&unit=invalid&buildingId=invalid", "/map")]
    [InlineData("?next=map&unit=%2F%2Fexample.test", "/map")]
    [InlineData("?next=notifications&unit=20000000-0000-0000-0000-000000000001", "/notifications")]
    [InlineData("?next=map&unit=20000000-0000-0000-0000-000000000001&leaseId=20000000-0000-0000-0000-000000000002",
        "/map/20000000-0000-0000-0000-000000000001")]
    [InlineData("?next=residents&leaseId=20000000-0000-0000-0000-000000000001&unit=20000000-0000-0000-0000-000000000002",
        "/residents?leaseId=20000000-0000-0000-0000-000000000001")]
    public async Task MicrosoftSignInReturnsOnlyToKnownWorkspaceRoutes(string query, string destination)
    {
        using var client = Client();
        using var result = await factory.SignInAsync(client, query);
        Assert.Equal(HttpStatusCode.Redirect, result.StatusCode);
        Assert.Equal(destination, result.Headers.Location!.ToString());
    }

    private sealed class SignInFactory(string connection, SecurityKey key, bool appServiceHttpsOnly = false,
        string publicOrigin = PublicOrigin)
        : WebApplicationFactory<Program>
    {
        public string Defect { get; set; } = "";
        private string Nonce { get; set; } = "";

        public async Task<HttpResponseMessage> SignInAsync(HttpClient client, string queryString = "")
        {
            using var challenge = await client.GetAsync("/api/v1/auth/microsoft" + queryString);
            Assert.Equal(HttpStatusCode.Redirect, challenge.StatusCode);
            var query = QueryHelpers.ParseQuery(challenge.Headers.Location!.Query);
            Nonce = query["nonce"].ToString();
            Assert.Equal("code", query["response_type"]);
            Assert.Equal("S256", query["code_challenge_method"]);
            Assert.Equal($"{publicOrigin}/api/v1/auth/microsoft/callback", query["redirect_uri"]);
            Assert.DoesNotContain("offline_access", query["scope"].ToString());
            return await client.GetAsync(QueryHelpers.AddQueryString("/api/v1/auth/microsoft/callback",
                new Dictionary<string, string?> { ["code"] = "synthetic-authorization-code", ["state"] = query["state"] }));
        }

        protected override IHost CreateHost(IHostBuilder builder)
        {
            var settings = new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Entra",
                ["Auth:PublicOrigin"] = publicOrigin,
                ["Hosting:AppServiceHttpsOnly"] = appServiceHttpsOnly.ToString(),
                ["WEBSITE_INSTANCE_ID"] = appServiceHttpsOnly ? "test-worker" : null,
                ["Entra:TenantId"] = Tenant,
                ["Entra:ClientId"] = ClientId,
                ["Entra:ClientSecret"] = "synthetic-server-secret"
            };
            if (appServiceHttpsOnly) settings["Cors:Origins:0"] = publicOrigin;
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(settings));
            return base.CreateHost(builder);
        }
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(appServiceHttpsOnly ? Environments.Production : Environments.Development);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Entra",
                ["Auth:PublicOrigin"] = publicOrigin,
                ["Entra:TenantId"] = Tenant,
                ["Entra:ClientId"] = ClientId,
                ["Entra:ClientSecret"] = "synthetic-server-secret",
                ["ConnectionStrings:Operations"] = connection,
                ["Jobs:Enabled"] = "false",
                ["Logging:LogLevel:Default"] = "Warning"
            }));
            builder.ConfigureServices(services => services.PostConfigure<OpenIdConnectOptions>("Microsoft", options =>
            {
                var configuration = new OpenIdConnectConfiguration
                {
                    Issuer = Issuer,
                    AuthorizationEndpoint = $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/authorize",
                    TokenEndpoint = $"https://login.microsoftonline.com/{Tenant}/oauth2/v2.0/token"
                };
                configuration.SigningKeys.Add(key);
                options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                options.Backchannel = new HttpClient(new TokenEndpoint(() => MakeToken()));
            }));
        }

        private string MakeToken()
        {
            using var otherRsa = RSA.Create(2048);
            var now = DateTime.UtcNow;
            var claims = new List<Claim>
            {
                new("tid", Defect == "wrong-tenant" ? Guid.NewGuid().ToString() : Tenant),
                new("oid", Defect == "missing-user" ? "not-an-object-id" :
                    Defect == "unknown-account" ? Guid.NewGuid().ToString() : ApiFactory.AdminOid.ToString()),
                new("sub", "synthetic-subject"),
                new("iat", DateTimeOffset.UtcNow.ToUnixTimeSeconds().ToString(), ClaimValueTypes.Integer64),
                new("nonce", Defect == "wrong-nonce" ? "incorrect" : Nonce)
            };
            return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
                issuer: Defect == "wrong-issuer" ? "https://invalid.example" : Issuer,
                audience: Defect == "wrong-audience" ? "another-client" : ClientId, claims: claims,
                notBefore: now.AddHours(-2), expires: Defect == "expired" ? now.AddHours(-1) : now.AddMinutes(10),
                signingCredentials: new SigningCredentials(Defect == "bad-signature" ? new RsaSecurityKey(otherRsa) : key,
                    SecurityAlgorithms.RsaSha256)));
        }
    }

    private sealed class TokenEndpoint(Func<string> token) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = JsonContent.Create(new { token_type = "Bearer", access_token = "synthetic-unused-access-token", id_token = token() }) });
    }
}
