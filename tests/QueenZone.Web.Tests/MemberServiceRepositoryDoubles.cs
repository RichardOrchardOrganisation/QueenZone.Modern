using System.Reflection;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web.Tests;

internal sealed class FailingUpdateAvatarRepository(IMemberAccountRepository inner) : IMemberAccountRepository
{
    public Task<MemberAccount?> FindByEmailAsync(string email, CancellationToken cancellationToken = default) =>
        inner.FindByEmailAsync(email, cancellationToken);

    public Task<MemberAccount?> FindByIdAsync(Guid id, CancellationToken cancellationToken = default) =>
        inner.FindByIdAsync(id, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, MemberAccount>> ListByIdsAsync(
        IReadOnlyCollection<Guid> memberIds,
        CancellationToken cancellationToken = default) =>
        inner.ListByIdsAsync(memberIds, cancellationToken);

    public Task<IReadOnlyDictionary<Guid, string>> ListDisplayNamesAsync(
        IReadOnlyCollection<Guid> memberIds,
        CancellationToken cancellationToken = default) =>
        inner.ListDisplayNamesAsync(memberIds, cancellationToken);

    public Task<IReadOnlySet<Guid>> ListActiveMemberIdsAsync(
        IReadOnlyCollection<Guid> memberIds,
        CancellationToken cancellationToken = default) =>
        inner.ListActiveMemberIdsAsync(memberIds, cancellationToken);

    public Task<MemberAccount?> FindByExternalLoginAsync(string provider, string providerKey, CancellationToken cancellationToken = default) =>
        inner.FindByExternalLoginAsync(provider, providerKey, cancellationToken);

    public Task<IReadOnlyList<string>> ListExternalProvidersAsync(Guid memberAccountId, CancellationToken cancellationToken = default) =>
        inner.ListExternalProvidersAsync(memberAccountId, cancellationToken);

    public Task<MemberAccount> CreateAsync(MemberAccount account, CancellationToken cancellationToken = default) =>
        inner.CreateAsync(account, cancellationToken);

    public Task AddExternalLoginAsync(Guid memberAccountId, string provider, string providerKey, string email, CancellationToken cancellationToken = default) =>
        inner.AddExternalLoginAsync(memberAccountId, provider, providerKey, email, cancellationToken);

    public Task SaveAppleRefreshTokenAsync(Guid memberAccountId, string providerKey, string protectedToken, CancellationToken cancellationToken = default) =>
        inner.SaveAppleRefreshTokenAsync(memberAccountId, providerKey, protectedToken, cancellationToken);

    public Task<IReadOnlyList<PendingAppleRevocation>> ListPendingAppleRevocationsAsync(int limit, CancellationToken cancellationToken = default) =>
        inner.ListPendingAppleRevocationsAsync(limit, cancellationToken);

    public Task CompleteAppleRevocationAsync(Guid externalLoginId, CancellationToken cancellationToken = default) =>
        inner.CompleteAppleRevocationAsync(externalLoginId, cancellationToken);

    public Task<MemberAccount?> UpdateDisplayNameAsync(Guid memberId, string displayName, CancellationToken cancellationToken = default) =>
        inner.UpdateDisplayNameAsync(memberId, displayName, cancellationToken);

    public Task<MemberAccount?> UpdateAvatarUrlAsync(Guid memberId, string? avatarBlobPath, CancellationToken cancellationToken = default) =>
        throw new InvalidOperationException("Simulated database failure.");

    public Task<MemberAccount?> UpdateMessagePrivacyAsync(
        Guid memberId,
        MemberMessagePrivacy messagePrivacy,
        CancellationToken cancellationToken = default) =>
        inner.UpdateMessagePrivacyAsync(memberId, messagePrivacy, cancellationToken);

    public Task<MemberAccount?> UpdateThemePreferenceAsync(
        Guid memberId,
        MemberThemePreference themePreference,
        CancellationToken cancellationToken = default) =>
        inner.UpdateThemePreferenceAsync(memberId, themePreference, cancellationToken);

    public Task<MemberAccount?> FindByLinkedLegacyUserIdAsync(int legacyUserId, CancellationToken cancellationToken = default) =>
        inner.FindByLinkedLegacyUserIdAsync(legacyUserId, cancellationToken);

    public Task<MemberAccount?> LinkLegacyUserIdAsync(Guid memberId, int legacyUserId, CancellationToken cancellationToken = default) =>
        inner.LinkLegacyUserIdAsync(memberId, legacyUserId, cancellationToken);

    public Task<MemberAccount?> UnlinkLegacyUserIdAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        inner.UnlinkLegacyUserIdAsync(memberId, cancellationToken);

    public Task RecordLoginAsync(Guid memberId, DateTime loginAt, CancellationToken cancellationToken = default) =>
        inner.RecordLoginAsync(memberId, loginAt, cancellationToken);

    public Task RecordPasswordFailureAsync(
        Guid memberId,
        int failureCount,
        DateTime windowStartedAt,
        CancellationToken cancellationToken = default) =>
        inner.RecordPasswordFailureAsync(memberId, failureCount, windowStartedAt, cancellationToken);

    public Task RecordPasswordSignInAsync(
        Guid memberId,
        DateTime loginAt,
        string? rehashedPassword,
        CancellationToken cancellationToken = default) =>
        inner.RecordPasswordSignInAsync(memberId, loginAt, rehashedPassword, cancellationToken);

    public Task<MemberStats> GetStatsAsync(DateTime utcNow, CancellationToken cancellationToken = default) =>
        inner.GetStatsAsync(utcNow, cancellationToken);

    public Task<IReadOnlyList<RecentLogin>> GetRecentLoginsAsync(int count, CancellationToken cancellationToken = default) =>
        inner.GetRecentLoginsAsync(count, cancellationToken);

    public Task<IReadOnlyList<DailyRegistration>> GetDailyRegistrationsAsync(DateOnly fromDate, CancellationToken cancellationToken = default) =>
        inner.GetDailyRegistrationsAsync(fromDate, cancellationToken);

    public Task<IReadOnlyList<MemberRecipientMatch>> SearchByDisplayNameAsync(
        string query,
        Guid? excludeMemberId = null,
        int maxResults = PrivateMessageLimits.MaxRecipientSearchResults,
        CancellationToken cancellationToken = default) =>
        inner.SearchByDisplayNameAsync(query, excludeMemberId, maxResults, cancellationToken);

    public Task<MemberSearchResult> SearchMembersAsync(
        string? query,
        int pageNumber,
        int pageSize,
        CancellationToken cancellationToken = default) =>
        inner.SearchMembersAsync(query, pageNumber, pageSize, cancellationToken);

    public Task<IReadOnlyList<LocalPasswordAccountSummary>> ListLocalPasswordAccountsAsync(
        CancellationToken cancellationToken = default) =>
        inner.ListLocalPasswordAccountsAsync(cancellationToken);

    public Task<MemberAccount?> UpdateLocalPasswordAccountAsync(
        Guid memberId,
        string email,
        string displayName,
        string? passwordHash,
        CancellationToken cancellationToken = default) =>
        inner.UpdateLocalPasswordAccountAsync(memberId, email, displayName, passwordHash, cancellationToken);

    public Task<bool> RemoveLocalPasswordAsync(
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        inner.RemoveLocalPasswordAsync(memberId, cancellationToken);

    public Task<MemberAccount?> SuspendAsync(
        Guid memberId,
        string reason,
        string suspendedByAdminEmail,
        DateTime suspendedAt,
        CancellationToken cancellationToken = default) =>
        inner.SuspendAsync(memberId, reason, suspendedByAdminEmail, suspendedAt, cancellationToken);

    public Task<MemberAccount?> ReinstateAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        inner.ReinstateAsync(memberId, cancellationToken);

    public Task<IReadOnlyList<MemberAccount>> ListAutoSuspendedSinceAsync(
        DateTimeOffset since,
        string suspendedByAdminEmail,
        CancellationToken cancellationToken = default) =>
        inner.ListAutoSuspendedSinceAsync(since, suspendedByAdminEmail, cancellationToken);

    public Task<MemberAccount?> MarkForumTrustedAsync(
        Guid memberId, DateTime trustedAt, CancellationToken cancellationToken = default) =>
        inner.MarkForumTrustedAsync(memberId, trustedAt, cancellationToken);

    public Task<MemberAccountDeletionRequestResult?> RequestDeletionAsync(
        Guid memberId,
        DateTime requestedAt,
        bool immediate = false,
        CancellationToken cancellationToken = default) =>
        inner.RequestDeletionAsync(memberId, requestedAt, immediate, cancellationToken);

    public Task<MemberAccount?> CancelDeletionAsync(
        Guid memberId,
        DateTime cancelledAt,
        CancellationToken cancellationToken = default) =>
        inner.CancelDeletionAsync(memberId, cancelledAt, cancellationToken);

    public Task<MemberAccountDeletionPurgeResult> PurgeDeletedAccountsAsync(
        DateTime purgeBefore,
        DateTime purgedAt,
        CancellationToken cancellationToken = default) =>
        inner.PurgeDeletedAccountsAsync(purgeBefore, purgedAt, cancellationToken);

    public Task<IReadOnlyList<PendingMemberDeletionBlob>> ListPendingDeletionBlobsAsync(int limit, CancellationToken cancellationToken = default) =>
        inner.ListPendingDeletionBlobsAsync(limit, cancellationToken);

    public Task CompleteDeletionBlobAsync(Guid id, CancellationToken cancellationToken = default) =>
        inner.CompleteDeletionBlobAsync(id, cancellationToken);

    public Task<MemberDeletionProgress?> GetDeletionProgressAsync(Guid memberId, CancellationToken cancellationToken = default) =>
        inner.GetDeletionProgressAsync(memberId, cancellationToken);

    public Task<IReadOnlyList<MemberSocialLink>> ListSocialLinksAsync(
        Guid memberId,
        CancellationToken cancellationToken = default) =>
        inner.ListSocialLinksAsync(memberId, cancellationToken);

    public Task ReplaceSocialLinksAsync(
        Guid memberId,
        IReadOnlyList<MemberSocialLink> links,
        CancellationToken cancellationToken = default) =>
        inner.ReplaceSocialLinksAsync(memberId, links, cancellationToken);
}

/// <summary>
/// Delegates to an inner repository but throws from <see cref="IMemberAccountRepository.PurgeDeletedAccountsAsync"/>.
/// </summary>
public class ThrowingPurgeMemberAccountRepository : DispatchProxy
{
    private IMemberAccountRepository inner = null!;

    public static (IMemberAccountRepository Proxy, ThrowingPurgeMemberAccountRepository Counter) Create(
        IMemberAccountRepository inner)
    {
        var proxy = DispatchProxy.Create<IMemberAccountRepository, ThrowingPurgeMemberAccountRepository>();
        var counter = (ThrowingPurgeMemberAccountRepository)(object)proxy;
        counter.inner = inner;
        return (proxy, counter);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IMemberAccountRepository.PurgeDeletedAccountsAsync))
        {
            throw new InvalidOperationException("Simulated purge failure.");
        }

        return targetMethod!.Invoke(inner, args);
    }
}

