using System.Net;
using Microsoft.Extensions.Time.Testing;

namespace QueenZone.Web.Tests;

public sealed class ForumSignupIpCounterTests
{
    [Fact]
    public void Hour_cap_records_only_allowed_attempts()
    {
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        var ip = IPAddress.Parse("192.0.2.1");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.False(counter.TryRecord(ip, options));
        Assert.True(counter.TryRecord(IPAddress.Parse("192.0.2.2"), options));
    }

    [Fact]
    public void Day_cap_binds_when_the_hour_window_has_capacity()
    {
        var clock = new FakeTimeProvider();
        var counter = new ForumSignupIpCounter(clock);
        var options = new ForumAntiSpamOptions();
        options.Signup.MaxAccountsPerIpPerHour = 10;
        options.Signup.MaxAccountsPerIpPerDay = 8;
        var ip = IPAddress.Parse("192.0.2.10");
        for (var i = 0; i < 8; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.False(counter.TryRecord(ip, options));
        clock.Advance(TimeSpan.FromHours(1));
        Assert.False(counter.TryRecord(ip, options));
        clock.Advance(TimeSpan.FromHours(23));
        Assert.True(counter.TryRecord(ip, options));
    }

    [Fact]
    public void Hour_window_roll_off_frees_capacity_inside_the_day_cap()
    {
        var clock = new FakeTimeProvider();
        var counter = new ForumSignupIpCounter(clock);
        var options = new ForumAntiSpamOptions();
        var ip = IPAddress.Parse("192.0.2.11");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.False(counter.TryRecord(ip, options));
        clock.Advance(TimeSpan.FromHours(1));
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.False(counter.TryRecord(ip, options));
    }

    [Fact]
    public void Expiry_frees_capacity_and_prunes_idle_keys()
    {
        var clock = new FakeTimeProvider();
        var counter = new ForumSignupIpCounter(clock);
        var options = new ForumAntiSpamOptions();
        for (var i = 1; i <= 100; i++)
        {
            Assert.True(counter.TryRecord(IPAddress.Parse($"192.0.2.{i}"), options));
        }

        Assert.Equal(100, counter.BucketCount);
        clock.Advance(TimeSpan.FromHours(24));
        var ip = IPAddress.Parse("192.0.2.1");
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.Equal(1, counter.BucketCount);
        Assert.False(counter.TryRecord(ip, options));
        clock.Advance(TimeSpan.FromHours(1));
        Assert.True(counter.TryRecord(ip, options));
    }

    [Theory]
    [InlineData("2001:db8:1234:5678::1", "2001:db8:1234:5678:ffff::2", "2001:db8:1234:5679::1")]
    [InlineData("192.0.2.1", "::ffff:192.0.2.1", "192.0.2.2")]
    public void Equivalent_addresses_share_capacity(string first, string same, string different)
    {
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(IPAddress.Parse(first), options));
        }

        Assert.False(counter.TryRecord(IPAddress.Parse(same), options));
        Assert.True(counter.TryRecord(IPAddress.Parse(different), options));
    }

    [Fact]
    public void Unknown_ip_is_never_limited_or_stored()
    {
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        for (var i = 0; i < 100; i++)
        {
            Assert.True(counter.TryRecord(null, new ForumAntiSpamOptions()));
        }

        Assert.Equal(0, counter.BucketCount);
    }

    [Fact]
    public void Reset_clears_recorded_attempts()
    {
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        var ip = IPAddress.Loopback;
        for (var i = 0; i < 3; i++)
        {
            Assert.True(counter.TryRecord(ip, options));
        }

        Assert.False(counter.TryRecord(ip, options));
        counter.Reset();
        Assert.Equal(0, counter.BucketCount);
        Assert.True(counter.TryRecord(ip, options));
    }

    [Fact]
    public async Task Concurrent_attempts_cannot_exceed_capacity()
    {
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var options = new ForumAntiSpamOptions();
        var results = await Task.WhenAll(Enumerable.Range(0, 100).Select(_ =>
            Task.Run(() => counter.TryRecord(IPAddress.Loopback, options))));
        Assert.Equal(3, results.Count(allowed => allowed));
    }
}
