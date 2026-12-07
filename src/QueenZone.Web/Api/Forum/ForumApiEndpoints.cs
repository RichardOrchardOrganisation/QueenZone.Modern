using System.Globalization;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc;
using QueenZone.Data;

namespace QueenZone.Web;

/// <summary>
/// <c>/api/v1/forum/*</c> routes for browsing boards, topics, and topic threads
/// (issues #731 / #732), plus authenticated create-topic, reply, and edit
/// writes (#733). Reads require no authentication: the website forum index,
/// category, and topic pages are public. Visibility is the same
/// <see cref="IForumRepository"/> path used by Razor Pages — synthetic boards
/// and unvalidated topic starters stay hidden. Topic posts default and clamp
/// <c>pageSize</c> to <see cref="ForumRoutes.PostsPageSize"/>. Writes require
/// <see cref="MemberAuthenticationSchemes.MobileMemberPolicy"/> and reuse
/// <see cref="ForumPostWriteService"/> (sanitization, attachments,
/// <see cref="ForumPostRateLimiter"/>). Poll, topic watch, attachment download,
/// and <c>/api/v1/me/forum</c> moderation routes are registered here from
/// sibling endpoint types with the same paths and route names.
/// </summary>
public static class ForumApiEndpoints
{
    public const string RootPath = "/api/v1/forum";

    public static void MapForumApiEndpoints(this WebApplication app)
    {
        var group = app.MapApiV1Group(RootPath, "Forum")
            .DisableAntiforgery();

        var memberGroup = app.MapApiV1Group("/api/v1/me/forum", "Forum moderation")
            .DisableAntiforgery()
            .RequireAuthorization(MemberAuthenticationSchemes.MobileMemberPolicy);

        memberGroup.MapForumModerationApiEndpoints();

        group.MapPagedList<ForumCategoryListItemDto>(
            "/categories",
            GetCategoriesAsync,
            "GetForumCategories",
            "Paged list of public forum boards, in website sort order.");

        group.MapDetail<ForumCategoryListItemDto>(
            "/categories/{id:int}",
            GetCategoryAsync,
            "GetForumCategory",
            "A single public forum board.");

        group.MapGet("/stats", GetStatsAsync)
            .WithName("GetForumStats")
            .WithSummary("Public forum index totals (boards, threads, posts). Same ToForumIndexStats source as /forum.")
            .Produces<ForumIndexStatsDto>();

        group.MapGet("/recent-threads", GetRecentThreadsAsync)
            .WithName("GetForumRecentThreads")
            .WithSummary("Cross-board recent-activity thread feed, most-recent first. Same source as the website forum index activity list.")
            .Produces<IReadOnlyList<ForumRecentThreadDto>>();

        group.MapGet("/categories/{id:int}/topics", GetCategoryTopicsAsync)
            .WithName("GetForumCategoryTopics")
            .WithSummary("Paged public topics in a board. Sticky threads first, then last activity.")
            .Produces<ApiPagedResponse<ForumTopicListItemDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/categories/{id:int}/topics", CreateTopicAsync)
            .WithName("CreateForumTopic")
            .WithSummary("Create a topic in a public board. Same validation and rate limit as /forum/c/{slug}/new-thread.")
            .RequireAuthorization(MemberAuthenticationSchemes.MobileMemberPolicy)
            .RequireRateLimiting(QueenZoneRateLimitPolicies.AuthenticatedWrite)
            .Accepts<ForumWriteRequestDto>("application/json", "multipart/form-data")
            .Produces<ForumTopicCreatedDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapGet("/topics/{id:int}", GetTopicAsync)
            .WithName("GetForumTopic")
            .WithSummary("A single public forum topic header.")
            .Produces<ForumTopicDetailDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/topics/{id:int}/posts", GetTopicPostsAsync)
            .WithName("GetForumTopicPosts")
            .WithSummary("Paged public posts in a topic, chronological, matching website pages (pageSize defaults to 15).")
            .Produces<ApiPagedResponse<ForumPostDto>>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/topics/{id:int}/posts", CreateReplyAsync)
            .WithName("CreateForumReply")
            .WithSummary("Reply to a public topic. Same validation and rate limit as the website topic form.")
            .RequireAuthorization(MemberAuthenticationSchemes.MobileMemberPolicy)
            .RequireRateLimiting(QueenZoneRateLimitPolicies.AuthenticatedWrite)
            .Accepts<ForumWriteRequestDto>("application/json", "multipart/form-data")
            .Produces<ForumPostCreatedDto>(StatusCodes.Status201Created)
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapPatch("/topics/{id:int}/posts/{postId:int}", UpdatePostAsync)
            .WithName("UpdateForumPost")
            .WithSummary("Edit a public forum post. Same owner/admin and edit-window rules as /forum/post/{id}/edit.")
            .RequireAuthorization(MemberAuthenticationSchemes.MobileMemberPolicy)
            .RequireRateLimiting(QueenZoneRateLimitPolicies.AuthenticatedWrite)
            .Accepts<ForumPostUpdateRequestDto>("application/json")
            .Produces<ForumPostCreatedDto>()
            .ProducesProblem(StatusCodes.Status400BadRequest)
            .ProducesProblem(StatusCodes.Status422UnprocessableEntity)
            .ProducesProblem(StatusCodes.Status401Unauthorized)
            .ProducesProblem(StatusCodes.Status403Forbidden)
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests);

