using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.ChangeTracking;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>Lists kept as JSON text in one column. Nobody searches inside them.</summary>
internal static class SupportJsonColumns
{
    public static void HasJsonList<TEntity, TItem>(this PropertyBuilder<List<TItem>> property, EntityTypeBuilder<TEntity> _)
        where TEntity : class
        where TItem : notnull =>
        property.HasConversion(
                list => JsonSerializer.Serialize(list, (JsonSerializerOptions?)null),
                json => JsonSerializer.Deserialize<List<TItem>>(json, (JsonSerializerOptions?)null) ?? new List<TItem>(),
                new ValueComparer<List<TItem>>(
                    (a, b) => a == b || (a != null && b != null && a.SequenceEqual(b)),
                    list => list.Aggregate(0, (hash, item) => HashCode.Combine(hash, item.GetHashCode())),
                    list => list.ToList()))
            .HasColumnType("json")
            .IsRequired();
}

public class SupportArticleConfiguration : IEntityTypeConfiguration<SupportArticle>
{
    public void Configure(EntityTypeBuilder<SupportArticle> builder)
    {
        builder.ToTable("support_articles");
        builder.HasKey(a => a.Id);
        builder.Property(a => a.Slug).HasMaxLength(100).IsRequired();
        builder.Property(a => a.Type).HasMaxLength(20).IsRequired();
        builder.Property(a => a.Status).HasMaxLength(20).IsRequired();
        builder.Property(a => a.Route).HasMaxLength(200);
        builder.Property(a => a.Title).HasMaxLength(200).IsRequired();
        builder.Property(a => a.Keywords).HasJsonList(builder);
        builder.Property(a => a.Related).HasJsonList(builder);
        builder.Property(a => a.Targets).HasJsonList(builder);
        builder.Property(a => a.ContentHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(a => a.Slug).IsUnique();
        // No HasQueryFilter: product text, the same for every studio. Who may read it is SupportArticleAudience.
        builder.HasMany(a => a.Audiences).WithOne().HasForeignKey(x => x.ArticleId).OnDelete(DeleteBehavior.Cascade);
        builder.HasMany(a => a.Sections).WithOne(s => s.Article).HasForeignKey(s => s.ArticleId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SupportArticleAudienceConfiguration : IEntityTypeConfiguration<SupportArticleAudience>
{
    public void Configure(EntityTypeBuilder<SupportArticleAudience> builder)
    {
        builder.ToTable("support_article_audiences");
        builder.HasKey(a => new { a.ArticleId, a.Audience });
        builder.Property(a => a.Audience).HasMaxLength(20);
        builder.HasIndex(a => a.Audience);
    }
}

public class SupportArticleSectionConfiguration : IEntityTypeConfiguration<SupportArticleSection>
{
    public void Configure(EntityTypeBuilder<SupportArticleSection> builder)
    {
        builder.ToTable("support_article_sections");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.Heading).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Title).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Keywords).HasColumnType("text").IsRequired();
        builder.Property(s => s.BodyText).HasColumnType("text").IsRequired();
        builder.Property(s => s.BlocksJson).HasColumnType("json").IsRequired();
        builder.HasIndex(s => new { s.ArticleId, s.Order });
        // The search matches on exactly these four together: MySQL needs an index over the same list of columns.
        builder.HasIndex(s => new { s.Title, s.Heading, s.BodyText, s.Keywords })
            .IsFullText()
            .HasDatabaseName("ft_support_article_sections");
    }
}

public class SupportConversationConfiguration : IEntityTypeConfiguration<SupportConversation>
{
    public void Configure(EntityTypeBuilder<SupportConversation> builder)
    {
        builder.ToTable("support_conversations");
        builder.HasKey(c => c.Id);
        builder.Property(c => c.GuestSessionHash).HasMaxLength(64);
        builder.Property(c => c.Audiences).HasMaxLength(60).IsRequired();
        // No HasQueryFilter: a visitor has no studio. Every read filters by UserId or GuestSessionHash (SupportChats.Of).
        builder.HasIndex(c => c.UserId);
        builder.HasIndex(c => c.GuestSessionHash);
        builder.HasIndex(c => c.ExpiresAt);
        builder.HasMany(c => c.Messages).WithOne().HasForeignKey(m => m.ConversationId).OnDelete(DeleteBehavior.Cascade);
    }
}

public class SupportMessageConfiguration : IEntityTypeConfiguration<SupportMessage>
{
    public void Configure(EntityTypeBuilder<SupportMessage> builder)
    {
        builder.ToTable("support_messages");
        builder.HasKey(m => m.Id);
        builder.Property(m => m.Sender).HasMaxLength(20).IsRequired();
        builder.Property(m => m.Text).HasColumnType("text").IsRequired();
        builder.Property(m => m.Outcome).HasMaxLength(20);
        builder.Property(m => m.SensitiveCategory).HasMaxLength(80);
        builder.Property(m => m.CitedSectionIds).HasJsonList(builder);
        builder.Property(m => m.Route).HasMaxLength(200);
        builder.Property(m => m.SuggestedRoute).HasMaxLength(200);
        builder.Property(m => m.SuggestedTarget).HasMaxLength(100);
        builder.Property(m => m.PromptVersion).HasMaxLength(30);
        builder.Property(m => m.ScreenshotKey).HasMaxLength(500);
        builder.HasIndex(m => new { m.ConversationId, m.Number });
        builder.HasIndex(m => m.ExpiresAt);
    }
}

public class SupportScreenshotConfiguration : IEntityTypeConfiguration<SupportScreenshot>
{
    public void Configure(EntityTypeBuilder<SupportScreenshot> builder)
    {
        builder.ToTable("support_screenshots");
        builder.HasKey(s => s.Id);
        builder.Property(s => s.GuestSessionHash).HasMaxLength(64);
        builder.Property(s => s.ImageUrl).HasMaxLength(500).IsRequired();
        // No HasQueryFilter, like the chats above: every read filters by UserId or GuestSessionHash (SupportChats.Of).
        builder.HasIndex(s => s.UserId);
        builder.HasIndex(s => s.GuestSessionHash);
        builder.HasIndex(s => s.ExpiresAt);
    }
}

public class SupportQuotaUsageConfiguration : IEntityTypeConfiguration<SupportQuotaUsage>
{
    public void Configure(EntityTypeBuilder<SupportQuotaUsage> builder)
    {
        builder.ToTable("support_quota_usages");
        builder.HasKey(q => new { q.PoolKey, q.Period });
        builder.Property(q => q.PoolKey).HasMaxLength(60);
        builder.Property(q => q.Period).HasMaxLength(7);
    }
}

public class SupportDailyStatConfiguration : IEntityTypeConfiguration<SupportDailyStat>
{
    public void Configure(EntityTypeBuilder<SupportDailyStat> builder)
    {
        builder.ToTable("support_daily_stats");
        builder.HasKey(s => new { s.Date, s.Audience });
        builder.Property(s => s.Audience).HasMaxLength(20);
        // Six decimals: one answer costs a few hundredths of a cent.
        builder.Property(s => s.CostUsd).HasPrecision(14, 6);
    }
}

public class SupportAdminAccessLogConfiguration : IEntityTypeConfiguration<SupportAdminAccessLog>
{
    public void Configure(EntityTypeBuilder<SupportAdminAccessLog> builder)
    {
        builder.ToTable("support_admin_access_logs");
        builder.HasKey(l => l.Id);
        builder.Property(l => l.Reason).HasMaxLength(SupportAdminAccessLog.MaxReasonLength).IsRequired();
        // No HasQueryFilter: a child of FeedbackReport, which has none. Read through the request it belongs to.
        builder.HasOne<FeedbackReport>().WithMany(r => r.ChatReads).HasForeignKey(l => l.FeedbackReportId).OnDelete(DeleteBehavior.Cascade);
    }
}
