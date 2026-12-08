using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;
using QueenZone.Web.Infrastructure;

namespace QueenZone.Web.Pages.Account;

public sealed class ExternalLoginCallbackModel(
    MemberAuthenticationService memberAccountService,
    AppleAccountTokenService appleTokens) : PageModel
{
    public async Task<IActionResult> OnGetAsync(string? returnUrl, CancellationToken cancellationToken)
    {
        var externalResult = await HttpContext.AuthenticateAsync(MemberAuthenticationSchemes.ExternalCookie);
        if (!externalResult.Succeeded || externalResult.Principal is null)
        {
            return Redirect("/account/login");
        }

        var principal = externalResult.Principal;
        var provider = principal.Identities.First().AuthenticationType
            ?? throw new InvalidOperationException("External login is missing its provider scheme name.");
        var providerKey = principal.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? throw new InvalidOperationException("External login did not return a subject id.");
        var email = principal.FindFirstValue(ClaimTypes.Email);
        var displayName = principal.FindFirstValue(ClaimTypes.Name) ?? email ?? provider;
        var emailVerified = ExternalLoginEmail.IsVerified(provider, principal);
        var appleRefreshToken = string.Equals(provider, MemberAuthenticationSchemes.Apple, StringComparison.OrdinalIgnoreCase)
            ? externalResult.Properties?.GetTokenValue("refresh_token")
            : null;
        var protectedAppleToken = string.IsNullOrWhiteSpace(appleRefreshToken)
            ? null
            : appleTokens.Protect(appleRefreshToken);
        var safeReturnUrl = LocalReturnUrl.Resolve(returnUrl);

        var resolution = await memberAccountService.FindOrCreateFromExternalLoginAsync(
            provider,
            providerKey,
            email,
            displayName,
            emailVerified,
            HttpContext.Connection.RemoteIpAddress,
            ForumWriteRoute.Web,
            cancellationToken);

        var pending = await ExternalLoginLinkCookie.ReadAsync(HttpContext);
        await HttpContext.SignOutAsync(MemberAuthenticationSchemes.ExternalCookie);

        if (pending is not null)
        {
            return await ResumePendingLinkAsync(resolution, pending);
        }

        return await FinishExternalLoginAsync(
            resolution,
            provider,
            providerKey,
            email,
            displayName,
            safeReturnUrl,
            protectedAppleToken,
            cancellationToken);
    }

    private async Task<IActionResult> FinishExternalLoginAsync(
        ExternalLoginResolution resolution,
        string provider,
        string providerKey,
        string? email,
        string displayName,
        string safeReturnUrl,
        string? protectedAppleToken,
        CancellationToken cancellationToken)
    {
        switch (resolution.Status)
        {
            case ExternalLoginStatus.SignedIn when resolution.Account is not null:
                if (protectedAppleToken is not null)
                {
                    await appleTokens.SaveProtectedAsync(
                        resolution.Account.Id, providerKey, protectedAppleToken, cancellationToken);
                }
                await MemberCookieSignIn.SignInAsync(HttpContext, resolution.Account);
                return Redirect(safeReturnUrl);
            case ExternalLoginStatus.LinkConfirmationRequired:
                await ExternalLoginLinkCookie.SignInAsync(
                    HttpContext,
                    new PendingExternalLink(
                        MemberAuthenticationSchemes.NormalizeExternalProvider(provider) ?? provider,
                        providerKey,
                        email ?? string.Empty,
                        displayName,
                        safeReturnUrl,
                        MobileRequestId: null,
                        ProtectedAppleRefreshToken: protectedAppleToken));
                return Redirect(ExternalLoginLinkCookie.PagePath);
            default:
                return Redirect(LoginPathForUnresolved(resolution.Status));
        }
    }

    internal static string LoginPathForUnresolved(ExternalLoginStatus status) => status switch
    {
        ExternalLoginStatus.Suspended => "/account/login?suspended=1",
        ExternalLoginStatus.SignupThrottled => "/account/login?signupThrottled=1",
        _ => "/account/login?externalEmail=unverified",
    };

    private async Task<IActionResult> ResumePendingLinkAsync(
        ExternalLoginResolution resolution,
        PendingExternalLink pending)
    {
        var matched = resolution.Status == ExternalLoginStatus.SignedIn
            && resolution.Account is not null
            && ExternalLoginEmail.EmailsMatch(pending.Email, resolution.Account.Email);
        if (matched && resolution.Account is not null)
        {
            await MemberCookieSignIn.SignInAsync(HttpContext, resolution.Account);
            return Redirect(ExternalLoginLinkCookie.PagePath);
        }

        var error = resolution.Status switch
        {
            ExternalLoginStatus.Suspended => "suspended",
            ExternalLoginStatus.UnverifiedEmail => "unverified",
            _ => "provider",
        };
        return Redirect($"{ExternalLoginLinkCookie.PagePath}?linkError={error}");
    }
}
