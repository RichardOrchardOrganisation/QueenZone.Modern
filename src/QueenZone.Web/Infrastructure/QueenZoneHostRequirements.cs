namespace QueenZone.Web;

public static class QueenZoneHostRequirements
{
    /// <summary>Detects local authentication requirements before any sample stores or services are created.</summary>
    public static bool RequiresLocalHostSupport(IHostEnvironment environment, IConfiguration configuration)
    {
        if (QueenZoneEnvironments.UsesTestAuth(environment))
            return true;

        if (!environment.IsDevelopment())
            return false;

        return !AzureAdClientId.IsConfigured(configuration["AzureAd:ClientId"]);
    }
}
