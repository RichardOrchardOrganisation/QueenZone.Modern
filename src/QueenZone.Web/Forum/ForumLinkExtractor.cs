using System.Buffers;
using System.Text.RegularExpressions;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public sealed class ForumLinkExtractor(IOptions<ForumAntiSpamOptions> optionsAccessor)
{
    private static readonly SearchValues<char> ZeroWidth = SearchValues.Create(
        "\u200B\u200C\u200D\uFEFF\u2060\u180E");

    private static readonly Regex SchemeUrlRegex = new(
        @"https?://[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexDefaults.MatchTimeout);

    private static readonly Regex WwwUrlRegex = new(
        @"www\.[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexDefaults.MatchTimeout);

    public IReadOnlyList<string> ExtractNonAllowlistedHosts(string? html)
    {
        var options = optionsAccessor.Value;
        var hosts = ExtractHosts(html, options.LinkTlds);
        return hosts.Where(host => !IsAllowlisted(host, options.LinkHostAllowlist)).ToList();
    }

    public IReadOnlyList<string> ExtractHosts(string? html) =>
        ExtractHosts(html, optionsAccessor.Value.LinkTlds);

    private static IReadOnlyList<string> ExtractHosts(string? html, IReadOnlyList<string> tlds)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return [];
        }

        var text = StripZeroWidth(html);
        var hosts = new HashSet<string>(StringComparer.Ordinal);
        AddHostsFromHtml(text, hosts);
        AddHostsFromText(text, tlds, hosts);
        return [.. hosts];
    }

    private static void AddHostsFromHtml(string html, ISet<string> hosts)
    {
        var parser = new HtmlParser();
        using var document = parser.ParseDocument(html);
        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            AddHostFromToken(anchor.GetAttribute("href"), hosts);
        }
    }

    private static void AddHostsFromText(string html, IReadOnlyList<string> tlds, ISet<string> hosts)
    {
        var parser = new HtmlParser();
        using var document = parser.ParseDocument(html);
        var text = document.Body?.TextContent ?? html;
        AddHostsFromMatches(SchemeUrlRegex, text, hosts);
        AddHostsFromMatches(WwwUrlRegex, text, hosts);
        AddHostsFromMatches(CreateBareHostRegex(tlds), text, hosts);
    }

    private static void AddHostsFromMatches(Regex regex, string text, ISet<string> hosts)
    {
        foreach (Match match in regex.Matches(text))
        {
            AddHostFromToken(match.Value, hosts);
        }
    }

    private static void AddHostFromToken(string? token, ISet<string> hosts)
    {
        var host = HostFromToken(token);
        if (host is not null)
        {
            hosts.Add(host);
        }
    }

    internal static string? HostFromToken(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var value = StripZeroWidth(token.Trim().TrimEnd('.', ',', ';', ')', ']'));
        if (!value.Contains("://", StringComparison.Ordinal) &&
            !value.StartsWith("//", StringComparison.Ordinal))
        {
            value = "http://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri)
            || string.IsNullOrEmpty(uri.Host))
        {
            return null;
        }

        var host = uri.Host.Trim().TrimEnd('.').ToLowerInvariant();
        if (host.StartsWith("www.", StringComparison.Ordinal))
        {
            host = host[4..];
        }

        return host.Length == 0 ? null : host;
    }

    internal static bool IsAllowlisted(string host, IReadOnlyList<string> allowlist)
    {
        foreach (var entry in allowlist)
        {
            var needle = entry.Trim().TrimStart('.').ToLowerInvariant();
            if (needle.Length == 0)
            {
                continue;
            }

            if (host.Equals(needle, StringComparison.Ordinal)
                || host.EndsWith("." + needle, StringComparison.Ordinal))
            {
                return true;
            }
        }

        return false;
    }

    private static string StripZeroWidth(string value)
    {
        if (value.AsSpan().IndexOfAny(ZeroWidth) < 0)
        {
            return value;
        }

        var chars = value.Where(ch => !ZeroWidth.Contains(ch)).ToArray();
        return new string(chars);
    }

    private static Regex CreateBareHostRegex(IReadOnlyList<string> tlds)
    {
        var escaped = tlds
            .Select(tld => Regex.Escape(tld.Trim().TrimStart('.').ToLowerInvariant()))
            .Where(tld => tld.Length > 0)
            .ToArray();
        if (escaped.Length == 0)
        {
            return new Regex("(?!)", RegexOptions.Compiled, RegexDefaults.MatchTimeout);
        }

        var pattern = $@"\b[a-z0-9](?:[a-z0-9-]*[a-z0-9])?\.(?:{string.Join('|', escaped)})\b";
        return new Regex(
            pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexDefaults.MatchTimeout);
    }
}
