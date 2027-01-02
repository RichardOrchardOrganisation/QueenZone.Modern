using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;
using QueenZone.Data.Entities;

namespace QueenZone.Web.E2E;

public abstract class MemberMirrorPageTest : RealDataPageTest
{
    protected async Task<MemberAccount> SeedMemberAsync(string slug)
    {
        var marker = NextMarker(slug);
        var email = marker + "@example.test";
        var member = new MemberAccount
        {
            Id = Guid.NewGuid(),
            Email = email,
            NormalizedEmail = email.ToUpperInvariant(),
            DisplayName = marker,
            CreatedAt = DateTime.UtcNow.AddDays(-30),
        };
        await using var db = RealDataDb.CreateContext();
        db.MemberAccounts.Add(member);
        await db.SaveChangesAsync();
        return member;
    }

    protected async Task<IPage> OpenAsAsync(MemberAccount member)
    {
        var context = await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-Member-Id"] = member.Id.ToString(),
                ["X-Test-Member-Name"] = member.DisplayName,
                ["X-Test-Member-Email"] = member.Email,
            },
        });
        return await context.NewPageAsync();
    }

    protected override async Task CleanupCreatedRowsAsync(IReadOnlyList<string> markers)
    {
        await using var db = RealDataDb.CreateContext();
        var emails = markers.Select(m => m + "@example.test").ToArray();
        var members = db.MemberAccounts.Where(m => emails.Contains(m.Email));
        var ids = await members.Select(m => m.Id).ToListAsync();
        await db.MemberFollows.Where(f => ids.Contains(f.FollowerMemberId) && ids.Contains(f.FollowedMemberId)).ExecuteDeleteAsync();
        await db.MemberMessageBlocks.Where(b => ids.Contains(b.BlockerMemberId) && ids.Contains(b.BlockedMemberId)).ExecuteDeleteAsync();
        await members.ExecuteDeleteAsync();
        Assert.That(await members.AnyAsync(), Is.False);
    }
}
