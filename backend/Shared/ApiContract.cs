using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using BuildingOperations.Modules.Identity;
using BuildingOperations.Modules.Occupancy;
using BuildingOperations.Modules.Properties;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ModelBinding;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace BuildingOperations.Shared;

internal static class ApiContract
{
    private const string Cookie = "Session";
    private const string Csrf = "Csrf";
    private const string OccupancyHistoryPath = "api/v1/buildings/{buildingId}/units/{unitId}/occupancy-history";
    private const string LeaseDocumentPath = "api/v1/leases/{id}/document";
    private static readonly JsonSerializerOptions ExampleJson = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonStringEnumConverter() }
    };

    public static void Configure(OpenApiOptions options)
    {
        options.AddDocumentTransformer((document, _, _) =>
        {
            document.Info.Title = "Building Operations API";
            document.Info.Description = "Server-side Microsoft Entra sign-in and Development/Testing-only Local sign-in "
                + "both use revocable secure cookie sessions. Bearer tokens are not accepted. Building and role permissions still apply.";
            document.Components ??= new();
            document.Extensions ??= new Dictionary<string, IOpenApiExtension>();
            document.Extensions["x-validation-messages"] =
                new JsonNodeExtension(JsonSerializer.SerializeToNode(RequestValidation.Messages)!);
            document.Components.SecuritySchemes = new Dictionary<string, IOpenApiSecurityScheme>
            {
                [Cookie] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Cookie,
                    Name = SessionAuthentication.CookieName,
                    Description = "HttpOnly, Secure, SameSite=Strict cookie issued by local login or server-side Microsoft sign-in."
                },
                [Csrf] = new OpenApiSecurityScheme
                {
                    Type = SecuritySchemeType.ApiKey,
                    In = ParameterLocation.Header,
                    Name = SessionAuthentication.CsrfHeader,
                    Description = "In either sign-in mode, get a request token from GET /api/v1/auth/csrf and send it with "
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
                controller.ControllerTypeInfo.AsType() == typeof(LocalAuthController) &&
                controller.ActionName == nameof(LocalAuthController.Login))
            {
                operation.Description = "Available only in Local mode.";
            }
            if (!action.EndpointMetadata.OfType<IAllowAnonymous>().Any())
            {
                operation.Security = [needsCsrf ? Requirement(context.Document, Cookie, Csrf) : Requirement(context.Document, Cookie)];
            }
            else if (needsCsrf)
                operation.Security = [Requirement(context.Document, Csrf)];
            if (operation.Responses?.TryGetValue("201", out var response) == true &&
                response is OpenApiResponse created)
            {
                created.Headers ??= new Dictionary<string, IOpenApiHeader>();
                created.Headers["Location"] = new OpenApiHeader
                {
                    Required = true,
                    Description = "URI reference identifying the resource created by the request.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "uri-reference" }
                };
            }
            if (action is ControllerActionDescriptor leaseAction &&
                leaseAction.ControllerTypeInfo.AsType() == typeof(OccupancyController) &&
                leaseAction.ActionName == nameof(OccupancyController.UpdateLease) &&
                operation.Responses?.TryGetValue("409", out var conflict) == true &&
                conflict is OpenApiResponse amendmentConflict)
                amendmentConflict.Description = "Lease amendment conflict, including lease_ended, lease_terminated, " +
                    "issued_period, lease_overlap, occupancy_outside_lease, or concurrent_change.";
            if (context.Description.RelativePath == "health/live" &&
                operation.Responses?.TryGetValue("200", out var liveResponse) == true &&
                liveResponse is OpenApiResponse live)
            {
                live.Headers ??= new Dictionary<string, IOpenApiHeader>();
                live.Headers["X-Backend-Build"] = new OpenApiHeader
                {
                    Description = "Opaque delivery build ID, present on CI-published backend images.",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
                live.Headers["Cache-Control"] = new OpenApiHeader
                {
                    Required = true,
                    Description = "Liveness is not cacheable (no-store).",
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
            }
            var privateRead = context.Description.RelativePath switch
            {
                "api/v1/me/profile" => "Personal contact details are not cacheable (no-store).",
                OccupancyHistoryPath => "Named occupancy history is not cacheable (no-store).",
                LeaseDocumentPath or LeaseDocumentPath + "/metadata" => "Lease documents and their metadata are not cacheable (no-store).",
                _ => null
            };
            if (privateRead != null && operation.Responses?.TryGetValue("200", out var privateResponse) == true &&
                privateResponse is OpenApiResponse cacheSensitiveResponse)
            {
                cacheSensitiveResponse.Headers ??= new Dictionary<string, IOpenApiHeader>();
                cacheSensitiveResponse.Headers["Cache-Control"] = new OpenApiHeader
                {
                    Required = true,
                    Description = privateRead,
                    Schema = new OpenApiSchema { Type = JsonSchemaType.String }
                };
            }
            if (context.Description.RelativePath == OccupancyHistoryPath &&
                operation.Parameters?.Single(p => p.Name == "on" && p.In == ParameterLocation.Query).Schema is OpenApiSchema on)
                on.Format = "date";
            if (context.Description.RelativePath == LeaseDocumentPath)
            {
                if (method == "POST" && operation.RequestBody?.Content?.TryGetValue("multipart/form-data", out var form) == true &&
                    form is OpenApiMediaType { Schema: OpenApiSchema fileForm })
                    fileForm.Required = new HashSet<string> { "file" };
                if (method == "GET" && operation.Responses?.TryGetValue("200", out var download) == true &&
                    download is OpenApiResponse pdf && pdf.Content?.TryGetValue("application/pdf", out var media) == true &&
                    media is OpenApiMediaType pdfContent)
                {
                    pdfContent.Schema = new OpenApiSchema { Type = JsonSchemaType.String, Format = "binary" };
                    pdf.Description = "Private PDF attachment with a server-generated filename and nosniff header.";
                }
            }
            return Task.CompletedTask;
        });

        options.AddSchemaTransformer((schema, context, _) =>
        {
            var type = context.JsonTypeInfo.Type;
            var underlyingType = Nullable.GetUnderlyingType(type);
            if ((underlyingType ?? type).IsEnum)
            {
                // MVC writes enum names through JsonStringEnumConverter.
                schema.Type = JsonSchemaType.String;
                schema.Format = null;
                schema.Enum = Enum.GetNames(underlyingType ?? type).Select(name => (JsonNode)JsonValue.Create(name)).ToList();
                if (underlyingType is not null && context.ParameterDescription?.Source != BindingSource.Query)
                {
                    schema.Type |= JsonSchemaType.Null;
                    schema.Enum.Add(null!);
                }
            }
            else if (type == typeof(BuildingRequest))
                schema.Examples = [Example(new BuildingRequest("Example Apartments", "100 Sample Street",
                    "Office - office@example.invalid", BuildingStatus.Active))];
            else if (type == typeof(Building) || type == typeof(Page<Building>))
            {
                var building = new Building
                {
                    Id = Guid.Parse("10000000-0000-0000-0000-000000000001"),
                    Name = "Example Apartments",
                    Address = "100 Sample Street",
                    Contact = "Office - office@example.invalid",
                    Status = BuildingStatus.Active,
                    Version = [0, 0, 0, 0, 0, 0, 0, 1]
                };
                schema.Examples = [type == typeof(Building)
                    ? Example(building)
                    : Example(new Page<Building>([building], 1, 25, 1))];
            }
            // MVC validates these records' constructor parameters, not their JSON properties.
            if (type == typeof(LeaseRenewalRequest) && schema.Properties?["monthlyRent"] is OpenApiSchema rent)
            {
                rent.Minimum = LeaseRenewalRequest.MinimumRent;
                rent.Maximum = LeaseRenewalRequest.MaximumRent;
            }
            if (type == typeof(LeaseTerminationRequest) && schema.Properties?["reason"] is OpenApiSchema reason)
                reason.MaxLength = LeaseTerminationRequest.ReasonLimit;
            if ((type == typeof(Building) || type == typeof(Floor) || type == typeof(Unit) || type == typeof(LayoutFeature) ||
                type == typeof(Household) || type == typeof(Notification)) &&
                schema.Properties is { } properties)
                schema.Required = properties.Keys.ToHashSet();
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
