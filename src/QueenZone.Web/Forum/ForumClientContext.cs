using System.Net;

namespace QueenZone.Web;

public enum ForumWriteRoute { Web, Api }

public sealed record ForumClientContext(IPAddress? Ip, ForumWriteRoute Route)
{
    public static ForumClientContext Unknown { get; } = new(null, ForumWriteRoute.Web);
}
