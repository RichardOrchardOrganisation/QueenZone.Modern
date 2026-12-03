using System.Net.Http;
using System.Text.Json;
using static QueenZone.Web.E2E.LiveSiteContentApiJsonAssertions;

namespace QueenZone.Web.E2E;

/// <summary>
/// Forum category topics, optional polls, and posts for the public mobile JSON API
/// (<c>/api/v1</c>, issues #726 / #731 / #732 / #734) in the live-site and nightly RealData suites.
/// Anonymous read-only routes only; no auth or admin calls. Sampled ids come from list responses.
/// </summary>
[Parallelizable(ParallelScope.Self)]
[TestFixture]
[Category(E2ECategories.RealData)]
[Category(E2ECategories.ReadOnly)]
public class ForumTopicsLiveSiteContentApiTests : LiveSiteContentApiTestBase
{
    [Test]
    public async Task ForumCategoryTopics_MeetShapeAssertionsAsync()
    {
        using var client = CreateHttpClient();
        var failures = new List<string>();

        var list = await TryGetJsonAsync(client, "/api/v1/forum/categories?page=1&pageSize=1", failures);
        if (list is null
            || !TryGetFirstItem(list.Value, out var item)
            || !TryGetPositiveInt(item, "id", out var categoryId))
        {
            AssertNoFailures(failures, "Forum topics sweep could not read a public category:");
            return;
        }

        await AssertTopicListAsync(client, categoryId, failures);

        AssertNoFailures(failures, "Forum topics sweep failures:");
    }

    private async Task AssertTopicListAsync(HttpClient client, int categoryId, List<string> failures)
    {
        var topicsPath = $"/api/v1/forum/categories/{categoryId}/topics?page=1&pageSize={SamplePageSize}";
        var topics = await TryGetJsonAsync(client, topicsPath, failures);
        if (topics is null)
        {
            return;
        }

        AssertPagedEnvelope(topics.Value, topicsPath, failures);
        if (!TryGetFirstItem(topics.Value, out var item))
        {
            return;
        }

        AssertRequiredStrings(
            item,
            ["title", "authorUsername", "lastActivityAt", "detailPath"],
            topicsPath,
            failures);
        if (!TryGetPositiveInt(item, "id", out var topicId))
        {
            return;
        }

        await AssertTopicDetailAsync(client, topicId, failures);
        await AssertTopicPostsAsync(client, topicId, failures);
    }

    private async Task AssertTopicDetailAsync(HttpClient client, int topicId, List<string> failures)
    {
        var topicPath = $"/api/v1/forum/topics/{topicId}";
        var topic = await TryGetJsonAsync(client, topicPath, failures);
        if (topic is null)
        {
            return;
        }

        AssertRequiredStrings(
            topic.Value,
            ["title", "forumName", "categoryPath", "detailPath"],
            topicPath,
            failures);
        if (topic.Value.TryGetProperty("hasPoll", out var hasPoll) && hasPoll.ValueKind is JsonValueKind.True)
        {
            await AssertTopicPollAsync(client, topicId, failures);
        }
    }

    private async Task AssertTopicPollAsync(HttpClient client, int topicId, List<string> failures)
    {
        var pollPath = $"/api/v1/forum/topics/{topicId}/poll";
        var poll = await TryGetJsonAsync(client, pollPath, failures);
        if (poll is null)
        {
            return;
        }

        AssertRequiredStrings(poll.Value, ["pollId", "question"], pollPath, failures);
        if (!TryGetArray(poll.Value, "options", out _))
        {
            failures.Add($"{pollPath}: 'options' must be a JSON array.");
        }
    }

    private async Task AssertTopicPostsAsync(HttpClient client, int topicId, List<string> failures)
    {
        var postsPath = $"/api/v1/forum/topics/{topicId}/posts?page=1&pageSize={SamplePageSize}";
        var posts = await TryGetJsonAsync(client, postsPath, failures);
        if (posts is null)
        {
            return;
        }

        AssertPagedEnvelope(posts.Value, postsPath, failures);
        if (!TryGetFirstItem(posts.Value, out var item))
        {
            return;
        }

        AssertRequiredStrings(item, ["body", "authorUsername", "postedAt"], postsPath, failures);
        if (!TryGetArray(item, "attachments", out _))
        {
            failures.Add($"{postsPath}: first post 'attachments' must be a JSON array.");
        }
    }
}
