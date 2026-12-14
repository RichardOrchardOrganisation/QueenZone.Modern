using System.Collections.Concurrent;
using System.Diagnostics.Metrics;
using System.Net;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using QueenZone.Data;
using QueenZone.Web;
using static QueenZone.Web.Tests.MemberServiceTestSupport;
using static QueenZone.Web.Tests.MobileAuthServiceTestSupport;

namespace QueenZone.Web.Tests;

public sealed class ForumSignupVelocityTests
{
    [Fact]
    public async Task Create_is_throttled_after_the_hour_cap_and_does_not_create_an_account()
    {
        var repository = new InMemoryMemberAccountRepository();
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var service = CreateAuthenticationService(repository, signupIpCounter: counter);
        var ip = IPAddress.Parse("198.51.100.1");
        for (var i = 0; i < 3; i++)
        {
            var created = await service.FindOrCreateFromExternalLoginAsync(
                new ExternalLoginIdentity("Google", $"sub-create-{i}", $"create-{i}@example.com", "Fan", true), ip, ForumWriteRoute.Web);
            Assert.Equal(ExternalLoginStatus.SignedIn, created.Status);
        }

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
        var blocked = await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-blocked", "blocked@example.com", "Fan", true), ip, ForumWriteRoute.Web);

        Assert.Equal(ExternalLoginStatus.SignupThrottled, blocked.Status);
        Assert.Null(blocked.Account);
        Assert.Null(await repository.FindByEmailAsync("blocked@example.com"));
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "sub-blocked"));
        Assert.Contains(measurements, tags => tags.Length == 3 &&
            tags.Any(tag => tag.Key == "reason" && Equals(tag.Value, "signup_throttled")) &&
            tags.Any(tag => tag.Key == "route" && Equals(tag.Value, "web")) &&
            tags.Any(tag => tag.Key == "tier" && Equals(tag.Value, "new")));
    }

    [Fact]
    public async Task Existing_member_sign_in_is_never_throttled()
    {
        var repository = new InMemoryMemberAccountRepository();
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var service = CreateAuthenticationService(repository, signupIpCounter: counter);
        var ip = IPAddress.Parse("198.51.100.2");
        var first = await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-existing", "existing@example.com", "Fan", true), ip, ForumWriteRoute.Web);
        Assert.Equal(ExternalLoginStatus.SignedIn, first.Status);

        for (var i = 0; i < 2; i++)
        {
            var extra = await service.FindOrCreateFromExternalLoginAsync(
                new ExternalLoginIdentity("Google", $"sub-extra-{i}", $"extra-{i}@example.com", "Fan", true), ip, ForumWriteRoute.Web);
            Assert.Equal(ExternalLoginStatus.SignedIn, extra.Status);
        }

        var blocked = await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-new-blocked", "new-blocked@example.com", "Fan", true), ip, ForumWriteRoute.Web);
        Assert.Equal(ExternalLoginStatus.SignupThrottled, blocked.Status);

        var again = await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-existing", "existing@example.com", "Fan", true), ip, ForumWriteRoute.Web);
        Assert.Equal(ExternalLoginStatus.SignedIn, again.Status);
        Assert.Equal(first.Account!.Id, again.Account!.Id);
        Assert.Null(await repository.FindByEmailAsync("new-blocked@example.com"));
    }

    [Fact]
    public async Task Window_roll_off_allows_a_later_create()
    {
        var clock = new FakeTimeProvider();
        var repository = new InMemoryMemberAccountRepository();
        var counter = new ForumSignupIpCounter(clock);
        var service = CreateAuthenticationService(repository, timeProvider: clock, signupIpCounter: counter);
        var ip = IPAddress.Parse("198.51.100.3");
        for (var i = 0; i < 3; i++)
        {
            Assert.Equal(ExternalLoginStatus.SignedIn, (await service.FindOrCreateFromExternalLoginAsync(
                new ExternalLoginIdentity("Google", $"sub-roll-{i}", $"roll-{i}@example.com", "Fan", true), ip, ForumWriteRoute.Web)).Status);
        }

        Assert.Equal(ExternalLoginStatus.SignupThrottled, (await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-roll-blocked", "roll-blocked@example.com", "Fan", true), ip, ForumWriteRoute.Web)).Status);
        clock.Advance(TimeSpan.FromHours(1));
        var later = await service.FindOrCreateFromExternalLoginAsync(
            new ExternalLoginIdentity("Google", "sub-roll-later", "roll-later@example.com", "Fan", true), ip, ForumWriteRoute.Web);
        Assert.Equal(ExternalLoginStatus.SignedIn, later.Status);
        Assert.NotNull(await repository.FindByEmailAsync("roll-later@example.com"));
        Assert.Null(await repository.FindByEmailAsync("roll-blocked@example.com"));
    }

    [Fact]
    public async Task Mobile_create_over_limit_does_not_create_an_account()
    {
        var repository = new InMemoryMemberAccountRepository();
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var members = CreateAuthenticationService(repository, signupIpCounter: counter);
        var ip = IPAddress.Parse("198.51.100.4");
        var service = CreateMobileAuthService(members);
        for (var i = 0; i < 3; i++)
        {
            var created = await CompleteGoogleSignInAsync(service, $"mobile-sub-{i}", $"mobile-{i}@example.com", ip);
            Assert.True(created.Success);
        }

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
        var blocked = await CompleteGoogleSignInAsync(service, "mobile-blocked", "mobile-blocked@example.com", ip);
        Assert.False(blocked.Success);
        Assert.Equal("temporarily_unavailable", blocked.Error);
        Assert.Equal(ExternalLoginMessages.SignupThrottled, blocked.ErrorDescription);
        Assert.Null(await repository.FindByEmailAsync("mobile-blocked@example.com"));
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "mobile-blocked"));
        Assert.Contains(measurements, tags => tags.Length == 3 &&
            tags.Any(tag => tag.Key == "reason" && Equals(tag.Value, "signup_throttled")) &&
            tags.Any(tag => tag.Key == "route" && Equals(tag.Value, "api")) &&
            tags.Any(tag => tag.Key == "tier" && Equals(tag.Value, "new")));
    }

    [Fact]
    public async Task Mobile_existing_member_sign_in_is_never_throttled()
    {
        var repository = new InMemoryMemberAccountRepository();
        var counter = new ForumSignupIpCounter(TimeProvider.System);
        var members = CreateAuthenticationService(repository, signupIpCounter: counter);
        var ip = IPAddress.Parse("198.51.100.5");
        var service = CreateMobileAuthService(members);
        var first = await CompleteGoogleSignInAsync(service, "mobile-existing", "mobile-existing@example.com", ip);
        Assert.True(first.Success);
        for (var i = 0; i < 2; i++)
        {
            Assert.True((await CompleteGoogleSignInAsync(service, $"mobile-fill-{i}", $"mobile-fill-{i}@example.com", ip)).Success);
        }

        Assert.False((await CompleteGoogleSignInAsync(service, "mobile-new", "mobile-new@example.com", ip)).Success);
        var again = await CompleteGoogleSignInAsync(service, "mobile-existing", "mobile-existing@example.com", ip);
        Assert.True(again.Success);
        Assert.Null(await repository.FindByEmailAsync("mobile-new@example.com"));
    }

    private static MobileAuthService CreateMobileAuthService(MemberAuthenticationService members)
    {
        var options = Options.Create(new MobileAuthOptions());
        var clock = TimeProvider.System;
        var processing = new MobileAuthGrantProcessingService(
            new InMemoryMobileAuthGrantRepository(new SharedMobileAuthGrantStore()),
            CreateTokenIssuer(new MobileAuthOptions(), clock, "Testing"),
            CreateAccountAccess(members, clock, new AuthRateLimitingOptions(), NullLogger<MobileAuthAccountRateLimiter>.Instance),
            new MobileAuthReplayRecoveryLimiter(
                new MemoryCache(new MemoryCacheOptions()),
                clock,
                options),
            options,
            clock,
            NullLogger<MobileAuthService>.Instance);
        return new MobileAuthService(new MobileAuthAuthorizationSessionStore(clock), members, options, processing);
    }

    private static async Task<MobileAuthCallbackResult> CompleteGoogleSignInAsync(
        MobileAuthService service,
        string subject,
        string email,
        IPAddress ip)
    {
        var started = service.StartAuthorization(
            "code",
            MobileAuthOptions.DefaultClientId,
            MobileAuthPkceTestData.RedirectUri,
            MobileAuthPkceTestData.CreatePair().Challenge,
            MobileAuthPkce.MethodS256,
            "csrf-state",
            MemberAuthenticationSchemes.Google);
        return await service.CompleteExternalLoginAsync(
            started.Session!.RequestId,
            new ExternalLoginIdentity(MemberAuthenticationSchemes.Google, subject, email, "Fan", true),
            ip,
            CancellationToken.None);
    }
}
