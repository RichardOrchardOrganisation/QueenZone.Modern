using Microsoft.AspNetCore.StaticFiles;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using QueenZone.Web.Health;

namespace QueenZone.Web;

public static class QueenZoneRequestPipeline
{
    /// <summary>Must be the first registered middleware, before forwarded headers or any other request work.</summary>
    public static void UseProbeShortCircuit(this WebApplication app)
    {
        // Registered before literally everything else. Mapped endpoints only execute at the
        // position of the implicit UseEndpoints() — always the very end of the pipeline,
        // regardless of where Map* is called in source — so wrapping MapQueenZoneHealthEndpoints
        // in a UseWhen branch further down (as done for the authenticated pipeline) cannot make
        // probe paths skip earlier middleware like UseForwardedHeaders or UseStaticFiles. Only a
        // short-circuiting middleware here can. #666's second cold-start hang happened even after
        // probe paths were excluded from the authenticated pipeline, on requests that reached
        // "Now listening" and ran a background query fine, then went silent for the platform's
        // full startup-probe timeout — consistent with something earlier in the pipeline (a
        // leading static-file existence check against the then-read-only, zip-mounted wwwroot
        // under WEBSITE_RUN_FROM_PACKAGE, since removed, was the leading suspect) blocking
        // before the health endpoint's own handler ever ran. Keeping the short-circuit here
        // regardless: it is still the cheapest, most robust way to guarantee probe paths never
        // wait on anything later in the pipeline.
        app.Use(async (context, next) =>
        {
            if (await QueenZoneHealthEndpoints.TryHandleProbeAsync(context))
            {
                return;
            }

            await next();
        });
    }

    /// <summary>Forwarded headers precede host filtering, telemetry, redirects, and optional compression.</summary>
    public static void UseProxyAndHostEdge(this WebApplication app)
    {
        // Azure App Service (and Cloudflare) terminates TLS and forwards plain HTTP. Without forwarded
        // headers, OAuth redirect_uri values use the internal scheme and IP partitions see the proxy.
        // Only the platform front end and Cloudflare's published ranges (config/cloudflare-ip-ranges.json,
        // shared with the App Service ingress rules) may set the client IP and scheme. X-Forwarded-Host
        // is not honored. See docs/architecture/azure-hosting-plan.md (forwarded-headers trust), #1654.
        app.UseForwardedHeaders(QueenZoneForwardedHeaders.CreateOptions());
        // ASP.NET Core's automatic AllowedHosts filter runs outside this visible pipeline,
        // before the probe short-circuit above. App Service startup pings use an internal
        // link-local Host header, so that automatic filter returned 400 before /health could
        // answer and WEBSITE_WARMUP_STATUSES=200 crash-looped the container (#684). The
        // framework filter is deliberately disabled with AllowedHosts="*"; normal traffic is
        // validated here, after probe paths have returned and forwarded Host is restored.
        app.UseQueenZoneHostFiltering();
        // Azure Monitor uses client.address for request geolocation, then masks the raw IP by
        // default. The origin restriction makes Cloudflare's connecting-IP header trustworthy.
        app.UseClientAddressTelemetry();
        app.UseCanonicalHostRedirect();
        app.UseForumPathCaseRedirect();

        if (ResponseCompressionBootstrap.IsEnabled(app.Environment))
        {
            app.UseResponseCompression();
        }
    }

    /// <summary>HTML and API exception handlers precede static files and the authenticated branch.</summary>
    public static void UseErrorHandling(this WebApplication app)
    {
        // HTML exception re-execute must stay on the main pipeline. Nesting
        // UseExceptionHandler("/error") inside UseWhen breaks re-execution, and
        // UseStatusCodePagesWithReExecute then turns the failed /error path into
        // 404 (same class of bug as ApiV1ErrorHandling.UseApiV1StatusCodePages).
        // Register this before the API handler so /api/v1 still gets JSON Problem
        // Details from the inner UseWhen exception handler.
        if (!app.Environment.IsDevelopment())
        {
            app.UseExceptionHandler("/error");
        }

        app.UseMiddleware<MemberDetailFailureMiddleware>();
        app.UseApiV1ExceptionHandler();
    }

