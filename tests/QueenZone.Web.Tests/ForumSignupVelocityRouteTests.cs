using System.Net;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.DependencyInjection;
using QueenZone.Data;
using QueenZone.Web;

namespace QueenZone.Web.Tests;

public sealed class ForumSignupVelocityRouteTests(WebHostVariantCache variants) : IClassFixture<WebHostVariantCache>
{
    [Fact]
    public async Task Web_callback_over_limit_does_not_create_an_account()
    {
        using var factory = CreateSignupFactory(WebHostVariants.ExternalCookieSignupVelocity);
        for (var i = 0; i < 3; i++)
        {
            using var allowed = CreateExternalClient(factory, $"google-signup-{i}", $"signup-{i}@example.com");
            using var created = await allowed.GetAsync("/account/external-login-callback");
            Assert.Equal(HttpStatusCode.Redirect, created.StatusCode);
            Assert.DoesNotContain("/account/login", created.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        using var blockedClient = CreateExternalClient(factory, "google-signup-blocked", "signup-blocked@example.com");
        using var blocked = await blockedClient.GetAsync("/account/external-login-callback");
        Assert.Equal(HttpStatusCode.Redirect, blocked.StatusCode);
        Assert.Contains("signupThrottled=1", blocked.Headers.Location!.OriginalString, StringComparison.Ordinal);
        using var login = await blockedClient.GetAsync(blocked.Headers.Location);
        var loginBody = await login.Content.ReadAsStringAsync();
        Assert.Contains("Try again later", loginBody, StringComparison.Ordinal);
        Assert.Contains("/contact", loginBody, StringComparison.Ordinal);

        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>();
        Assert.Null(await repository.FindByEmailAsync("signup-blocked@example.com"));
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "google-signup-blocked"));
        Assert.NotNull(await repository.FindByExternalLoginAsync("Google", "google-signup-0"));
    }

    [Fact]
    public async Task Web_callback_existing_member_signs_in_after_the_create_cap()
    {
        using var factory = CreateSignupFactory(WebHostVariants.ExternalCookieSignupVelocity);
        using var returning = CreateExternalClient(factory, "google-signup-return", "signup-return@example.com");
        using var first = await returning.GetAsync("/account/external-login-callback");
        Assert.DoesNotContain("/account/login", first.Headers.Location!.OriginalString, StringComparison.Ordinal);
        for (var i = 0; i < 2; i++)
        {
            using var filler = CreateExternalClient(factory, $"google-signup-fill-{i}", $"signup-fill-{i}@example.com");
            using var created = await filler.GetAsync("/account/external-login-callback");
            Assert.DoesNotContain("/account/login", created.Headers.Location!.OriginalString, StringComparison.Ordinal);
        }

        using var blockedClient = CreateExternalClient(factory, "google-signup-return-blocked", "signup-return-blocked@example.com");
        using var blocked = await blockedClient.GetAsync("/account/external-login-callback");
        Assert.Contains("signupThrottled=1", blocked.Headers.Location!.OriginalString, StringComparison.Ordinal);

        using var again = await returning.GetAsync("/account/external-login-callback?returnUrl=%2Fforum");
        Assert.Equal("/forum", again.Headers.Location!.OriginalString);
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>();
        Assert.Null(await repository.FindByEmailAsync("signup-return-blocked@example.com"));
    }

    [Fact]
    public async Task Mobile_callback_over_limit_does_not_create_an_account()
    {
        using var factory = CreateSignupFactory(WebHostVariants.ExternalCookieMobilePkceSignupVelocity);
        for (var i = 0; i < 3; i++)
        {
            using var allowed = await CompleteMobileCallbackAsync(factory, $"mobile-signup-{i}", $"mobile-signup-{i}@example.com");
            Assert.False(QueryHelpers.ParseQuery(allowed.Headers.Location!.Query).ContainsKey("error"));
        }

        using var blocked = await CompleteMobileCallbackAsync(factory, "mobile-signup-blocked", "mobile-signup-blocked@example.com");
        var query = QueryHelpers.ParseQuery(blocked.Headers.Location!.Query);
        Assert.Equal("temporarily_unavailable", query["error"].ToString());
        Assert.Equal(ExternalLoginMessages.SignupThrottled, query["error_description"].ToString());
        using var scope = factory.Services.CreateScope();
        var repository = scope.ServiceProvider.GetRequiredService<IMemberAccountRepository>();
        Assert.Null(await repository.FindByEmailAsync("mobile-signup-blocked@example.com"));
        Assert.Null(await repository.FindByExternalLoginAsync("Google", "mobile-signup-blocked"));
    }

    private WebApplicationFactory<Program> CreateSignupFactory(WebHostVariant variant) =>
        variants.Get(variant).WithWebHostBuilder(builder =>
            builder.ConfigureServices(services => services.AddTransient<IStartupFilter, LoopbackPeerStartupFilter>()));

    private static HttpClient CreateExternalClient(WebApplicationFactory<Program> factory, string subject, string email)
    {
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.ProviderHeader, "Google");
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.SubjectHeader, subject);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.EmailHeader, email);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.NameHeader, "Signup Fan");
        return client;
    }

    private static async Task<HttpResponseMessage> CompleteMobileCallbackAsync(
        WebApplicationFactory<Program> factory,
        string subject,
        string email)
    {
        var pair = MobileAuthPkceTestData.CreatePair();
        var client = factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = false,
        });
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.ProviderHeader, MemberAuthenticationSchemes.Google);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.SubjectHeader, subject);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.EmailHeader, email);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.NameHeader, "Mobile Signup Fan");
        var authorizeUrl =
            $"{MobileAuthEndpoints.AuthorizePath}?response_type=code" +
            $"&client_id={MobileAuthOptions.DefaultClientId}" +
            $"&redirect_uri={Uri.EscapeDataString(MobileAuthPkceTestData.RedirectUri)}" +
            $"&code_challenge={pair.Challenge}&code_challenge_method=S256" +
            $"&state=signup-state&provider={MemberAuthenticationSchemes.Google}";
        using var authorize = await client.GetAsync(authorizeUrl);
        Assert.Equal(HttpStatusCode.Redirect, authorize.StatusCode);
        return await client.GetAsync(authorize.Headers.Location!);
    }
}
