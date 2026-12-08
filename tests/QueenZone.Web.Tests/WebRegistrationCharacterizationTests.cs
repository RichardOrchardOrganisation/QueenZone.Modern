using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.Storage;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web.Tests;

public sealed class WebRegistrationCharacterizationTests
{
    [Fact]
    public void Application_services_preserve_registration_order_and_lifetimes()
    {
        var services = new ServiceCollection();
        services.AddQueenZoneWebAppServices();

        // Captured before #2591. Framework/transitive registrations are deliberately excluded.
        (Type ServiceType, ServiceLifetime Lifetime)[] expected =
        [
            (typeof(MemberAuthenticationService), ServiceLifetime.Scoped),
            (typeof(MemberProfileService), ServiceLifetime.Scoped),
            (typeof(LegacyAccountLinkService), ServiceLifetime.Scoped),
            (typeof(MemberAvatarService), ServiceLifetime.Scoped),
            (typeof(AppleAccountTokenService), ServiceLifetime.Scoped),
            (typeof(IAppleTokenRevoker), ServiceLifetime.Scoped),
            (typeof(MemberDeletionReceiptService), ServiceLifetime.Scoped),
            (typeof(PrivateMessageRateLimiter), ServiceLifetime.Scoped),
            (typeof(PrivateMessageNotificationSender), ServiceLifetime.Scoped),
            (typeof(PrivateMessageService), ServiceLifetime.Scoped),
            (typeof(MemberFollowService), ServiceLifetime.Scoped),
            (typeof(TopicWatchService), ServiceLifetime.Scoped),
            (typeof(PhotoSubmissionService), ServiceLifetime.Scoped),
            (typeof(FanPerformanceSubmissionService), ServiceLifetime.Scoped),
            (typeof(FanPerformanceCreditResolver), ServiceLifetime.Scoped),
            (typeof(FanPerformanceReportService), ServiceLifetime.Scoped),
            (typeof(AdminPhotoService), ServiceLifetime.Scoped),
            (typeof(PhotoCorrectionReviewService), ServiceLifetime.Scoped),
            (typeof(AdminDiscographyService), ServiceLifetime.Scoped),
            (typeof(AdminFanPerformanceWriteService), ServiceLifetime.Scoped),
            (typeof(PhotoSubmissionPromotionService), ServiceLifetime.Scoped),
            (typeof(FanPerformanceSubmissionPromotionService), ServiceLifetime.Scoped),
            (typeof(NewsSuggestionService), ServiceLifetime.Scoped),
            (typeof(HelpRequestFormStamp), ServiceLifetime.Singleton),
            (typeof(HelpRequestRateLimiter), ServiceLifetime.Singleton),
            (typeof(ISmtpTransport), ServiceLifetime.Singleton),
            (typeof(IEmailSender), ServiceLifetime.Singleton),
            (typeof(HelpRequestNotificationSender), ServiceLifetime.Scoped),
            (typeof(HelpRequestService), ServiceLifetime.Scoped),
            (typeof(HelpRequestReplyService), ServiceLifetime.Scoped),
            (typeof(PublicWarmupService), ServiceLifetime.Scoped),
            (typeof(UgcHtml), ServiceLifetime.Scoped),
            (typeof(FanPerformanceDurationResolver), ServiceLifetime.Scoped),
            (typeof(FanPerformanceAudioUploadService), ServiceLifetime.Scoped),
            (typeof(ForumPostRateLimiter), ServiceLifetime.Scoped),
            (typeof(ForumSignupIpCounter), ServiceLifetime.Singleton),
            (typeof(MemberUploadQuotaService), ServiceLifetime.Singleton),
            (typeof(ForumAttachmentValidator), ServiceLifetime.Scoped),
            (typeof(ForumAttachmentUploadService), ServiceLifetime.Scoped),
            (typeof(ForumPostContentService), ServiceLifetime.Scoped),
            (typeof(ForumPostWriteEffects), ServiceLifetime.Scoped),
            (typeof(ForumPostModerationService), ServiceLifetime.Scoped),
            (typeof(ForumAutoSuspendEvaluator), ServiceLifetime.Scoped),
            (typeof(ForumPostWriteService), ServiceLifetime.Scoped),
            (typeof(ForumPostEditService), ServiceLifetime.Scoped),
            (typeof(ForumPostReportService), ServiceLifetime.Scoped),
            (typeof(ForumModerationService), ServiceLifetime.Scoped),
            (typeof(HomePollVoteService), ServiceLifetime.Scoped),
            (typeof(QuizSprintService), ServiceLifetime.Scoped),
            (typeof(IFcmAccessTokenProvider), ServiceLifetime.Singleton),
            (typeof(IPushTransport), ServiceLifetime.Singleton),
            (typeof(INotificationDispatcher), ServiceLifetime.Scoped),
            (typeof(NewsForumCategoryResolver), ServiceLifetime.Scoped),
            (typeof(INewsForumTopicService), ServiceLifetime.Scoped),
            (typeof(NewsDiscussionComposer), ServiceLifetime.Scoped),
            (typeof(AdminNewsWriteService), ServiceLifetime.Scoped),
            (typeof(AdminMemberSuspendService), ServiceLifetime.Scoped),
            (typeof(AdminReviewerAccountService), ServiceLifetime.Scoped),
            (typeof(NewsArticleImageService), ServiceLifetime.Scoped),
            (typeof(IGoogleAnalyticsDataClient), ServiceLifetime.Singleton),
            (typeof(IGoogleAnalyticsTrafficService), ServiceLifetime.Scoped),
            (typeof(AdminDashboardService), ServiceLifetime.Scoped),
            (typeof(MobileAuthAuthorizationSessionStore), ServiceLifetime.Singleton),
            (typeof(MobileAuthTokenIssuer), ServiceLifetime.Singleton),
            (typeof(MobileAuthGrantAccountAccess), ServiceLifetime.Scoped),
            (typeof(MobileAuthGrantProcessingService), ServiceLifetime.Scoped),
            (typeof(MobileAuthService), ServiceLifetime.Scoped),
        ];
        var types = expected.Select(item => item.ServiceType).ToHashSet();
        var actual = services.Where(item => types.Contains(item.ServiceType))
            .Select(item => (item.ServiceType, item.Lifetime));
        Assert.Equal(expected, actual);
        Assert.Single(services, item => item.ImplementationType == typeof(StartupWarmupHostedService));
    }

