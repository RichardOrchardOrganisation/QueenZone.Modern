namespace QueenZone.Web;

public static class ForumHoldReason
{
    public const string Link = "held_link";
    public const string Duplicate = "held_dup";

    public static string Infer(ForumLinkScan scan) =>
        scan.TimedOut || scan.Hosts.Count > 0 ? Link : Duplicate;
}
