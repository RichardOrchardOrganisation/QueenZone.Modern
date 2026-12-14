namespace QueenZone.Web;

public readonly record struct ForumMemberContext(
    Guid MemberId,
    DateTime? AccountCreatedAt,
    DateTime? ForumTrustedAt = null);
