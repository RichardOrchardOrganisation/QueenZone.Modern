using Microsoft.AspNetCore.Mvc.RazorPages;
using Microsoft.AspNetCore.RateLimiting;

namespace QueenZone.Web;

public static class QueenZoneRazorPagesConventions
{
    // Preserve registration order, including folders interleaved with individual pages.
    private static readonly (string Path, string Policy, bool IsFolder)[] RateLimits =
    [
        ("/Submit", QueenZoneRateLimitPolicies.AuthenticatedWrite, true),
        ("/Account/ExternalLogin", QueenZoneRateLimitPolicies.Auth, false),
        ("/Account/Login", QueenZoneRateLimitPolicies.Auth, false),
        ("/Account/LinkExternalLogin", QueenZoneRateLimitPolicies.Auth, false),
        ("/Account/Logout", QueenZoneRateLimitPolicies.Auth, false),
        ("/Account/Settings", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Search", QueenZoneRateLimitPolicies.Search, false),
        ("/Index", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Account/Delete", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Account/MySubmissions", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/Block", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/EditPost", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/HideAuthor", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/NewThread", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/Report", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/Topic", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Forum/TopicPage", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Members/Profile", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Quizzes/Play", QueenZoneRateLimitPolicies.AuthenticatedWrite, false),
        ("/Messages", QueenZoneRateLimitPolicies.AuthenticatedWrite, true),
        ("/Help/Index", QueenZoneRateLimitPolicies.AnonymousWrite, false),
        ("/Quizzes/Sprint", QueenZoneRateLimitPolicies.AnonymousWrite, false),
    ];

    public static void ConfigureRazorPages(RazorPagesOptions options)
    {
        options.Conventions.AuthorizeFolder("/Admin", AdminAuthenticationSchemes.Policy);
        // Abuse-sensitive public/member surfaces (process-local rate limits; single B1 instance).
        // EnableRateLimitingAttribute is endpoint metadata, not an MVC filter.
        foreach (var (path, policy, isFolder) in RateLimits)
        {
            if (isFolder)
            {
                options.Conventions.AddFolderApplicationModelConvention(
                    path, model => model.EndpointMetadata.Add(new EnableRateLimitingAttribute(policy)));
            }
            else
            {
                options.Conventions.AddPageApplicationModelConvention(
                    path, model => model.EndpointMetadata.Add(new EnableRateLimitingAttribute(policy)));
            }
        }
    }
}
