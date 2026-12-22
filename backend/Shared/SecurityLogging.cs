using Microsoft.Extensions.Logging.Console;

namespace BuildingOperations.Shared;

public static class SecurityLogging
{
    public static void Configure(ILoggingBuilder logging)
    {
        logging.Services.PostConfigure<JsonConsoleFormatterOptions>(options => options.IncludeScopes = false);
        logging.Services.PostConfigure<LoggerFilterOptions>(options =>
        {
            // Wrap every rule so a more-specific configuration override cannot expose framework payloads.
            for (var index = 0; index < options.Rules.Count; index++)
            {
                var rule = options.Rules[index];
                options.Rules[index] = new LoggerFilterRule(rule.ProviderName, rule.CategoryName, rule.LogLevel,
                    (provider, category, level) => IsReviewedCategory(category) &&
                        (rule.Filter?.Invoke(provider, category, level) ?? true));
            }
            options.Rules.Insert(0, new LoggerFilterRule(null, null, null,
                (_, category, _) => IsReviewedCategory(category)));
        });
    }

    private static bool IsReviewedCategory(string? category) => category is "Program" or "Microsoft.Hosting.Lifetime" ||
        category?.StartsWith("BuildingOperations.", StringComparison.Ordinal) == true;
}

public sealed class SecurityEventLog(ILogger<SecurityEventLog> logger)
{
    public void Rejected(AuditEntry audit, int status)
    {
        var kind = audit.Action == "session.signed_in" ? "sign_in.failed" :
            status is 401 or 403 ? "permission.denied" :
            IsRoleChange(audit.Action) ? "role.change_failed" : null;
        if (kind is not null) Write(LogLevel.Warning, kind, audit, status);
    }

    public void CommittedRoles(IEnumerable<AuditEntry> audits)
    {
        foreach (var audit in audits.Where(a => a.Outcome == "Success" && IsRoleChange(a.Action)))
            Write(LogLevel.Information, "role.changed", audit, null);
    }

    private static bool IsRoleChange(string action) => action is "role.granted" or "role.updated" or "role.revoked";

    private void Write(LogLevel level, string kind, AuditEntry audit, int? status)
        => logger.Log(level,
            "Security {SecurityEvent}: {Action}, actor {ActorId}, resource {ResourceId}, outcome {Outcome}, status {StatusCode} ({CorrelationId})",
            kind, audit.Action, audit.ActorId, audit.ResourceId, audit.Outcome, status, audit.CorrelationId);
}
