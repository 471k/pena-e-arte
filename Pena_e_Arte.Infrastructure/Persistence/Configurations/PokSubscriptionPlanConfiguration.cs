using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class PokSubscriptionPlanConfiguration : IEntityTypeConfiguration<PokSubscriptionPlan>
{
    public void Configure(EntityTypeBuilder<PokSubscriptionPlan> builder)
    {
        builder.ToTable("pok_subscription_plans");
        builder.HasKey(p => p.Id).HasName("pk_pok_subscription_plans");

        builder.Property(p => p.BillingInterval).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(p => p.Currency).HasMaxLength(3).IsRequired();
        builder.Property(p => p.Amount).HasPrecision(10, 2);
        builder.Property(p => p.PokMerchantId).HasMaxLength(64).IsRequired();
        builder.Property(p => p.PokPlanId).HasMaxLength(64).IsRequired();
        builder.Property(p => p.WebhookSecretPath).HasMaxLength(255).IsRequired();

        // Every webhook looks its plan up by POK's id.
        builder.HasIndex(p => p.PokPlanId).IsUnique().HasDatabaseName("ix_pok_subscription_plans_pok_plan_id");
        builder.HasIndex(p => new { p.PlanId, p.BillingInterval, p.Currency, p.IsFounding, p.IsLaunchOffer, p.IsActive })
               .HasDatabaseName("ix_pok_subscription_plans_lookup");

        builder.HasOne(p => p.Plan).WithMany().HasForeignKey(p => p.PlanId)
               .HasConstraintName("fk_pok_subscription_plans_plans").OnDelete(DeleteBehavior.Restrict);
    }
}
