using System.Diagnostics.Metrics;

namespace QueenZone.Web;

public static class ForumAntiSpamTelemetry
{
    private static readonly Meter Meter = new("QueenZone.Forum.AntiSpam");
    private static readonly Counter<long> Decisions = Meter.CreateCounter<long>("forum.antispam.decisions");

    public static void Denied(string reason, ForumWriteRoute route, bool isNew) =>
        Decisions.Add(1,
            new KeyValuePair<string, object?>("reason", reason),
            new KeyValuePair<string, object?>("route", route == ForumWriteRoute.Api ? "api" : "web"),
            new KeyValuePair<string, object?>("tier", isNew ? "new" : "established"));
}
