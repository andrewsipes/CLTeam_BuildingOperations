using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.AspNetCore.Routing;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class ApiContractTests
{
    [Theory]
    [InlineData("Testing")]
    [InlineData("Development")]
    [InlineData("Production")]
    public void BusinessEndpointsUseControllersWithOnlyExplicitInfrastructureExceptions(string environment)
    {
        using var factory = new ContractFactory(environment);
        using var client = Client(factory);
        var endpoints = factory.Services.GetRequiredService<EndpointDataSource>()
            .Endpoints.OfType<RouteEndpoint>().ToArray();
        Assert.NotEmpty(endpoints);
        Assert.Contains(endpoints, endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is not null);
        Assert.All(endpoints.Where(endpoint => endpoint.Metadata.GetMetadata<ControllerActionDescriptor>() is null),
            endpoint => Assert.Contains(endpoint.RoutePattern.RawText,
                new[] { "/health/live", "/health/ready", "/openapi/{documentName}.json" }));
    }

    [Fact]
    public async Task HostedLivenessIsNonCacheableAndDocumentsOptionalBuildHeader()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        using var live = await client.GetAsync("/health/live");
        Assert.Equal(HttpStatusCode.OK, live.StatusCode);
        Assert.True(live.Headers.CacheControl?.NoStore == true);
        Assert.Equal("live", JsonNode.Parse(await live.Content.ReadAsStringAsync())?["status"]?.GetValue<string>());

        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"));
        var headers = document?["paths"]?["/health/live"]?["get"]?["responses"]?["200"]?["headers"];
        Assert.Equal("string", headers?["X-Backend-Build"]?["schema"]?["type"]?.GetValue<string>());
        Assert.False(headers?["X-Backend-Build"]?["required"]?.GetValue<bool>() ?? false);
        Assert.True(headers?["Cache-Control"]?["required"]?.GetValue<bool>());
    }

    [Fact]
    public void LocalDatabaseConfigurationDoesNotUseAzureOverrides()
    {
        const string connection = "Server=unused;Database=unused;Integrated Security=true;Pooling=false;Max Pool Size=43;TrustServerCertificate=true";
        using var factory = new ContractFactory(connection: connection);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var settings = new SqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.True(settings.IntegratedSecurity);
        Assert.Equal(SqlAuthenticationMethod.NotSpecified, settings.Authentication);
        Assert.False(settings.Pooling);
        Assert.Equal(43, settings.MaxPoolSize);
        Assert.True(settings.TrustServerCertificate);
        Assert.False(settings.MultiSubnetFailover);
        Assert.False(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Theory]
    [InlineData("Pooling=false;Min Pool Size=5;TrustServerCertificate=true;Encrypt=false;Connect Retry Count=4", 20, 15, 30, false)]
    [InlineData("Max Pool Size=35;Connect Timeout=8;Command Timeout=12;Encrypt=Strict", 35, 8, 12, true)]
    public void AzureDatabaseConfigurationUsesManagedIdentityAndSecurePooling(
        string options, int maxPoolSize, int connectTimeout, int commandTimeout, bool strict)
    {
        using var factory = new ContractFactory(connection: $"Server=example.database.windows.net;Database=unused;{options}", useAzureSql: true);
        using var scope = factory.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var settings = new SqlConnectionStringBuilder(db.Database.GetConnectionString());

        Assert.Equal(SqlAuthenticationMethod.ActiveDirectoryManagedIdentity, settings.Authentication);
        Assert.Empty(settings.UserID);
        Assert.Empty(settings.Password);
        Assert.Equal(strict ? SqlConnectionEncryptOption.Strict : SqlConnectionEncryptOption.Mandatory, settings.Encrypt);
        Assert.False(settings.TrustServerCertificate);
        Assert.True(settings.Pooling);
        Assert.Equal(0, settings.MinPoolSize);
        Assert.Equal(maxPoolSize, settings.MaxPoolSize);
        Assert.Equal(connectTimeout, settings.ConnectTimeout);
        Assert.Equal(commandTimeout, settings.CommandTimeout);
        Assert.Equal(0, settings.ConnectRetryCount);
        Assert.True(settings.MultiSubnetFailover);
        Assert.False(db.Database.CreateExecutionStrategy().RetriesOnFailure);
    }

    [Theory]
    [InlineData("User ID=synthetic-input", "system-assigned managed identity")]
    [InlineData("Password=synthetic-input", "system-assigned managed identity")]
    [InlineData("Integrated Security=true", "system-assigned managed identity")]
    [InlineData("Authentication=Active Directory Default", "system-assigned managed identity")]
    [InlineData("Connect Timeout=0", "finite connection and command timeouts")]
    [InlineData("Command Timeout=0", "finite connection and command timeouts")]
    [InlineData("Unsupported Keyword=synthetic-input", "not a valid SQL Server connection string")]
    public void AzureDatabaseConfigurationRejectsUnsafeOrInvalidOptions(string options, string expectedError)
    {
        using var factory = new ContractFactory(connection: $"Server=example.database.windows.net;Database=unused;{options}", useAzureSql: true);
        using var scope = factory.Services.CreateScope();
        var error = Assert.Throws<InvalidOperationException>(() =>
            scope.ServiceProvider.GetRequiredService<OperationsDbContext>());
        Assert.Contains(expectedError, error.Message);
        Assert.DoesNotContain("synthetic-input", error.ToString());
    }

    [Theory]
    [InlineData("Production")]
    [InlineData("Release")]
    public async Task SwaggerUiIsNotServedOutsideDevelopment(string environment)
    {
        using var factory = new ContractFactory(environment);
        using var client = Client(factory);
        Authenticate(client);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task VersionedOpenApiMatchesTheCurrentGenerator()
    {
        using var factory = new ContractFactory();
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync();
        var actual = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1));
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "openapi", "v1.json")));
        Assert.True(JsonNode.DeepEquals(expected, actual), "OpenAPI v1 is out of date. Run ./scripts/Update-OpenApi.ps1.");
    }

    [Fact]
    public async Task ProtectedOpenApiDescribesBuildingsAndSharedSecureSessions()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!;
        var buildings = paths["/api/v1/buildings"]!;
        var list = buildings["get"]!;
        var create = buildings["post"]!;
        var schemas = document["components"]!["schemas"]!;

        Assert.Equal("#/components/schemas/PageOfBuilding", (string?)list["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal("#/components/schemas/BuildingRequest", (string?)create["requestBody"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal("#/components/schemas/Building", (string?)create["responses"]!["201"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal("uri-reference", (string?)create["responses"]!["201"]!["headers"]!["Location"]!["schema"]!["format"]);
        Assert.False(string.IsNullOrEmpty((string?)schemas["BuildingRequest"]!["examples"]![0]!["address"]));
        Assert.True(Guid.TryParse((string?)schemas["PageOfBuilding"]!["examples"]![0]!["items"]![0]!["id"], out _));
        Assert.True(Guid.TryParse((string?)schemas["Building"]!["examples"]![0]!["id"], out _));

        var schemes = document["components"]!["securitySchemes"]!;
        Assert.Null(schemes["EntraBearer"]);
        Assert.Equal(SessionAuthentication.CookieName, (string?)schemes["Session"]!["name"]);
        Assert.Equal("cookie", (string?)schemes["Session"]!["in"]);
        Assert.Equal(SessionAuthentication.CsrfHeader, (string?)schemes["Csrf"]!["name"]);
        Assert.Equal("header", (string?)schemes["Csrf"]!["in"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"Session":[]}]"""), list["security"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"Session":[],"Csrf":[]}]"""), create["security"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"Csrf":[]}]"""), paths["/api/v1/auth/login"]!["post"]!["security"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"Csrf":[]}]"""), paths["/api/v1/auth/logout"]!["post"]!["security"]));
        Assert.Null(paths["/api/v1/auth/csrf"]!["get"]!["security"]);
        Assert.Null(paths["/api/v1/auth/microsoft"]!["get"]!["security"]);
        Assert.Null(paths["/health/live"]!["get"]!["security"]);
    }

    [Fact]
    public async Task M308OpenApiDescribesMultipartUploadAndPrivateBinaryDownload()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!;
        const string path = "/api/v1/leases/{id}/document";
        var upload = paths[path]!["post"]!;
        Assert.Equal("file", (string?)Assert.Single(upload["requestBody"]!["content"]!["multipart/form-data"]!["schema"]!["required"]!.AsArray()));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"Session":[],"Csrf":[]}]"""), upload["security"]));
        Assert.NotNull(upload["responses"]!["201"]!["headers"]!["Location"]);

        var download = paths[path]!["get"]!["responses"]!["200"]!;
        Assert.Equal("binary", (string?)download["content"]!["application/pdf"]!["schema"]!["format"]);
        Assert.True((bool?)download["headers"]!["Cache-Control"]!["required"]);
        Assert.True((bool?)paths[$"{path}/metadata"]!["get"]!["responses"]!["200"]!["headers"]!["Cache-Control"]!["required"]);
    }

    [Fact]
    public async Task OpenApiDescribesTheRequiredOccupancyHistoryDate()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var operation = document["paths"]!["/api/v1/buildings/{buildingId}/units/{unitId}/occupancy-history"]!["get"]!;
        var on = Assert.Single(operation["parameters"]!.AsArray(), p => (string?)p?["name"] == "on");
        Assert.Equal("query", (string?)on!["in"]);
        Assert.Equal(true, (bool?)on["required"]);
        Assert.Equal("string", (string?)on["schema"]!["type"]);
        Assert.Equal("date", (string?)on["schema"]!["format"]);
    }

    [Fact]
    public async Task OpenApiDistinguishesCreationFromSuccessfulRetries()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!;
        var payment = paths["/api/v1/statements/{id}/simulated-payments"]!["post"]!["responses"]!;
        Assert.Equal(true, (bool?)payment["201"]!["headers"]!["Location"]!["required"]);
        Assert.Null(payment["200"]!["headers"]?["Location"]);
        var reading = paths["/api/v1/meters/{id}/readings"]!["post"]!["responses"]!;
        Assert.Equal("#/components/schemas/MeterReading", (string?)reading["201"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Null(reading["200"]);
        var logout = paths["/api/v1/auth/logout"]!["post"]!["responses"]!;
        Assert.NotNull(logout["204"]);
        Assert.Null(logout["204"]!["content"]);
    }

    [Fact]
    public async Task OpenApiDescribesTheClientSessionAndNotificationPayloads()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!;
        const string schemaRoot = "#/components/schemas/";
        var selfProfileOperation = paths["/api/v1/me/profile"]!["get"]!;
        var expectedAccount = Assert.Single(selfProfileOperation["parameters"]!.AsArray());
        Assert.Equal("expectedAccountId", (string?)expectedAccount!["name"]);
        Assert.Equal("query", (string?)expectedAccount["in"]);
        Assert.Equal(true, (bool?)expectedAccount["required"]);
        Assert.Equal("uuid", (string?)expectedAccount["schema"]!["format"]);
        var selfProfile = selfProfileOperation["responses"]!;
        Assert.Equal(schemaRoot + "SelfProfileResponse", (string?)selfProfile["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.True((bool?)selfProfile["200"]!["headers"]!["Cache-Control"]!["required"]);
        Assert.Contains("no-store", (string?)selfProfile["200"]!["headers"]!["Cache-Control"]!["description"]);
        Assert.Equal(schemaRoot + "ValidationProblemDetails", (string?)selfProfile["400"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "ProblemDetails", (string?)selfProfile["401"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "ProblemDetails", (string?)selfProfile["403"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "SessionResponse", (string?)paths["/api/v1/auth/session"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "LoginResponse", (string?)paths["/api/v1/auth/login"]!["post"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "PageOfNotification", (string?)paths["/api/v1/notifications"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        var schemas = document["components"]!["schemas"]!;
        Assert.Contains("InProgress", schemas["WorkStatus"]!["enum"]!.AsArray().Select(value => (string?)value));
        Assert.Contains("kind", schemas["Notification"]!["required"]!.AsArray().Select(value => (string?)value));
    }

    [Fact]
    public async Task OpenApiDescribesLeaseDraftActivationAndOverlap()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var responses = document["paths"]!["/api/v1/buildings/{buildingId}/lease-drafts/{id}/activate"]!["post"]!["responses"]!;
        Assert.Equal(true, (bool?)responses["201"]!["headers"]!["Location"]!["required"]);
        Assert.Equal("#/components/schemas/Lease", (string?)responses["201"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal("#/components/schemas/ProblemDetails", (string?)responses["409"]!["content"]!["application/problem+json"]!["schema"]!["$ref"]);
    }

    [Fact]
    public async Task OpenApiDescribesLeaseTermsValidationAndAmendmentConflicts()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var terms = document["components"]!["schemas"]!["LeaseTermsRequest"]!;
        Assert.Contains("currency", terms["required"]!.AsArray().Select(value => (string?)value));
        var fields = terms["properties"]!;
        Assert.Equal("^[A-Za-z]{3}$", (string?)fields["currency"]!["pattern"]);
        Assert.Equal(0m, (decimal?)fields["deposit"]!["minimum"]);
        Assert.Equal(100000000m, (decimal?)fields["deposit"]!["maximum"]);
        Assert.Equal(1000, (int?)fields["notes"]!["maxLength"]);
        var renewal = document["components"]!["schemas"]!["LeaseRenewalRequest"]!;
        Assert.DoesNotContain("continueMemberships", renewal["required"]!.AsArray().Select(value => (string?)value));
        Assert.Equal(0m, (decimal?)renewal["properties"]!["monthlyRent"]!["minimum"]);
        Assert.Equal(100000000m, (decimal?)renewal["properties"]!["monthlyRent"]!["maximum"]);
        var termination = document["components"]!["schemas"]!["LeaseTerminationRequest"]!;
        Assert.Equal(400, (int?)termination["properties"]!["reason"]!["maxLength"]);
        var responses = document["paths"]!["/api/v1/leases/{id}"]!["put"]!["responses"]!;
        Assert.Equal("#/components/schemas/Lease", (string?)responses["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        var conflict = responses["409"]!;
        Assert.Equal("#/components/schemas/ProblemDetails", (string?)conflict["content"]!["application/problem+json"]!["schema"]!["$ref"]);
        Assert.Contains("lease_ended", (string?)conflict["description"]);
        Assert.Contains("lease_terminated", (string?)conflict["description"]);
    }

    internal static HttpClient Client(ContractFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    internal static void Authenticate(HttpClient client) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", ApiFactory.AdminOid.ToString());

    internal sealed class ContractFactory(string environment = "Testing",
        string connection = "Server=unused;Database=unused;Integrated Security=true", bool useAzureSql = false) : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Entra",
                ["Auth:PublicOrigin"] = "https://localhost",
                ["Entra:TenantId"] = "20000000-0000-0000-0000-000000000001",
                ["Entra:ClientId"] = "20000000-0000-0000-0000-000000000002",
                ["Entra:ClientSecret"] = "synthetic-contract-secret"
            }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Operations"] = connection,
                ["Database:UseAzureSqlManagedIdentity"] = useAzureSql ? "true" : null,
                ["Jobs:Enabled"] = "false",
                ["Logging:LogLevel:Default"] = "Warning"
            }));
            builder.ConfigureServices(services => services.AddAuthentication(options =>
            {
                options.DefaultAuthenticateScheme = "Test";
                options.DefaultChallengeScheme = "Test";
            }).AddScheme<AuthenticationSchemeOptions, TestAuthHandler>("Test", _ => { }));
        }
    }

}

public sealed partial class ApiTests
{
    [Fact]
    public async Task OpenApiRequiresAuthenticationAndDoesNotAcceptBearerTokens()
    {
        using var client = factory.Client();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        ApiContractTests.Authenticate(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task DevelopmentSwaggerUiAndItsDocumentRequireAuthentication()
    {
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        using var development = new ApiContractTests.ContractFactory("Development", db.Database.GetConnectionString()!);
        using var client = ApiContractTests.Client(development);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);

        ApiContractTests.Authenticate(client);
        var redirect = await client.GetAsync("/swagger");
        Assert.Equal(HttpStatusCode.MovedPermanently, redirect.StatusCode);
        var page = await client.GetAsync(redirect.Headers.Location);
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        Assert.Equal("text/html", page.Content.Headers.ContentType?.MediaType);
        Assert.Contains("index.js", await page.Content.ReadAsStringAsync());
        Assert.Contains("../openapi/v1.json", await client.GetStringAsync("/swagger/index.js"));
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }
}
