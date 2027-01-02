using Microsoft.AspNetCore.Authentication;
using QueenZone.Data;

namespace QueenZone.Web;

public sealed class TestingHostSupport : ILocalHostSupport
{
    public AuthenticationBuilder AddAuthentication(AuthenticationBuilder builder, bool includeMembers)
    {
        builder.AddScheme<AuthenticationSchemeOptions, TestAuthHandler>(LocalHostSupport.AdminScheme, null);
        if (includeMembers)
            builder.AddScheme<AuthenticationSchemeOptions, TestMemberAuthHandler>(LocalHostSupport.MemberScheme, null);
        return builder;
    }

    public void AddContractHost(IServiceCollection services, IHostEnvironment environment)
    {
        if (MobileApiContractHost.IsEnabled(environment)
            && Environment.GetEnvironmentVariable("QUEENZONE_MOBILE_SMOKE_SESSION") == "1")
        {
            services.AddSingleton<MobileSmokeSession>();
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter>(provider =>
                provider.GetRequiredService<MobileSmokeSession>());
        }

        if (MobileApiContractHost.IsEnabled(environment))
        {
            services.AddHostedService<MobileApiContractHostedService>();
            services.AddSingleton<Microsoft.AspNetCore.Hosting.IStartupFilter, MobileRequestTrace>();
        }
    }

    public async Task SeedAsync(IHostEnvironment environment, IConfiguration configuration, IServiceProvider services)
    {
        await CrosswordBrowserFixture.SeedAsync(environment,
            configuration.GetValue<bool>("CrosswordBrowserFixture:Enabled"), services);
        await MemberBrowserFixture.SeedAsync(environment,
            configuration.GetValue<bool>("MemberBrowserFixture:Enabled"), services);
        if (environment.IsEnvironment(QueenZoneEnvironments.Testing) && configuration.GetValue<bool>("MemberBrowserFixture:Enabled"))
            await SeedEditorialReviewAsync(services);
    }

    private static async Task SeedEditorialReviewAsync(IServiceProvider services)
    {
        using var scope = services.CreateScope();
        if (scope.ServiceProvider.GetRequiredService<INewsDiscoveryRepository>() is not InMemoryNewsDiscoveryRepository discovery ||
            scope.ServiceProvider.GetRequiredService<INewsAgentGuidanceRepository>() is not InMemoryNewsAgentGuidanceRepository guidance)
            throw new InvalidOperationException("Editorial browser fixtures require in-memory Testing repositories.");

        // Independent of the candidate consumed by the promotion workflow.
        var source = await discovery.GetSourceByKeyAsync("queen-online-e2e");
        var at = new DateTime(2026, 7, 2, 12, 0, 0, DateTimeKind.Utc);
        const string url = "https://example.org/editorial-review";
        var id = await discovery.CreateCandidateAsync(new NewsCandidateCreateRequest(
            source!.Id, url, "Fixture discovery source", at, "Source excerpt", at));
        await discovery.TryUpdateCandidateStatusAsync(id, new NewsCandidateStatusUpdate(NewsCandidateStatus.NeedsReview));
        await discovery.TryUpdateCandidateStatusAsync(id, new NewsCandidateStatusUpdate(NewsCandidateStatus.Drafted));
        await discovery.AddCandidateEvidenceAsync(id, new NewsCandidateEvidenceDraft(
            url, "Test source", NewsDiscoveryTrustTier.Primary, "Fixture evidence", at, "Evidence excerpt", null, at));
        await discovery.UpsertDraftAsync(id, new NewsAgentDraftUpsert(
            "Review fixture title", "review-fixture", "Sample excerpt", "Sample body", null, null, null, at, null));

        const string editor = "editor@example.com";
        const NewsAgentGuidanceType type = NewsAgentGuidanceType.Triage;
        foreach (var content in new[] { "Earlier guidance", "Current guidance" })
        {
            var revision = await guidance.SaveDraftAsync(type, content, editor, null);
            await guidance.PublishDraftAsync(type, editor, revision.RowVersion);
        }
        await guidance.SaveDraftAsync(type, "Proposed guidance", editor, null);
    }
}
