using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>W1 S4c: upgrades of POK card plans. No tenant query filter (platform scope, like subscriptions).</summary>
public class PokUpgradeConfiguration : IEntityTypeConfiguration<PokUpgrade>
{
    public void Configure(EntityTypeBuilder<PokUpgrade> builder)
    {
        builder.ToTable("pok_upgrades");
        builder.HasKey(u => u.Id).HasName("pk_pok_upgrades");

        builder.Property(u => u.Status).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(u => u.PokMerchantId).HasMaxLength(64).IsRequired();
        builder.Property(u => u.PokSubscriptionId).HasMaxLength(64).IsRequired();
        builder.Property(u => u.ReplacedPokMerchantId).HasMaxLength(64).IsRequired();
        builder.Property(u => u.ReplacedPokSubscriptionId).HasMaxLength(64).IsRequired();
        builder.Property(u => u.RefundAmount).HasPrecision(10, 2);
        builder.Property(u => u.RefundCurrency).HasMaxLength(3).IsRequired();
        builder.Property(u => u.RefundRule).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(u => u.MonthlyReferencePrice).HasPrecision(10, 2);

        // The new subscription identifies its upgrade (the return page, the webhook job): one row per POK subscription.
        builder.HasIndex(u => u.PokSubscriptionId).IsUnique().HasDatabaseName("ix_pok_upgrades_pok_subscription_id");
        builder.HasIndex(u => new { u.StudioId, u.Status }).HasDatabaseName("ix_pok_upgrades_studio_id_status");

        builder.HasOne(u => u.Subscription).WithMany().HasForeignKey(u => u.SubscriptionId)
               .HasConstraintName("fk_pok_upgrades_subscriptions").OnDelete(DeleteBehavior.Cascade);
    }
}
