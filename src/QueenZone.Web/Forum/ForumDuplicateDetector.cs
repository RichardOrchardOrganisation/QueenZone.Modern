using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Extensions.Options;
using QueenZone.Data;

namespace QueenZone.Web;

public enum ForumDuplicateKind
{
    None,
    Exact,
    Near,
    LinkHostReuse,
}

public readonly record struct ForumDuplicateDecision(ForumDuplicateKind Kind)
{
    public bool ShouldHold => Kind is ForumDuplicateKind.Near or ForumDuplicateKind.LinkHostReuse;

    public static ForumDuplicateDecision None { get; } = new(ForumDuplicateKind.None);

    public static ForumDuplicateDecision Exact { get; } = new(ForumDuplicateKind.Exact);

    public static ForumDuplicateDecision Near { get; } = new(ForumDuplicateKind.Near);

    public static ForumDuplicateDecision LinkHostReuse { get; } = new(ForumDuplicateKind.LinkHostReuse);
}

public sealed partial class ForumDuplicateDetector(
    IForumWriteRepository writes,
    IOptions<ForumAntiSpamOptions> optionsAccessor,
    ForumLinkExtractor extractor)
{
    public const int MinNormalizedLength = 20;

    public const int RecentPostLimit = 20;

    public const double NearJaccardThreshold = 0.80;

    public static readonly TimeSpan ExactWindow = TimeSpan.FromMinutes(10);

    public static readonly TimeSpan NearWindow = TimeSpan.FromMinutes(60);

    public static readonly TimeSpan LinkHostReuseWindow = TimeSpan.FromHours(24);

    public async Task<ForumDuplicateDecision> EvaluateCreateAsync(
        Guid memberId,
        string sanitizedBody,
        bool isNew,
        DateTimeOffset now,
        CancellationToken cancellationToken = default)
    {
        var normalized = Normalize(sanitizedBody);
        if (normalized.Length < MinNormalizedLength)
        {
            return ForumDuplicateDecision.None;
        }

        var recent = await writes.ListRecentPostsByMemberAsync(
            memberId, now - LinkHostReuseWindow, RecentPostLimit, cancellationToken);
        if (recent.Count == 0)
        {
            return ForumDuplicateDecision.None;
        }

        var hash = Hash(normalized);
        if (HasExactMatch(hash, recent, now))
        {
            return ForumDuplicateDecision.Exact;
        }

        if (!isNew || optionsAccessor.Value.NewMember.HoldMode == ForumHoldMode.Off)
        {
            return ForumDuplicateDecision.None;
        }

        if (HasNearMatch(normalized, recent, now))
        {
            return ForumDuplicateDecision.Near;
        }

        return ReusesHost(extractor.ScanNonAllowlistedHosts(sanitizedBody), recent.Select(post =>
            extractor.ScanNonAllowlistedHosts(post.Body)))
            ? ForumDuplicateDecision.LinkHostReuse
            : ForumDuplicateDecision.None;
    }

    internal static string Normalize(string? html)
    {
        if (string.IsNullOrWhiteSpace(html))
        {
            return string.Empty;
        }

        var plain = HtmlTags.Pattern().Replace(html, " ");
        plain = WebUtility.HtmlDecode(plain).ToLowerInvariant();
        plain = SchemeOrWww().Replace(plain, string.Empty);
        return Punctuation().Replace(plain, " ").Trim();
    }

    internal static string Hash(string normalized) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(normalized)));

    internal static double Jaccard(IReadOnlySet<string> left, IReadOnlySet<string> right)
    {
        if (left.Count == 0 || right.Count == 0)
        {
            return 0;
        }

        var intersection = 0;
        foreach (var item in left)
        {
            if (right.Contains(item))
            {
                intersection++;
            }
        }

        return (double)intersection / (left.Count + right.Count - intersection);
    }

    internal static HashSet<string> WordShingles(string normalized)
    {
        var words = normalized.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var shingles = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i <= words.Length - 3; i++)
        {
            shingles.Add(string.Concat(words[i], " ", words[i + 1], " ", words[i + 2]));
        }

        return shingles;
    }

    private static bool HasExactMatch(
        string hash, IReadOnlyList<ForumMemberRecentPost> recent, DateTimeOffset now)
    {
        var cutoff = now - ExactWindow;
        foreach (var post in recent)
        {
            if (post.PostedAt < cutoff)
            {
                continue;
            }

            var previous = Normalize(post.Body);
            if (previous.Length >= MinNormalizedLength && Hash(previous) == hash)
            {
                return true;
            }
        }

        return false;
    }

    private static bool HasNearMatch(
        string normalized, IReadOnlyList<ForumMemberRecentPost> recent, DateTimeOffset now)
    {
        var cutoff = now - NearWindow;
        var current = WordShingles(normalized);
        if (current.Count == 0)
        {
            return false;
        }

        foreach (var post in recent)
        {
            if (post.PostedAt < cutoff)
            {
                continue;
            }

            var previous = Normalize(post.Body);
            if (previous.Length < MinNormalizedLength)
            {
                continue;
            }

            if (Jaccard(current, WordShingles(previous)) >= NearJaccardThreshold)
            {
                return true;
            }
        }

        return false;
    }

    internal static bool ReusesHost(ForumLinkScan current, IEnumerable<ForumLinkScan> previous)
    {
        if (current.TimedOut)
        {
            return true;
        }

        if (current.Hosts.Count == 0)
        {
            return false;
        }

        var hosts = current.Hosts.ToHashSet(StringComparer.Ordinal);
        foreach (var scan in previous)
        {
            if (scan.TimedOut || scan.Hosts.Any(hosts.Contains))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"(?:https?://|(?<![a-z0-9])www\.)", RegexOptions.CultureInvariant)]
    private static partial Regex SchemeOrWww();

    [GeneratedRegex(@"[^a-z0-9]+", RegexOptions.CultureInvariant)]
    private static partial Regex Punctuation();
}
