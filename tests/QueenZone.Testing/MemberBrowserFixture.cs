using Microsoft.AspNetCore.Identity;
using QueenZone.Data;
using QueenZone.Data.Entities;

namespace QueenZone.Web;

/// <summary>
/// Opt-in deterministic browser members (<see cref="BrowserFixtureMembers"/>). Runs only in the
/// Testing environment against the in-memory member store; never writes to a database.
/// </summary>
internal static class MemberBrowserFixture
{
    public static async Task SeedAsync(IHostEnvironment environment, bool enabled, IServiceProvider services,
        CancellationToken cancellationToken = default)
    {
        if (!enabled || !environment.IsEnvironment(QueenZoneEnvironments.Testing)) return;
        using var scope = services.CreateScope();
        var members = scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>();
        if (members is not InMemoryMemberAccountRepository)
            throw new InvalidOperationException("Member browser fixtures require an in-memory Testing member store.");
        if (scope.ServiceProvider.GetRequiredService<IForumWriteRepository>() is not InMemoryForumWriteRepository forum)
            throw new InvalidOperationException("Member browser fixtures require an in-memory Testing forum store.");

        var active = new BrowserFixtureMember(Guid.Parse("e2e0a000-0000-4000-8000-000000000009"), "E2E Active Author");
        if (await members.FindByIdAsync(active.Id, cancellationToken) is null)
            await members.CreateAsync(active.ToAccount(), cancellationToken);

        const string name = "E2E Suspended Author";
        var suspended = new BrowserFixtureMember(Guid.Parse("e2e0a000-0000-4000-8000-000000000008"), name);
        if (await members.FindByIdAsync(suspended.Id, cancellationToken) is null)
        {
            var account = suspended.ToAccount();
            account.IsSuspended = true;
            account.SuspendedReason = "Testing fixture";
            account.SuspendedByAdminEmail = "admin@test.local";
            account.SuspendedAt = account.CreatedAt.AddDays(1);
            await members.CreateAsync(account, cancellationToken);
            await forum.CreateThreadAsync(new NewForumThread(
                1, suspended.Id, name, "Fixture thread", "<p>Fixture</p>", account.CreatedAt), cancellationToken);
            await forum.HideAuthorForumContentAsync(suspended.Id, name, cancellationToken);
        }

        // Sequential awaits keep seeding idempotent; the existence check is async, so LINQ Where cannot express it.
        foreach (var member in BrowserFixtureMembers.All)
        {
            var existing = await members.FindByIdAsync(member.Id, cancellationToken);
            if (existing is not null) continue;
            var account = member.ToAccount();
            if (member == BrowserFixtureMembers.AuthenticationOwner)
                account.PasswordHash = new PasswordHasher<MemberAccount>().HashPassword(account, BrowserFixtureMembers.AuthenticationPassword);
            await members.CreateAsync(account, cancellationToken);
        }
    }
}
