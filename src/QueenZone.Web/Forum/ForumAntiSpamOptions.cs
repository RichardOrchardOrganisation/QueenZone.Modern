namespace QueenZone.Web;

public enum ForumHoldMode { Off, Links, All }

public sealed class ForumAntiSpamOptions
{
    public const string SectionName = "Forum:AntiSpam";

    public ForumNewMemberLimits NewMember { get; set; } = new();

    public ForumEstablishedLimits Established { get; set; } = new();
}

public class ForumMemberLimits
{
    public int MaxPostsPerMinute { get; set; }
    public int MaxPostsPer10Minutes { get; set; }
    public int MaxPostsPerHour { get; set; }
}

public sealed class ForumNewMemberLimits : ForumMemberLimits
{
    public ForumNewMemberLimits()
    {
        MaxPostsPerMinute = 2;
        MaxPostsPer10Minutes = 4;
        MaxPostsPerHour = 10;
    }

    public int AccountAgeDays { get; set; } = 7;
    public int MinApprovedPosts { get; set; } = 3;

    /// <summary>Counts only posts by new members from that IP.</summary>
    public int MaxPostsPerIp10Minutes { get; set; } = 10;

    /// <summary>Links = default pending Richard's decision between Links and All; consumed by the link-hold PR.</summary>
    public ForumHoldMode HoldMode { get; set; } = ForumHoldMode.Links;
}

public sealed class ForumEstablishedLimits : ForumMemberLimits
{
    public ForumEstablishedLimits()
    {
        MaxPostsPerMinute = ForumPostRateLimiter.MaxPostsPerMinute;
        MaxPostsPer10Minutes = 30;
        MaxPostsPerHour = 120;
    }

    /// <summary>Counts every member's posts from that IP, applied to all posts.</summary>
    public int MaxPostsPerIp10Minutes { get; set; } = 30;
}
