using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Playwright.NUnit;
using NUnit.Framework.Api;
using NUnit.Framework.Interfaces;

namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
public class BrowserRouteCoverageTests
{
    private static readonly Lazy<ILookup<string, ITest>> Cases = new(() =>
        Leaves(new DefaultTestAssemblyBuilder().Build(typeof(E2EPageTest).Assembly, new Dictionary<string, object>()))
            .ToLookup(test => $"{test.TypeInfo!.Type.Name}.{test.Name}", StringComparer.Ordinal));

    private static IEnumerable<ITest> Leaves(ITest node)
    {
        if (!node.IsSuite)
        {
            yield return node;
        }
        else
        {
            foreach (var child in node.Tests.SelectMany(Leaves))
            {
                yield return child;
            }
        }
    }

    private static bool Matches(string name, string suite, string kind)
    {
        var tests = Cases.Value[name].ToArray();
        if (tests.Length != 1 || tests[0].TypeInfo?.Type is not { } type ||
            !typeof(PageTest).IsAssignableFrom(type) || typeof(LiveSiteContentApiTestBase).IsAssignableFrom(type) ||
            (type == typeof(SitemapPublicRouteSweepTests) && kind == "workflow"))
        {
            return false;
        }

        bool selected = false;
        for (ITest? node = tests[0]; node is not null; node = node.Parent)
        {
            if (node.RunState != RunState.Runnable)
            {
                return false;
            }

            selected |= node.Properties["Category"].Contains(suite);
        }

        return selected;
    }

    [Test]
    public void MappedCasesAreRunnableInTheNamedSuite()
    {
        var path = Path.Combine(ProjectDirectory(), "../../docs/feature-map/browser-routes.json");
        using var rows = JsonDocument.Parse(File.ReadAllText(path));
        var errors = new List<string>();
        foreach (var row in rows.RootElement.EnumerateArray())
        {
            var kind = row.GetProperty("kind").GetString()!;
            if (kind == "exception")
            {
                continue;
            }

            var test = row.GetProperty("test").GetString()!;
            var suite = row.GetProperty("suite").GetString()!;
            if (!Matches(test, suite, kind))
            {
                errors.Add($"{row.GetProperty("page")} {row.GetProperty("route")} — update {suite} {test} in {path}");
            }
        }

        Assert.That(errors, Is.Empty, string.Join(Environment.NewLine, errors));
    }

    [TestCase("SmokeTests.RenamedCase", "Deterministic", false)]
    [TestCase("SmokeTests.Homepage_ShowsLatestNews", "RealData", false)]
    [TestCase("SitemapPublicRouteSweepTests.SitemapDiscoveredAndStaticUrls_MeetShapeAssertionsAsync", "RealData", false)]
    [TestCase("CrosswordResultsTests.Empty_leaderboard_is_accessible_and_history_requires_member(390)", "Deterministic", true)]
    [TestCase("CrosswordResultsTests.Empty_leaderboard_is_accessible_and_history_requires_member(42)", "Deterministic", false)]
    public void ChecksExactWorkflowCase(string name, string suite, bool expected) =>
        Assert.That(Matches(name, suite, "workflow"), Is.EqualTo(expected));

    private static string ProjectDirectory([CallerFilePath] string source = "") => Path.GetDirectoryName(source)!;
}
