using System.Text.Json;

namespace QueenZone.Web.E2E;

internal static class LiveSiteContentApiJsonAssertions
{
    internal const int SamplePageSize = 1;

    private static string PhotoCdnOrigin
    {
        get
        {
            var configuredHost = Environment.GetEnvironmentVariable("E2E_EXPECTED_PHOTO_HOST");
            var host = string.IsNullOrWhiteSpace(configuredHost)
                ? "cdn.queenzone.org"
                : configuredHost.Trim().TrimEnd('/');
            return $"https://{host}/";
        }
    }

    internal static void AssertPagedEnvelope(JsonElement payload, string path, List<string> failures)
    {
        if (!TryGetArray(payload, "items", out var items))
        {
            failures.Add($"{path}: 'items' must be a JSON array.");
            return;
        }

        AssertPageSelection(payload, path, failures);
        AssertPageTotals(payload, items.GetArrayLength(), path, failures);
    }

    private static void AssertPageSelection(JsonElement payload, string path, List<string> failures)
    {
        if (!HasIntegerValue(payload, "page", 1))
        {
            failures.Add($"{path}: 'page' must be 1.");
        }

        if (!HasIntegerValue(payload, "pageSize", SamplePageSize))
        {
            failures.Add($"{path}: 'pageSize' must be {SamplePageSize}.");
        }
    }

    private static void AssertPageTotals(JsonElement payload, int itemCount, string path, List<string> failures)
    {
        if (!payload.TryGetProperty("totalCount", out var totalCount)
            || totalCount.ValueKind != JsonValueKind.Number)
        {
            failures.Add($"{path}: 'totalCount' must be a number.");
        }
        else if (totalCount.GetInt32() < itemCount)
        {
            failures.Add($"{path}: 'totalCount' must be >= items.Length.");
        }

        if (!payload.TryGetProperty("totalPages", out var totalPages)
            || totalPages.ValueKind != JsonValueKind.Number)
        {
            failures.Add($"{path}: 'totalPages' must be a number.");
        }
    }

    internal static void AssertCdnUrl(JsonElement obj, string name, string path, List<string> failures)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String)
        {
            failures.Add($"{path}: '{name}' must be a CDN URL.");
            return;
        }

        var url = value.GetString();
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith(PhotoCdnOrigin, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{path}: '{name}' must start with {PhotoCdnOrigin}.");
        }
    }

    internal static void AssertOptionalCdnUrl(JsonElement obj, string name, string path, List<string> failures)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
        {
            return;
        }

        if (value.ValueKind != JsonValueKind.String)
        {
            failures.Add($"{path}: '{name}' must be a string or null.");
            return;
        }

        var url = value.GetString();
        if (string.IsNullOrWhiteSpace(url))
        {
            return;
        }

        if (!url.StartsWith(PhotoCdnOrigin, StringComparison.OrdinalIgnoreCase))
        {
            failures.Add($"{path}: '{name}' must start with {PhotoCdnOrigin} when present.");
        }
    }

    internal static void AssertRequiredStrings(
        JsonElement obj,
        IReadOnlyList<string> names,
        string path,
        List<string> failures)
    {
        foreach (var name in names)
        {
            if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
                || string.IsNullOrWhiteSpace(value.GetString()))
            {
                failures.Add($"{path}: '{name}' must be a non-empty string.");
            }
        }
    }

    internal static void AssertString(
        JsonElement obj,
        string name,
        string expected,
        string path,
        List<string> failures)
    {
        if (!obj.TryGetProperty(name, out var value) || value.ValueKind != JsonValueKind.String
            || !string.Equals(value.GetString(), expected, StringComparison.Ordinal))
        {
            failures.Add($"{path}: '{name}' must be '{expected}'.");
        }
    }

    internal static bool TryGetObject(
        JsonElement obj,
        string name,
        string path,
        List<string> failures,
        out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object)
        {
            return true;
        }

        failures.Add($"{path}: '{name}' must be a JSON object.");
        value = default;
        return false;
    }

    internal static bool TryGetPositiveInt(JsonElement obj, string name, out int value)
    {
        value = 0;
        if (!obj.TryGetProperty(name, out var property) || property.ValueKind != JsonValueKind.Number)
        {
            return false;
        }

        if (!property.TryGetInt32(out value) || value <= 0)
        {
            return false;
        }

        return true;
    }

    internal static bool HasOpenApiPath(JsonElement paths, string path) =>
        paths.TryGetProperty(path, out _)
        || paths.TryGetProperty(path.TrimEnd('/') + "/", out _)
        || paths.TryGetProperty(path.TrimEnd('/'), out _);

    internal static bool TryGetArray(JsonElement obj, string name, out JsonElement value) =>
        obj.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Array;

    internal static bool TryGetFirstItem(JsonElement payload, out JsonElement item)
    {
        item = default;
        if (!TryGetArray(payload, "items", out var items) || items.GetArrayLength() == 0)
        {
            return false;
        }

        item = items[0];
        return true;
    }

    private static bool HasIntegerValue(JsonElement obj, string name, int expected) =>
        obj.TryGetProperty(name, out var value)
        && value.ValueKind == JsonValueKind.Number
        && value.GetInt32() == expected;
}