/// <summary>
/// Counts <see cref="IMemberAccountRepository.AddExternalLoginAsync"/> while delegating every call.
/// </summary>
public class CountingMemberAccountRepository : DispatchProxy
{
    private IMemberAccountRepository inner = null!;

    public int AddExternalLoginCalls { get; private set; }

    public static (IMemberAccountRepository Proxy, CountingMemberAccountRepository Counter) Create(
        IMemberAccountRepository inner)
    {
        var proxy = DispatchProxy.Create<IMemberAccountRepository, CountingMemberAccountRepository>();
        var counter = (CountingMemberAccountRepository)(object)proxy;
        counter.inner = inner;
        return (proxy, counter);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == nameof(IMemberAccountRepository.AddExternalLoginAsync))
        {
            AddExternalLoginCalls++;
        }

        return targetMethod!.Invoke(inner, args);
    }
}

/// <summary>
/// Throws <paramref name="failure"/> from one named repository operation, recording the token it received,
/// and delegates every other call.
/// </summary>
public class FailingMemberAccountRepository : DispatchProxy
{
    private IMemberAccountRepository inner = null!;
    private string operation = null!;
    private Exception failure = null!;

    public CancellationToken ReceivedToken { get; private set; }

    public static (IMemberAccountRepository Proxy, FailingMemberAccountRepository Failing) Create(
        IMemberAccountRepository inner,
        string operation,
        Exception failure)
    {
        var proxy = DispatchProxy.Create<IMemberAccountRepository, FailingMemberAccountRepository>();
        var failing = (FailingMemberAccountRepository)(object)proxy;
        failing.inner = inner;
        failing.operation = operation;
        failing.failure = failure;
        return (proxy, failing);
    }

    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
    {
        if (targetMethod?.Name == operation)
        {
            ReceivedToken = (CancellationToken)args![^1]!;
            throw failure;
        }

        return targetMethod!.Invoke(inner, args);
    }
}
