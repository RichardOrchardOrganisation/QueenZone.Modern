using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web;

internal static class QueenZoneWebOptionsExtensions
{
    internal static IServiceCollection AddConfiguredWebOptions(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.AddOptions<CrosswordRankingOptions>()
            .Bind(configuration.GetSection("Crosswords:Ranking"))
            .Validate(options => options.MinimumSecondsPer25Cells > 0, "Crossword ranking minimum time must be positive.")
            .ValidateOnStart();

        services.AddSiteOptions(configuration);
        services.AddOptions<MemberAuthenticationOptions>()
            .Bind(configuration.GetSection(MemberAuthenticationOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MemberAuthenticationOptions>, MemberAuthenticationOptionsValidator>();

        services.AddForumOptions(configuration);
        services.AddPublicQueryOptions(configuration);
        services.AddUploadOptions(configuration);
        services.AddSubmissionOptions(configuration);
        services.AddMessagingOptions(configuration);
        services.AddMobileSignInOptions(configuration);
        services.AddOptions<GalleryOrphanSweepOptions>()
            .Bind(configuration.GetSection(GalleryOrphanSweepOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<GalleryOrphanSweepOptions>, GalleryOrphanSweepOptionsValidator>();

        services.AddOptions<PushNotificationOptions>()
            .Configure<IHostEnvironment>((options, environment) =>
            {
                options.Apns.Environment =
                    environment.IsDevelopment() ? "sandbox" : "production";
            })
            .Bind(configuration.GetSection(PushNotificationOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<
            IValidateOptions<PushNotificationOptions>,
            PushNotificationOptionsValidator>();

        return services;
    }

    private static void AddSiteOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<AdminOptions>()
            .Bind(configuration.GetSection(AdminOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AdminOptions>, AdminOptionsValidator>();

        services.AddOptions<SiteOptions>()
            .Bind(configuration.GetSection(SiteOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SiteOptions>, SiteOptionsValidator>();

        services.AddOptions<QueenZoneHostFilteringOptions>()
            .Bind(configuration.GetSection(QueenZoneHostFilteringOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<QueenZoneHostFilteringOptions>, QueenZoneHostFilteringOptionsValidator>();

        services.AddOptions<AnalyticsOptions>()
            .Bind(configuration.GetSection(AnalyticsOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<AnalyticsOptions>, AnalyticsOptionsValidator>();

        services.AddOptions<SitemapOptions>()
            .Bind(configuration.GetSection(SitemapOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<SitemapOptions>, SitemapOptionsValidator>();
    }

    private static void AddForumOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ForumDataOptions>()
            .Bind(configuration.GetSection(ForumDataOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ForumDataOptions>, ForumDataOptionsValidator>();

        services.AddOptions<ForumAntiSpamOptions>()
            .Bind(configuration.GetSection(ForumAntiSpamOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ForumAntiSpamOptions>, ForumAntiSpamOptionsValidator>();

        services.AddOptions<ForumOptions>()
            .Bind(configuration.GetSection(ForumOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ForumOptions>, ForumOptionsValidator>();

        services.AddOptions<NewsForumOptions>()
            .Bind(configuration.GetSection(NewsForumOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NewsForumOptions>, NewsForumOptionsValidator>();
    }

    private static void AddPublicQueryOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<PublicQueryCacheOptions>()
            .Bind(configuration.GetSection(PublicQueryCacheOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PublicQueryCacheOptions>, PublicQueryCacheOptionsValidator>();

        services.AddOptions<PublicOutputCacheOptions>()
            .Bind(configuration.GetSection(PublicOutputCacheOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PublicOutputCacheOptions>, PublicOutputCacheOptionsValidator>();

        services.AddOptions<StartupWarmupOptions>()
            .Bind(configuration.GetSection(StartupWarmupOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<StartupWarmupOptions>, StartupWarmupOptionsValidator>();
    }

    private static void AddUploadOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<ForumAttachmentOptions>()
            .Bind(configuration.GetSection(ForumAttachmentOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<ForumAttachmentOptions>, ForumAttachmentOptionsValidator>();

        services.AddOptions<UploadQuotaOptions>()
            .Bind(configuration.GetSection(UploadQuotaOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<UploadQuotaOptions>, UploadQuotaOptionsValidator>();

        services.AddOptions<BlobUploadOptions>()
            .Bind(configuration.GetSection(BlobUploadOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<BlobUploadOptions>, BlobUploadOptionsValidator>();
    }

    private static void AddSubmissionOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<NewsSuggestionOptions>()
            .Bind(configuration.GetSection(NewsSuggestionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<NewsSuggestionOptions>, NewsSuggestionOptionsValidator>();

        services.AddOptions<FanPerformanceSubmissionOptions>()
            .Bind(configuration.GetSection(FanPerformanceSubmissionOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<FanPerformanceSubmissionOptions>, FanPerformanceSubmissionOptionsValidator>();
    }

    private static void AddMessagingOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<HelpRequestOptions>()
            .Bind(configuration.GetSection(HelpRequestOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<HelpRequestOptions>, HelpRequestOptionsValidator>();

        services.AddOptions<SmtpEmailOptions>()
            .Bind(configuration.GetSection(SmtpEmailOptions.SectionName));

        services.AddOptions<PrivateMessageRateLimitOptions>()
            .Bind(configuration.GetSection(PrivateMessageRateLimitOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PrivateMessageRateLimitOptions>, PrivateMessageRateLimitOptionsValidator>();
    }

    private static void AddMobileSignInOptions(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MobileAuthOptions>()
            .Bind(configuration.GetSection(MobileAuthOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<MobileAuthOptions>, MobileAuthOptionsValidator>();

        services.AddOptions<PasswordSignInLockoutOptions>()
            .Bind(configuration.GetSection(PasswordSignInLockoutOptions.SectionName))
            .ValidateOnStart();
        services.AddSingleton<IValidateOptions<PasswordSignInLockoutOptions>, PasswordSignInLockoutOptionsValidator>();
    }
}
