using System.Buffers;
using System.Collections.Concurrent;
using System.Text.RegularExpressions;
using AngleSharp.Dom;
using AngleSharp.Html.Parser;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public readonly record struct ForumLinkScan(IReadOnlyList<string> Hosts, bool TimedOut);

public sealed class ForumLinkExtractor(IOptions<ForumAntiSpamOptions> optionsAccessor)
{
    internal const string UnresolvedHost = "!";

    internal const int UnresolvedHostKeyMaxLength = 200;

    private static readonly SearchValues<char> ZeroWidth = SearchValues.Create(
        "\u200B\u200C\u200D\uFEFF\u2060\u180E");

    private static readonly ConcurrentDictionary<string, Regex> BareHostRegexes = new(StringComparer.Ordinal);

    private static readonly Regex SchemeUrlRegex = new(
        @"https?://[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexDefaults.MatchTimeout);

    private static readonly Regex WwwUrlRegex = new(
        @"www\.[^\s<>""']+",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
        RegexDefaults.MatchTimeout);

    public IReadOnlyList<string> ExtractNonAllowlistedHosts(string? html) =>
        ScanNonAllowlistedHosts(html).Hosts;

    public ForumLinkScan ScanNonAllowlistedHosts(string? html)
    {
        var options = optionsAccessor.Value;
        return CatchTimeout(() => ExtractHosts(html, options.LinkTlds)
            .Where(host => !IsAllowlisted(host, options.LinkHostAllowlist))
            .ToList());
    }

    internal static ForumLinkScan CatchTimeout(Func<IReadOnlyList<string>> scan)
    {
        try
        {
            return new ForumLinkScan(scan(), TimedOut: false);
        }
        catch (RegexMatchTimeoutException)
        {
            return new ForumLinkScan([UnresolvedHost], TimedOut: true);
        }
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
        CollectHosts(text, GetBareHostRegex(tlds), hosts);
        return [.. hosts];
    }

    private static void CollectHosts(string html, Regex bareHostRegex, ISet<string> hosts)
    {
        var parser = new HtmlParser();
        using var document = parser.ParseDocument(html);
        if (document.Body is null)
        {
            AddHostsFromTextNode(html, bareHostRegex, hosts);
            return;
        }

        foreach (var anchor in document.QuerySelectorAll("a[href]"))
        {
            AddHref(anchor.GetAttribute("href"), hosts);
        }

        CollectTextNodes(document.Body, bareHostRegex, hosts);
    }

    private static void CollectTextNodes(INode node, Regex bareHostRegex, ISet<string> hosts)
    {
        foreach (var child in node.ChildNodes)
        {
            if (child is IText text)
            {
                AddHostsFromTextNode(text.Data, bareHostRegex, hosts);
            }
            else
            {
                CollectTextNodes(child, bareHostRegex, hosts);
            }
        }
    }

    private static void AddHref(string? href, ISet<string> hosts)
    {
        if (string.IsNullOrWhiteSpace(href))
        {
            return;
        }

        var normalized = NormalizeToken(href);
        if (normalized.Length == 0 || IsIgnorableHref(normalized))
        {
            return;
        }

        hosts.Add(TryParseHost(normalized) ?? UnresolvedHostKey(normalized));
    }

    internal static bool IsIgnorableHref(string href) =>
        UgcHtml.IsInternalHref(href)
        || href.StartsWith('#')
        || href.StartsWith('?');

    private static void AddHostsFromTextNode(string text, Regex bareHostRegex, ISet<string> hosts)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return;
        }

