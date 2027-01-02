using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

public partial class CommunitySubmissionWorkflowTests
{
    [Test]
    public async Task TriviaApprovalIsIdempotentAndAdminCanEditANewFact()
    {
        var member = await CreateMemberAsync("fact");
        var suggestion = member.Marker + " submitted fact";
        await using var db = RealDataDb.CreateContext();
        var facts = db.TriviaFacts.AsNoTracking().Where(f => f.Text.StartsWith(member.Marker));
        try
        {
            await Page.GotoAsync("/submit/trivia");
            await Page.GetByLabel("Trivia fact").FillAsync(suggestion);
            await Page.GetByLabel("Category").FillAsync("Instruments");
            await Page.GetByRole(AriaRole.Button, new() { Name = "Submit for review" }).ClickAsync();
            await Expect(Page.Locator(".qz-account-settings__meta")).ToContainTextAsync("Pending");
            var context = await CreateExtraContextAsync(new()
            {
                BaseURL = BaseUrl,
                ExtraHTTPHeaders = new Dictionary<string, string> { [AdminEmailHeader] = AdminEmail },
            });
            var admin = await context.NewPageAsync();
            await admin.GotoAsync("/admin/trivia-submissions");
            var row = admin.GetByRole(AriaRole.Row).Filter(new() { HasText = suggestion });
            await row.GetByRole(AriaRole.Link, new() { Name = "Review" }).ClickAsync();
            var stale = await context.NewPageAsync();
            await stale.GotoAsync(admin.Url);
            await admin.GetByRole(AriaRole.Button, new() { Name = "Approve and publish" }).ClickAsync();
            await Expect(admin.GetByText("Trivia fact approved and published.")).ToBeVisibleAsync();
            await stale.GetByRole(AriaRole.Button, new() { Name = "Approve and publish" }).ClickAsync();
            await Expect(stale.GetByText("Only pending suggestions can be approved.")).ToBeVisibleAsync();
            await Page.GotoAsync("/account/my-submissions?tab=trivia");
            await Expect(Page.GetByRole(AriaRole.Row).Filter(new() { HasText = suggestion })).ToContainTextAsync("Approved");
            var submission = await db.TriviaFactSubmissions.SingleAsync(s => s.SubmitterMemberId == member.Id);
            var published = await facts.SingleAsync();
            Assert.That(published.Id, Is.EqualTo(submission.PromotedTriviaId));
            Assert.That(published.Text, Is.EqualTo(suggestion));
            Assert.That(published.IsPublished, Is.True);

            await admin.GotoAsync("/admin/trivia");
            await admin.GetByRole(AriaRole.Link, new() { Name = "Add trivia fact" }).ClickAsync();
            var text = admin.Locator("textarea[name=text]");
            var save = admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true });
            await text.FillAsync("   ");
            await save.ClickAsync();
            await Expect(admin.GetByText("Fact text is required.")).ToBeVisibleAsync();
            Assert.That(await facts.CountAsync(), Is.EqualTo(1));
            var draft = member.Marker + " admin fact";
            await text.FillAsync(draft);
            await save.ClickAsync();
            await Expect(admin.GetByText("Added trivia fact.")).ToBeVisibleAsync();
            var created = await facts.SingleAsync(f => f.Text == draft);
            await admin.GotoAsync($"/admin/trivia/{created.Id}/edit");
            await Expect(text).ToHaveValueAsync(draft);
            await text.FillAsync(draft + " revised");
            await save.ClickAsync();
            await Expect(admin.GetByText("Saved trivia fact.")).ToBeVisibleAsync();
            await admin.ReloadAsync();
            await Expect(text).ToHaveValueAsync(draft + " revised");
            Assert.That((await facts.SingleAsync(f => f.Id == created.Id)).Text, Is.EqualTo(draft + " revised"));
        }
        finally
        {
            var submissions = db.TriviaFactSubmissions.Where(s => s.SubmitterMemberId == member.Id);
            await db.TriviaFactSubmissionAuditLogs.Where(a => submissions.Any(s => s.Id == a.TriviaFactSubmissionId)).ExecuteDeleteAsync();
            await submissions.ExecuteDeleteAsync();
            await facts.ExecuteDeleteAsync();
            Assert.That(await facts.AnyAsync(), Is.False);
        }
    }

    [Test]
    public async Task TriviaRotationShowsOnlyPublishedFacts()
    {
        await using var db = RealDataDb.CreateContext();
        await Page.GotoAsync("/trivia");
        var first = await Page.Locator(".qz-trivia__text").TextContentAsync();
        Assert.That(first, Is.Not.Null.And.Not.Empty);
        Assert.That(await db.TriviaFacts.AnyAsync(f => f.IsPublished && f.Text == first), Is.True);
        var response = await Page.RunAndWaitForResponseAsync(
            () => Page.GetByRole(AriaRole.Button, new() { Name = "Next fact" }).ClickAsync(),
            r => r.Request.Method == "POST" && r.Url.EndsWith("/trivia?handler=Next", StringComparison.Ordinal));
        Assert.That(response.Status, Is.EqualTo(200));
        var second = await Page.Locator(".qz-trivia__text").TextContentAsync();
        Assert.That(second, Is.Not.Null.And.Not.Empty);
        Assert.That(await db.TriviaFacts.AnyAsync(f => f.IsPublished && f.Text == second), Is.True);
    }
}
