namespace BuildingOperations.Shared;

public sealed record JobHealthSnapshot(string Status, DateTimeOffset? LastStartedAt,
    DateTimeOffset? LastCompletedAt, DateTimeOffset? LastFailedAt, int ConsecutiveFailures);

// This measures this worker instance, not a cluster-wide scheduler or a durable execution history.
public sealed class JobHealth(TimeProvider time, IConfiguration configuration)
{
    private readonly object gate = new();
    private readonly DateTimeOffset createdAt = time.GetUtcNow();
    private DateTimeOffset? started, completed, failed;
    private bool running;
    private int failures;

    public void Start()
    {
        lock (gate) { started = time.GetUtcNow(); running = true; }
    }

    public void Complete()
    {
        lock (gate) { completed = time.GetUtcNow(); running = false; failures = 0; }
    }

    public void Fail()
    {
        lock (gate) { failed = time.GetUtcNow(); running = false; failures++; }
    }

    public JobHealthSnapshot Snapshot()
    {
        lock (gate)
        {
            var stale = time.GetUtcNow() - (started ?? createdAt) > TimeSpan.FromSeconds(90);
            var status = !configuration.GetValue("Jobs:Enabled", true) ? "Disabled" :
                stale ? "Stale" : running ? "Running" : failures > 0 ? "Failed" :
                completed is not null ? "Healthy" : "Starting";
            return new(status, started, completed, failed, failures);
        }
    }
}
