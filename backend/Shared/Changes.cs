using System.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Caching.Memory;

namespace BuildingOperations.Shared;

public enum ReadCacheTarget { MapGeometry, LegacyDashboard }

public sealed class ReadCache(IMemoryCache cache, ILogger<ReadCache> logger, IHttpContextAccessor http)
{
    private long generation;
    public async Task<T> GetAsync<T>(ReadCacheTarget target, string key, Func<Task<T>> load)
    {
        var version = Interlocked.Read(ref generation);
        var scopedKey = (target, key, version);
        var hit = cache.TryGetValue<T>(scopedKey, out var cached);
        logger.LogDebug("Read cache {CacheTarget}: {CacheOutcome} ({CorrelationId})",
            target.ToString(), hit ? "hit" : "miss", http.HttpContext?.TraceIdentifier);
        if (hit) return cached!;
        var value = await load();
        // A load spanning a commit must never populate the new generation.
        if (version == Interlocked.Read(ref generation))
            cache.Set(scopedKey, value, TimeSpan.FromSeconds(30));
        return value;
    }

    public void Invalidate() => Interlocked.Increment(ref generation);
}

public sealed class Changes(OperationsDbContext db, Access access, IHttpContextAccessor http,
    TimeProvider time, ReadCache cache, SecurityEventLog security)
{
    public async Task RecordAsync(string action, Guid resourceId, Guid? buildingId, CancellationToken ct)
    {
        var actor = await access.AccountAsync(ct);
        db.Audit.Add(new AuditEntry
        {
            ActorId = actor.Id,
            ActorType = "Account",
            BuildingId = buildingId,
            Action = action,
            ResourceId = resourceId,
            At = time.GetUtcNow(),
            CorrelationId = http.HttpContext?.TraceIdentifier ?? Guid.NewGuid().ToString("N"),
            EntityType = action == "work_orders.exported" ? nameof(Building) : "Unknown",
            ChangesJson = action == "work_orders.exported" ? "{\"operation\":\"export\",\"dataChanged\":false}" : "{}"
        });
    }

    public void Notify(string key, string kind, Guid resourceId, Guid recipientId)
        => db.Outbox.Add(new OutboxMessage
        {
            Key = key,
            Kind = kind,
            ResourceId = resourceId,
            RecipientId = recipientId,
            CreatedAt = time.GetUtcNow()
        });

    public async Task NotifyManagersAsync(Guid buildingId, string key, string kind, Guid resourceId,
        CancellationToken ct, Guid? excludedRecipientId = null)
    {
        var users = await db.Roles.Where(r => r.Role == Role.Administrator ||
            (r.BuildingId == buildingId && r.Role == Role.BuildingManager))
            .Where(r => excludedRecipientId == null || r.UserAccountId != excludedRecipientId)
            .Select(r => r.UserAccountId).Distinct().ToListAsync(ct);
        foreach (var id in users) Notify($"{key}:{id}", kind, resourceId, id);
    }

    public async Task SaveAsync(CancellationToken ct)
    {
        if (db.Database.CurrentTransaction is not null)
        {
            await db.SaveChangesAsync(ct);
            return;
        }

        await using var transaction = await db.Database.BeginTransactionAsync(IsolationLevel.ReadCommitted, ct);
        await db.SaveChangesAsync(ct);
        await CommitAsync(transaction, ct);
    }

    public async Task CommitAsync(IDbContextTransaction transaction, CancellationToken ct)
    {
        await transaction.CommitAsync(ct);
        AuditRequestState.MarkCommitted(http.HttpContext);
        cache.Invalidate();
        security.CommittedRoles(db.ChangeTracker.Entries<AuditEntry>().Select(entry => entry.Entity));
    }
}
