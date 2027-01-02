using System.Net;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace QueenZone.Web.Tests;

public sealed partial class MemberLogoutTests : IClassFixture<ExternalCookieWebApplicationFactory>
{
    private readonly WebApplicationFactory<Program> factory;

    public MemberLogoutTests(ExternalCookieWebApplicationFactory factory)
    {
        this.factory = factory;
    }

    [Theory]
    [InlineData("E2E", false, true)]
    [InlineData("Testing", true, true)]
    [InlineData("Testing", false, false)]
    public async Task Browser_hosts_register_the_external_signout_cookie_without_replacing_factory_handlers(
        string environment, bool browserFixture, bool expected)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MemberBrowserFixture:Enabled"] = browserFixture.ToString(),
        }).Build();
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddQueenZoneAuth(config, new FakeHostEnvironment(environment));
        using var provider = services.BuildServiceProvider();
        var scheme = await provider.GetRequiredService<IAuthenticationSchemeProvider>()
            .GetSchemeAsync(MemberAuthenticationSchemes.ExternalCookie);
        Assert.Equal(expected, scheme is not null);
        if (expected)
            Assert.True(typeof(IAuthenticationSignOutHandler).IsAssignableFrom(scheme!.HandlerType));
    }

    [Fact]
    public async Task LogoutPost_ClearsMemberCookie_AndRedirectsToSignedOutLogin()
    {
        var client = await CreateSignedInMemberClientAsync(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var performancesPage = await client.GetStringAsync("/fan-performances");
        var token = ExtractAntiforgeryToken(performancesPage);
        var logoutResponse = await client.PostAsync(
            "/account/logout",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = token,
            }));

        Assert.Equal(HttpStatusCode.Redirect, logoutResponse.StatusCode);
        Assert.Equal("/account/login?signedOut=1", logoutResponse.Headers.Location!.OriginalString);

        Assert.Contains("data-crossword-member=\"\"", await client.GetStringAsync("/account/login?signedOut=1"));
        var probeResponse = await client.GetAsync("/account/member-probe");
        Assert.Equal(HttpStatusCode.Redirect, probeResponse.StatusCode);
        Assert.Contains("/account/login", probeResponse.Headers.Location!.OriginalString);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Logout_and_account_switch_clear_inherited_theme_but_preserve_device_override(bool deviceOverride)
    {
        using var client = await CreateSignedInMemberClientAsync(new WebApplicationFactoryClientOptions
        {
            BaseAddress = new Uri("https://localhost"),
            AllowAutoRedirect = false,
            HandleCookies = true,
        });
        var settings = await client.GetStringAsync("/account/settings");
        var saved = await client.PostAsync("/account/settings?handler=UpdateThemePreference",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = ExtractAntiforgeryToken(settings),
                ["ThemePreference"] = "Dark",
            }));
        Assert.Equal(HttpStatusCode.Redirect, saved.StatusCode);
        settings = await client.GetStringAsync("/account/settings");
        Assert.Contains("data-theme=\"dark\"", settings);
        var device = await client.PostAsync("/account/settings?handler=UpdateDeviceTheme",
            new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["__RequestVerificationToken"] = ExtractAntiforgeryToken(settings),
                ["DeviceTheme"] = deviceOverride ? "Light" : "Account",
            }));
        Assert.Equal(HttpStatusCode.Redirect, device.StatusCode);
        var header = await client.GetStringAsync("/fan-performances");
        var logout = await client.PostAsync("/account/logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = ExtractAntiforgeryToken(header),
        }));
        Assert.Equal(HttpStatusCode.Redirect, logout.StatusCode);
        var guest = await client.GetStringAsync("/account/login?signedOut=1");
        if (deviceOverride) Assert.Contains("data-theme=\"light\"", guest);
        else Assert.DoesNotContain("data-theme=", guest);

        client.DefaultRequestHeaders.Remove(ExternalCookieTestHandler.SubjectHeader);
        client.DefaultRequestHeaders.Remove(ExternalCookieTestHandler.EmailHeader);
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.SubjectHeader, "theme-switch-" + Guid.NewGuid());
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.EmailHeader, Guid.NewGuid() + "@example.com");
        var switched = await client.GetAsync("/account/external-login-callback");
        Assert.Equal(HttpStatusCode.Redirect, switched.StatusCode);
        var secondAccount = await client.GetStringAsync("/account/settings");
        if (deviceOverride) Assert.Contains("data-theme=\"light\"", secondAccount);
        else Assert.DoesNotContain("data-theme=", secondAccount);
    }

    [Fact]
    public async Task LogoutGet_StillClearsMemberCookie_ForLegacyLinks()
    {
        var client = await CreateSignedInMemberClientAsync(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false });

        var logoutResponse = await client.GetAsync("/account/logout");

        Assert.Equal(HttpStatusCode.Redirect, logoutResponse.StatusCode);
        Assert.Equal("/account/login?signedOut=1", logoutResponse.Headers.Location!.OriginalString);

        Assert.Contains("data-crossword-member=\"\"", await client.GetStringAsync("/account/login?signedOut=1"));
        var probeResponse = await client.GetAsync("/account/member-probe");
        Assert.Equal(HttpStatusCode.Redirect, probeResponse.StatusCode);
    }

    [Fact]
    public async Task SignedOutLoginPage_ShowsConfirmationMessage()
    {
        var client = factory.CreateClient();

        var body = await client.GetStringAsync("/account/login?signedOut=1");

        Assert.Contains("You have been signed out of QueenZone.", body);
    }

    [Fact]
    public async Task SignedInHeader_RendersPostSignOutForm()
    {
        var client = await CreateSignedInMemberClientAsync();

        var body = await client.GetStringAsync("/fan-performances");

        Assert.Contains("method=\"post\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("action=\"/account/logout\"", body, StringComparison.OrdinalIgnoreCase);
        Assert.Contains(">Sign out</button>", body);
        Assert.DoesNotContain("href=\"/account/logout\"", body);
    }

    private async Task<HttpClient> CreateSignedInMemberClientAsync(
        WebApplicationFactoryClientOptions? options = null)
    {
        var client = factory.CreateClient(options ?? new WebApplicationFactoryClientOptions
        {
            HandleCookies = true,
            AllowAutoRedirect = true,
        });
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.ProviderHeader, "Google");
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.SubjectHeader, "google-logout-subject");
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.EmailHeader, "logouttest@example.com");
        client.DefaultRequestHeaders.Add(ExternalCookieTestHandler.NameHeader, "Logout Test");

        var callbackResponse = await client.GetAsync("/account/external-login-callback");
        Assert.True(
            callbackResponse.StatusCode is HttpStatusCode.OK or HttpStatusCode.Redirect,
            $"Unexpected callback status code: {callbackResponse.StatusCode}");
        if (callbackResponse.StatusCode == HttpStatusCode.Redirect)
        {
            Assert.DoesNotContain("/account/login", callbackResponse.Headers.Location!.OriginalString);
        }

        return client;
    }

    private static string ExtractAntiforgeryToken(string html)
    {
        var match = AntiforgeryTokenRegex().Match(html);
        Assert.True(match.Success, "Antiforgery token was not found in the form.");
        return match.Groups["token"].Value;
    }

    [GeneratedRegex("""name="__RequestVerificationToken" value="(?<token>[^"]+)""", RegexOptions.IgnoreCase)]
    private static partial Regex AntiforgeryTokenRegex();
}
