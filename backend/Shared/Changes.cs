using System.Collections.Concurrent;
using Microsoft.EntityFrameworkCore;

namespace BuildingOperations.Shared;

public sealed class ReadCache(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, (DateTimeOffset Until, object Value)> entries = new();
    private long generation;
    public async Task<T> GetAsync<T>(string key, Func<Task<T>> load)
    {
        var version = Interlocked.Read(ref generation);
        var scopedKey = $"{version}:{key}";
        if (entries.TryGetValue(scopedKey, out var cached) && cached.Until > time.GetUtcNow())
            return (T)cached.Value;
        var value = await load();
        entries[scopedKey] = (time.GetUtcNow().AddSeconds(30), value!);
        return value;
    }
    public void Invalidate()
    {
        Interlocked.Increment(ref generation);
        entries.Clear();
    }
}

public sealed class Changes(OperationsDbContext db, Access access, IHttpContextAccessor http,
    TimeProvider time, ReadCache cache)
{
    public async Task RecordAsync(string action, Guid resourceId, Guid? buildingId, CancellationToken ct)
    {
        var actor = await access.AccountAsync(ct);
        db.Audit.Add(new AuditEntry
        {
            ActorId = actor.Id,
            BuildingId = buildingId,
            Action = action,
            ResourceId = resourceId,
            At = time.GetUtcNow(),
            CorrelationId = http.HttpContext?.TraceIdentifier ?? "background"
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
        await db.SaveChangesAsync(ct);
        cache.Invalidate();
    }
}
