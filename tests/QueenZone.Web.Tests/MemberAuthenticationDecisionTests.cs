using System.Reflection;
using Microsoft.Extensions.Options;
using Microsoft.Extensions.Time.Testing;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class MemberAuthenticationDecisionTests
{
    private const string Email = "fan@example.com";
    private const string Password = "S3curePass!";
    private static readonly DateTimeOffset Start = new(2026, 12, 3, 0, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(-1, true, false, 2)]
    [InlineData(-1, false, false, 2)]
    [InlineData(0, true, true, 0)]
    [InlineData(0, false, false, 1)]
    public async Task Password_lockout_expires_at_the_boundary_without_extending_the_window(
        int boundaryTicks, bool correctPassword, bool succeeds, int failures)
    {
        var repository = new InMemoryMemberAccountRepository();
        var clock = new FakeTimeProvider(Start);
        var service = CreateService(repository, clock);
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;
        await repository.RecordPasswordFailureAsync(account.Id, 2, Start.UtcDateTime);
        clock.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromTicks(boundaryTicks));

        var result = await service.SignInAsync(Email, correctPassword ? Password : "incorrect");

        Assert.Equal(succeeds, result.Succeeded);
        Assert.Equal(failures, account.PasswordFailureCount);
        Assert.Equal(succeeds ? null : MemberAuthenticationService.InvalidPasswordSignInError, result.Error);
        var expectedWindow = boundaryTicks < 0 ? Start.UtcDateTime : clock.GetUtcNow().UtcDateTime;
        Assert.Equal(succeeds ? (DateTime?)null : expectedWindow, account.PasswordFailureWindowStartedAt);
        Assert.Equal(succeeds ? clock.GetUtcNow().UtcDateTime : (DateTime?)null, account.LastLoginAt);
    }

    [Fact]
    public async Task Suspended_password_sign_in_records_failure_without_signing_in()
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateService(repository, new FakeTimeProvider(Start));
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;
        await repository.SuspendAsync(account.Id, "Suspended", "admin@example.com", Start.UtcDateTime);

        var result = await service.SignInAsync(Email, Password);

        Assert.Equal(MemberAccountOutcome.InvalidCredentials, result.Outcome);
        Assert.Equal(MemberAuthenticationService.InvalidPasswordSignInError, result.Error);
        Assert.Equal(1, account.PasswordFailureCount);
        Assert.Equal(Start.UtcDateTime, account.PasswordFailureWindowStartedAt);
        Assert.Null(account.LastLoginAt);
    }

    [Theory]
    [InlineData(false, ExternalLoginStatus.SignedIn)]
    [InlineData(true, ExternalLoginStatus.Suspended)]
    public async Task Returning_provider_uses_subject_even_without_email_but_respects_suspension(
        bool suspended, ExternalLoginStatus expected)
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateService(repository, new FakeTimeProvider(Start));
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;
        await repository.AddExternalLoginAsync(account.Id, "Google", "subject", Email);
        if (suspended)
            await repository.SuspendAsync(account.Id, "Suspended", "admin@example.com", Start.UtcDateTime);

        var result = await service.FindOrCreateFromExternalLoginAsync("google", "subject", null, null, false);

        Assert.Equal(expected, result.Status);
        Assert.Equal(account.Id, result.Account!.Id);
        Assert.Equal(suspended, account.LastLoginAt is null);
        Assert.Equal(["Google"], await repository.ListExternalProvidersAsync(account.Id));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" ")]
    public async Task New_provider_with_verified_but_missing_email_cannot_create_an_account(string? email)
    {
        var repository = new InMemoryMemberAccountRepository();
        var service = CreateService(repository, new FakeTimeProvider(Start));

        var result = await service.FindOrCreateFromExternalLoginAsync("Google", "subject", email, "Fan", true);

        Assert.Equal(ExternalLoginStatus.UnverifiedEmail, result.Status);
        Assert.Null(result.Account);
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "subject"));
        Assert.Equal(0, (await repository.GetStatsAsync(Start.UtcDateTime)).Total);
    }

    [Fact]
    public async Task Linking_an_owned_subject_again_is_idempotent()
    {
        var repository = new InMemoryMemberAccountRepository();
        var (proxy, counter) = CountingMemberAccountRepository.Create(repository);
        var service = CreateService(proxy, new FakeTimeProvider(Start));
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;

        var first = await service.LinkExternalLoginAsync(account.Id, "Google", "subject", Email);
        var second = await service.LinkExternalLoginAsync(account.Id, "google", "subject", " FAN@example.com ");

        Assert.True(first.Succeeded);
        Assert.True(second.Succeeded);
        Assert.Equal(account.Id, second.Account!.Id);
        Assert.Equal(1, counter.AddExternalLoginCalls);
        Assert.Equal(["Google"], await repository.ListExternalProvidersAsync(account.Id));
    }

    [Theory]
    [InlineData(true, "other@example.com", MemberAccountOutcome.Suspended)]
    [InlineData(true, Email, MemberAccountOutcome.Suspended)]
    [InlineData(false, "other@example.com", MemberAccountOutcome.Invalid)]
    [InlineData(false, Email, MemberAccountOutcome.PendingDeletion)]
    public async Task Linking_rejections_preserve_precedence_and_do_not_write(
        bool suspended, string providerEmail, MemberAccountOutcome expected)
    {
        var repository = new InMemoryMemberAccountRepository();
        var (proxy, counter) = CountingMemberAccountRepository.Create(repository);
        var service = CreateService(proxy, new FakeTimeProvider(Start));
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;
        account.IsSuspended = suspended;
        account.DeletionRequestedAt = Start.UtcDateTime;

        var result = await service.LinkExternalLoginAsync(account.Id, "Google", "subject", providerEmail);

        Assert.Equal(expected, result.Outcome);
        Assert.Null(result.Account);
        Assert.Equal(0, counter.AddExternalLoginCalls);
        Assert.Null(account.LastLoginAt);
        Assert.Empty(await repository.ListExternalProvidersAsync(account.Id));
    }

    [Theory]
    [InlineData(nameof(IMemberAccountRepository.RecordPasswordFailureAsync), false)]
    [InlineData(nameof(IMemberAccountRepository.RecordPasswordFailureAsync), true)]
    [InlineData(nameof(IMemberAccountRepository.AddExternalLoginAsync), false)]
    [InlineData(nameof(IMemberAccountRepository.AddExternalLoginAsync), true)]
    public async Task Failed_or_cancelled_persistence_propagates_without_recording_a_login(string operation, bool cancel)
    {
        var repository = new InMemoryMemberAccountRepository();
        var proxy = DispatchProxy.Create<IMemberAccountRepository, AuthenticationFailureRepository>();
        var failureRepository = (AuthenticationFailureRepository)(object)proxy;
        failureRepository.Inner = repository;
        var service = CreateService(proxy, new FakeTimeProvider(Start));
        var account = (await service.RegisterAsync(Email, Password, "Fan")).Account!;
        using var cancellation = new CancellationTokenSource();
        if (cancel)
            cancellation.Cancel();
        Exception failure = cancel
            ? new OperationCanceledException(cancellation.Token)
            : new InvalidOperationException("Persistence unavailable");
        failureRepository.Operation = operation;
        failureRepository.Failure = failure;

        var thrown = await Record.ExceptionAsync(async () =>
        {
            if (operation == nameof(IMemberAccountRepository.RecordPasswordFailureAsync))
                await service.SignInAsync(Email, "incorrect", cancellation.Token);
            else
                await service.LinkExternalLoginAsync(account.Id, "Google", "subject", Email, cancellation.Token);
        });

        Assert.Same(failure, thrown);
        Assert.Equal(cancellation.Token, failureRepository.ReceivedToken);
        Assert.Null(account.LastLoginAt);
        Assert.Equal(0, account.PasswordFailureCount);
        Assert.Empty(await repository.ListExternalProvidersAsync(account.Id));
    }

    private static MemberAuthenticationService CreateService(IMemberAccountRepository repository, TimeProvider clock) =>
        new(repository,
            new LegacyAccountLinkService(repository,
                new InMemoryLegacyMemberLookupRepository(new Dictionary<string, LegacyMemberMatch>()),
                new MemberProfileService(repository)),
            clock,
            Options.Create(new PasswordSignInLockoutOptions { MaxFailures = 2, WindowMinutes = 15 }));
}

public class AuthenticationFailureRepository : DispatchProxy
{
    public IMemberAccountRepository Inner { get; set; } = null!;
    public string? Operation { get; set; }
    public Exception? Failure { get; set; }
    public CancellationToken ReceivedToken { get; private set; }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod!.Name == Operation)
        {
            ReceivedToken = (CancellationToken)args![^1]!;
            throw Failure!;
        }

        return targetMethod.Invoke(Inner, args);
    }
}
