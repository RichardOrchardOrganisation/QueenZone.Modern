using Microsoft.AspNetCore.Mvc;
using QueenZone.Web.Pages.Admin.PrivateMessages;

namespace QueenZone.Web.Pages.Admin.Forum.Moderation;

public sealed class ReinstateModel(ForumModerationService moderation) : AdminPrivateMessageReportsPageModel
{
    public IActionResult OnGet() => NotFound();

    public async Task<IActionResult> OnPostAsync(Guid id, CancellationToken cancellationToken)
    {
        var result = await moderation.ReinstateAutoSuspendAsync(id, cancellationToken);
        if (!result.Found)
        {
            return NotFound();
        }

        TempData["ForumModerationMessage"] = result.Message;
        return Redirect("/admin/forum/moderation");
    }
}
