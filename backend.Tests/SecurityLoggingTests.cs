using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using BuildingOperations.Shared;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Logging.Console;
using Xunit;

namespace BuildingOperations.Tests;

public sealed partial class ApiTests
{
    [Fact]
    public async Task PermissionDenialsWithoutOperationMetadataAreAuditedAndLoggedOnce()
    {
        var logs = new FailureLogCapture(LogLevel.Information);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var anonymous = factory.Client();
        using var resident = factory.Client(ApiFactory.ResidentOid);
        var responses = new[]
        {
            await anonymous.GetAsync("/api/v1/accounts?private=synthetic-private-query"),
            await resident.GetAsync("/api/v1/accounts?private=synthetic-private-query"),
            await resident.PostAsJsonAsync($"/api/v1/accounts/{factory.TechnicianId}/roles",
                new { role = "Administrator", privateText = "synthetic-private-body" })
        };
        Assert.Equal(HttpStatusCode.Unauthorized, responses[0].StatusCode);
        Assert.All(responses.Skip(1), response => Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode));
        var problem = await responses[1].Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("forbidden", problem.GetProperty("title").GetString());
        Assert.Equal(Assert.Single(responses[1].Headers.GetValues("X-Correlation-ID")), problem.GetProperty("traceId").GetString());

        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        foreach (var response in responses)
        {
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            var audit = await db.Audit.AsNoTracking().SingleAsync(a => a.CorrelationId == correlation);
            Assert.Equal(response == responses[2] ? "role.granted" : "access.denied", audit.Action);
            Assert.Equal("Failure", audit.Outcome);
            Assert.Null(audit.BuildingId);
            Assert.Equal(response == responses[0] ? "Anonymous" : "Account", audit.ActorType);
            Assert.Equal(response == responses[0] ? null : (Guid?)factory.ResidentId, audit.ActorId);
            using var context = JsonDocument.Parse(audit.ChangesJson);
            Assert.Equal((int)response.StatusCode, context.RootElement.GetProperty("status").GetInt32());
            Assert.Contains("api/v1/accounts", context.RootElement.GetProperty("endpoint").GetString());
            Assert.DoesNotContain("synthetic-private", audit.ChangesJson);
            var log = Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", correlation)) &&
                entry.State.Contains(new("SecurityEvent", "permission.denied")));
            Assert.Equal(LogLevel.Warning, log.Level);
            Assert.Contains(new KeyValuePair<string, object?>("ActorId", audit.ActorId), log.State);
            Assert.False(log.HasException);
            response.Dispose();
        }
        Assert.DoesNotContain("synthetic-private", logs.Serialized);
    }

    [Fact]
    public async Task RoleSecurityLogsFollowCommittedAuditRecordsAndExcludeRolledBackChanges()
    {
        var logs = new FailureLogCapture(LogLevel.Information);
        factory.Services.GetRequiredService<ILoggerFactory>().AddProvider(logs);
        using var admin = factory.Client(ApiFactory.AdminOid);
        using var granted = await admin.PostAsJsonAsync($"/api/v1/accounts/{factory.TechnicianId}/roles",
            new { role = "Resident", buildingId = factory.BuildingId });
        Assert.Equal(HttpStatusCode.Created, granted.StatusCode);
        var grant = await granted.Content.ReadFromJsonAsync<JsonElement>();
        var id = grant.GetProperty("id").GetGuid();
        var path = $"/api/v1/accounts/{factory.TechnicianId}/roles/{id}";
        await using var scope = factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
        var assignment = await db.Roles.AsNoTracking().SingleAsync(r => r.Id == id);
        using var updated = await admin.PutAsJsonAsync(path,
            new { role = "BuildingManager", buildingId = factory.BuildingId, assignment.Version });
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        using var stale = await admin.PutAsJsonAsync(path,
            new { role = "Technician", buildingId = factory.BuildingId, assignment.Version });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var problem = await stale.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("concurrent_change", problem.GetProperty("title").GetString());
        var staleCorrelation = Assert.Single(stale.Headers.GetValues("X-Correlation-ID"));
        Assert.Equal(staleCorrelation, problem.GetProperty("traceId").GetString());
        Assert.False(await db.Audit.AnyAsync(a => a.CorrelationId == staleCorrelation && a.Outcome == "Success"));
        Assert.DoesNotContain(logs.Entries, entry => entry.State.Contains(new("CorrelationId", staleCorrelation)) &&
            entry.State.Contains(new("SecurityEvent", "role.changed")));
        Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", staleCorrelation)) &&
            entry.State.Contains(new("SecurityEvent", "role.change_failed")));
        using var revoked = await admin.DeleteAsync(path);
        Assert.Equal(HttpStatusCode.NoContent, revoked.StatusCode);

        foreach (var response in new[] { granted, updated, revoked })
        {
            var correlation = Assert.Single(response.Headers.GetValues("X-Correlation-ID"));
            var audit = await db.Audit.AsNoTracking().SingleAsync(a => a.CorrelationId == correlation &&
                a.Outcome == "Success" && !a.Action.StartsWith("database."));
            var log = Assert.Single(logs.Entries, entry => entry.State.Contains(new("CorrelationId", correlation)) &&
                entry.State.Contains(new("SecurityEvent", "role.changed")));
            Assert.Equal(LogLevel.Information, log.Level);
            Assert.Contains(new KeyValuePair<string, object?>("Action", audit.Action), log.State);
            Assert.Contains(new KeyValuePair<string, object?>("ActorId", audit.ActorId), log.State);
            Assert.Contains(new KeyValuePair<string, object?>("ResourceId", id), log.State);
            Assert.False(log.HasException);
        }
        Assert.Equal(3, logs.Entries.Count(entry => entry.State.Contains(new("SecurityEvent", "role.changed"))));
    }
}

