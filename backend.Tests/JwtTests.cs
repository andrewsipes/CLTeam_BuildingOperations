using System.IdentityModel.Tokens.Jwt;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Claims;
using System.Security.Cryptography;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.Protocols;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;
using Microsoft.IdentityModel.Tokens;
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

    private sealed class JwtFactory(SecurityKey key) : WebApplicationFactory<Program>
    {
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["Entra:TenantId"] = Tenant,
                ["Entra:Audience"] = Audience,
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