        group.MapForumPollApiEndpoints();

        group.MapForumTopicWatchApiEndpoints();

        group.MapForumAttachmentApiEndpoints();
    }

    internal static async Task<IResult> GetCategoriesAsync(
        IForumRepository forumRepository,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var categories = await forumRepository.GetCategoriesAsync(cancellationToken);
        return ApiV1EndpointHelpers.OkPagedSlice(
            categories,
            page,
            pageSize,
            ForumApiMapper.ToCategoryListItems);
    }

    internal static async Task<IResult> GetStatsAsync(
        PublicQueryCacheService publicQueryCache,
        CancellationToken cancellationToken)
    {
        var categories = await publicQueryCache.GetForumCategoriesAsync(cancellationToken);
        var threadCount = await publicQueryCache.GetForumThreadCountAsync(cancellationToken);
        var stats = PublicContentMapper.ToForumIndexStats(categories, threadCount);
        return Results.Ok(ForumApiMapper.ToIndexStats(stats));
    }

    internal static async Task<IResult> GetRecentThreadsAsync(
        PublicQueryCacheService publicQueryCache,
        int? count,
        CancellationToken cancellationToken)
    {
        var clamped = Math.Clamp(count ?? 3, 1, ForumRoutes.RecentThreadsCount);
        var threads = await publicQueryCache.GetForumRecentThreadsAsync(ForumRoutes.RecentThreadsCount, cancellationToken);
        return Results.Ok(ForumApiMapper.ToRecentThreads(threads.Take(clamped)));
    }

    internal static async Task<IResult> GetCategoryAsync(
        IForumRepository forumRepository,
        int id,
        CancellationToken cancellationToken)
    {
        var category = await forumRepository.GetCategoryByIdAsync(id, cancellationToken);
        if (category is null)
        {
            return ApiV1EndpointHelpers.NotFound($"No public forum board with id '{id}'.");
        }

        return Results.Ok(ForumApiMapper.ToCategoryListItem(category));
    }

    internal static async Task<IResult> GetCategoryTopicsAsync(
        IForumRepository forumRepository,
        int id,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var category = await forumRepository.GetCategoryByIdAsync(id, cancellationToken);
        if (category is null)
        {
            return ApiV1EndpointHelpers.NotFound($"No public forum board with id '{id}'.");
        }

        var request = ApiPagination.Normalize(page, pageSize);
        var topicsPage = await forumRepository.GetCategoryTopicsPageAsync(
            id,
            request.Page,
            request.PageSize,
            cancellationToken);

        return ApiV1EndpointHelpers.OkPaged(
            ForumApiMapper.ToTopicListItems(topicsPage.Topics),
            request.Page,
            request.PageSize,
            topicsPage.TotalCount);
    }

    internal static async Task<IResult> GetTopicAsync(
        IForumRepository forumRepository,
        IForumWriteRepository forumWriteRepository,
        int id,
        CancellationToken cancellationToken)
    {
        var topicPage = await forumRepository.GetTopicPostsPageAsync(id, 1, 1, cancellationToken);
        if (topicPage is null)
        {
            return TopicNotFound(id);
        }

        var thread = await forumWriteRepository.GetThreadAsync(id, cancellationToken);
        return Results.Ok(ForumApiMapper.ToTopicDetail(
            topicPage.Header,
            topicPage.TotalCount,
            thread?.IsLocked == true));
    }

    internal static async Task<IResult> GetTopicPostsAsync(
        IForumRepository forumRepository,
        UgcHtml ugcHtml,
        int id,
        int? page,
        int? pageSize,
        CancellationToken cancellationToken)
    {
        var request = ApiPagination.Normalize(
            page,
            pageSize,
            ForumRoutes.PostsPageSize,
            ForumRoutes.PostsPageSize);
        var topicPage = await forumRepository.GetTopicPostsPageAsync(
            id,
            request.Page,
            request.PageSize,
            cancellationToken);
        if (topicPage is null)
        {
            return TopicNotFound(id);
        }

        var response = ApiPagedResponse<ForumPostDto>.Create(
            ForumApiMapper.ToPosts(topicPage.Posts, ugcHtml),
            request.Page,
            request.PageSize,
            topicPage.TotalCount);

        return Results.Ok(response);
    }

    internal static async Task<IResult> CreateTopicAsync(
        HttpRequest request,
        ClaimsPrincipal user,
        int id,
        ForumPostWriteService writeService,
        IIdempotencyStore idempotencyStore,
        CancellationToken cancellationToken)
    {
        var memberId = ForumMember.GetMemberId(user);
        if (memberId is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized");
        }

        var (title, body, files) = await ReadWriteRequestAsync(request, cancellationToken);
        var payloadHash = IdempotentApiWrites.ForumPayload(id, title, body, files);
        return await IdempotentApiWrites.ExecuteAsync(
            request,
            memberId.Value,
            IdempotencyOperationKinds.ForumCreateTopic,
            payloadHash,
            idempotencyStore,
            async ct =>
            {
                var outcome = await writeService.CreateTopicAsync(new NewForumTopicRequest(memberId.Value, user.Identity?.Name, id, title, body, files, Poll: null) { Client = new(request.HttpContext.Connection.RemoteIpAddress, ForumWriteRoute.Api) }, ct);

                if (!outcome.Succeeded)
                {
                    return new IdempotentWrite(MapWriteFailure(outcome, categoryId: id, topicId: null), null);
                }

                var dto = new ForumTopicCreatedDto(
                    outcome.TopicId,
                    outcome.PostId,
                    outcome.Title,
                    ForumRoutes.GetTopicCanonicalPath(outcome.TopicId, outcome.Title),
                    outcome.Held);
                return IdempotentApiWrites.Created(
                    request,
                    $"{RootPath}/topics/{outcome.TopicId}",
                    dto,
                    payloadHash);
            },
            cancellationToken);
    }

    internal static async Task<IResult> CreateReplyAsync(
        HttpRequest request,
        ClaimsPrincipal user,
        int id,
        ForumPostWriteService writeService,
        IIdempotencyStore idempotencyStore,
        CancellationToken cancellationToken)
    {
        var memberId = ForumMember.GetMemberId(user);
        if (memberId is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized");
        }

        var (_, body, files) = await ReadWriteRequestAsync(request, cancellationToken);
        var payloadHash = IdempotentApiWrites.ForumPayload(id, title: null, body, files);
        return await IdempotentApiWrites.ExecuteAsync(
            request,
            memberId.Value,
            IdempotencyOperationKinds.ForumCreateReply,
            payloadHash,
            idempotencyStore,
            async ct =>
            {
                var outcome = await writeService.CreateReplyAsync(
                    memberId.Value,
                    user.Identity?.Name,
                    id,
                    body,
                    files,
                    new(request.HttpContext.Connection.RemoteIpAddress, ForumWriteRoute.Api), ct);

                if (!outcome.Succeeded)
                {
                    return new IdempotentWrite(MapWriteFailure(outcome, categoryId: null, topicId: id), null);
                }

                var detailPath = ForumRoutes.GetTopicCanonicalPath(outcome.TopicId, outcome.Title)
                    + $"#post-{outcome.PostId}";
                var dto = new ForumPostCreatedDto(
                    outcome.PostId,
                    outcome.TopicId,
                    detailPath,
                    outcome.Held);
                return IdempotentApiWrites.Created(request, detailPath, dto, payloadHash);
            },
            cancellationToken);
    }

    internal static async Task<IResult> UpdatePostAsync(
        HttpContext httpContext,
        ClaimsPrincipal user,
        [AsParameters] ForumPostRouteIds route,
        ForumPostUpdateRequestDto request,
        ForumPostEditService editService,
        CancellationToken cancellationToken)
    {
        var id = route.Id;
        var postId = route.PostId;
        var memberId = ForumMember.GetMemberId(user);
        if (memberId is null)
        {
            return Results.Problem(
                statusCode: StatusCodes.Status401Unauthorized,
                title: "Unauthorized");
        }

        var result = await editService.EditAsync(
            id, postId, new ForumPostEditActor(memberId.Value, false),
            request.Body, request.UpdatedAt, cancellationToken, new(httpContext.Connection.RemoteIpAddress, ForumWriteRoute.Api));

        return result.Status switch
        {
            ForumPostUpdateStatus.Success => Results.Ok(new ForumPostCreatedDto(
                postId,
                result.TopicId,
                ForumRoutes.GetTopicCanonicalPath(result.TopicId, result.TopicSubject) + $"#post-{postId}")),
            ForumPostUpdateStatus.ValidationFailed => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Bad Request",
                detail: "Body is required."),
            ForumPostUpdateStatus.LinksNotAllowed => Results.Problem(
                statusCode: StatusCodes.Status422UnprocessableEntity,
                title: "Unprocessable Entity",
                detail: ForumPostWriteService.NewMemberEditAddsLinkMessage),
            ForumPostUpdateStatus.NotFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not Found",
                detail: $"No public forum post with id '{postId}'."),
            ForumPostUpdateStatus.ConcurrencyConflict => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Conflict",
                detail: OptimisticConcurrencyException.UserMessage),
            ForumPostUpdateStatus.EditWindowExpired => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "This post can no longer be edited."),
            ForumPostUpdateStatus.EditingDisabled => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "Post editing is currently disabled."),
            _ => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: "You do not have permission to edit this post."),
        };
    }

    private static IResult MapWriteFailure(ForumWriteOutcome outcome, int? categoryId, int? topicId)
    {
        return outcome.Status switch
        {
            ForumWriteStatus.CategoryNotFound => Results.Problem(
                statusCode: StatusCodes.Status404NotFound,
                title: "Not Found",
                detail: $"No public forum board with id '{categoryId}'."),
            ForumWriteStatus.TopicNotFound => TopicNotFound(topicId ?? 0),
            ForumWriteStatus.TopicLocked => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: ForumPostWriteService.TopicLockedMessage),
            ForumWriteStatus.MemberSuspended => Results.Problem(
                statusCode: StatusCodes.Status403Forbidden,
                title: "Forbidden",
                detail: ForumPostWriteService.SuspendedMessage),
            ForumWriteStatus.RateLimited => new RateLimitedProblemResult(outcome.RetryAfterSeconds),
            ForumWriteStatus.Duplicate => Results.Problem(
                statusCode: StatusCodes.Status409Conflict,
                title: "Conflict",
                detail: ForumPostWriteService.DuplicateMessage),
            ForumWriteStatus.ValidationFailed or ForumWriteStatus.AttachmentFailed => Results.Problem(
                statusCode: StatusCodes.Status400BadRequest,
                title: "Bad Request",
                detail: string.Join(' ', outcome.FieldErrors.Select(error => error.Message))),
            _ => Results.Problem(
                statusCode: StatusCodes.Status500InternalServerError,
                title: "Server Error",
                detail: "Unable to save this post."),
        };
    }

    private static async Task<(string? Title, string? Body, IReadOnlyList<IFormFile> Files)> ReadWriteRequestAsync(
        HttpRequest request,
        CancellationToken cancellationToken)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(cancellationToken);
            var title = FirstNonEmpty(
                form["title"].ToString(),
                form["Title"].ToString(),
                form["subject"].ToString(),
                form["Subject"].ToString());
            var body = FirstNonEmpty(form["body"].ToString(), form["Body"].ToString());
            var files = form.Files.Where(file => file is { Length: > 0 }).ToList();
            return (title, body, files);
        }

        try
        {
            var json = await request.ReadFromJsonAsync<ForumWriteRequestDto>(cancellationToken);
            return (json?.ResolvedTitle, json?.Body, []);
        }
        catch (JsonException)
        {
            return (null, null, []);
        }
    }

    private static string? FirstNonEmpty(params string?[] values)
    {
        foreach (var value in values)
        {
            if (!string.IsNullOrWhiteSpace(value))
            {
                return value;
            }
        }

        return null;
    }

    internal static IResult TopicNotFound(int id) =>
        Results.Problem(
            statusCode: StatusCodes.Status404NotFound,
            title: "Not Found",
            detail: $"No public forum topic with id '{id}'.");

    private sealed class RateLimitedProblemResult(int retryAfterSeconds) : IResult
    {
        public async Task ExecuteAsync(HttpContext httpContext)
        {
            httpContext.Response.Headers.RetryAfter = Math.Max(1, retryAfterSeconds)
                .ToString(CultureInfo.InvariantCulture);
            await Results.Problem(
                    statusCode: StatusCodes.Status429TooManyRequests,
                    title: "Too Many Requests",
                    detail: ForumPostWriteService.RateLimitedMessage)
                .ExecuteAsync(httpContext);
        }
    }
}

public sealed record ForumPostRouteIds(
    [property: FromRoute(Name = "id")] int Id,
    [property: FromRoute(Name = "postId")] int PostId);
