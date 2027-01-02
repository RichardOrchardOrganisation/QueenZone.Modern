using QueenZone.Web;

namespace QueenZone.TestHost;

public static class LocalProgram
{
    public static async Task Main(string[] args)
    {
        if (!File.Exists(Path.Combine(Directory.GetCurrentDirectory(), "appsettings.json")))
        {
            var webRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory,
                "../../../../../src/QueenZone.Web"));
            if (Directory.Exists(webRoot))
                Directory.SetCurrentDirectory(webRoot);
        }
        LocalHostSupport.Register(new TestingHostSupport());
        // A deletion on the SQL mirror must never send email or contact Apple,
        // even when the developer shell has real provider settings.
        if (Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == QueenZoneEnvironments.E2E)
        {
            args = [.. args, "--SmtpEmail:AppPassword=", "--Authentication:Apple:ClientId=",
                "--Authentication:Apple:TeamId=", "--Authentication:Apple:KeyId=", "--Authentication:Apple:PrivateKey="];
        }

        await Program.RunAsync(args);
    }
}
