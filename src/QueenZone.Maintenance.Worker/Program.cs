using System.Data.Common;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using QueenZone.Application;
using QueenZone.Data;

try
{
    // Regex reads REGEX_DEFAULT_MATCH_TIMEOUT once in its static constructor.
    RegexDefaults.ApplyProcessDefault();
    var options = MaintenanceJobCommandOptions.Parse(args);
    if (options is null)
    {
        Console.WriteLine("QueenZone maintenance worker");
        Console.WriteLine();
        Console.WriteLine("Usage:");
        Console.WriteLine("  dotnet run --project src/QueenZone.Maintenance.Worker -- run-jobs <selector>...");
        Console.WriteLine($"  Selectors: {MaintenanceJobs.SixHourlySelector}, {MaintenanceJobs.DailySelector}, {MaintenanceJobs.AllSelector}, {string.Join(", ", MaintenanceJobs.All)}");
        return 1;
    }

    var configuration = new ConfigurationBuilder()
        .SetBasePath(AppContext.BaseDirectory)
        .AddJsonFile("appsettings.json", optional: true)
        .AddJsonFile("appsettings.Local.json", optional: true)
        .AddEnvironmentVariables()
        .Build();

    var services = new ServiceCollection();
    services.AddLogging(builder => builder.AddSimpleConsole(console =>
    {
        console.TimestampFormat = "yyyy-MM-dd HH:mm:ss'Z' ";
        console.UseUtcTimestamp = true;
    }));
    // Retention and sweep jobs moved off the public web process (#1677).
    services.AddQueenZoneMaintenanceWorker(configuration);

    await using var provider = services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    return await provider.GetRequiredService<MaintenanceJobRunner>().RunAsync(options.Jobs);
}
catch (Exception exception)
{
    Console.Error.WriteLine($"Maintenance worker failed: {RedactSecrets(exception.ToString())}");
    return 1;
}

static string RedactSecrets(string text)
{
    var secrets = new List<string>();
    foreach (var name in new[] { "ConnectionStrings__QueenZoneLegacy", "ConnectionStrings__BlobStorage", "BWS_ACCESS_TOKEN" })
    {
        var value = Environment.GetEnvironmentVariable(name);
        if (string.IsNullOrEmpty(value)) continue;
        secrets.Add(value);
        if (name == "BWS_ACCESS_TOKEN") continue;

        try
        {
            var connection = new DbConnectionStringBuilder { ConnectionString = value };
            foreach (var key in new[] { "Password", "Pwd", "AccountKey" })
            {
                if (connection.TryGetValue(key, out var component) && component is string { Length: > 0 } secret)
                    secrets.Add(secret);
            }
        }
        catch (ArgumentException)
        {
            // Invalid configuration must not hide the original failure; redact its full value above.
        }
    }

    foreach (var secret in secrets.OrderByDescending(value => value.Length))
        text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
    return text;
}
