using System.Diagnostics.CodeAnalysis;
using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Options;
using QueenZone.Data;
using QueenZone.NewsAgent;
using QueenZone.Storage;
using QueenZone.Web.Health;
using QueenZone.Web.Search;
using QueenZone.Web.Sitemap;

namespace QueenZone.Web;

public static class QueenZoneWebServiceCollectionExtensions
{
    public static IServiceCollection AddQueenZoneWebOptions(
        this IServiceCollection services,
        IConfiguration configuration)
        => services.AddConfiguredWebOptions(configuration);

    public static IServiceCollection AddQueenZoneRateLimiting(
        this IServiceCollection services,
        IConfiguration configuration)
        => services.AddConfiguredWebRateLimiting(configuration);

    public static IServiceCollection AddQueenZoneCaching(this IServiceCollection services)
    {
        services.AddMemoryCache();
        services.AddOutputCache(options =>
        {
            options.AddPolicy(PublicOutputCachePolicies.PublicSitemaps, policy => policy
                .With(context => PublicOutputCachePolicies.IsPublicReadOnlyRequest(context.HttpContext))
                .Expire(PublicOutputCachePolicies.SitemapDuration)
                .SetVaryByRouteValue("*")
                .Tag(PublicOutputCachePolicies.PublicSitemapTag));

            foreach (var (name, duration) in new[]
            {
                (PublicOutputCachePolicies.PublicHtml, PublicOutputCachePolicies.HtmlDuration),
                (PublicOutputCachePolicies.PublicArchiveAuthors, PublicOutputCachePolicies.ArchiveAuthorsDuration),
            })
            {
                options.AddPolicy(name, policy => policy
                    .With(context => PublicOutputCachePolicies.IsCacheablePublicHtmlRequest(context.HttpContext))
                    .Expire(duration)
                    .SetVaryByRouteValue("*")
                    .SetVaryByQuery(PublicOutputCachePolicies.PublicHtmlQueryKeys)
                    .Tag(PublicOutputCachePolicies.PublicHtmlTag));
            }
        });
        services.AddOptions<OutputCacheOptions>()
            .Configure<IOptions<PublicOutputCacheOptions>>((options, configured) =>
            {
                options.SizeLimit = configured.Value.SizeLimit;
                options.MaximumBodySize = configured.Value.MaximumBodySize;
            });
        services.AddScoped<PublicQueryCacheStore>();
        services.AddScoped<PublicEditorialQueryCache>();
        services.AddScoped<PublicForumQueryCache>();
        services.AddScoped<PublicCatalogQueryCache>();
        services.AddScoped<PublicMediaQueryCache>();
        services.AddScoped<PublicQueryCacheService>();
        return services;
    }

    public static IServiceCollection AddQueenZoneSitemaps(this IServiceCollection services)
    {
        services.AddSingleton(TimeProvider.System);
        // Scoped: sitemap builders depend on EF-backed content repositories (scoped DbContext).
        services.AddScoped<ArticleSitemapEntriesBuilder>();
        services.AddScoped<CoreSitemapBuilder>();
        services.AddScoped<CoreSitemapService>();
        services.AddScoped<ICoreSitemapService>(provider => provider.GetRequiredService<CoreSitemapService>());
        services.AddScoped<ForumSitemapBuilder>();
        services.AddScoped<SitemapIndexBuilder>();
        return services;
    }

    public static IServiceCollection AddQueenZoneWebAppServices(this IServiceCollection services)
        => services.AddWebFeatureServices();

    public static IServiceCollection AddQueenZoneData(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        // WebApplicationFactory tests must never inherit a developer or CI shell's
        // production connection string. Opt-in live probes construct their SQL-backed
        // repositories directly and do not use the Testing web host composition. E2E falls
        // through to the real legacy data branch below, but only after E2EConnectionGuard
        // confirms the connection string targets the disposable SQL Express mirror.
        services.AddScoped<CatalogSearchReindexer>();
        services.AddScoped<SearchReindexBuilder>();
        services.AddScoped<Search.ForumSearchIndexSynchronizer>();
        // In-process single-flight job for /admin/search (single-instance hosting).
        services.AddSingleton<Search.SearchReindexJobService>();

        if (QueenZoneEnvironments.UsesInMemoryData(environment))
        {
            services.AddQueenZoneInMemoryData();
            services.AddHostedService<Search.SearchIndexSeedHostedService>();
            services.AddHostedService<SampleGalleryImageSeedHostedService>();
            services.AddHostedService<SampleLegacyForumAttachmentSeedHostedService>();
            return services;
        }

        var legacyConnectionString = configuration.GetConnectionString("QueenZoneLegacy");
        if (environment.IsEnvironment(QueenZoneEnvironments.E2E))
        {
            E2EConnectionGuard.EnsureSafe(legacyConnectionString);
        }

        if (!string.IsNullOrWhiteSpace(legacyConnectionString))
        {
            var forumDataOptions = configuration
                .GetSection(ForumDataOptions.SectionName)
                .Get<ForumDataOptions>() ?? new ForumDataOptions();

            services.AddQueenZoneLegacyData(legacyConnectionString, forumDataOptions);
            services.AddOptions<SlowQueryLoggingOptions>()
                .Bind(configuration.GetSection(SlowQueryLoggingOptions.SectionName));
            if (environment.IsEnvironment(QueenZoneEnvironments.E2E))
            {
                // Sync/skip_sync copies production Azure SQL, which may not yet have
                // modern tables such as QuizSprintRuns. Apply pending EF migrations to
                // the disposable Express mirror before the RealData host serves GET /.
                services.AddHostedService<E2EMirrorMigrationHostedService>();
            }
        }
        else
        {
            SampleDataFallbackGuard.EnsureAllowed(environment, configuration);
            services.AddQueenZoneInMemoryData();
            services.AddHostedService<Search.SearchIndexSeedHostedService>();
            services.AddHostedService<SampleGalleryImageSeedHostedService>();
        }

        return services;
    }

