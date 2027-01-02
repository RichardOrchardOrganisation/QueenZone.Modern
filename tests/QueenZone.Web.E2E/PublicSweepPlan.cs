namespace QueenZone.Web.E2E;

internal static class PublicSweepPlan
{
    public static readonly IReadOnlyDictionary<string, string> Required = new Dictionary<string, string>
    {
        ["/timeline"] = "#qz-htl-filterbar [data-filter=all]",
        ["/trivia"] = ".qz-trivia__text, p:text-is('No trivia facts have been published yet.')",
        ["/freddie-mercury-tribute"] = ".qz-tribute-row__thought, p:text-is('No Freddie Mercury tributes are available yet.')",
        ["/discography/rare-discography"] = ".qz-table tbody a, p:text-is('No rare discography posts are available yet.')",
    };

    private static readonly string[] StaticRoutes =
    [
        "/about", "/contact", "/privacy", "/terms", "/data-deletion", "/search", "/links",
        "/news", "/articles", "/photography", "/forum", "/fan-performances",
    ];

    public static Dictionary<string, string> Build(IReadOnlyDictionary<string, IReadOnlyList<string>> sections)
    {
        var plan = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var path in Required.Keys.Concat(StaticRoutes))
            plan.Add(path, "required");
        foreach (var (section, paths) in sections)
        {
            foreach (var path in paths)
                plan.TryAdd(SafePath(path).TrimEnd('/') is { Length: > 0 } key ? key : "/", section);
        }
        return plan;
    }

    public static IEnumerable<string> Missing(IEnumerable<string> planned, IEnumerable<string> visited) =>
        planned.Except(visited, StringComparer.OrdinalIgnoreCase);

    public static string SafePath(string value)
    {
        if (!value.StartsWith('/'))
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https")
                || uri.UserInfo.Length > 0 || uri.Fragment.Length > 0 ||
                !(uri.IsLoopback || uri.Host is "www.queenzone.org" or "queenzone.org" or "dev.queenzone.org"))
                throw new FormatException("Unexpected sitemap origin.");
            value = uri.PathAndQuery;
        }

        var path = Uri.UnescapeDataString(value.Split('?')[0]);
        if (path.Contains("//", StringComparison.Ordinal) || path.Contains('\\') || value.Contains('#')
            || path.Split('/').Any(s => s is "." or "..") || path.Any(char.IsControl)
            || path.Split('/').ElementAtOrDefault(1)?.ToLowerInvariant() is "admin" or "account" or "api" or "messages" or "submit")
            throw new FormatException("Unsafe public sitemap path.");
        return value;
    }
}
