using System.Net;
using System.Net.Http.Headers;
using System.Text.Json.Nodes;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class ApiContractTests
{
    [Fact]
    public async Task OpenApiRequiresAuthenticationAndDoesNotAcceptBearerTokens()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", "synthetic-token");
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Authenticate(client);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task DevelopmentSwaggerUiAndItsDocumentRequireAuthentication()
    {
        using var factory = new ContractFactory("Development");
        using var client = Client(factory);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);

        Authenticate(client);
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
    public async Task OpenApiDescribesTheClientSessionAndNotificationPayloads()
    {
        using var factory = new ContractFactory();
        using var client = Client(factory);
        Authenticate(client);
        var document = JsonNode.Parse(await client.GetStringAsync("/openapi/v1.json"))!;
        var paths = document["paths"]!;
        const string schemaRoot = "#/components/schemas/";
        Assert.Equal(schemaRoot + "SessionResponse", (string?)paths["/api/v1/auth/session"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "LoginResponse", (string?)paths["/api/v1/auth/login"]!["post"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        Assert.Equal(schemaRoot + "PageOfNotification", (string?)paths["/api/v1/notifications"]!["get"]!["responses"]!["200"]!["content"]!["application/json"]!["schema"]!["$ref"]);
        var schemas = document["components"]!["schemas"]!;
        Assert.Contains("InProgress", schemas["WorkStatus"]!["enum"]!.AsArray().Select(value => (string?)value));
        Assert.Contains("kind", schemas["Notification"]!["required"]!.AsArray().Select(value => (string?)value));
    }

    private static HttpClient Client(ContractFactory factory) => factory.CreateClient(
        new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false });

    private static void Authenticate(HttpClient client) =>
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Test", ApiFactory.AdminOid.ToString());

    private sealed class ContractFactory(string environment = "Testing") : WebApplicationFactory<Program>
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
                ["ConnectionStrings:Operations"] = "Server=unused;Database=unused;Integrated Security=true",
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