    public static IServiceCollection AddQueenZoneWebComposition(
        this IServiceCollection services,
        IConfiguration configuration,
        IHostEnvironment environment)
    {
        services.AddQueenZoneWebOptions(configuration);
        services.AddQueenZoneCaching();
        services.AddQueenZoneRateLimiting(configuration);
        services.AddQueenZoneSitemaps();
        services.AddQueenZoneWebAppServices();
        services.AddQueenZoneMaintenanceHostedServices(configuration);

        if (ResponseCompressionBootstrap.IsEnabled(environment))
        {
            ResponseCompressionBootstrap.ConfigureServices(services);
        }

        services.AddQueenZoneData(configuration, environment);
        services.AddSiteSearchResultCache();
        if (QueenZoneEnvironments.UsesInMemoryBlobStorage(environment))
        {
            services.AddQueenZoneFunctionalInMemoryStorage(configuration);
        }
        else
        {
            services.AddQueenZoneStorage(configuration);
        }

        services.AddQueenZoneHealthChecks();
        // Admin draft regenerate only — discovery fetchers/worker stay on NewsAgent.Worker (#336).
        services.AddQueenZoneNewsAgentWeb(configuration);
        services.AddQueenZoneAuth(configuration, environment);
        services.AddQueenZoneAuthorization(configuration, environment);
        services.AddQueenZoneJsonApi();
        services.AddMobileApiContractHost(environment);

        return services;
    }

    /// <summary>
    /// Wraps the already-registered <see cref="ISiteSearchService"/> with a size-bounded
    /// in-process result cache. Dedicated <see cref="SiteSearchResultCache"/> so search
    /// entries do not share the app-wide memory cache.
    /// </summary>
    public static IServiceCollection AddSiteSearchResultCache(this IServiceCollection services)
    {
        services.AddHttpContextAccessor();
        services.TryAddSingleton<SearchIndexRevision>();
        services.TryAddSingleton<SiteSearchResultCache>();

        var existing = services.LastOrDefault(descriptor => descriptor.ServiceType == typeof(ISiteSearchService));
        if (existing is null)
        {
            throw new InvalidOperationException("ISiteSearchService must be registered before the search result cache.");
        }

        services.Remove(existing);
        RegisterUnwrappedInner(services, existing);
        services.Add(new ServiceDescriptor(
            typeof(ISiteSearchService),
            provider => new CachingSiteSearchService(
                CreateSiteSearchInner(provider, existing),
                provider.GetRequiredService<SiteSearchResultCache>(),
                provider.GetRequiredService<IHttpContextAccessor>(),
                provider.GetRequiredService<IServiceScopeFactory>(),
                scopedProvider => CreateSiteSearchInner(scopedProvider, existing),
                provider.GetService<TimeProvider>()),
            existing.Lifetime));

        return services;
    }

    /// <summary>
    /// Keep the concrete/undecorated inner resolvable from a dedicated scope without
    /// going through <see cref="ISiteSearchService"/> — that slot is the caching
    /// decorator and would recurse.
    /// </summary>
    private static void RegisterUnwrappedInner(IServiceCollection services, ServiceDescriptor existing)
    {
        var innerType = existing.ImplementationType;
        if (!IsUnwrappedInnerRegistrable(innerType))
        {
            return;
        }

        services.TryAdd(new ServiceDescriptor(innerType, innerType, existing.Lifetime));
    }

    private static bool IsUnwrappedInnerRegistrable([NotNullWhen(true)] Type? innerType)
    {
        if (innerType is null || innerType.IsInterface)
        {
            return false;
        }

        return innerType != typeof(ISiteSearchService)
            && innerType != typeof(CachingSiteSearchService);
    }

    private static ISiteSearchService CreateSiteSearchInner(IServiceProvider provider, ServiceDescriptor existing)
    {
        ISiteSearchService inner;
        if (existing.ImplementationInstance is ISiteSearchService instance)
        {
            inner = instance;
        }
        else if (existing.ImplementationFactory is not null)
        {
            inner = (ISiteSearchService)existing.ImplementationFactory(provider);
        }
        else
        {
            var innerType = existing.ImplementationType
                ?? throw new InvalidOperationException("ISiteSearchService registration has no implementation.");
            inner = (ISiteSearchService)provider.GetRequiredService(innerType);
        }

        if (inner is CachingSiteSearchService)
        {
            throw new InvalidOperationException(
                "Shared search fetch must resolve the unwrapped inner service, not ISiteSearchService.");
        }

        return inner;
    }

    /// <summary>
    /// Opt-in Testing-only contract-host bootstrap (#869). Never registered for E2E or
    /// production-like environments, and never unless
    /// the contract-host opt-in flag is set.
    /// </summary>
    public static IServiceCollection AddMobileApiContractHost(
        this IServiceCollection services,
        IHostEnvironment environment)
    {
        if (QueenZoneEnvironments.UsesInMemoryData(environment))
        {
            LocalHostSupport.Require().AddContractHost(services, environment);
        }

        return services;
    }
}
