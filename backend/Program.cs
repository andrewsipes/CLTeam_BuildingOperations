using System.Security.Claims;
using System.Threading.RateLimiting;
using BuildingOperations.Shared;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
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
builder.Services.AddControllers().AddJsonOptions(options =>
    options.JsonSerializerOptions.Converters.Add(new System.Text.Json.Serialization.JsonStringEnumConverter()));
builder.Services.AddOpenApi();
builder.Services.AddDbContext<OperationsDbContext>(options => options.UseSqlServer(
    builder.Configuration.GetConnectionString("Operations")
        ?? throw new InvalidOperationException("ConnectionStrings:Operations is required.")));
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<Access>();
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<ReadCache>();
builder.Services.AddScoped<Changes>();
builder.Services.AddScoped<ScheduledOperations>();
builder.Services.AddHostedService<OperationsWorker>();
builder.Services.AddHealthChecks().AddDbContextCheck<OperationsDbContext>("sql");

var localAuthentication = LocalAuthentication.Enabled(builder.Configuration, builder.Environment);
SessionAuthentication.Configure(builder.Services, SessionPolicy.Read(builder.Configuration));
if (builder.Configuration["Auth:KeyPath"] is { Length: > 0 } keyPath)
    builder.Services.AddDataProtection().SetApplicationName("BuildingOperations").PersistKeysToFileSystem(new DirectoryInfo(keyPath));
if (localAuthentication) LocalAuthentication.Configure(builder.Services);
else MicrosoftAuthentication.Configure(builder.Services, builder.Configuration, builder.Environment);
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
            context.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? context.User.FindFirstValue("oid") ??
                context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
            _ => new FixedWindowRateLimiterOptions { PermitLimit = 200, Window = TimeSpan.FromMinutes(1) }));
});

var app = builder.Build();
app.UseExceptionHandler();
app.Use(async (context, next) =>
{
    if (!context.Request.IsHttps && !context.Request.Path.StartsWithSegments("/health"))
    {
        context.Response.StatusCode = 400;
        await context.Response.WriteAsJsonAsync(new { title = "HTTPS is required." });
        return;
    }
    context.Response.Headers["X-Correlation-ID"] = context.TraceIdentifier;
    context.Response.Headers["X-Content-Type-Options"] = "nosniff";
    using var scope = app.Logger.BeginScope(new Dictionary<string, object>
    { ["CorrelationId"] = context.TraceIdentifier });
    await next();
    app.Logger.LogInformation("HTTP {Method} completed {StatusCode}", context.Request.Method, context.Response.StatusCode);
});
app.UseStatusCodePages();
if (!app.Environment.IsDevelopment() && !app.Environment.IsEnvironment("Testing"))
{
    app.UseHsts();
    app.UseHttpsRedirection();
}
app.UseCors();
app.UseAuthentication();
app.UseRateLimiter();
if (localAuthentication || !app.Environment.IsEnvironment("Testing"))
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
app.MapControllers();
app.MapHealthChecks("/health/ready").AllowAnonymous();
app.MapGet("/health/live", () => Results.Ok(new { status = "live" })).AllowAnonymous();
app.MapOpenApi().RequireAuthorization();

if (args.Contains("--migrate") || args.Contains("--seed") || args.Contains("--bootstrap") || args.Contains("--seed-role-tests"))
{
    await using var scope = app.Services.CreateAsyncScope();
    var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
    if (args.Contains("--migrate")) await db.Database.MigrateAsync();
    if (args.Contains("--bootstrap")) await SeedData.BootstrapAsync(db, app.Configuration);
    if (args.Contains("--seed"))
    {
        if (!app.Environment.IsDevelopment()) throw new InvalidOperationException("Synthetic seeding requires Development.");
        await SeedData.SeedAsync(db);
    }
    if (args.Contains("--seed-role-tests"))
    {
        await RoleTestData.SeedAsync(db, app.Configuration, app.Environment, app.Services.GetRequiredService<TimeProvider>());
        app.Logger.LogInformation("Four local role-test accounts are ready in Role Test Building.");
    }
}
if (!args.Contains("--exit")) await app.RunAsync();

public partial class Program;
