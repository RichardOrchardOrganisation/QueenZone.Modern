using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web.Pages.Forum;

public sealed class CategoryModel(
    IForumRepository forumRepository,
    IOptions<CookieTempDataProviderOptions> tempDataCookieOptions)
    : ForumCategoryPageModel(forumRepository, tempDataCookieOptions)
{
    public async Task<IActionResult> OnGetAsync(int id, string slug, CancellationToken cancellationToken) =>
        await LoadCategoryPageAsync(id, slug, 1, cancellationToken);
}
