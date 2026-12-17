using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class SubscriptionRevenueEventConfiguration : IEntityTypeConfiguration<SubscriptionRevenueEvent>
{
    public void Configure(EntityTypeBuilder<SubscriptionRevenueEvent> builder)
    {
        builder.ToTable("subscription_revenue_events");
        builder.HasKey(e => e.Id).HasName("pk_subscription_revenue_events");

        builder.Property(e => e.Type).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(e => e.Interval).HasConversion<string>().HasMaxLength(32);
        builder.Property(e => e.MrrBefore).HasPrecision(10, 2);
        builder.Property(e => e.MrrAfter).HasPrecision(10, 2);
        // The default is for rows written without it: those older than the column, and those an older app version
        // writes while a deploy is under way. Every one of them is in euros.
        builder.Property(e => e.Currency).HasMaxLength(3).IsRequired().HasDefaultValue("eur");
        builder.Property(e => e.PreviousCurrency).HasMaxLength(3);
        builder.Property(e => e.Source).HasMaxLength(100).IsRequired();
        // RUN18 add-on: nullable, no default (null = not recorded; a default would invent a payment method).
        builder.Property(e => e.PaymentMethod).HasConversion<string>().HasMaxLength(20);
        builder.Property(e => e.StripeEventId).HasMaxLength(255);
        builder.Property(e => e.IdempotencyKey).HasMaxLength(128);

        builder.HasIndex(e => e.SubscriptionId).HasDatabaseName("ix_subscription_revenue_events_subscription_id");
        builder.HasIndex(e => e.OccurredAt).HasDatabaseName("ix_subscription_revenue_events_occurred_at");

        // MySQL/EF Core don't support a filtered unique index the way SQL Server does, so this is
        // a plain unique index — every row needs a non-null StripeEventId. Non-webhook sources get
        // a deterministic synthetic key from RevenueEventRecorder so it still does useful work.
        builder.HasIndex(e => e.StripeEventId).IsUnique()
               .HasDatabaseName("ix_subscription_revenue_events_stripe_event_id");

        // PB8: null on rows older than the key (MySQL allows any number of nulls in a unique index).
        builder.HasIndex(e => e.IdempotencyKey).IsUnique()
               .HasDatabaseName(RevenueLedgerIdempotency.IndexName);

        builder.HasOne<Subscription>().WithMany().HasForeignKey(e => e.SubscriptionId)
               .HasConstraintName("fk_subscription_revenue_events_subscriptions").OnDelete(DeleteBehavior.Cascade);
    }
}
