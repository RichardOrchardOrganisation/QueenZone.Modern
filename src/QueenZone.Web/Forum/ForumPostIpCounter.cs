using System.Net;
using System.Net.Sockets;

namespace QueenZone.Web;

/// <summary>Process-local rolling IP counters. Addresses never leave the in-memory keys.</summary>
public sealed class ForumPostIpCounter(TimeProvider timeProvider)
{
    private readonly object sync = new();
    private readonly Dictionary<IPAddress, Queue<(DateTimeOffset At, bool IsNew)>> buckets = [];
    private DateTimeOffset nextSweep;

    internal int BucketCount { get { lock (sync) { return buckets.Count; } } }

    public bool TryRecord(IPAddress? ip, bool isNew, ForumAntiSpamOptions options)
    {
        if (ip is null)
        {
            return true;
        }

        var key = Normalize(ip);
        lock (sync)
        {
            var now = timeProvider.GetUtcNow();
            var since = now.AddMinutes(-10);
            Sweep(now, since);
            if (!buckets.TryGetValue(key, out var hits))
            {
                hits = new();
                buckets.Add(key, hits);
            }

            Prune(hits, since);
            if (hits.Count >= options.Established.MaxPostsPerIp10Minutes ||
                (isNew && hits.Count(hit => hit.IsNew) >= options.NewMember.MaxPostsPerIp10Minutes))
            {
                return false;
            }

            hits.Enqueue((now, isNew));
            return true;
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

    private static void Prune(Queue<(DateTimeOffset At, bool IsNew)> hits, DateTimeOffset since)
    {
        while (hits.TryPeek(out var hit) && hit.At <= since)
        {
            hits.Dequeue();
        }
    }

    private static IPAddress Normalize(IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6)
        {
            return ip.MapToIPv4();
        }

        if (ip.AddressFamily != AddressFamily.InterNetworkV6)
        {
            return ip;
        }

        var bytes = ip.GetAddressBytes();
        Array.Clear(bytes, 8, 8);
        return new IPAddress(bytes);
    }
}
