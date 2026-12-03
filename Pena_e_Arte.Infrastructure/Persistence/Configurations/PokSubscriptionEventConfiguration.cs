using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class PokSubscriptionEventConfiguration : IEntityTypeConfiguration<PokSubscriptionEvent>
{
    public void Configure(EntityTypeBuilder<PokSubscriptionEvent> builder)
    {
        builder.ToTable("pok_subscription_events");
        builder.HasKey(e => e.Id).HasName("pk_pok_subscription_events");

        // Limits match the receive handler's envelope check (ReceivePokSubscriptionWebhookHandler).
        builder.Property(e => e.EventId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.EventType).HasMaxLength(64).IsRequired();
        builder.Property(e => e.PokSubscriptionId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.PokPlanId).HasMaxLength(64).IsRequired();
        builder.Property(e => e.SubscriptionStatus).HasMaxLength(32);
        builder.Property(e => e.RawBody).HasColumnType("longtext").IsRequired();
        builder.Property(e => e.LastError).HasMaxLength(255);

        // The deduplication: a retried or resent delivery carries the same event id.
        builder.HasIndex(e => e.EventId).IsUnique().HasDatabaseName("ix_pok_subscription_events_event_id");
        builder.HasIndex(e => new { e.PokSubscriptionId, e.EventCreatedAt })
               .HasDatabaseName("ix_pok_subscription_events_subscription_created");
        builder.HasIndex(e => e.ProcessedAt).HasDatabaseName("ix_pok_subscription_events_processed_at");
    }
}
