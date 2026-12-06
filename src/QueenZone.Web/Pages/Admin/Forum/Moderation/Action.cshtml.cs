using Microsoft.AspNetCore.Mvc;
using QueenZone.Data;
using QueenZone.Web.Pages.Admin.PrivateMessages;

namespace QueenZone.Web.Pages.Admin.Forum.Moderation;

public sealed class ActionModel(ForumModerationService moderation) : AdminPrivateMessageReportsPageModel
{
    [BindProperty]
    public DateTimeOffset? ExpectedUpdatedAt { get; set; }

    public IActionResult OnGet() => NotFound();

    public Task<IActionResult> OnPostApproveAsync(int postId, CancellationToken cancellationToken) =>
        DecideAsync(postId, ForumModerationAction.Approve, cancellationToken);

    public Task<IActionResult> OnPostRejectAsync(int postId, CancellationToken cancellationToken) =>
        DecideAsync(postId, ForumModerationAction.Reject, cancellationToken);

    public Task<IActionResult> OnPostApproveAndTrustAsync(int postId, CancellationToken cancellationToken) =>
        DecideAsync(postId, ForumModerationAction.ApproveAndTrust, cancellationToken);

    public Task<IActionResult> OnPostRejectAndSuspendAsync(int postId, CancellationToken cancellationToken) =>
        DecideAsync(postId, ForumModerationAction.RejectAndSuspend, cancellationToken);

    private async Task<IActionResult> DecideAsync(
        int postId, ForumModerationAction action, CancellationToken cancellationToken)
    {
        var result = await moderation.ExecuteAsync(
            postId, action, EditorEmail, ExpectedUpdatedAt, cancellationToken);
        if (result.Status == ForumHoldDecisionStatus.NotFound)
        {
            return NotFound();
        }

        TempData["ForumModerationMessage"] = result.Message;
        return Redirect("/admin/forum/moderation");
    }
}