public sealed class SecurityLoggingTests
{
    [Fact]
    public void JsonConsoleExcludesAmbientRequestScopesEvenWhenEnabledByConfiguration()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Logging.ClearProviders();
        builder.Logging.AddJsonConsole(options => options.IncludeScopes = true);
        SecurityLogging.Configure(builder.Logging);
        using var host = builder.Build();
        var formatter = Assert.Single(host.Services.GetServices<ConsoleFormatter>(),
            formatter => formatter.Name == ConsoleFormatterNames.Json);
        var scopes = new LoggerExternalScopeProvider();
        using var scope = scopes.Push(new Dictionary<string, object?>
        {
            ["RequestPath"] = "/synthetic-private-path",
            ["PersonalData"] = "synthetic-private-identity"
        });
        var entry = new LogEntry<string>(LogLevel.Warning, "BuildingOperations.Shared.SecurityEventLog",
            default, "Safe security event", null, static (message, _) => message);
        using var output = new StringWriter();
        formatter.Write(in entry, scopes, output);
        using var json = JsonDocument.Parse(output.ToString());
        Assert.Equal("Safe security event", json.RootElement.GetProperty("Message").GetString());
        Assert.False(json.RootElement.TryGetProperty("Scopes", out _));
        Assert.DoesNotContain("synthetic-private", output.ToString());
    }

    [Fact]
    public void FrameworkPayloadsRemainExcludedDespiteCategoryAndProviderTraceOverrides()
    {
        var builder = Host.CreateApplicationBuilder();
        builder.Configuration.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Logging:LogLevel:Default"] = "Trace",
            ["Logging:LogLevel:Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectHandler"] = "Trace",
            ["Logging:Console:LogLevel:Microsoft.EntityFrameworkCore"] = "Trace"
        });
        var logs = new ApiTests.FailureLogCapture(LogLevel.Trace);
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();
        builder.Logging.AddProvider(logs);
        SecurityLogging.Configure(builder.Logging);
        using var host = builder.Build();
        var loggers = host.Services.GetRequiredService<ILoggerFactory>();
        foreach (var category in new[] { "Microsoft.AspNetCore.Hosting.Diagnostics",
            "Microsoft.AspNetCore.Authentication.OpenIdConnect.OpenIdConnectHandler",
            "Microsoft.AspNetCore.Diagnostics.ExceptionHandlerMiddleware",
            "Microsoft.EntityFrameworkCore.Database.Command", "Microsoft.EntityFrameworkCore.Query",
            "Microsoft.IdentityModel", "System.Net.Http.HttpClient", "Unreviewed.Provider" })
        {
            var logger = loggers.CreateLogger(category);
            Assert.False(logger.IsEnabled(LogLevel.Critical));
            logger.LogCritical(new InvalidOperationException("synthetic-private-exception"),
                "Unreviewed payload {PersonalData}", "synthetic-private-content");
        }
        var safeLogger = loggers.CreateLogger("BuildingOperations.Shared.ReadCache");
        safeLogger.LogDebug("Reviewed cache diagnostic");
        Assert.Contains(logs.Entries, entry => entry.Message == "Reviewed cache diagnostic");
        Assert.DoesNotContain("synthetic-private", logs.Serialized);
    }
}
