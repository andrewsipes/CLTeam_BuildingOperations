using System.Diagnostics;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class DomainException(int status, string code, string message) : Exception(message)
{
    public int Status { get; } = status;
    public string Code { get; } = code;
    public static DomainException NotFound() => new(404, "not_found", "The requested resource was not found.");
    public static DomainException Forbidden() => new(403, "forbidden", "You do not have permission for this operation.");
    public static DomainException Conflict(string code, string message) => new(409, code, message);
    public static DomainException Unprocessable(string code, string message) => new(422, code, message);
}

internal static class FailureLog
{
    public static bool IsDatabaseFailure(Exception exception) => exception is DbUpdateException || FindSqlException(exception) is not null;

    public static void Write(ILogger logger, LogLevel level, string code, Exception exception, string? correlationId = null)
    {
        var sql = FindSqlException(exception);
        // Never pass the exception object or message to the logger: SQL errors can embed submitted values.
        var exceptionType = exception.GetType().Name;
        var causeType = (sql ?? exception.InnerException)?.GetType().Name;
        var message = $"Failure {code} ({exceptionType}; cause {causeType}; SQL {sql?.Number}), correlation {correlationId}";
        KeyValuePair<string, object?>[] state =
        [
            new("ErrorCode", code),
            new("ExceptionType", exceptionType),
            new("CauseType", causeType),
            new("SqlErrorNumber", sql?.Number),
            new("CorrelationId", correlationId),
            new("StackTrace", new StackTrace(exception, fNeedFileInfo: false).ToString())
        ];
        logger.Log(level, default, state, null, (_, _) => message);
    }

    private static SqlException? FindSqlException(Exception? exception)
    {
        for (var cause = exception; cause is not null; cause = cause.InnerException)
            if (cause is SqlException sql) return sql;
        return null;
    }
}

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken token)
    {
        var (status, code, detail) = ApiErrors.Describe(exception);
        var databaseFailure = FailureLog.IsDatabaseFailure(exception);
        if (databaseFailure)
            FailureLog.Write(logger, status == 500 ? LogLevel.Error : LogLevel.Warning, code, exception, context.TraceIdentifier);
        else if (status == 500)
            logger.LogError("Unhandled failure {ExceptionType} ({CorrelationId})", exception.GetType().Name, context.TraceIdentifier);
        else
            logger.LogWarning("Request rejected: {ErrorCode} ({CorrelationId})", code, context.TraceIdentifier);
        context.Response.StatusCode = status;
        await problems.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = new ProblemDetails
            {
                Status = status,
                Title = code,
                Detail = detail,
                Type = $"urn:building-operations:problem:{code}"
            }
        });
        // Keep the mapped status even when the client cannot accept a ProblemDetails body.
        return true;
    }
}

internal static class ApiErrors
{
    public static (int Status, string Code, string Detail) Describe(Exception exception) => exception switch
    {
        DomainException e => (e.Status, e.Code, e.Message),
        BadHttpRequestException { StatusCode: StatusCodes.Status413PayloadTooLarge } =>
            (413, "payload_too_large", "The request body exceeds the allowed size."),
        DbUpdateConcurrencyException => (409, "concurrent_change", "The record changed. Reload and retry."),
        DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } =>
            (409, "duplicate", "A record with the same unique key already exists."),
        DbUpdateException { InnerException: SqlException { Number: 547 } } =>
            (409, "constraint_violation", "The operation violates a database relationship or rule."),
        DbUpdateException { InnerException: SqlException { Number: 51001 } } =>
            (409, "immutable_record", "Historical and issued records cannot be changed."),
        _ => (500, "internal_error", "An unexpected error occurred. Use the trace ID when reporting it.")
    };
}

public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int Total);

public static class Queries
{
    public static (DateTimeOffset? From, DateTimeOffset? UntilExclusive) DateRange(DateOnly? from, DateOnly? until)
    {
        if (from > until)
            throw DomainException.Unprocessable("invalid_date_range", "From date must be on or before To date.");
        return (from is { } start ? new(start.ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null,
            until is { } end && end < DateOnly.MaxValue ? new(end.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.Zero) : null);
    }

    public static async Task<Page<T>> PageAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
            throw new DomainException(400, "invalid_pagination", "Use a positive page within the supported range and pageSize between 1 and 100.");
        return new Page<T>(await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct),
            page, pageSize, await query.CountAsync(ct));
    }
}
