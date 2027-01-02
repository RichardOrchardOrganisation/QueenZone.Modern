using Microsoft.EntityFrameworkCore;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.RealData)]
public sealed class ContactResolutionWorkflowTests : RealDataPageTest
{
    [Test]
    public async Task VisitorRequestReachesOnlyThePrivateHelpQueue()
    {
        var marker = NextMarker("contact");
        var email = marker + "@example.test";
        var message = marker + " help with the archive";
        var note = marker + " internal review only";
        await using var db = RealDataDb.CreateContext();
        var requests = db.HelpRequests.AsNoTracking().Where(r => r.Email == email);
        await Page.GotoAsync("/contact");
        await Page.GetByLabel("Subject").FillAsync(marker);
        await Page.GetByLabel("Your name").FillAsync("Test Visitor");
        await Page.GetByLabel("Email address").FillAsync(email);
        await Page.GetByLabel("Your message").FillAsync(message);
        var topic = Page.GetByLabel("Topic");
        await topic.EvaluateAsync("s => { s.add(new Option('Unknown', 'unknown-test')); s.value = 'unknown-test'; }");
        var send = Page.GetByRole(AriaRole.Button, new() { Name = "Send message" });
        await WaitForFormStampAsync();
        await send.ClickAsync();
        await Expect(Page.GetByText("Please choose a topic.").First).ToBeVisibleAsync();
        Assert.That(await requests.AnyAsync(), Is.False);

        await topic.SelectOptionAsync(new SelectOptionValue { Label = "Other" });
        await WaitForFormStampAsync();
        await send.ClickAsync();
        await Expect(Page).ToHaveURLAsync(BaseUrl + "/contact/confirmation");
        var request = await requests.SingleAsync();
        Assert.That(request.Message, Is.EqualTo(message));
        Assert.That(request.Status, Is.EqualTo("Open"));

        var adminContext = await CreateExtraContextAsync(new()
        {
            BaseURL = BaseUrl,
            ExtraHTTPHeaders = new Dictionary<string, string>
            {
                ["X-Test-User-Email"] = Environment.GetEnvironmentVariable("E2E_ADMIN_EMAIL") ?? "admin@test.local",
            },
        });
        var admin = await adminContext.NewPageAsync();
        const string queue = "/admin/help";
        var detail = $"{queue}/{request.Id}";
        await admin.GotoAsync(queue + "?status=Open");
        var row = admin.GetByRole(AriaRole.Row).Filter(new() { HasText = marker });
        await Expect(row).ToContainTextAsync(email);
        await row.Locator($"a[href='{detail}']").ClickAsync();
        await Expect(admin.Locator("main")).ToContainTextAsync(message);
        var reply = admin.GetByTestId("admin-help-reply-form");
        await reply.Locator("textarea").FillAsync("");
        Assert.That(await reply.EvaluateAsync<bool>("form => form.checkValidity()"), Is.False);
        // Do not submit a reply. The test host also disables outbound SMTP for notifications.
        await admin.GetByLabel("Internal notes").FillAsync(note);
        await admin.Locator("select[name=status]").SelectOptionAsync("Resolved");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Save", Exact = true }).ClickAsync();
        await Expect(admin.GetByRole(AriaRole.Status)).ToContainTextAsync("Marked as Resolved");
        await admin.ReloadAsync();
        await Expect(admin.GetByLabel("Internal notes")).ToHaveValueAsync(note);
        await admin.GotoAsync(queue + "?status=Open");
        await Expect(row).ToHaveCountAsync(0);
        await admin.GetByLabel("Status").SelectOptionAsync("Resolved");
        await admin.GetByRole(AriaRole.Button, new() { Name = "Filter" }).ClickAsync();
        await Expect(row).ToContainTextAsync("Resolved");
        var reviewed = await requests.SingleAsync();
        Assert.That(reviewed.ReviewNotes, Is.EqualTo(note));
        Assert.That(reviewed.Status, Is.EqualTo("Resolved"));
        Assert.That(await db.HelpRequestReplies.AnyAsync(r => r.HelpRequestId == request.Id), Is.False);
        await Page.ReloadAsync();
        await Expect(Page.Locator("body")).Not.ToContainTextAsync(note);
        var denied = await Context.APIRequest.GetAsync(detail, new() { MaxRedirects = 0 });
        Assert.That(denied.Status, Is.AnyOf(302, 401, 403));
        Assert.That(await denied.TextAsync(), Does.Not.Contain(note));
    }

    // The E2E host silently drops submissions made in the first three seconds.
    // Each validation response issues a new stamp. Measure from that document's response.
    private Task WaitForFormStampAsync() =>
        Page.WaitForFunctionAsync("() => performance.now() - performance.getEntriesByType('navigation')[0].responseEnd >= 3250",
            null, new() { Timeout = 7500 });

    protected override async Task CleanupCreatedRowsAsync(IReadOnlyList<string> markers)
    {
        await using var db = RealDataDb.CreateContext();
        foreach (var marker in markers)
        {
            var requests = db.HelpRequests.Where(r => r.Email == marker + "@example.test" && r.Subject == marker);
            await db.HelpRequestReplies.Where(r => requests.Any(q => q.Id == r.HelpRequestId)).ExecuteDeleteAsync();
            await requests.ExecuteDeleteAsync();
            Assert.That(await requests.AnyAsync(), Is.False);
        }
    }
}
