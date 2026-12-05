using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Time.Testing;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class ForumAntiSpamTests
{
    [Theory]
    [InlineData(1, 0, true)]
    [InlineData(7, 3, false)]
    [InlineData(6.958333, 3, true)]
    [InlineData(8, 2, true)]
    public async Task Tier_uses_age_or_approved_history(double days, int approved, bool expected)
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync(approved, fixture.Now.AddDays(-2));
        Assert.Equal(expected, await ForumMemberTier.IsNewAsync(
            fixture.MemberId, fixture.Now.UtcDateTime.AddDays(-days), fixture.Now,
            fixture.Options.NewMember, fixture.Repository));
    }

    [Theory]
    [InlineData(true, 2)]
    [InlineData(false, 5)]
    public async Task Minute_limit_allows_cap_and_denies_next(bool isNew, int cap)
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync(3, fixture.Now.AddDays(-2));
        var created = fixture.Now.UtcDateTime.AddDays(isNew ? -1 : -30);
        for (var i = 0; i < cap; i++)
        {
            Assert.True(await fixture.PostAsync(created));
        }

        Assert.False(await fixture.PostAsync(created));
    }

    [Fact]
    public async Task Incident_shape_is_stopped_by_ten_minute_window()
    {
        using var fixture = new Fixture();
        var start = fixture.Now;
        var created = start.UtcDateTime.AddDays(-1);
        foreach (var seconds in new[] { 0, 34, 171, 239 })
        {
            fixture.Clock.SetUtcNow(start.AddSeconds(seconds));
            Assert.True(await fixture.PostAsync(created));
        }

        fixture.Clock.SetUtcNow(start.AddSeconds(270));
        Assert.False(await fixture.PostAsync(created));
    }

    [Theory]
    [InlineData(true, 10, 60)]
    [InlineData(false, 30, 10)]
    [InlineData(false, 120, 60)]
    public async Task Longer_window_caps_apply_without_minute_pressure(bool isNew, int cap, int windowMinutes)
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync(3, fixture.Now.AddDays(-2));
        // Keep all existing hits outside the smaller windows.
        await fixture.SeedAsync(cap - 1, fixture.Now.AddMinutes(windowMinutes == 60 ? -20 : -2));
        Assert.True(await fixture.PostAsync(fixture.Now.UtcDateTime.AddDays(isNew ? -1 : -30)));
        Assert.False(await fixture.PostAsync(fixture.Now.UtcDateTime.AddDays(isNew ? -1 : -30)));
    }

    [Fact]
    public async Task Hidden_posts_still_limit_but_do_not_establish_tier()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync(2, fixture.Now);
        await fixture.Repository.HideAuthorForumContentAsync(fixture.MemberId, "Member");
        Assert.Equal(0, await fixture.Repository.CountApprovedPostsByMemberAsync(fixture.MemberId));
        Assert.Equal(2, await fixture.Repository.CountPostsByMemberSinceAsync(fixture.MemberId, fixture.Now.AddMinutes(-1)));
        Assert.False(await fixture.PostAsync(fixture.Now.UtcDateTime.AddDays(-30)));
    }

    [Fact]
    public async Task Unknown_account_uses_established_limits()
    {
        using var fixture = new Fixture();
        for (var i = 0; i < 5; i++)
        {
            Assert.True(await fixture.PostAsync(null));
        }

        Assert.False(await fixture.PostAsync(null));
    }

    [Fact]
    public async Task Trusted_member_uses_established_limits_and_skips_approved_probe()
    {
        using var fixture = new Fixture();
        var created = fixture.Now.UtcDateTime.AddDays(-1);
        var trustedAt = fixture.Now.UtcDateTime;
        for (var i = 0; i < 5; i++)
        {
            var allowed = await fixture.Limiter.EvaluateAsync(
                fixture.MemberId, created, ForumClientContext.Unknown, trustedAt);
            Assert.True(allowed.Allowed);
            await fixture.SeedAsync(1, fixture.Now);
        }

        var denied = await fixture.Limiter.EvaluateAsync(
            fixture.MemberId, created, ForumClientContext.Unknown, trustedAt);
        Assert.False(denied.Allowed);
        Assert.Equal(ForumPostRateLimiter.MinuteRetryAfterSeconds, denied.RetryAfterSeconds);
    }

    [Fact]
    public async Task Minute_denial_reports_retry_after_seconds()
    {
        using var fixture = new Fixture();
        await fixture.SeedAsync(2, fixture.Now);
        var denied = await fixture.Limiter.EvaluateAsync(
            fixture.MemberId, fixture.Now.UtcDateTime.AddDays(-1), ForumClientContext.Unknown, null);
        Assert.False(denied.Allowed);
        Assert.Equal(ForumPostRateLimiter.MinuteRetryAfterSeconds, denied.RetryAfterSeconds);
    }

    [Fact]
    public async Task Cache_does_not_extend_old_rolling_hits()
    {
        using var fixture = new Fixture();
        var created = fixture.Now.UtcDateTime.AddDays(-1);
        await fixture.SeedAsync(1, fixture.Now.AddSeconds(-59));
        Assert.True(await fixture.PostAsync(created));
        fixture.Clock.Advance(TimeSpan.FromSeconds(2));
        Assert.True(await fixture.PostAsync(created));
    }

    [Theory]
    [InlineData(true, 10)]
    [InlineData(false, 30)]
    public async Task Shared_ip_limits_different_members(bool isNew, int cap)
    {
        using var fixture = new Fixture();
        var client = new ForumClientContext(IPAddress.Parse("192.0.2.1"), ForumWriteRoute.Api);
        for (var i = 0; i < cap; i++)
        {
            Assert.True(await fixture.Limiter.IsAllowedAsync(
                Guid.NewGuid(), isNew ? fixture.Now.UtcDateTime.AddDays(-1) : null, client));
        }

        Assert.False(await fixture.Limiter.IsAllowedAsync(
            Guid.NewGuid(), isNew ? fixture.Now.UtcDateTime.AddDays(-1) : null, client));
    }

    [Theory]
    [InlineData(false, ForumWriteRoute.Web, "member_rate", "new")]
    [InlineData(true, ForumWriteRoute.Api, "ip_rate", "established")]
    public async Task Denial_telemetry_has_only_reason_route_and_tier(
        bool ipLimit, ForumWriteRoute route, string reason, string tier)
    {
        using var fixture = new Fixture();
        var measurements = new ConcurrentQueue<KeyValuePair<string, object?>[]>();
        using var listener = new MeterListener();
        listener.InstrumentPublished = (instrument, current) =>
        {
            if (instrument.Meter.Name == "QueenZone.Forum.AntiSpam" && instrument.Name == "forum.antispam.decisions")
            {
                current.EnableMeasurementEvents(instrument);
            }
        };
        listener.SetMeasurementEventCallback<long>((_, value, tags, _) =>
        {
            if (value == 1)
            {
                measurements.Enqueue(tags.ToArray());
            }
        });
        listener.Start();
        var client = new ForumClientContext(IPAddress.Parse("192.0.2.22"), route);
        if (ipLimit)
        {
            for (var i = 0; i < 30; i++)
            {
                Assert.True(fixture.IpCounter.TryRecord(client.Ip, false, fixture.Options));
            }
        }
        else
        {
            await fixture.SeedAsync(2, fixture.Now);
        }

        Assert.False(await fixture.Limiter.IsAllowedAsync(fixture.MemberId,
            ipLimit ? null : fixture.Now.UtcDateTime.AddDays(-1), client));
        Assert.Contains(measurements, tags => tags.Length == 3 &&
            tags.Any(tag => tag.Key == "reason" && Equals(tag.Value, reason)) &&
            tags.Any(tag => tag.Key == "route" && Equals(tag.Value, route == ForumWriteRoute.Web ? "web" : "api")) &&
            tags.Any(tag => tag.Key == "tier" && Equals(tag.Value, tier)));
    }

    private sealed class Fixture : IDisposable
    {
        private readonly MemoryCache cache = new(new MemoryCacheOptions());
        public FakeTimeProvider Clock { get; } = new(new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero));
        public DateTimeOffset Now => Clock.GetUtcNow();
        public Guid MemberId { get; } = Guid.NewGuid();
        public InMemoryForumWriteRepository Repository { get; } = new();
        public ForumAntiSpamOptions Options { get; } = new();
        public ForumPostIpCounter IpCounter { get; }
        public ForumPostRateLimiter Limiter { get; }

        public Fixture()
        {
            IpCounter = new(Clock);
            Limiter = new(Repository, cache, Clock, NullLogger<ForumPostRateLimiter>.Instance,
                Microsoft.Extensions.Options.Options.Create(Options), IpCounter);
        }

        public async Task SeedAsync(int count, DateTimeOffset at)
        {
            for (var i = 0; i < count; i++)
            {
                await Repository.CreatePostAsync(new NewForumPost(1002, MemberId, "Member", "Body", at));
            }
        }

        public async Task<bool> PostAsync(DateTime? accountCreatedAt)
        {
            if (!await Limiter.IsAllowedAsync(MemberId, accountCreatedAt, ForumClientContext.Unknown))
            {
                return false;
            }

            await SeedAsync(1, Now);
            return true;
        }

        public void Dispose() => cache.Dispose();
    }
}
