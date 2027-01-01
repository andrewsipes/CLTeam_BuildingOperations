using System.Security.Claims;
using System.Threading.RateLimiting;
using BuildingOperations.Modules.Billing.Adapters;
using BuildingOperations.Modules.Billing.Application;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;

static string? NormalizeOrigin(string origin)
{
    if (!Uri.TryCreate(origin, UriKind.Absolute, out var uri) ||
        (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) ||
        uri.UserInfo.Length > 0 || uri.AbsolutePath != "/" || uri.Query.Length > 0 || uri.Fragment.Length > 0)
        return null;
    return uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
}

if (args.FirstOrDefault() == "--migrate-hosted")
{
    await HostedMigrations.RunAsync(args);
    return;
}

if (args.Contains("--health-check"))
{
    using var client = new HttpClient { Timeout = TimeSpan.FromSeconds(4) };
    try
    {
        var response = await client.GetAsync("http://127.0.0.1:8080/health/ready");
        Environment.ExitCode = response.IsSuccessStatusCode ? 0 : 1;
    }
    catch (HttpRequestException) { Environment.ExitCode = 1; }
    catch (TaskCanceledException) { Environment.ExitCode = 1; }
    return;
}

var builder = WebApplication.CreateBuilder(args);
if (builder.Configuration.GetSection("Hosting:TrustedProxyAddresses").Exists())
    throw new InvalidOperationException("Hosting:TrustedProxyAddresses has been removed. Remove the setting and see OPS-C04 for supported HTTP hosting.");
if (builder.Configuration.GetValue<bool>("ForwardedHeaders_Enabled"))
    throw new InvalidOperationException("Disable ASPNETCORE_FORWARDEDHEADERS_ENABLED; client forwarding headers are not trusted.");
var appServiceHttpsOnly = builder.Configuration.GetValue<bool>("Hosting:AppServiceHttpsOnly");
if (appServiceHttpsOnly && (string.IsNullOrWhiteSpace(builder.Configuration["WEBSITE_INSTANCE_ID"]) ||
    (builder.Configuration["Auth:Mode"] ?? "Entra") != "Entra"))
    throw new InvalidOperationException("Hosting:AppServiceHttpsOnly requires Azure App Service and Entra authentication.");
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
SecurityLogging.Configure(builder.Logging);
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddControllers(options =>
{
    var messages = options.ModelBindingMessageProvider;
    messages.SetAttemptedValueIsInvalidAccessor((_, _) => RequestValidation.Messages["invalid"]);
    messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => RequestValidation.Messages["invalid"]);
    messages.SetValueIsInvalidAccessor(_ => RequestValidation.Messages["invalid"]);
    messages.SetValueMustNotBeNullAccessor(_ => RequestValidation.Messages["required"]);
    options.ModelMetadataDetailsProviders.Add(new RequestValidationMetadataProvider());
}).AddJsonOptions(options =>
{
    options.AllowInputFormatterExceptionMessages = false;
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});
builder.Services.AddOpenApi(ApiContract.Configure);
// Local SqlClient pooling keeps its defaults; the opt-in Azure SQL profile is documented in docs/architecture/sql-transactions-and-pooling.md.
builder.Services.AddDbContext<OperationsDbContext>(options => options.UseSqlServer(
    SqlConnectionSettings.GetOperationsConnectionString(builder.Configuration))
    .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.SaveChangesFailed, CoreEventId.QueryIterationFailed)));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Access>();
builder.Services.AddScoped<CurrentAccount>();
builder.Services.AddScoped<IAuthorizationHandler, BuildingAccessHandler>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<BuildingOperations.Modules.Billing.ISimulatedPaymentProvider, FakePaymentProvider>();
builder.Services.AddScoped<IPaymentAuthorization, SqlPaymentAuthorization>();
builder.Services.AddScoped<IPaymentStore, SqlPaymentStore>();
builder.Services.AddScoped<SimulatedPaymentService>();
builder.Services.AddMemoryCache();
builder.Services.AddSingleton<ReadCache>();
builder.Services.AddScoped<Changes>();
builder.Services.AddSingleton<AuditFailureWriter>();
builder.Services.AddSingleton<SecurityEventLog>();
builder.Services.AddScoped<ScheduledOperations>();
builder.Services.AddSingleton<JobHealth>();
builder.Services.AddHostedService<OperationsWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<OperationsDbContext>("sql");

