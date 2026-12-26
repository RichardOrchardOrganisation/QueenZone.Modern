using Microsoft.AspNetCore.Authentication;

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
    }
}
