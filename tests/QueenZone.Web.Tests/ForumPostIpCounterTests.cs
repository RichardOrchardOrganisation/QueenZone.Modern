using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace QueenZone.Web.Tests;

public sealed class ForumPostIpCounterTests
{
    [Fact]
    public void New_and_all_caps_record_only_allowed_attempts()
    {
        var counter = new ForumPostIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        var ip = IPAddress.Parse("192.0.2.1");
        for (var i = 0; i < 10; i++)
        {
            Assert.True(counter.TryRecord(ip, true, options));
        }

        for (var i = 0; i < 20; i++)
        {
            Assert.False(counter.TryRecord(ip, true, options));
            Assert.True(counter.TryRecord(ip, false, options));
        }

        Assert.False(counter.TryRecord(ip, false, options));
        Assert.False(counter.TryRecord(ip, true, options));
    }

    [Fact]
    public void Expiry_frees_capacity_and_prunes_idle_keys()
    {
        var clock = new FakeTimeProvider();
        var counter = new ForumPostIpCounter(clock);
        var options = new ForumAntiSpamOptions();
        for (var i = 1; i <= 100; i++)
        {
            Assert.True(counter.TryRecord(IPAddress.Parse($"192.0.2.{i}"), true, options));
        }

        Assert.Equal(100, counter.BucketCount);
        clock.Advance(TimeSpan.FromMinutes(10));
        var ip = IPAddress.Parse("192.0.2.1");
        for (var i = 0; i < 10; i++)
        {
            Assert.True(counter.TryRecord(ip, true, options));
        }

        Assert.Equal(1, counter.BucketCount);
        Assert.False(counter.TryRecord(ip, true, options));
        clock.Advance(TimeSpan.FromMinutes(10));
        Assert.True(counter.TryRecord(ip, true, options));
    }

    [Theory]
    [InlineData("2001:db8:1234:5678::1", "2001:db8:1234:5678:ffff::2", "2001:db8:1234:5679::1")]
    [InlineData("192.0.2.1", "::ffff:192.0.2.1", "192.0.2.2")]
    public void Equivalent_addresses_share_capacity(string first, string same, string different)
    {
        var counter = new ForumPostIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        for (var i = 0; i < 10; i++)
        {
            Assert.True(counter.TryRecord(IPAddress.Parse(first), true, options));
        }

        Assert.False(counter.TryRecord(IPAddress.Parse(same), true, options));
        Assert.True(counter.TryRecord(IPAddress.Parse(different), true, options));
    }

    [Fact]
    public void Unknown_ip_is_never_limited_or_stored()
    {
        var counter = new ForumPostIpCounter(TimeProvider.System);
        for (var i = 0; i < 100; i++)
        {
            Assert.True(counter.TryRecord(null, true, new ForumAntiSpamOptions()));
        }

        Assert.Equal(0, counter.BucketCount);
    }

    [Fact]
    public async Task Concurrent_attempts_cannot_exceed_capacity()
    {
        var counter = new ForumPostIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
            Task.Run(() => counter.TryRecord(IPAddress.Loopback, true, options))));
        Assert.Equal(10, results.Count(allowed => allowed));
    }
}
