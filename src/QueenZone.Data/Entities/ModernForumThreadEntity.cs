using System.Diagnostics.CodeAnalysis;

namespace QueenZone.Data.Entities;

[ExcludeFromCodeCoverage]
public sealed class ModernForumThreadEntity
{
    public long Id { get; set; }

    public int LegacyTopicId { get; set; }

    public int LegacyForumId { get; set; }

    public int CategoryId { get; set; }

    public string Title { get; set; } = string.Empty;

    public int? StartedByLegacyUserId { get; set; }

    public string StartedByDisplayName { get; set; } = string.Empty;

    public DateTime? StartedAt { get; set; }

    public DateTime? LastActivityAt { get; set; }

    public int ReplyCount { get; set; }

    public bool IsSticky { get; set; }

    public bool IsLegacyTopicStarter { get; set; }

    public byte LegacyDiscography { get; set; }

    public bool? StartedByUserValidated { get; set; }

    /// <summary>
    /// True when the topic starter has been suspended. Hidden topics are excluded from every
    /// public forum read surface while the row remains available for reinstatement.
    /// </summary>
    public bool IsHidden { get; set; }

    /// <summary>UTC time the content was held for moderation.</summary>
    public DateTime? HeldAt { get; set; }

    /// <summary>UTC time the held content was rejected.</summary>
    public DateTime? RejectedAt { get; set; }

    public string? StarterAttachment { get; set; }

    public string? StarterFileSize { get; set; }

    public int StarterAttachCount { get; set; }

    public DateTime ImportedAt { get; set; }

    public DateTime UpdatedAt { get; set; }

    public ModernForumCategoryEntity? Category { get; set; }
}
