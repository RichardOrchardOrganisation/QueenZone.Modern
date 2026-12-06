using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using QueenZone.Data.Entities;

namespace QueenZone.Data.Configurations;

public sealed class ForumModerationLogEntityConfiguration : IEntityTypeConfiguration<ForumModerationLogEntity>
{
    public void Configure(EntityTypeBuilder<ForumModerationLogEntity> builder)
    {
        builder.ToTable("ForumModerationLog");
        builder.HasKey(log => log.Id);
        builder.Property(log => log.Action).HasMaxLength(50).IsRequired();
        builder.Property(log => log.Result).HasMaxLength(50).IsRequired();
        builder.Property(log => log.ActorEmail).HasMaxLength(256).IsRequired();
        builder.Property(log => log.OccurredAt).IsRequired();
        builder.Property(log => log.Details).HasMaxLength(2000);
        builder.HasIndex(log => new { log.PostId, log.OccurredAt })
            .IsDescending(false, true)
            .HasDatabaseName("IX_ForumModerationLog_PostId_OccurredAt");
        builder.HasIndex(log => log.OccurredAt)
            .IsDescending()
            .HasDatabaseName("IX_ForumModerationLog_OccurredAt");
    }
}
