using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

internal static class AuditRequestState
{
    private static readonly object CommitKey = new();
    private static readonly object FailureKey = new();
    public static void MarkCommitted(HttpContext? context)
    {
        if (context is not null) context.Items[CommitKey] = true;
    }
    public static bool IsCommitted(HttpContext context) => context.Items.ContainsKey(CommitKey);
    public static void MarkFailureRecorded(HttpContext context) => context.Items[FailureKey] = true;
    public static bool IsFailureRecorded(HttpContext context) => context.Items.ContainsKey(FailureKey);
}

[AttributeUsage(AttributeTargets.Method)]
public sealed class AuditOperationAttribute(string action, string entityType, string routeKey = "id") : Attribute
{
    public string Action { get; } = action;
    public string EntityType { get; } = entityType;
    public string RouteKey { get; } = routeKey;
}

public sealed class AuditFailureWriter(IServiceScopeFactory scopes, TimeProvider time, ILogger<AuditFailureWriter> logger,
    SecurityEventLog security)
{
    public async Task WriteAsync(HttpContext context, AuditOperationAttribute operation, int status, string code)
    {
        var target = Guid.TryParse(context.Request.RouteValues[operation.RouteKey]?.ToString(), out var id)
            ? id : (Guid?)null;
        var audit = new AuditEntry
        {
            Action = operation.Action,
            EntityType = target is null ? "OperationAttempt" : operation.EntityType,
            ResourceId = target ?? Guid.NewGuid(),
            At = time.GetUtcNow(),
            ActorType = context.User.Identity?.IsAuthenticated == true ? "Unknown" : "Anonymous",
            Outcome = "Failure",
            CorrelationId = context.TraceIdentifier,
            ChangesJson = JsonSerializer.Serialize(new
            {
                targetEntityType = operation.EntityType,
                targetEntityId = target,
                status,
                code,
                committed = AuditRequestState.IsCommitted(context),
                endpoint = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText
            })
        };
        await PersistAsync(audit, context.User);
        AuditRequestState.MarkFailureRecorded(context);
        security.Rejected(audit, status);
    }

    public Task WriteSystemAsync(string action, Guid runId, string correlationId, string code)
        => PersistAsync(new AuditEntry
        {
            ActorType = "System",
            EntityType = "ScheduledRun",
            ResourceId = runId,
            Action = action,
            At = time.GetUtcNow(),
            Outcome = "Failure",
            CorrelationId = correlationId,
            ChangesJson = JsonSerializer.Serialize(new { code, committed = false })
        }, null);

    private async Task PersistAsync(AuditEntry audit, ClaimsPrincipal? principal)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
            if (principal?.Identity?.IsAuthenticated == true)
            {
                if (principal.Identity.AuthenticationType == SessionAuthentication.Scheme &&
                    Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var accountId))
                    audit.ActorId = await db.Accounts.Where(a => a.Id == accountId)
                        .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(timeout.Token);
                else if (Guid.TryParse(principal.FindFirstValue("oid"), out var oid))
                    audit.ActorId = await db.Accounts.Where(a => a.ObjectId == oid)
                        .Select(a => (Guid?)a.Id).SingleOrDefaultAsync(timeout.Token);
                if (audit.ActorId is not null) audit.ActorType = "Account";
            }
            // No unverified request building ID is exposed in a building-scoped viewer.
            db.Audit.Add(audit);
            await db.SaveChangesAsync(timeout.Token);
        }
        catch (Exception exception) when (FailureLog.IsDatabaseFailure(exception) ||
            exception is OperationCanceledException or TimeoutException)
        {
            FailureLog.Write(logger, LogLevel.Critical, "audit_persistence_failed", exception, audit.CorrelationId);
            throw;
        }
    }
}

public sealed class AuditFailureMiddleware(RequestDelegate next)
{
    private static readonly AuditOperationAttribute Denied = new("access.denied", "OperationAttempt", "__none");

    public async Task InvokeAsync(HttpContext context, AuditFailureWriter failures)
    {
        var operation = context.GetEndpoint()?.Metadata.GetMetadata<AuditOperationAttribute>();
        try
        {
            await next(context);
        }
        catch (Exception exception)
        {
            var (status, code, _) = ApiErrors.Describe(exception);
            if (!AuditRequestState.IsFailureRecorded(context) && (operation is not null || status is 401 or 403))
                await failures.WriteAsync(context, operation ?? Denied, status, code);
            throw;
        }
        var responseStatus = context.Response.StatusCode;
        if (!AuditRequestState.IsFailureRecorded(context) &&
            (operation is not null && responseStatus >= 400 || responseStatus is 401 or 403))
            await failures.WriteAsync(context, operation ?? Denied, responseStatus, "request_rejected");
    }
}
