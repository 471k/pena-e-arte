using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>S4-auto: charges scheduled for a POK period end. No tenant query filter (platform scope, like
/// subscriptions and pok_upgrades).</summary>
public class PokPeriodEndChargeConfiguration : IEntityTypeConfiguration<PokPeriodEndCharge>
{
    public void Configure(EntityTypeBuilder<PokPeriodEndCharge> builder)
    {
        builder.ToTable("pok_period_end_charges");
        builder.HasKey(c => c.Id).HasName("pk_pok_period_end_charges");

        builder.Property(c => c.Kind).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(c => c.PokMerchantId).HasMaxLength(64).IsRequired();
        builder.Property(c => c.SourcePokSubscriptionId).HasMaxLength(64).IsRequired();
        builder.Property(c => c.NewPokSubscriptionId).HasMaxLength(64);
        builder.Property(c => c.Amount).HasPrecision(10, 2);
        builder.Property(c => c.Currency).HasMaxLength(3).IsRequired();
        builder.Property(c => c.Outcome).HasMaxLength(64);

        // The job reads what is due; owner handlers read by studio.
        builder.HasIndex(c => new { c.Status, c.DueAt }).HasDatabaseName("ix_pok_period_end_charges_status_due_at");
        builder.HasIndex(c => new { c.StudioId, c.Status }).HasDatabaseName("ix_pok_period_end_charges_studio_id_status");
        // One row per new POK subscription (null until it is started).
        builder.HasIndex(c => c.NewPokSubscriptionId).IsUnique().HasDatabaseName("ix_pok_period_end_charges_new_pok_subscription_id");

        builder.HasOne(c => c.Subscription).WithMany().HasForeignKey(c => c.SubscriptionId)
               .HasConstraintName("fk_pok_period_end_charges_subscriptions").OnDelete(DeleteBehavior.Cascade);
    }
}