    [Fact]
    public void Web_options_preserve_validator_order_and_singleton_lifetimes()
    {
        var services = new ServiceCollection();
        services.AddQueenZoneWebOptions(new ConfigurationBuilder().Build());
        Type[] expected =
        [
            typeof(IValidateOptions<CrosswordRankingOptions>),
            typeof(IValidateOptions<AdminOptions>),
            typeof(IValidateOptions<SiteOptions>),
            typeof(IValidateOptions<QueenZoneHostFilteringOptions>),
            typeof(IValidateOptions<AnalyticsOptions>),
            typeof(IValidateOptions<SitemapOptions>),
            typeof(IValidateOptions<MemberAuthenticationOptions>),
            typeof(IValidateOptions<ForumDataOptions>),
            typeof(IValidateOptions<ForumAntiSpamOptions>),
            typeof(IValidateOptions<ForumOptions>),
            typeof(IValidateOptions<NewsForumOptions>),
            typeof(IValidateOptions<PublicQueryCacheOptions>),
            typeof(IValidateOptions<PublicOutputCacheOptions>),
            typeof(IValidateOptions<StartupWarmupOptions>),
            typeof(IValidateOptions<ForumAttachmentOptions>),
            typeof(IValidateOptions<UploadQuotaOptions>),
            typeof(IValidateOptions<BlobUploadOptions>),
            typeof(IValidateOptions<NewsSuggestionOptions>),
            typeof(IValidateOptions<FanPerformanceSubmissionOptions>),
            typeof(IValidateOptions<HelpRequestOptions>),
            typeof(IValidateOptions<PrivateMessageRateLimitOptions>),
            typeof(IValidateOptions<MobileAuthOptions>),
            typeof(IValidateOptions<PasswordSignInLockoutOptions>),
            typeof(IValidateOptions<GalleryOrphanSweepOptions>),
            typeof(IValidateOptions<PushNotificationOptions>),
        ];
        var validators = services.Where(item => item.ServiceType.IsGenericType
            && item.ServiceType.GetGenericTypeDefinition() == typeof(IValidateOptions<>)).ToArray();
        Assert.Equal(expected, validators.Select(item => item.ServiceType));
        Assert.All(validators, item => Assert.Equal(ServiceLifetime.Singleton, item.Lifetime));
    }
}
