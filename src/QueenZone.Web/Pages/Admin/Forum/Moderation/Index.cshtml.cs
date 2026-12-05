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

    public async Task<IActionResult> OnGetAsync(int page = 1, CancellationToken cancellationToken = default)
    {
        PageNumber = Math.Max(1, page);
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

        Items = held.Select(item =>
        {
            var author = item.AuthorMemberId is Guid id && authors.TryGetValue(id, out var match) ? match : null;
            return new ForumModerationQueueRow(
                item,
                author,
                author?.IsSuspended == true,
                author?.ForumTrustedAt is not null);
        }).ToList();
        StatusMessage = TempData["ForumModerationMessage"] as string;
        ViewData["Title"] = "Forum moderation";
        Breadcrumbs = AdminBreadcrumbs.Section("Forum moderation", "/admin/forum/moderation");
        return Page();
    }
}

public sealed record ForumModerationQueueRow(
    ForumHeldPost Post,
    MemberAccount? Author,
    bool AuthorIsSuspended,
    bool AuthorIsTrusted);
