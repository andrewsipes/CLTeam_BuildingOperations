using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json.Nodes;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using Xunit;

namespace BuildingOperations.Tests;

public sealed class JwtTests
{
    private const string Tenant = "20000000-0000-0000-0000-000000000001";
    private const string Issuer = $"https://login.microsoftonline.com/{Tenant}/v2.0";
    private const string Audience = "20000000-0000-0000-0000-000000000002";

    [Theory]
    [InlineData("wrong-audience")]
    [InlineData("wrong-issuer")]
    [InlineData("wrong-tenant")]
    [InlineData("missing-scope")]
    [InlineData("missing-user")]
    [InlineData("expired")]
    [InlineData("bad-signature")]
    public async Task ProductionJwtAuthenticationRejectsInvalidTokens(string defect)
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "synthetic-validation-key" };
        using var factory = new JwtFactory(signingKey);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        var token = MakeToken(signingKey, defect);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/me")).StatusCode);
    }

    [Fact]
    public async Task ValidJwtCanReadProtectedOpenApiWithoutNetworkAuthentication()
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "synthetic-validation-key" };
        using var factory = new JwtFactory(signingKey);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MakeToken(signingKey, ""));
        // This endpoint validates the production bearer pipeline without touching SQL.
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/api/v1/auth/csrf")).StatusCode);
    }

    [Fact]
    public async Task DevelopmentSwaggerUiAndItsDocumentRequireAuthentication()
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "synthetic-validation-key" };
        using var factory = new JwtFactory(signingKey, "Development");
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"), AllowAutoRedirect = false
        });
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/openapi/v1.json")).StatusCode);

        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MakeToken(signingKey, ""));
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
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "synthetic-validation-key" };
        using var factory = new JwtFactory(signingKey, environment);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MakeToken(signingKey, ""));

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync("/swagger/swagger-ui-bundle.js")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/openapi/v1.json")).StatusCode);
    }

    [Fact]
    public async Task VersionedOpenApiMatchesTheCurrentGenerator()
    {
        using var key = RSA.Create(2048);
        using var factory = new JwtFactory(new RsaSecurityKey(key));
        using var scope = factory.Services.CreateScope();
        var provider = scope.ServiceProvider.GetRequiredKeyedService<IOpenApiDocumentProvider>("v1");
        var document = await provider.GetOpenApiDocumentAsync();
        var actual = JsonNode.Parse(await document.SerializeAsJsonAsync(OpenApiSpecVersion.OpenApi3_1));
        var expected = JsonNode.Parse(await File.ReadAllTextAsync(Path.Combine(AppContext.BaseDirectory, "openapi", "v1.json")));

        Assert.True(JsonNode.DeepEquals(expected, actual), "OpenAPI v1 is out of date. Run ./scripts/Update-OpenApi.ps1.");
    }

    [Fact]
    public async Task ProtectedOpenApiDescribesBuildingsAndAuthenticationModes()
    {
        using var key = RSA.Create(2048);
        var signingKey = new RsaSecurityKey(key) { KeyId = "synthetic-validation-key" };
        using var factory = new JwtFactory(signingKey);
        using var client = factory.CreateClient(new WebApplicationFactoryClientOptions { BaseAddress = new Uri("https://localhost") });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", MakeToken(signingKey, ""));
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
        Assert.Equal("bearer", (string?)schemes["EntraBearer"]!["scheme"]);
        Assert.Equal("buildingops.local", (string?)schemes["LocalSession"]!["name"]);
        Assert.Equal("cookie", (string?)schemes["LocalSession"]!["in"]);
        Assert.Equal("X-CSRF-TOKEN", (string?)schemes["LocalCsrf"]!["name"]);
        Assert.Equal("header", (string?)schemes["LocalCsrf"]!["in"]);
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"EntraBearer":[]},{"LocalSession":[]}]"""), list["security"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"EntraBearer":[]},{"LocalSession":[],"LocalCsrf":[]}]"""), create["security"]));
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse("""[{"LocalCsrf":[]}]"""), paths["/api/v1/auth/login"]!["post"]!["security"]));
        Assert.Null(paths["/api/v1/auth/csrf"]!["get"]!["security"]);
        Assert.Null(paths["/health/live"]!["get"]!["security"]);
    }

    private static string MakeToken(SecurityKey key, string defect)
    {
        using var otherRsa = RSA.Create(2048);
        var claims = new List<Claim>
        {
            new("tid", defect == "wrong-tenant" ? Guid.NewGuid().ToString() : Tenant),
            new("oid", defect == "missing-user" ? "not-an-object-id" : ApiFactory.AdminOid.ToString()),
            new("scp", defect == "missing-scope" ? "unrelated" : "access_as_user")
        };
        var now = DateTime.UtcNow;
        return new JwtSecurityTokenHandler().WriteToken(new JwtSecurityToken(
            issuer: defect == "wrong-issuer" ? "https://invalid.example" : Issuer,
            audience: defect == "wrong-audience" ? "another-api" : Audience,
            claims: claims,
            notBefore: now.AddHours(-2),
            expires: defect == "expired" ? now.AddHours(-1) : now.AddMinutes(10),
            signingCredentials: new SigningCredentials(defect == "bad-signature" ? new RsaSecurityKey(otherRsa) : key,
                SecurityAlgorithms.RsaSha256)));
    }

    private sealed class JwtFactory(SecurityKey key, string environment = "Testing") : WebApplicationFactory<Program>
    {
        protected override IHost CreateHost(IHostBuilder builder)
        {
            builder.ConfigureHostConfiguration(config => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Auth:Mode"] = "Entra",
                ["Entra:TenantId"] = Tenant,
                ["Entra:Audience"] = Audience
            }));
            return base.CreateHost(builder);
        }

        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment(environment);
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Operations"] = "Server=unused;Database=unused;Integrated Security=true",
                ["Jobs:Enabled"] = "false"
            }));
            builder.ConfigureServices(services => services.PostConfigure<JwtBearerOptions>(
                JwtBearerDefaults.AuthenticationScheme, options =>
                {
                    var configuration = new OpenIdConnectConfiguration { Issuer = Issuer };
                    configuration.SigningKeys.Add(key);
                    options.ConfigurationManager = new StaticConfigurationManager<OpenIdConnectConfiguration>(configuration);
                }));
        }
    }
}