var localAuthentication = LocalAuthentication.Enabled(builder.Configuration, builder.Environment);
var localHttp = builder.Configuration.GetValue<bool>("Auth:AllowLocalHttp");
if (localHttp && (!localAuthentication || !builder.Environment.IsDevelopment() ||
    !Uri.TryCreate(builder.Configuration["Auth:PublicOrigin"], UriKind.Absolute, out var localOrigin) ||
    localOrigin.Scheme != Uri.UriSchemeHttp || localOrigin.Host != "localhost"))
    throw new InvalidOperationException("Auth:AllowLocalHttp requires Development, Local authentication, and an HTTP localhost public origin.");
SessionAuthentication.Configure(builder.Services, SessionPolicy.Read(builder.Configuration), localHttp);
var corsOrigins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
var allowedOriginKeys = corsOrigins.Select(NormalizeOrigin).OfType<string>()
    .ToHashSet(StringComparer.OrdinalIgnoreCase);
if (builder.Configuration["Auth:KeyPath"] is { Length: > 0 } keyPath)
    builder.Services.AddDataProtection().SetApplicationName("BuildingOperations").PersistKeysToFileSystem(new DirectoryInfo(keyPath));
if (localAuthentication) LocalAuthentication.Configure(builder.Services);
else MicrosoftAuthentication.Configure(builder.Services, builder.Configuration, builder.Environment);
builder.Services.AddAuthorization(BuildingPolicies.Configure);
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    if (corsOrigins.Length > 0) policy.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod();
}));
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddFixedWindowLimiter("login", limiter =>
    {
        limiter.PermitLimit = 10;
        limiter.Window = TimeSpan.FromMinutes(1);
    });
    options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(context =>
        RateLimitPartition.GetFixedWindowLimiter(
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("oid") ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 200, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
if (appServiceHttpsOnly)
{
    // HTTPS Only at App Service ingress is the trust boundary, not a request header.
    app.Use((context, next) =>
    {
        context.Request.Scheme = Uri.UriSchemeHttps;
        return next(context);
    });
}
if (!app.Environment.IsDevelopment()) app.UseHsts();
app.Use(async (context, next) =>
{
    // The exception handler clears headers; retain the value selected by UseHsts.
    var hsts = context.Response.Headers.StrictTransportSecurity;
    context.Response.OnStarting(() =>
    {
        if (hsts.Count > 0) context.Response.Headers.StrictTransportSecurity = hsts;
        context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        context.Response.Headers["Referrer-Policy"] = "no-referrer";
        return Task.CompletedTask;
    });
    using var scope = app.Logger.BeginScope(new Dictionary<string, object>
    { ["CorrelationId"] = context.TraceIdentifier });
    await next();
    var method = context.Request.Method is "GET" or "HEAD" or "POST" or "PUT" or "PATCH" or "DELETE" or
        "OPTIONS" or "CONNECT" or "TRACE" ? context.Request.Method : "OTHER";
    app.Logger.LogInformation("HTTP {Method} completed {StatusCode} ({CorrelationId})",
        method, context.Response.StatusCode, context.TraceIdentifier);
});
app.UseExceptionHandler();
app.UseStatusCodePages();
app.UseRouting();
app.UseCors();
app.UseMiddleware<AuditFailureMiddleware>();
app.UseAuthentication();
app.UseRateLimiter();
if (localAuthentication || !app.Environment.IsEnvironment("Testing"))
{
    app.Use(async (context, next) =>
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
            !HttpMethods.IsOptions(context.Request.Method))
        {
            var origin = context.Request.Headers["Origin"];
            var originKey = origin.Count == 1 ? NormalizeOrigin(origin[0] ?? string.Empty) : null;
            if (origin.Count > 0 && (originKey is null || !allowedOriginKeys.Contains(originKey)))
                throw new DomainException(400, "invalid_csrf", "Refresh the page and retry the request.");
            try { await context.RequestServices.GetRequiredService<IAntiforgery>().ValidateRequestAsync(context); }
            catch (AntiforgeryValidationException)
            {
                throw new DomainException(400, "invalid_csrf", "Refresh the page and retry the request.");
            }
        }
        await next();
    });
}
app.UseAuthorization();
if (app.Environment.IsDevelopment())
{
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("../openapi/v1.json", "Building Operations API v1");
        options.ConfigObject.ValidatorUrl = "none";
    });
}
app.MapControllers();
app.MapHealthChecks("/health/ready").AllowAnonymous();
app.MapGet("/health/live", (HttpContext context) =>
{
    if (Environment.GetEnvironmentVariable("DELIVERY_BUILD_ID") is { Length: > 0 } build)
        context.Response.Headers["X-Backend-Build"] = build;
    context.Response.Headers.CacheControl = "no-store";
    return TypedResults.Ok(new LivenessResponse("live"));
}).AllowAnonymous();
app.MapOpenApi().RequireAuthorization();