        var covered = new List<(int Start, int End)>();
        AddUrlMatches(SchemeUrlRegex, text, hosts, covered);
        AddUrlMatches(WwwUrlRegex, text, hosts, covered);
        foreach (Match match in bareHostRegex.Matches(text))
        {
            if (IsCovered(match.Index, match.Length, covered))
            {
                continue;
            }

            AddHostFromToken(match.Value, hosts);
        }
    }

    private static void AddUrlMatches(
        Regex regex, string text, ISet<string> hosts, List<(int Start, int End)> covered)
    {
        foreach (Match match in regex.Matches(text))
        {
            AddHostFromToken(match.Value, hosts);
            covered.Add((match.Index, match.Index + match.Length));
        }
    }

    private static bool IsCovered(int start, int length, List<(int Start, int End)> covered)
    {
        var end = start + length;
        foreach (var range in covered)
        {
            if (start >= range.Start && end <= range.End)
            {
                return true;
            }
        }

        return false;
    }

    private static void AddHostFromToken(string? token, ISet<string> hosts)
    {
        var host = TryParseHost(token);
        if (host is not null)
        {
            hosts.Add(host);
        }
    }

    internal static string UnresolvedHostKey(string href)
    {
        var key = NormalizeToken(href).ToLowerInvariant();
        if (key.Length > UnresolvedHostKeyMaxLength)
        {
            key = key[..UnresolvedHostKeyMaxLength];
        }

        return UnresolvedHost + key;
    }

    internal static string? HostFromToken(string? token) => TryParseHost(token);

    internal static string? TryParseHost(string? token)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return null;
        }

        var value = NormalizeToken(token).TrimEnd('.', ',', ';', ')', ']');
        if (value.Length == 0)
        {
            return null;
        }

        value = value.Replace('\\', '/');
        value = EnsureAbsoluteHttpUrl(value);
        if (!TryCreateAbsolute(value, out var uri))
        {
            value = PercentDecodeAuthority(value);
            if (!TryCreateAbsolute(value, out uri))
            {
                return null;
            }
        }

        return CanonicalHost(uri);
    }

    private static bool TryCreateAbsolute(string value, out Uri uri) =>
        Uri.TryCreate(value, UriKind.Absolute, out uri!);

    private static string PercentDecodeAuthority(string value)
    {
        var schemeSep = value.IndexOf("://", StringComparison.Ordinal);
        if (schemeSep < 0)
        {
            return UnescapeHostLabel(value);
        }

        var start = schemeSep + 3;
        var rest = value.AsSpan(start);
        var slash = rest.IndexOfAny("/?#");
        var authorityLength = slash < 0 ? rest.Length : slash;
        var authority = value.Substring(start, authorityLength);
        var at = authority.LastIndexOf('@');
        var hostPart = at >= 0 ? authority[(at + 1)..] : authority;
        var userinfo = at >= 0 ? authority[..(at + 1)] : string.Empty;
        return string.Concat(
            value.AsSpan(0, start), userinfo, UnescapeHostLabel(hostPart), value.AsSpan(start + authorityLength));
    }

    private static string UnescapeHostLabel(string host)
    {
        var dotted = host.Replace("%2E", ".", StringComparison.OrdinalIgnoreCase);
        try
        {
            return Uri.UnescapeDataString(dotted);
        }
        catch (UriFormatException)
        {
            return dotted;
        }
    }

    private static string EnsureAbsoluteHttpUrl(string value)
    {
        if (value.StartsWith("//", StringComparison.Ordinal))
        {
            return "http:" + value;
        }

        var colon = value.IndexOf(':');
        if (colon <= 0)
        {
            return "http://" + value;
        }

        if (colon + 2 < value.Length && value[colon + 1] == '/' && value[colon + 2] == '/')
        {
            return value;
        }

        if (!IsSchemePrefix(value.AsSpan(0, colon)))
        {
            return "http://" + value;
        }

        return value[colon + 1] == '/'
            ? string.Concat(value.AsSpan(0, colon + 1), "/", value.AsSpan(colon + 1))
            : string.Concat(value.AsSpan(0, colon + 1), "//", value.AsSpan(colon + 1));
    }

    private static bool IsSchemePrefix(ReadOnlySpan<char> scheme)
    {
        foreach (var character in scheme)
        {
            if (!char.IsAsciiLetterOrDigit(character) && character is not '+' and not '-' and not '.')
            {
                return false;
            }
        }

        return scheme.Length > 0;
    }

    private static string? CanonicalHost(Uri uri)
    {
        var raw = uri.IdnHost;
        if (string.IsNullOrEmpty(raw))
        {
            raw = uri.Host;
        }

        if (string.IsNullOrEmpty(raw))
        {
            return null;
        }

        string decoded;
        try
        {
            decoded = Uri.UnescapeDataString(raw);
        }
        catch (UriFormatException)
        {
            decoded = raw;
        }

        var host = decoded.Trim().TrimEnd('.').ToLowerInvariant();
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

    internal static string NormalizeToken(string value)
    {
        var withoutZeroWidth = StripZeroWidth(value);
        if (withoutZeroWidth.AsSpan().IndexOfAnyExceptInRange('\u0020', '\u007e') < 0
            && withoutZeroWidth.AsSpan().IndexOf('\u007f') < 0)
        {
            return withoutZeroWidth.Trim();
        }

        var chars = withoutZeroWidth.Where(ch => ch > '\u001f' && ch != '\u007f').ToArray();
        return new string(chars).Trim();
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

    private static Regex GetBareHostRegex(IReadOnlyList<string> tlds)
    {
        var key = string.Join('\n', tlds
            .Select(tld => tld.Trim().TrimStart('.').ToLowerInvariant())
            .Where(tld => tld.Length > 0)
            .OrderBy(tld => tld, StringComparer.Ordinal));
        return BareHostRegexes.GetOrAdd(key, static (_, list) => CreateBareHostRegex(list), tlds);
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

        // Lookbehind plus inner-atomic labels: dotted a.a.a… stays linear, but
        // the repetition can yield a trailing "label." so "evil.com." still matches.
        var pattern =
            $@"(?<![a-z0-9.-])(?>[a-z0-9](?>[a-z0-9-]{{0,61}}[a-z0-9])?\.)+(?:{string.Join('|', escaped)})\b";
        return new Regex(
            pattern,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled,
            RegexDefaults.MatchTimeout);
    }
}
