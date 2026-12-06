using Microsoft.Extensions.Options;

namespace QueenZone.Web.Tests;

public sealed class ForumLinkExtractorTests
{
    private readonly ForumLinkExtractor extractor = new(Options.Create(new ForumAntiSpamOptions()));

    [Theory]
    [InlineData("""<p><a href="https://kinpict.com/x">pic</a></p>""", "kinpict.com")]
    [InlineData("See https://KINPICT.com/gallery", "kinpict.com")]
    [InlineData("www.spam.example/path", "spam.example")]
    [InlineData("Bare host kinpict.com in the body", "kinpict.com")]
    public void Extracts_anchor_scheme_www_and_bare_hosts(string html, string host)
    {
        Assert.Equal(host, Assert.Single(extractor.ExtractHosts(html)));
    }

    [Fact]
    public void Strips_zero_width_characters_before_matching()
    {
        const string html = "https://kin\u200Bpict.com/x";
        Assert.Equal("kinpict.com", Assert.Single(extractor.ExtractHosts(html)));
    }

    [Fact]
    public void Allowlist_matches_host_or_subdomain_but_not_suffix_collisions()
    {
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://youtube.com/watch"));
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://m.youtube.com/watch"));
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://en.wikipedia.org/wiki/Queen"));
        Assert.Equal("evilyoutube.com", Assert.Single(
            extractor.ExtractNonAllowlistedHosts("https://evilyoutube.com/x")));
    }

    [Fact]
    public void Short_ccTlds_are_not_treated_as_bare_hosts()
    {
        Assert.Empty(extractor.ExtractHosts("Thanks.Me for the note"));
        Assert.Empty(extractor.ExtractHosts("See the co.ly mention"));
    }

    [Fact]
    public void Distinct_lowercase_hosts_drop_www()
    {
        var hosts = extractor.ExtractHosts("https://www.Kinpict.com/a https://kinpict.com/b");
        Assert.Equal("kinpict.com", Assert.Single(hosts));
    }
}
