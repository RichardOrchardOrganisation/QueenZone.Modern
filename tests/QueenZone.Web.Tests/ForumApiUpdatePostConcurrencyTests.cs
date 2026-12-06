using System.Security.Claims;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class ForumApiUpdatePostConcurrencyTests(QueenZoneWebApplicationFactory factory) : IClassFixture<QueenZoneWebApplicationFactory>
{
    [Fact]
    public async Task UpdatePostAsync_maps_each_write_status()
    {
        using var scope = factory.Services.CreateScope();
        var effects = scope.ServiceProvider.GetRequiredService<ForumPostWriteEffects>();
        var memberId = Guid.NewGuid();
        var user = new ClaimsPrincipal(new ClaimsIdentity(
            [new Claim(ClaimTypes.NameIdentifier, memberId.ToString("D"))],
            "test"));
        var ugc = new UgcHtml(Options.Create(new BlobUploadOptions()));
        var forumOptions = Options.Create(new ForumOptions { PostEditWindowMinutes = 60 });
        var existing = new ForumEditablePost(
            10,
            3,
            "Topic",
            "Body",
            memberId,
            "Fan",
            DateTimeOffset.UtcNow,
            null,
            0,
            1,
            DateTimeOffset.UtcNow);

        foreach (var (status, code) in new (ForumPostUpdateStatus Status, int Code)[]
        {
            (ForumPostUpdateStatus.Success, StatusCodes.Status200OK),
            (ForumPostUpdateStatus.ValidationFailed, StatusCodes.Status400BadRequest),
            (ForumPostUpdateStatus.NotFound, StatusCodes.Status404NotFound),
            (ForumPostUpdateStatus.ConcurrencyConflict, StatusCodes.Status409Conflict),
            (ForumPostUpdateStatus.EditWindowExpired, StatusCodes.Status403Forbidden),
            (ForumPostUpdateStatus.EditingDisabled, StatusCodes.Status403Forbidden),
            (ForumPostUpdateStatus.Forbidden, StatusCodes.Status403Forbidden),
            (ForumPostUpdateStatus.LinksNotAllowed, StatusCodes.Status422UnprocessableEntity),
        })
        {
            var result = await ForumApiEndpoints.UpdatePostAsync(
                new DefaultHttpContext(),
                user,
                new ForumPostRouteIds(existing.TopicId, existing.PostId),
                new ForumPostUpdateRequestDto { Body = status == ForumPostUpdateStatus.ValidationFailed ? " " : "Updated body text." },
                ForumEditServiceTestFactory.Create(new StatusForumWriteRepository(existing, status), effects, forumOptions, ugc),
                CancellationToken.None);
            var http = Assert.IsAssignableFrom<IStatusCodeHttpResult>(result);
            Assert.Equal(code, http.StatusCode);
        }

        var anonymous = await ForumApiEndpoints.UpdatePostAsync(
            new DefaultHttpContext(),
            new ClaimsPrincipal(),
            new ForumPostRouteIds(3, 10),
            new ForumPostUpdateRequestDto { Body = "Updated body text." },
            ForumEditServiceTestFactory.Create(
                new StatusForumWriteRepository(existing, ForumPostUpdateStatus.Success), effects, forumOptions, ugc),
            CancellationToken.None);
        Assert.Equal(StatusCodes.Status401Unauthorized, Assert.IsAssignableFrom<IStatusCodeHttpResult>(anonymous).StatusCode);
    }

    internal sealed class StatusForumWriteRepository(
        ForumEditablePost existing,
        ForumPostUpdateStatus status) : IForumWriteRepository
    {
        public int GetCalls { get; private set; }
        public int UpdateCalls { get; private set; }
        public (Guid MemberId, string Body, bool IsAdmin, int Window, DateTimeOffset? Expected, CancellationToken Token) Update { get; private set; }

        public Task<ForumThreadCreateResult> CreateThreadAsync(NewForumThread thread, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CreatePostAsync(NewForumPost post, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<ForumEditablePost?> GetPostAsync(int postId, CancellationToken cancellationToken = default)
        {
            GetCalls++;
            return Task.FromResult<ForumEditablePost?>(postId == existing.PostId ? existing : null);
        }

        public Task<ForumPostUpdateResult> UpdatePostAsync(
            int postId,
            Guid editorMemberId,
            string sanitisedBody,
            bool isAdmin,
            int editWindowMinutes,
            DateTimeOffset? expectedUpdatedAt = null,
            CancellationToken cancellationToken = default)
        {
            UpdateCalls++;
            Update = (editorMemberId, sanitisedBody, isAdmin, editWindowMinutes, expectedUpdatedAt, cancellationToken);
            return Task.FromResult(new ForumPostUpdateResult(status, existing.TopicId, existing.TopicSubject));
        }

        public Task<ForumWriteThread?> GetThreadAsync(int topicId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CountPostsByMemberSinceAsync(Guid memberId, DateTimeOffset since, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task<int> CountApprovedPostsByMemberAsync(Guid memberId, CancellationToken cancellationToken = default) =>
            throw new NotSupportedException();

        public Task HideAuthorForumContentAsync(Guid? memberId, string displayName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task UnhideAuthorForumContentAsync(Guid? memberId, string displayName, CancellationToken cancellationToken = default) =>
            Task.CompletedTask;

        public Task<int> EnsureCategoryAsync(string slug, string name, CancellationToken cancellationToken = default) =>
            Task.FromResult(1);
    }
}