var bootstrap = args.Contains("--bootstrap");
var ensureLocalAdmin = args.Contains("--ensure-local-admin");
if (bootstrap && ensureLocalAdmin)
    throw new InvalidOperationException("Choose either --bootstrap or --ensure-local-admin, not both.");
if (args.Contains("--migrate") || args.Contains("--seed") || args.Contains("--provision-app-login") || bootstrap || ensureLocalAdmin ||
    args.Contains("--seed-role-tests") || args.Contains("--seed-dashboard-tests") || args.Contains("--seed-layout-features"))
{
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        if (args.Contains("--migrate")) await db.Database.MigrateAsync();
        if (args.Contains("--provision-app-login")) await DatabaseInitialization.ProvisionApplicationAsync(app.Configuration);
        if (bootstrap) await SeedData.BootstrapAsync(db, app.Configuration);
        if (ensureLocalAdmin)
        {
            if (await SeedData.EnsureLocalAdminAsync(db, app.Configuration, app.Environment))
                app.Logger.LogInformation("Created the initial local administrator.");
            else
                app.Logger.LogInformation("An enabled local administrator already exists. Existing credentials and lockout state were left unchanged.");
        }
        if (args.Contains("--seed"))
        {
            var created = await DemoSeedData.SeedAsync(db, app.Configuration, app.Environment,
                app.Services.GetRequiredService<TimeProvider>());
            app.Logger.LogInformation(created ? "Created the PX-08 synthetic demo fixtures." :
                "PX-08 demo fixtures already exist; passwords and workflow progress were preserved.");
        }
        if (args.Contains("--seed-layout-features"))
        {
            var created = await DemoLayoutFeatures.SeedAsync(db, app.Configuration, app.Environment,
                app.Services.GetRequiredService<TimeProvider>());
            app.Logger.LogInformation(created ? "Added synthetic structural layout features without changing units." :
                "Structural layout examples were previously initialized; saved edits were preserved.");
        }
        if (args.Contains("--seed-role-tests"))
        {
            await RoleTestData.SeedAsync(db, app.Configuration, app.Environment, app.Services.GetRequiredService<TimeProvider>());
            app.Logger.LogInformation("Four local role-test accounts are ready in Role Test Building.");
        }
        if (args.Contains("--seed-dashboard-tests"))
        {
            var created = await DashboardTestData.SeedAsync(db, app.Configuration, app.Environment,
                app.Services.GetRequiredService<TimeProvider>());
            app.Logger.LogInformation(created
                ? "Created Dashboard Demo buildings and role-dashboard scenarios. Existing passwords and data were preserved."
                : "Dashboard Demo data already exists. Existing fixtures and workflow progress were left unchanged.");
        }
    }
    catch (Exception exception) when (FailureLog.IsDatabaseFailure(exception))
    {
        FailureLog.Write(app.Logger, LogLevel.Error, "database_initialization_failed", exception);
        Environment.ExitCode = 1;
        await app.DisposeAsync();
        return;
    }
}
if (!args.Contains("--exit")) await app.RunAsync();

public partial class Program;

internal sealed record LivenessResponse(string Status);
