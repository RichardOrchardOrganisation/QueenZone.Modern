namespace QueenZone.Data.Entities;

public sealed class ForumModerationLogEntity
{
    public long Id { get; set; }

    public int PostId { get; set; }

    public int TopicId { get; set; }

    public string Action { get; set; } = string.Empty;

    public string Result { get; set; } = string.Empty;

    public string ActorEmail { get; set; } = string.Empty;

    public DateTimeOffset OccurredAt { get; set; }

    public Guid? AuthorMemberId { get; set; }

    public string? Details { get; set; }
}
