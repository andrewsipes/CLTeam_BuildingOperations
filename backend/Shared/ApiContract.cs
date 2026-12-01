using System.Text.Json;
using System.Text.Json.Nodes;
using BuildingOperations.Modules.Identity;
using BuildingOperations.Modules.Properties;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace BuildingOperations.Shared;

internal static class ApiContract
{
    private const string Bearer = "EntraBearer";
    private const string Cookie = "LocalSession";
    private const string Csrf = "LocalCsrf";
    private static readonly JsonSerializerOptions ExampleJson = new(JsonSerializerDefaults.Web);

    public static void Configure(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Building Operations API";
            document.Info.Description = "The API runs in either Entra mode or Development/Testing-only Local mode. "
                + "Use the security option for the configured mode; building and role permissions still apply.";
            document.Components ??= new();
            document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
            {
                [Bearer] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
                    Description = "An Entra delegated API access token with the configured scope (default: access_as_user)."
                },
                [Cookie] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Cookie, Name = LocalAuthentication.CookieName,
                    Description = "HttpOnly session cookie issued by POST /api/v1/auth/login in Local mode."
                },
                [Csrf] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey, In = ParameterLocation.Header, Name = LocalAuthentication.CsrfHeader,
                    Description = "In Local mode, get a request token from GET /api/v1/auth/csrf and send it with "
                        + "the antiforgery cookie from that response. Get a fresh token after signing in."
                }
            };
            return Task.CompletedTask;
        });

        options.AddOperationTransformer((operation, context, _) =>
        {
            var action = context.Description.ActionDescriptor;
            var method = context.Description.HttpMethod;
            var needsCsrf = method is not ("GET" or "HEAD" or "OPTIONS");
            if (action is ControllerActionDescriptor controller &&
                controller.ControllerTypeInfo.AsType() == typeof(LocalAuthController))
            {
                operation.Description = "Available only in Local mode.";
                if (needsCsrf)
                    operation.Security = [Requirement(context.Document, Csrf)];
            }
            else if (!action.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security =
                [
                    Requirement(context.Document, Bearer),
                    needsCsrf ? Requirement(context.Document, Cookie, Csrf) : Requirement(context.Document, Cookie)
                ];
            }
            return Task.CompletedTask;
        });

        options.AddSchemaTransformer((schema, context, _) =>
        {
            var type = context.JsonTypeInfo.Type;
            if (type == typeof(BuildingRequest))
                schema.Examples = [Example(new BuildingRequest("Example Apartments", "100 Sample Street"))];
            else if (type == typeof(Building) || type == typeof(Page<Building>))
            {
                var building = new Building
                {
                    Id = Guid.Parse("10000000-0000-0000-0000-000000000001"),
                    Name = "Example Apartments",
                    Address = "100 Sample Street",
                    Version = [0, 0, 0, 0, 0, 0, 0, 1]
                };
                schema.Examples = [type == typeof(Building)
                    ? Example(building)
                    : Example(new Page<Building>([building], 1, 25, 1))];
            }
            return Task.CompletedTask;
        });
    }

    private static JsonNode Example<T>(T value) where T : notnull =>
        JsonSerializer.SerializeToNode(value, ExampleJson) ?? throw new InvalidOperationException("OpenAPI example must not be null.");

    private static OpenApiSecurityRequirement Requirement(OpenApiDocument? document, params string[] schemes)
    {
        var requirement = new OpenApiSecurityRequirement();
        foreach (var scheme in schemes)
            requirement.Add(new OpenApiSecuritySchemeReference(scheme, document), []);
        return requirement;
    }
}
