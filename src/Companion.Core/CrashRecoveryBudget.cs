namespace Companion.Core;

public sealed class CrashRecoveryBudget
{
    private readonly Queue<DateTimeOffset> _failures = new();
    public TimeSpan? RecordFailure(DateTimeOffset now)
    {
        while (_failures.TryPeek(out var at) && at < now.AddMinutes(-10)) _failures.Dequeue();
        _failures.Enqueue(now);
        return _failures.Count switch { 1 => TimeSpan.FromSeconds(5), 2 => TimeSpan.FromSeconds(15), 3 => TimeSpan.FromSeconds(30), _ => null };
    }
}
