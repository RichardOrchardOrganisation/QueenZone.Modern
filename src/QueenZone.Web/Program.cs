using QueenZone.Data;
using QueenZone.Web;

await Program.RunAsync(args);

public partial class Program
{
    public static async Task RunAsync(string[] args)
    {
        // Regex reads REGEX_DEFAULT_MATCH_TIMEOUT once in its static constructor.
        RegexDefaults.ApplyProcessDefault();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions
        {
            Args = args,
            ApplicationName = typeof(Program).Assembly.GetName().Name,
        });
        builder.Services.AddSingleton<MemberDetailFailureReporter>();
        builder.Logging.ClearProviders();
        builder.Logging.AddConsole();

        QueenZoneHostSettings.Configure(builder);
        // Reject a misconfigured production artifact before creating sample stores or other services.
        if (QueenZoneHostRequirements.RequiresLocalHostSupport(builder.Environment, builder.Configuration))
            LocalHostSupport.Require();

        DataProtectionBootstrap.ConfigureServices(
            builder.Services,
            builder.Configuration,
            builder.Environment);

        builder.Services.AddQueenZoneApplicationInsights(
            builder.Configuration,
            builder.Environment,
            builder.Logging);

        builder.Services.AddQueenZoneWebComposition(builder.Configuration, builder.Environment);

        builder.Services.AddRazorPages(QueenZoneRazorPagesConventions.ConfigureRazorPages);

        var app = builder.Build();
        GcRuntimeStartupLog.Write(app.Services.GetRequiredService<ILoggerFactory>());

        if (QueenZoneEnvironments.UsesTestAuth(app.Environment))
            await LocalHostSupport.Require().SeedAsync(app.Environment, app.Configuration, app.Services);

        app.UseProbeShortCircuit();
        app.UseProxyAndHostEdge();
        app.UseErrorHandling();
        app.UseStaticAndTransportSecurity();
        app.UseAuthenticatedPipeline();
        app.MapQueenZoneEndpoints();

        await app.RunAsync();
    }
}
