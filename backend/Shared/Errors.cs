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
}

public sealed class ApiExceptionHandler(IProblemDetailsService problems, ILogger<ApiExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken token)
    {
        var (status, code, detail) = exception switch
        {
            DomainException e => (e.Status, e.Code, e.Message),
            DbUpdateConcurrencyException => (409, "concurrent_change", "The record changed. Reload and retry."),
            DbUpdateException { InnerException: SqlException { Number: 2601 or 2627 } } =>
                (409, "duplicate", "A record with the same unique key already exists."),
            DbUpdateException { InnerException: SqlException { Number: 547 } } =>
                (409, "constraint_violation", "The operation violates a database relationship or rule."),
            DbUpdateException { InnerException: SqlException { Number: 51001 } } =>
                (409, "immutable_record", "Historical and issued records cannot be changed."),
            _ => (500, "internal_error", "An unexpected error occurred. Use the trace ID when reporting it.")
        };
        // SQL exception messages can contain submitted values. Never log the exception body.
        if (status == 500) logger.LogError("Unhandled failure {ExceptionType}", exception.GetType().Name);
        else logger.LogWarning("Request rejected: {ErrorCode}", code);
        context.Response.StatusCode = status;
        return await problems.TryWriteAsync(new ProblemDetailsContext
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
    }
}

public sealed record Page<T>(IReadOnlyList<T> Items, int PageNumber, int PageSize, int Total);

public static class Queries
{
    public static async Task<Page<T>> PageAsync<T>(this IQueryable<T> query, int page, int pageSize, CancellationToken ct)
    {
        if (page < 1 || pageSize is < 1 or > 100 || (long)(page - 1) * pageSize > int.MaxValue)
            throw new DomainException(400, "invalid_pagination", "Use a positive page within the supported range and pageSize between 1 and 100.");
        return new Page<T>(await query.Skip((page - 1) * pageSize).Take(pageSize).ToListAsync(ct),
            page, pageSize, await query.CountAsync(ct));
    }
}
