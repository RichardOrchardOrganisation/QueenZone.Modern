namespace QueenZone.Web;

public enum ForumHoldMode { Off, Links, All }

public sealed class ForumAntiSpamOptions
{
    public const string SectionName = "Forum:AntiSpam";

    public ForumNewMemberLimits NewMember { get; set; } = new();

    public ForumEstablishedLimits Established { get; set; } = new();

    public ForumSignupLimits Signup { get; set; } = new();

    public string[] LinkHostAllowlist { get; set; } =
    [
        "queenzone.org",
        "youtube.com",
        "youtu.be",
        "wikipedia.org",
        "spotify.com",
        "music.apple.com",
        "imdb.com",
        "bbc.co.uk",
        "discogs.com",
        "setlist.fm",
        "queenonline.com",
    ];

    public string[] LinkTlds { get; set; } =
    [
        "com", "net", "org", "io", "ai", "xyz", "shop", "online", "site", "app", "info", "biz", "click", "ru",
    ];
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

    /// <summary>Non-allowlisted hosts in a post before it is held. 0 means any link.</summary>
    public int MaxLinksPerPost { get; set; }

    /// <summary>Links = default pending Richard's decision between Links and All.</summary>
    public ForumHoldMode HoldMode { get; set; } = ForumHoldMode.Links;

    /// <summary>
    /// Rule A: a new member with zero approved posts who makes this many
    /// non-allowlisted link posts (including held and hidden) is auto-suspended.
    /// </summary>
    public int RuleALinkPosts { get; set; } = 3;

    /// <summary>Rolling window for <see cref="RuleALinkPosts"/>.</summary>
    public int RuleAWindowMinutes { get; set; } = 30;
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

    /// <summary>Non-allowlisted hosts in a post before anyone is held.</summary>
    public int MaxLinksPerPost { get; set; } = 10;
}

public sealed class ForumSignupLimits
{
    /// <summary>New accounts from one client IP (IPv6 grouped by /64) per rolling hour.</summary>
    public int MaxAccountsPerIpPerHour { get; set; } = 3;

    /// <summary>New accounts from one client IP (IPv6 grouped by /64) per rolling day.</summary>
    public int MaxAccountsPerIpPerDay { get; set; } = 8;
}
