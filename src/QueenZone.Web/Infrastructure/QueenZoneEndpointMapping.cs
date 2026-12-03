using QueenZone.Web.Health;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web;

public static class QueenZoneEndpointMapping
{
    public static void MapQueenZoneEndpoints(this WebApplication app)
    {
        // Liveness (/health) + readiness (/health/ready) — see QueenZoneHealthEndpoints.
        app.MapQueenZoneHealthEndpoints();

        // Member-gated fan-performance audio downloads use FanPerformanceEndpoints.
        app.MapGet("/account/member-probe", () => Results.Ok(new { authenticated = true }))
            .RequireAuthorization(MemberAuthenticationSchemes.MemberPolicy);

        app.MapFanPerformanceEndpoints();
        app.MapAdminFanPerformanceSubmissionEndpoints();
        app.MapForumAttachmentEndpoints();
        app.MapForumPollEndpoints();
        app.MapEditorImageUploadEndpoints();
        app.MapMemberAvatarEndpoints();
        app.MapUgcProxyEndpoints();
        app.MapSitemapEndpoints();
        app.MapArticleAutosaveEndpoint();
        app.MapArticlesFeedEndpoint();
        app.MapQueenZoneApiV1();
        app.MapAdminApiEndpoints();
        app.MapMobileAuthEndpoints();
        app.MapContentApiEndpoints();
        app.MapCrosswordApiEndpoints();
        app.MapSearchApiEndpoints();
        app.MapForumApiEndpoints();
        app.MapContactApiEndpoints();
        app.MapMeApiEndpoints();
        app.MapFanPerformanceReportApiEndpoints();
        app.MapMessagesApiEndpoints();
        app.MapSubmissionsApiEndpoints();
        app.MapMemberApiEndpoints();
        app.MapDevicesApiEndpoints();
        app.MapNotificationPreferencesApiEndpoints();
        // Anonymous public HTML is output-cached (90s, archive authors 10m); policy no-ops for authenticated users
        // and for the Testing environment so integration suites stay deterministic.
        app.MapRazorPages().CachePublicHtml();
        app.MapFallbackToPage("/NotFound");
    }
}