    /// <summary>Optional well-known files precede transport security; general static files precede authentication.</summary>
    public static void UseStaticAndTransportSecurity(this WebApplication app)
    {
        // PhysicalFileProvider excludes dot-prefixed files/folders by default, so the generic
        // UseStaticFiles() below would 404 on /.well-known/* (used for Microsoft's domain
        // association file, and any future well-known files like ACME challenges). Map it
        // explicitly with exclusion filtering turned off before the catch-all static handler.
        // WebRootPath can be null if no physical wwwroot folder is found relative to whatever
        // the process's working directory happens to be at startup (e.g. a misconfigured launch
        // script) â€” guard rather than crash the whole app over an optional route.
        var wellKnownPath = string.IsNullOrEmpty(app.Environment.WebRootPath)
            ? null
            : Path.Combine(app.Environment.WebRootPath, ".well-known");
        if (wellKnownPath is not null && Directory.Exists(wellKnownPath))
        {
            app.UseStaticFiles(new StaticFileOptions
            {
                FileProvider = new PhysicalFileProvider(wellKnownPath, ExclusionFilters.None),
                RequestPath = "/.well-known",
            });
        }

        if (!app.Environment.IsDevelopment() && !QueenZoneEnvironments.IsAutomatedTestHost(app.Environment))
        {
            app.UseHsts();
        }

        app.UseWhen(
            context => !QueenZoneHealthEndpoints.IsProbePath(context.Request.Path),
            branch => branch.UseHttpsRedirection());

        app.Use(async (context, next) =>
        {
            SecurityHeaders.Apply(context);
            await next();
        });

        app.UseStatusCodePagesWithReExecute("/error/{0}");
        app.UseApiV1StatusCodePages();
        var staticFileContentTypeProvider = new FileExtensionContentTypeProvider();
        staticFileContentTypeProvider.Mappings[".webmanifest"] = "application/manifest+json";
        app.UseStaticFiles(new StaticFileOptions
        {
            ContentTypeProvider = staticFileContentTypeProvider,
            OnPrepareResponse = ctx => StaticFileCacheControl.Apply(ctx.Context, app.Environment),
        });
    }

    /// <summary>Non-probes run authentication, member fallback, log scope, authorization, cache-control, rate limiting, output caching, then antiforgery.</summary>
    public static void UseAuthenticatedPipeline(this WebApplication app)
    {
        // Probe paths (/health, /health/ready, /warmup) skip authentication, authorization,
        // rate limiting, output caching, and antiforgery entirely. These are Azure's own
        // container startup gate and the deploy workflow's warmup poll — they must stay
        // genuinely cheap. Routing every request through the default OpenID Connect scheme's
        // AuthenticateAsync here, even for a liveness probe, risked a cold-container hang if
        // that handler touched Entra metadata retrieval on first use; a probe stuck behind it
        // blocked the platform's startup gate for its full timeout regardless of which probe
        // path was configured (#666).
        app.UseWhen(
            context => !QueenZoneHealthEndpoints.IsProbePath(context.Request.Path),
            branch =>
            {
                // Diagnostic marker: proves at runtime which requests actually entered the
                // full authenticated pipeline vs the probe fast-path (also exercised directly
                // by HealthEndpointsTests to guard against #666 regressing).
                branch.Use(async (context, next) =>
                {
                    context.Response.Headers["X-QueenZone-Pipeline"] = "full";
                    await next();
                });
                branch.UseAuthentication();
                branch.UseMemberCookieFallback();
                // After member-cookie fallback so User is populated; before authorization and
                // rate limiting so those warnings inherit TraceId / MemberId. Probe paths never
                // enter this UseWhen branch (#666); the middleware also no-ops IsProbePath.
                branch.UseRequestLogScope();
                branch.UseAuthorization();
                // Short browser/CDN Cache-Control for anonymous public HTML (after auth so User is known).
                // OnStarting runs when the response starts so Content-Type and status are available.
                branch.Use(async (context, next) =>
                {
                    context.Response.OnStarting(static state =>
                    {
                        PublicHtmlCacheControl.TryApply((HttpContext)state!);
                        return Task.CompletedTask;
                    }, context);
                    await next();
                });
                branch.UseRateLimiter();
                branch.Use(PublicOutputCachePolicies.ShareForumHeadCacheAsync);
                branch.UseOutputCache();
                branch.UseAntiforgery();
            });
    }
}
