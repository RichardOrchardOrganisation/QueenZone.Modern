using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using QueenZone.Data;

namespace QueenZone.Web.Tests;

public sealed class MemberBrowserFixtureTests
{
    [Theory]
    [InlineData("Production", true)]
    [InlineData("E2E", true)]
    [InlineData("Testing", false)]
    public async Task Fixture_is_disabled_without_both_testing_environment_and_explicit_opt_in(string environment, bool enabled)
    {
        var members = System.Reflection.DispatchProxy.Create<IMemberAccountRepository, RejectMembers>();
        using var guarded = new ServiceCollection().AddSingleton(members).BuildServiceProvider();
        await MemberBrowserFixture.SeedAsync(new Host(environment), enabled, guarded);
        Assert.Equal(0, ((RejectMembers)members).Calls);
    }

    [Fact]
    public async Task Fixture_seeds_every_browser_member_into_memory_and_is_idempotent()
    {
        var members = new InMemoryMemberAccountRepository();
        var forum = new InMemoryForumWriteRepository();
        using var services = new ServiceCollection().AddSingleton<IMemberAccountRepository>(members)
            .AddSingleton<IForumWriteRepository>(forum).BuildServiceProvider();

        await MemberBrowserFixture.SeedAsync(new Host("Testing"), true, services);
        await MemberBrowserFixture.SeedAsync(new Host("Testing"), true, services);

        var suspended = await members.FindByIdAsync(Guid.Parse("e2e0a000-0000-4000-8000-000000000008"));
        Assert.True(suspended!.IsSuspended);
        var content = await forum.GetAuthorForumContentSummaryAsync(suspended.Id, suspended.DisplayName);
        Assert.True(content.IsHidden);
        Assert.Equal(1, content.PostCount);
        foreach (var member in BrowserFixtureMembers.All)
        {
            var account = await members.FindByIdAsync(member.Id);
            Assert.NotNull(account);
            Assert.Equal(member.DisplayName, account.DisplayName);
            Assert.Equal(MemberMessagePrivacy.Members, account.MessagePrivacy);
            Assert.Equal(member.Id, (await members.FindByEmailAsync(member.Email))?.Id);
        }
    }

    [Fact]
    public async Task Database_or_unknown_member_store_is_rejected_before_any_fixture_write()
    {
        var members = System.Reflection.DispatchProxy.Create<IMemberAccountRepository, RejectMembers>();
        using var services = new ServiceCollection().AddSingleton(members).BuildServiceProvider();
        await Assert.ThrowsAsync<InvalidOperationException>(() => MemberBrowserFixture.SeedAsync(new Host("Testing"), true, services));
        Assert.Equal(0, ((RejectMembers)members).Calls);
    }

    [Fact]
    public void Production_host_config_does_not_enable_member_browser_fixture()
    {
        var production = new ConfigurationBuilder()
            .AddJsonFile(RepoPaths.Combine("src", "QueenZone.Web", "appsettings.json"))
            .AddInMemoryCollection(ProductionHostSettings.Values)
            .Build();
        Assert.False(production.GetValue<bool>("MemberBrowserFixture:Enabled"));
    }

    [Fact]
    public async Task Editorial_browser_fixture_keeps_the_promotion_candidate_and_seeds_guidance_history()
    {
        using var services = new ServiceCollection().AddQueenZoneInMemoryData().BuildServiceProvider();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["MemberBrowserFixture:Enabled"] = "true",
        }).Build();
        await new TestingHostSupport().SeedAsync(new Host("Testing"), config, services);
        var discovery = services.GetRequiredService<INewsDiscoveryRepository>();
        var candidates = await discovery.GetCandidatesAsync(NewsCandidateStatus.Drafted);
        Assert.Contains(candidates, c => c.SourceTitle == SampleNewsDiscoveryData.DraftedCandidateSourceTitle);
        var review = Assert.Single(candidates, c => c.SourceTitle == "Fixture discovery source");
        Assert.Single(await discovery.GetCandidateEvidenceAsync(review.Id), e => e.FetchedTitle == "Fixture evidence");
        Assert.Empty(await discovery.GetAiRunsForCandidateAsync(review.Id));
        var guidance = services.GetRequiredService<INewsAgentGuidanceRepository>();
        Assert.Equal("Current guidance", (await guidance.GetPublishedAsync(NewsAgentGuidanceType.Triage))?.Content);
        Assert.Equal("Proposed guidance", (await guidance.GetDraftAsync(NewsAgentGuidanceType.Triage))?.Content);
        Assert.Null(await guidance.GetDraftAsync(NewsAgentGuidanceType.Draft));
    }

    private sealed class Host(string name) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = name;
        public string ApplicationName { get; set; } = "Member fixture tests";
        public string ContentRootPath { get; set; } = "/tmp";
        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }

    public class RejectMembers : System.Reflection.DispatchProxy
    {
        public int Calls { get; private set; }
        protected override object? Invoke(System.Reflection.MethodInfo? targetMethod, object?[]? args)
        {
            Calls++;
            throw new InvalidOperationException("A non-memory member store must never be called by fixtures.");
        }
    }
}
