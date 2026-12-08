using System.Net;

namespace QueenZone.Web;

/// <summary>Process-local rolling signup counters. Addresses never leave the in-memory keys.</summary>
public sealed class ForumSignupIpCounter(TimeProvider timeProvider)
{
    private readonly object sync = new();
    private readonly Dictionary<IPAddress, Queue<DateTimeOffset>> buckets = [];
    private DateTimeOffset nextSweep;

    internal int BucketCount { get { lock (sync) { return buckets.Count; } } }

    public bool TryRecord(IPAddress? ip, ForumAntiSpamOptions options)
    {
        if (ip is null)
        {
            return true;
        }

        var key = ForumClientIp.Normalize(ip);
        lock (sync)
        {
            var now = timeProvider.GetUtcNow();
            var daySince = now.AddHours(-24);
            var hourSince = now.AddHours(-1);
            Sweep(now, daySince);
            if (!buckets.TryGetValue(key, out var hits))
            {
                hits = new();
                buckets.Add(key, hits);
            }

            Prune(hits, daySince);
            var hourCount = hits.Count(hit => hit > hourSince);
            if (hourCount >= options.Signup.MaxAccountsPerIpPerHour ||
                hits.Count >= options.Signup.MaxAccountsPerIpPerDay)
            {
                return false;
            }

            hits.Enqueue(now);
            return true;
        }
    }

    public void Reset()
    {
        lock (sync)
        {
            buckets.Clear();
            nextSweep = default;
        }
    }

    private void Sweep(DateTimeOffset now, DateTimeOffset since)
    {
        if (now < nextSweep)
        {
            return;
        }

        foreach (var (key, hits) in buckets)
        {
            Prune(hits, since);
            if (hits.Count == 0)
            {
                buckets.Remove(key);
            }
        }

        nextSweep = now.AddMinutes(1);
    }

    private static void Prune(Queue<DateTimeOffset> hits, DateTimeOffset since)
    {
        while (hits.TryPeek(out var hit) && hit <= since)
        {
            hits.Dequeue();
        }
    }
}
