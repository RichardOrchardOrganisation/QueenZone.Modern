using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace QueenZone.Web.Tests;

public sealed class QueenZoneHostRequirementsTests
{
    [Theory]
    [InlineData("Production", null, false)]
    [InlineData("Production", "configured-client", false)]
    [InlineData("Staging", null, false)]
    [InlineData("Preview", null, false)]
    [InlineData("Development", null, true)]
    [InlineData("Development", "", true)]
    [InlineData("Development", "  ", true)]
    [InlineData("Development", "YOUR_CLIENT_ID", true)]
    [InlineData("Development", "CHANGE_ME", true)]
    [InlineData("Development", "TODO", true)]
    [InlineData("Development", "configured-client", false)]
    [InlineData("Testing", null, true)]
    [InlineData("Testing", "configured-client", true)]
    [InlineData("E2E", null, true)]
    [InlineData("E2E", "configured-client", true)]
    public void RequiresLocalHostSupport_preserves_environment_and_client_id_guard(
        string environment, string? clientId, bool expected)
    {
        var configuration = new ConfigurationBuilder().AddInMemoryCollection(
            new Dictionary<string, string?> { ["AzureAd:ClientId"] = clientId }).Build();

        Assert.Equal(expected, QueenZoneHostRequirements.RequiresLocalHostSupport(
            new TestEnvironment(environment), configuration));
    }

    private sealed class TestEnvironment(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "QueenZone.Web.Tests";
        public string ContentRootPath { get; set; } = AppContext.BaseDirectory;
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
