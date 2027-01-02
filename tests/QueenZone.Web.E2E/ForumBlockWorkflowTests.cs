using System.Text.RegularExpressions;
using Microsoft.Playwright;

namespace QueenZone.Web.E2E;

[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
public class ForumBlockWorkflowTests : ForumMirrorPageTest
{
    [Test]
    public async Task MemberBlocksForumAuthorAndTheirPostCollapses()
    {
        var marker = NextMarker("forum-block");
        var author = await CreateMemberAsync(marker, "author");
        var reader = await CreateMemberAsync(marker, "reader");
        var subject = $"{marker} forum thread";
        var body = $"{marker} forum body";

        var authorContext = await CreateMemberContextAsync(author);
        var authorPage = await authorContext.NewPageAsync();
        var categoryPath = await FindWritableCategoryPathAsync(authorPage);
        await authorPage.GotoAsync($"{categoryPath}/new-thread");
        await authorPage.GetByLabel("Subject").FillAsync(subject);
        await FillEditorAsync(authorPage, body);
        await authorPage.GetByRole(AriaRole.Button, new() { Name = "Create thread" }).ClickAsync();
        await Expect(authorPage).ToHaveURLAsync(new Regex(".*/forum/topic/\\d+/.*"));
        var topicUrl = authorPage.Url;
        await Context.SetExtraHTTPHeadersAsync(HeadersFor(reader));
        await Page.GotoAsync(topicUrl);
        var post = Page.Locator(".qz-forum-post").Filter(new() { HasText = body });
        await Expect(post.GetByRole(AriaRole.Button, new() { Name = "Block member" })).ToBeVisibleAsync();
        await post.GetByRole(AriaRole.Button, new() { Name = "Block member" }).ClickAsync();
        await Page.Locator("dialog[open]").GetByRole(AriaRole.Button, new() { Name = "Block" }).ClickAsync();

        await Expect(Page.GetByRole(AriaRole.Status).Filter(new() { HasText = "Member blocked" })).ToContainTextAsync("Member blocked");
        var blockedPost = Page.Locator(".qz-forum-post").Filter(new() { HasText = body });
        await Expect(blockedPost.GetByText("Post from a blocked member. Show this post")).ToBeVisibleAsync();
        await Expect(blockedPost.GetByRole(AriaRole.Button, new() { Name = "Block member" })).ToHaveCountAsync(0);
        await Page.ReloadAsync();
        await Expect(Page.Locator(".qz-forum-post").Filter(new() { HasText = body })
            .GetByText("Post from a blocked member. Show this post")).ToBeVisibleAsync();

        var observer = await (await CreateExtraContextAsync()).NewPageAsync();
        await observer.GotoAsync(topicUrl);
        await Expect(observer.Locator(".qz-forum-post")).ToContainTextAsync(body);
        await Expect(observer.GetByText("Post from a blocked member. Show this post")).ToHaveCountAsync(0);

        await Page.GotoAsync($"/members/{author.Id}");
        await Page.GetByRole(AriaRole.Button, new() { Name = "Unblock", Exact = true }).ClickAsync();
        await Page.GotoAsync(topicUrl);
        await Expect(post.GetByRole(AriaRole.Button, new() { Name = "Block member" })).ToBeVisibleAsync();
        await Expect(post.GetByText("Post from a blocked member. Show this post")).ToHaveCountAsync(0);
    }
}
