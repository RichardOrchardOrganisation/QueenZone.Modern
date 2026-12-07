using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace QueenZone.Web;

internal static class ForumWriteFormResults
{
    public static IActionResult RateLimited(PageModel page, ForumWriteOutcome outcome)
    {
        page.Response.Headers.RetryAfter = Math.Max(1, outcome.RetryAfterSeconds)
            .ToString(CultureInfo.InvariantCulture);
        page.ModelState.AddModelError(string.Empty, ForumPostWriteService.RateLimitedMessage);
        page.Response.StatusCode = StatusCodes.Status429TooManyRequests;
        return page.Page();
    }

    public static IActionResult Duplicate(PageModel page)
    {
        page.ModelState.AddModelError(string.Empty, ForumPostWriteService.DuplicateMessage);
        page.Response.StatusCode = StatusCodes.Status409Conflict;
        return page.Page();
    }
}
