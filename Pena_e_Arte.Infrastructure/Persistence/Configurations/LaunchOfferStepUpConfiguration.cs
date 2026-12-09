using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>S5b: launch-offer subscribers' moves to the standard price. No tenant query filter (platform scope, like
/// subscriptions and pok_upgrades).</summary>
public class LaunchOfferStepUpConfiguration : IEntityTypeConfiguration<LaunchOfferStepUp>
{
    public void Configure(EntityTypeBuilder<LaunchOfferStepUp> builder)
    {
        builder.ToTable("launch_offer_step_ups");
        builder.HasKey(s => s.Id).HasName("pk_launch_offer_step_ups");

        builder.Property(s => s.State).HasConversion<string>().HasMaxLength(20).IsRequired();
        builder.Property(s => s.PokSubscriptionId).HasMaxLength(64).IsRequired();
        builder.Property(s => s.StandardAmount).HasPrecision(10, 2);
        builder.Property(s => s.Currency).HasMaxLength(3).IsRequired();
        builder.Property(s => s.Outcome).HasMaxLength(64);

        // One row per subscription: the notice is recorded once and the move happens once.
        builder.HasIndex(s => s.SubscriptionId).IsUnique().HasDatabaseName("ix_launch_offer_step_ups_subscription_id");
        builder.HasIndex(s => s.State).HasDatabaseName("ix_launch_offer_step_ups_state");
        builder.HasIndex(s => s.StudioId).HasDatabaseName("ix_launch_offer_step_ups_studio_id");

        builder.HasOne(s => s.Subscription).WithMany().HasForeignKey(s => s.SubscriptionId)
               .HasConstraintName("fk_launch_offer_step_ups_subscriptions").OnDelete(DeleteBehavior.Cascade);
    }
}
