using System.Net;

namespace QueenZone.Web;

internal static class QueenZoneWebAppServicesExtensions
{
    internal static IServiceCollection AddWebFeatureServices(this IServiceCollection services)
    {
        services.AddQueenZoneApplication();
        services.AddMemberAccountServices();
        services.AddMemberSocialServices();
        services.AddMediaSubmissionServices();
        services.AddScoped<NewsSuggestionService>();
        services.AddHelpRequestServices();
        services.AddScoped<PublicWarmupService>();
        services.AddHostedService<StartupWarmupHostedService>();
        services.AddScoped<UgcHtml>();
        services.AddScoped<FanPerformanceDurationResolver>();
        services.AddScoped<FanPerformanceAudioUploadService>();
        services.AddForumWriteServices();
        services.AddScoped<HomePollVoteService>();
        services.AddScoped<QuizSprintService>();
        services.AddPushServices();
        services.AddEditorialServices();
        services.AddAnalyticsServices();
        services.AddMobileAuthServices();

        // Header name used by the rich-text editor fetch() upload helper.
        services.AddAntiforgery(options =>
        {
            options.HeaderName = EditorImageUploadEndpoints.AntiforgeryHeaderName;
        });
        // Per-field cap. MultipartBodyLengthLimit is a different knob; page-level
        // [RequestFormLimits] is not applied until after UseAntiforgery reads the form.
        services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
        {
            options.ValueLengthLimit = 16 * 1024 * 1024;
        });
        return services;
    }

    private static void AddMemberAccountServices(this IServiceCollection services)
    {
        services.AddScoped<MemberAuthenticationService>();
        services.AddScoped<MemberProfileService>();
        services.AddScoped<LegacyAccountLinkService>();
        services.AddScoped<MemberAvatarService>();
        services.AddScoped<AppleAccountTokenService>();
        services.AddScoped<IAppleTokenRevoker>(provider => provider.GetRequiredService<AppleAccountTokenService>());
        services.AddScoped<MemberDeletionReceiptService>();
        services.AddHttpClient(AppleAccountTokenService.HttpClientName, client =>
            client.Timeout = TimeSpan.FromSeconds(15));
    }

    private static void AddMemberSocialServices(this IServiceCollection services)
    {
        services.AddScoped<PrivateMessageRateLimiter>();
        services.AddScoped<PrivateMessageNotificationSender>();
        services.AddScoped<PrivateMessageService>();
        services.AddScoped<MemberFollowService>();
        services.AddScoped<TopicWatchService>();
    }

    private static void AddMediaSubmissionServices(this IServiceCollection services)
    {
        services.AddScoped<PhotoSubmissionService>();
        services.AddScoped<FanPerformanceSubmissionService>();
        services.AddScoped<FanPerformanceCreditResolver>();
        services.AddScoped<FanPerformanceReportService>();
        services.AddScoped<AdminPhotoService>();
        services.AddScoped<PhotoCorrectionReviewService>();
        services.AddScoped<AdminDiscographyService>();
        services.AddScoped<AdminFanPerformanceWriteService>();
        services.AddScoped<PhotoSubmissionPromotionService>();
        services.AddScoped<FanPerformanceSubmissionPromotionService>();
    }

    private static void AddHelpRequestServices(this IServiceCollection services)
    {
        services.AddSingleton<HelpRequestFormStamp>();
        services.AddSingleton<HelpRequestRateLimiter>();
        services.AddSingleton<ISmtpTransport, GmailSmtpTransport>();
        services.AddSingleton<IEmailSender, SmtpEmailSender>();
        services.AddScoped<HelpRequestNotificationSender>();
        services.AddScoped<HelpRequestService>();
        services.AddScoped<HelpRequestReplyService>();
    }

    private static void AddForumWriteServices(this IServiceCollection services)
    {
        services.AddScoped<ForumPostRateLimiter>();
        services.AddSingleton<ForumPostIpCounter>();
        services.AddSingleton<ForumSignupIpCounter>();
        services.AddSingleton<MemberUploadQuotaService>();
        services.AddScoped<ForumAttachmentValidator>();
        services.AddScoped<ForumAttachmentUploadService>();
        services.AddScoped<ForumPostContentService>();
        services.AddScoped<ForumPostWriteEffects>();
        services.AddScoped<ForumPostModerationService>();
        services.AddScoped<ForumLinkExtractor>();
        services.AddScoped<ForumHoldEvaluator>();
        services.AddScoped<ForumDuplicateDetector>();
        services.AddScoped<ForumAutoSuspendEvaluator>();
        services.AddScoped<ForumPostModerationServices>();
        services.AddScoped<ForumPostWriteService>();
        services.AddScoped<ForumEditHoldServices>();
        services.AddScoped<ForumPostEditService>();
        services.AddScoped<ForumPostReportService>();
        services.AddScoped<ForumModerationEffects>();
        services.AddScoped<ForumModerationService>();
    }

    private static void AddPushServices(this IServiceCollection services)
    {
        services.AddSingleton<IFcmAccessTokenProvider, GoogleFcmAccessTokenProvider>();
        services.AddHttpClient(DirectPushTransport.ApnsClientName, client =>
        {
            client.DefaultRequestVersion = HttpVersion.Version20;
            client.DefaultVersionPolicy = HttpVersionPolicy.RequestVersionOrHigher;
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddHttpClient(DirectPushTransport.FcmClientName, client =>
        {
            client.Timeout = TimeSpan.FromSeconds(30);
        });
        services.AddSingleton<IPushTransport, DirectPushTransport>();
        services.AddScoped<INotificationDispatcher, NotificationDispatcher>();
    }

    private static void AddEditorialServices(this IServiceCollection services)
    {
        services.AddScoped<NewsForumCategoryResolver>();
        services.AddScoped<INewsForumTopicService, NewsForumTopicService>();
        services.AddScoped<NewsDiscussionComposer>();
        services.AddScoped<AdminNewsWriteService>();
        services.AddScoped<AdminMemberSuspendService>();
        services.AddScoped<AdminReviewerAccountService>();
        services.AddScoped<NewsArticleImageService>();
    }

    private static void AddAnalyticsServices(this IServiceCollection services)
    {
        services.AddSingleton<IGoogleAnalyticsDataClient, GoogleAnalyticsDataClient>();
        services.AddScoped<IGoogleAnalyticsTrafficService, GoogleAnalyticsTrafficService>();
        services.AddScoped<AdminDashboardService>();
    }

    private static void AddMobileAuthServices(this IServiceCollection services)
    {
        services.AddSingleton<MobileAuthAuthorizationSessionStore>();
        services.AddSingleton<MobileAuthTokenIssuer>();
        services.AddScoped<MobileAuthGrantAccountAccess>();
        services.AddScoped<MobileAuthGrantProcessingService>();
        services.AddScoped<MobileAuthService>();
    }
}
