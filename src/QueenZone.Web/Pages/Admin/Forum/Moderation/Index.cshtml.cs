using Microsoft.AspNetCore.Mvc;
using QueenZone.Data;
using QueenZone.Data.Entities;
using QueenZone.Web.Pages.Admin.PrivateMessages;

namespace QueenZone.Web.Pages.Admin.Forum.Moderation;

public sealed class IndexModel(
    IForumHoldRepository holds,
    IMemberAccountRepository members) : AdminPrivateMessageReportsPageModel
{
    public IReadOnlyList<ForumModerationQueueRow> Items { get; private set; } = [];
    public int TotalCount { get; private set; }
    public int PageNumber { get; private set; } = 1;
    public int TotalPages { get; private set; } = 1;
    public string? StatusMessage { get; private set; }
    public IReadOnlyList<BreadcrumbItem> Breadcrumbs { get; private set; } = [];
    public bool HasItems => Items.Count > 0;
    public bool HasStatusMessage => !string.IsNullOrWhiteSpace(StatusMessage);
    public bool ShowPagination => TotalPages > 1;
    public bool HasPreviousPage => PageNumber > 1;
    public bool HasNextPage => PageNumber < TotalPages;
    public string HeldCountLabel =>
        $"{TotalCount} held {(TotalCount == 1 ? "item" : "items")}.";

    public async Task<IActionResult> OnGetAsync(int pageNumber = 1, CancellationToken cancellationToken = default)
    {
        PageNumber = Math.Max(1, pageNumber);
        TotalCount = await holds.CountHeldAsync(cancellationToken);
        TotalPages = Math.Max(1, (int)Math.Ceiling(TotalCount / (double)ForumModerationService.PageSize));
        if (PageNumber > TotalPages)
        {
            PageNumber = TotalPages;
        }

        var held = await holds.ListHeldAsync(
            (PageNumber - 1) * ForumModerationService.PageSize,
            ForumModerationService.PageSize,
            cancellationToken);
        var authorIds = held.Select(item => item.AuthorMemberId)
            .OfType<Guid>()
            .Distinct()
            .ToList();
        var authors = new Dictionary<Guid, MemberAccount>();
        foreach (var authorId in authorIds)
        {
            var author = await members.FindByIdAsync(authorId, cancellationToken);
            if (author is not null)
            {
                authors[authorId] = author;
            }
        }

        Items = held.Select(item => ToRow(item, authors)).ToList();
        StatusMessage = TempData["ForumModerationMessage"] as string;
        ViewData["Title"] = "Forum moderation";
        Breadcrumbs = AdminBreadcrumbs.Section("Forum moderation", "/admin/forum/moderation");
        return Page();
    }

    private static ForumModerationQueueRow ToRow(
        ForumHeldPost item, IReadOnlyDictionary<Guid, MemberAccount> authors)
    {
        MemberAccount? author = null;
        if (item.AuthorMemberId is Guid id)
        {
            authors.TryGetValue(id, out author);
        }

        return new ForumModerationQueueRow(
            item,
            author,
            author?.IsSuspended == true,
            author?.ForumTrustedAt is not null);
    }
}

public sealed record ForumModerationQueueRow(
    ForumHeldPost Post,
    MemberAccount? Author,
    bool AuthorIsSuspended,
    bool AuthorIsTrusted)
{
    public bool ShowApprove => !AuthorIsSuspended;

    public bool ShowApproveAndTrust => ShowApprove && Post.AuthorMemberId is not null;

    public bool ShowRejectAndSuspend => !AuthorIsSuspended && Post.AuthorMemberId is not null;

    public string? AuthorMemberHref =>
        Post.AuthorMemberId is Guid id ? $"/admin/members/{id}" : null;

    public string? AuthorFlag => AuthorIsSuspended ? "Suspended" : AuthorIsTrusted ? "Trusted" : null;
}
