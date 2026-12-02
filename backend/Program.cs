using System.Security.Claims;
using System.Threading.RateLimiting;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.IdentityModel.Tokens;
using Microsoft.AspNetCore.Antiforgery;
using Microsoft.AspNetCore.RateLimiting;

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
builder.Logging.ClearProviders();
builder.Logging.AddJsonConsole();
builder.Services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
{
    context.ProblemDetails.Extensions["traceId"] = context.HttpContext.TraceIdentifier;
});
builder.Services.AddExceptionHandler<ApiExceptionHandler>();
builder.Services.AddControllers(options =>
{
    var messages = options.ModelBindingMessageProvider;
    messages.SetAttemptedValueIsInvalidAccessor((_, field) => $"Enter a valid value for {field}.");
    messages.SetNonPropertyAttemptedValueIsInvalidAccessor(_ => "Enter a valid value.");
    messages.SetValueIsInvalidAccessor(_ => "Enter a valid value.");
    messages.SetValueMustNotBeNullAccessor(_ => "A value is required.");
}).AddJsonOptions(options =>
{
    options.AllowInputFormatterExceptionMessages = false;
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter());
});
builder.Services.AddOpenApi(ApiContract.Configure);
builder.Services.AddDbContext<OperationsDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString("Operations")
        ?? throw new InvalidOperationException("ConnectionStrings:Operations is required."))
    .ConfigureWarnings(warnings => warnings.Ignore(CoreEventId.SaveChangesFailed, CoreEventId.QueryIterationFailed)));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Access>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReadCache>();
builder.Services.AddScoped<Changes>();
builder.Services.AddScoped<ScheduledOperations>();
builder.Services.AddHostedService<OperationsWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<OperationsDbContext>("sql");

var localAuthentication = LocalAuthentication.Enabled(builder.Configuration, builder.Environment);
if (localAuthentication) LocalAuthentication.Configure(builder.Services);
else
{
    var tenantId = builder.Configuration["Entra:TenantId"];
    var audience = builder.Configuration["Entra:Audience"];
    if (!builder.Environment.IsEnvironment("Testing") &&
        (!Guid.TryParse(tenantId, out _) || string.IsNullOrWhiteSpace(audience)))
        throw new InvalidOperationException("Configure Entra:TenantId and Entra:Audience before starting the API.");

    builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
    {
        var authTenant = builder.Configuration["Entra:TenantId"];
        var authAudience = builder.Configuration["Entra:Audience"];
        options.Authority = $"https://login.microsoftonline.com/{authTenant}/v2.0";
        options.Audience = authAudience;
        options.MapInboundClaims = false;
        options.RequireHttpsMetadata = true;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = $"https://login.microsoftonline.com/{authTenant}/v2.0",
            ValidateAudience = true,
            ValidAudience = authAudience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            NameClaimType = "oid",
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        options.Events = new JwtBearerEvents
        {
            OnTokenValidated = context =>
            {
                var principal = context.Principal!;
                var scopes = principal.FindFirstValue("scp")?.Split(' ') ?? [];
                if (principal.FindFirstValue("tid") != authTenant ||
                    !Guid.TryParse(principal.FindFirstValue("oid"), out _) ||
                    !scopes.Contains(builder.Configuration["Entra:Scope"] ?? "access_as_user"))
                    context.Fail("A delegated token for the configured tenant and API scope is required.");
                return Task.CompletedTask;
            }
        };
    });
}
builder.Services.AddAuthorization(options => options.FallbackPolicy =
    new AuthorizationPolicyBuilder().RequireAuthenticatedUser().Build());
builder.Services.AddCors(options => options.AddDefaultPolicy(policy =>
{
    var origins = builder.Configuration.GetSection("Cors:Origins").Get<string[]>() ?? [];
    if (origins.Length > 0) policy.WithOrigins(origins).AllowAnyHeader().AllowAnyMethod();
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
            context.User.FindFirstValue("oid") ?? context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 200, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.Use(async (context, next) =>
{
    context.Response.OnStarting(() =>
    {
        context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
        context.Response.Headers["X-Content-Type-Options"] = "nosniff";
        return Task.CompletedTask;
    });
    await next();
    app.Logger.LogInformation("HTTP {Method} completed {StatusCode} ({CorrelationId})",
        context.Request.Method, context.Response.StatusCode, context.TraceIdentifier);
});
app.UseExceptionHandler();
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
if (localAuthentication)
{
    app.Use(async (context, next) =>
    {
        if (!HttpMethods.IsGet(context.Request.Method) && !HttpMethods.IsHead(context.Request.Method) &&
            !HttpMethods.IsOptions(context.Request.Method))
        {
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
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapOpenApi().RequireAuthorization();

var bootstrap = args.Contains("--bootstrap");
var ensureLocalAdmin = args.Contains("--ensure-local-admin");
if (bootstrap && ensureLocalAdmin)
    throw new InvalidOperationException("Choose either --bootstrap or --ensure-local-admin, not both.");
if (args.Contains("--migrate") || args.Contains("--seed") || bootstrap || ensureLocalAdmin)
{
    try
    {
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        if (args.Contains("--migrate")) await db.Database.MigrateAsync();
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
            if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Synthetic seeding requires Development.");
            await SeedData.SeedAsync(db);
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
