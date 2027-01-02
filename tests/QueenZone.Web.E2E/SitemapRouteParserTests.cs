namespace QueenZone.Web.E2E;

[TestFixture]
[Category(E2ECategories.Deterministic)]
[Category(E2ECategories.ReadOnly)]
public class SitemapRouteParserTests
{
    [Test]
    public void Plan_PreservesRequiredRoutesWithoutSitemapSectionsAndDeduplicatesSamples()
    {
        var sections = new Dictionary<string, IReadOnlyList<string>> { ["empty"] = [] };
        var plan = PublicSweepPlan.Build(sections);
        foreach (var path in new[] { "/timeline", "/trivia", "/freddie-mercury-tribute", "/discography/rare-discography", "/articles", "/privacy" })
            Assert.That(plan[path], Is.EqualTo("required"));
        sections["core"] = ["/Timeline/", "/articles", "/news/42/example", "/news/42/example"];
        var combined = PublicSweepPlan.Build(sections);
        Assert.That(combined.Count, Is.EqualTo(plan.Count + 1));
        Assert.That(combined["/news/42/example"], Is.EqualTo("core"));
        Assert.That(PublicSweepPlan.Missing(combined.Keys, combined.Keys.Where(u => u != "/trivia")), Is.EqualTo(new[] { "/trivia" }));
    }

    [TestCase("//outside.example/page")]
    [TestCase("https://outside.example/")]
    [TestCase("javascript:alert(1)")]
    [TestCase("https://www.queenzone.org//outside.example")]
    [TestCase("/%5Coutside.example")]
    [TestCase("/%2Foutside.example")]
    [TestCase("/a/../admin")]
    [TestCase("/admin/news")]
    [TestCase("/account/logout")]
    public void UnsafeSitemapTargetsAreRejectedBeforeNavigation(string value)
    {
        Assert.Throws<FormatException>(() => SitemapRouteParser.ParseUrlSetPaths($"<urlset><url><loc>{value}</loc></url></urlset>"));
    }

    [Test]
    public void ParseIndexPaths_ReturnsPathsFromAbsoluteLocations()
    {
        const string xml = """
            <?xml version="1.0" encoding="utf-8"?>
            <sitemapindex xmlns="http://www.sitemaps.org/schemas/sitemap/0.9">
              <sitemap><loc>https://www.queenzone.org/sitemap-core.xml</loc></sitemap>
              <sitemap><loc>https://www.queenzone.org/sitemap-forum-2.xml?part=latest</loc></sitemap>
            </sitemapindex>
            """;

        var paths = SitemapRouteParser.ParseIndexPaths(xml);

        Assert.That(paths, Is.EqualTo(new[]
        {
            "/sitemap-core.xml",
            "/sitemap-forum-2.xml?part=latest",
        }));
    }

    [Test]
    public void ParseUrlSetPaths_SupportsNamespaceLessXmlAndRelativeLocations()
    {
        const string xml = """
            <urlset>
              <url><loc>/news</loc></url>
              <url><loc> /news/42/a-story </loc></url>
            </urlset>
            """;

        var paths = SitemapRouteParser.ParseUrlSetPaths(xml);

        Assert.That(paths, Is.EqualTo(new[] { "/news", "/news/42/a-story" }));
    }

    [Test]
    public void ParseUrlSetPaths_SupportsPrefixedSitemapNamespace()
    {
        const string xml = """
            <sm:urlset xmlns:sm="http://www.sitemaps.org/schemas/sitemap/0.9">
              <sm:url><sm:loc>https://www.queenzone.org/articles/a-story</sm:loc></sm:url>
            </sm:urlset>
            """;

        var paths = SitemapRouteParser.ParseUrlSetPaths(xml);

        Assert.That(paths, Is.EqualTo(new[] { "/articles/a-story" }));
    }

    [Test]
    public void ParseIndexPaths_RejectsUrlSetInsteadOfFollowingPageUrlsAsSitemaps()
    {
        const string xml = "<urlset><url><loc>/news</loc></url></urlset>";

        var exception = Assert.Throws<FormatException>(() => SitemapRouteParser.ParseIndexPaths(xml));

        Assert.That(exception!.Message, Does.Contain("Expected sitemap root 'sitemapindex'"));
    }

    [TestCase("/sitemap-core.xml", "core")]
    [TestCase("/sitemap-news.xml", "news")]
    [TestCase("/sitemap-forum-1.xml", "forum")]
    [TestCase("/sitemap-forum-12.xml", "forum")]
    [TestCase("/sitemap-forum-12.xml?part=latest", "forum")]
    [TestCase("/custom.xml", "custom.xml")]
    public void ResolveSectionName_GroupsSitemapFiles(string path, string expected)
    {
        Assert.That(SitemapRouteParser.ResolveSectionName(path), Is.EqualTo(expected));
    }
}
