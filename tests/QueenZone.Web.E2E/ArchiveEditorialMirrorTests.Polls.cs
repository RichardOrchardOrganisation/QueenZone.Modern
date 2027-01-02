using Microsoft.EntityFrameworkCore;
using QueenZone.Data;

namespace QueenZone.Web.E2E;

public sealed partial class ArchiveEditorialMirrorTests
{
    [Test]
    public async Task HomePoll_DraftAndIsolatedBallotPersistWithoutPublishing()
    {
        var marker = NextMarker("homepoll");
        await using var cleanup = RealDataDb.CreateContext();
        try
        {
            var admin = await OpenAdminAsync("/admin/polls/new");
            await admin.Locator("[name=question]").FillAsync(marker);
            await admin.Locator("[name=optionTexts]").First.FillAsync("First");
            await admin.Locator("[name=optionTexts]").Nth(1).FillAsync("Second");
            await admin.Locator(".admin-form button").ClickAsync();
            await Expect(admin.Locator(".admin-status")).ToContainTextAsync("Added draft");
            await using var db = RealDataDb.CreateContext();
            var draft = await db.HomePolls.Include(p => p.Options).SingleAsync(p => p.Question == marker);
            Assert.That(draft.IsCurrent, Is.False);
            var option = draft.Options.Single(o => o.OptionText == "First");
            var member = Guid.NewGuid();
            var polls = new EfHomePollRepository(db, TimeProvider.System);
            Assert.That(Assert.ThrowsAsync<ForumPollVoteException>(() => polls.CastVoteAsync(option.Id, member))!.Code,
                Is.EqualTo(ForumPollVoteException.NotFound));

            // The filtered unique index is shared by both runners. Simulate eligibility only
            // in this identity map. EF must never issue an UPDATE to publish the draft.
            var current = db.Entry(draft).Property(p => p.IsCurrent);
            current.CurrentValue = current.OriginalValue = true;
            current.IsModified = false;
            await polls.CastVoteAsync(option.Id, member);
            Assert.That(Assert.ThrowsAsync<ForumPollVoteException>(() => polls.CastVoteAsync(option.Id, member))!.Code,
                Is.EqualTo(ForumPollVoteException.AlreadyVoted));

            await using var check = RealDataDb.CreateContext();
            var saved = await check.HomePolls.Include(p => p.Votes).SingleAsync(p => p.Id == draft.Id);
            Assert.That(saved.IsCurrent, Is.False);
            Assert.That(saved.PublishedAt, Is.Null);
            var vote = saved.Votes.Single();
            Assert.That(vote.MemberAccountId, Is.EqualTo(member));
            Assert.That(vote.OptionId, Is.EqualTo(option.Id));
        }
        finally
        {
            var owned = cleanup.HomePolls.Where(p => p.Question == marker);
            var ids = await owned.Select(p => p.Id).ToArrayAsync();
            await owned.ExecuteDeleteAsync();
            Assert.That(await owned.AnyAsync(), Is.False);
            foreach (var id in ids)
            {
                Assert.That(await cleanup.HomePollVotes.AnyAsync(v => v.PollId == id), Is.False);
                Assert.That(await cleanup.HomePollOptions.AnyAsync(o => o.PollId == id), Is.False);
            }
        }
    }
}
