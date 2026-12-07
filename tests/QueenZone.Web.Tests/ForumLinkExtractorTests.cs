using System.Diagnostics;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using QueenZone.Storage;

namespace QueenZone.Web.Tests;

public sealed class ForumLinkExtractorTests
{
    private readonly ForumLinkExtractor extractor = new(Options.Create(new ForumAntiSpamOptions()));
    private readonly UgcHtml ugc = new(Options.Create(new BlobUploadOptions()));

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

    [Theory]
    [InlineData("<p>https://youtube.com/<br>https://spam.co.uk/</p>", "spam.co.uk")]
    [InlineData("<p>https://youtube.com/</p><p>https://evil.de/</p>", "evil.de")]
    public void Displayed_line_and_paragraph_breaks_are_scanned_as_separate_links(string html, string host)
    {
        Assert.Equal(host, Assert.Single(ExtractDisplayed(html)));
    }

    [Theory]
    [InlineData("""<p><a href="\\evil.com">x</a></p>""", "evil.com")]
    [InlineData("""<p><a href="/\evil.com">x</a></p>""", "evil.com")]
    [InlineData("""<p><a href="http:\\evil.com">x</a></p>""", "evil.com")]
    [InlineData("""<p><a href="http:evil.de">x</a></p>""", "evil.de")]
    [InlineData("""<p><a href="http://ev&#9;il.com">x</a></p>""", "evil.com")]
    [InlineData("""<p><a href="http://evil%2Ede">x</a></p>""", "evil.de")]
    public void Browser_followable_hrefs_are_held(string html, string host)
    {
        Assert.Equal(host, Assert.Single(ExtractDisplayed(html)));
    }

    [Fact]
    public void Unparseable_external_href_is_still_counted()
    {
        var hosts = ExtractDisplayed("""<p><a href="http://///">x</a></p>""");
        var host = Assert.Single(hosts);
        Assert.StartsWith(ForumLinkExtractor.UnresolvedHost, host, StringComparison.Ordinal);
        Assert.NotEqual(ForumLinkExtractor.UnresolvedHost, host);
    }

    [Fact]
    public void Distinct_unresolved_hrefs_are_not_collapsed()
    {
        var hosts = extractor.ExtractNonAllowlistedHosts(
            """<p><a href="http://///">a</a><a href="http:\\\\">b</a></p>""");
        Assert.Equal(2, hosts.Count);
        Assert.All(hosts, host => Assert.StartsWith(
            ForumLinkExtractor.UnresolvedHost, host, StringComparison.Ordinal));
        Assert.Equal(hosts.Count, hosts.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void Same_origin_paths_and_fragments_are_ignored()
    {
        Assert.Empty(ExtractDisplayed("""<p><a href="/forum/topic/1">thread</a></p>"""));
        Assert.Empty(ExtractDisplayed("""<p><a href="#post-1">here</a></p>"""));
        Assert.Empty(ExtractDisplayed("""<p><a href="?page=2">next</a></p>"""));
    }

    [Fact]
    public void Full_allowlisted_hostname_is_not_split_into_a_registrable_suffix()
    {
        Assert.Empty(ExtractDisplayed("https://music.apple.com/album/x"));
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://music.apple.com/album/x"));
    }

    [Fact]
    public void Domain_inside_a_query_string_is_not_counted()
    {
        Assert.Empty(ExtractDisplayed("https://youtube.com/watch?u=evil.com"));
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://youtube.com/watch?u=evil.com"));
    }

    [Theory]
    [InlineData("Visit evil.com.", "evil.com")]
    [InlineData("evil.com.au", "evil.com")]
    [InlineData("evil.com.uk", "evil.com")]
    [InlineData("evil.com.nz", "evil.com")]
    [InlineData("evil.com.Next", "evil.com")]
    [InlineData("go to evil.com.Buy now", "evil.com")]
    [InlineData("evil.com.hk/x", "evil.com")]
    [InlineData("evil.net.cn", "evil.net")]
    public void Bare_host_followed_by_dot_or_extra_label_is_extracted(string html, string host)
    {
        Assert.Equal(host, Assert.Single(ExtractDisplayed(html)));
        Assert.Equal(host, Assert.Single(extractor.ExtractNonAllowlistedHosts(html)));
    }

    [Fact]
    public void Pathological_hyphenated_body_does_not_time_out()
    {
        AssertPathologicalBodyDoesNotTimeOut(100_000, even => even ? 'a' : '-');
    }

    [Fact]
    public void Pathological_dotted_body_does_not_time_out()
    {
        AssertPathologicalBodyDoesNotTimeOut(100_000, even => even ? 'a' : '.');
    }

    [Fact]
    public void Pathological_one_megabyte_dotted_body_does_not_time_out()
    {
        var body = string.Create(1_000_000, 0, static (span, _) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = (i & 1) == 0 ? 'a' : '.';
            }
        });
        var stopwatch = Stopwatch.StartNew();
        var scan = extractor.ScanNonAllowlistedHosts(body);
        stopwatch.Stop();

        Assert.False(scan.TimedOut);
        Assert.Empty(scan.Hosts);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), stopwatch.Elapsed.ToString());
    }

    [Fact]
    public void Regex_timeout_becomes_a_timed_out_scan()
    {
        var regex = new Regex("(a+)+b", RegexOptions.None, TimeSpan.FromMilliseconds(1));
        var scan = ForumLinkExtractor.CatchTimeout(() =>
        {
            _ = regex.Match(new string('a', 30_000) + "c");
            return [];
        });

        Assert.True(scan.TimedOut);
        Assert.Equal(ForumLinkExtractor.UnresolvedHost, Assert.Single(scan.Hosts));
    }

    [Fact]
    public void Idn_host_is_used_for_allowlist_comparison()
    {
        Assert.Empty(extractor.ExtractNonAllowlistedHosts("https://xn--c1yn36f.wikipedia.org/wiki/Queen"));
    }

    private IReadOnlyList<string> ExtractDisplayed(string html)
    {
        var displayed = ugc.FormatForDisplay(ugc.Sanitize(html));
        return extractor.ExtractNonAllowlistedHosts(displayed);
    }

    private void AssertPathologicalBodyDoesNotTimeOut(int length, Func<bool, char> filler)
    {
        var body = string.Create(length, filler, static (span, choose) =>
        {
            for (var i = 0; i < span.Length; i++)
            {
                span[i] = choose((i & 1) == 0);
            }
        });
        var html = $"<p>{body}</p>";
        var stopwatch = Stopwatch.StartNew();
        var scan = extractor.ScanNonAllowlistedHosts(ugc.FormatForDisplay(ugc.Sanitize(html)));
        stopwatch.Stop();

        Assert.False(scan.TimedOut);
        Assert.Empty(scan.Hosts);
        Assert.True(stopwatch.Elapsed < TimeSpan.FromSeconds(1), stopwatch.Elapsed.ToString());
    }
}
