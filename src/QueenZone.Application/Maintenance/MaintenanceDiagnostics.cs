using System.Data.Common;

namespace QueenZone.Application;

public static class MaintenanceDiagnostics
{
    public static string RedactSecrets(string text, Func<string, string?> readVariable)
    {
        var secrets = new List<string>();
        AddConnectionSecrets(secrets, readVariable("ConnectionStrings__QueenZoneLegacy"));
        AddConnectionSecrets(secrets, readVariable("ConnectionStrings__BlobStorage"));
        if (readVariable("BWS_ACCESS_TOKEN") is { Length: > 0 } token)
        {
            secrets.Add(token);
        }

        foreach (var secret in secrets.OrderByDescending(value => value.Length))
        {
            text = text.Replace(secret, "[redacted]", StringComparison.Ordinal);
        }

        return text;
    }

    private static void AddConnectionSecrets(List<string> secrets, string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return;
        }

        secrets.Add(value);
        try
        {
            var connection = new DbConnectionStringBuilder { ConnectionString = value };
            foreach (var key in new[] { "Password", "Pwd", "AccountKey" })
            {
                if (connection.TryGetValue(key, out var component) && component is string { Length: > 0 } secret)
                {
                    secrets.Add(secret);
                }
            }
        }
        catch (ArgumentException)
        {
            // Preserve the original failure and redact the full malformed setting.
        }
    }
}
