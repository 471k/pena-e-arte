using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Enums;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class StudioConfiguration : IEntityTypeConfiguration<Studio>
{
    public void Configure(EntityTypeBuilder<Studio> builder)
    {
        builder.ToTable("studios");
        builder.HasKey(s => s.Id).HasName("pk_studios");

        builder.Property(s => s.Name).HasMaxLength(200).IsRequired();
        builder.Property(s => s.Slug).HasMaxLength(100).IsRequired();
        builder.Property(s => s.City).HasMaxLength(100).IsRequired();
        builder.Property(s => s.OwnerEmail).HasMaxLength(256).IsRequired();
        builder.Property(s => s.Description).HasMaxLength(1000);
        builder.Property(s => s.CoverImageUrl).HasMaxLength(500);
        builder.Property(s => s.LogoUrl).HasMaxLength(500);
        builder.Property(s => s.StorageUsageBytes).HasDefaultValue(0L);
        builder.Property(s => s.Nipt).HasMaxLength(10);
        builder.Property(s => s.AddressLine1).HasMaxLength(300);
        builder.Property(s => s.AddressLine2).HasMaxLength(150);
        builder.Property(s => s.PostalCode).HasMaxLength(20);
        builder.Property(s => s.IsSolo).HasDefaultValue(false);
        builder.Property(s => s.IsPublished).HasDefaultValue(true);
        builder.Property(s => s.ListedOnDiscover).HasDefaultValue(true);
        builder.Property(s => s.Timezone).HasMaxLength(100).HasDefaultValue("Europe/Tirane");
        builder.Property(s => s.PokMerchantId).HasMaxLength(64);
        builder.Property(s => s.CountryCode).HasMaxLength(2).IsFixedLength().IsRequired();
        builder.Property(s => s.Currency).HasMaxLength(3).IsFixedLength().IsRequired();
        builder.Property(s => s.DefaultPayArrangement)
               .HasConversion<string>().HasMaxLength(32).IsRequired()
               .HasDefaultValue(ArtistPayArrangement.Commission);
        builder.Property(s => s.DefaultCommissionRate).HasColumnType("decimal(5,2)");
        builder.Property(s => s.DefaultFlatFeePerSession).HasColumnType("decimal(18,4)");
        // OWNER-DASHBOARD: nullable, no default; null = the setup checklist's booking-page step is still to do.
        builder.Property(s => s.BookingPageSharedAt).IsRequired(false);

        builder.HasIndex(s => s.Slug).IsUnique().HasDatabaseName("ix_studios_slug");
        builder.HasIndex(s => s.IsActive).HasDatabaseName("ix_studios_is_active");
        builder.HasIndex(s => s.PendingReferralCodeId).HasDatabaseName("ix_studios_pending_referral_code_id");

        // Not unique: the business rule is "no two DIFFERENT owners may share a NIPT",
        // not "no two studios may share a NIPT" — the same owner legitimately reuses
        // their NIPT across multiple locations (see NewStudio /
        // UpdateMyStudioHandler). A plain SQL unique index cannot express that
        // conditional exception, so uniqueness is enforced at the application layer;
        // this index exists only to make the handlers' Nipt lookups efficient.
        builder.HasIndex(s => s.Nipt).HasDatabaseName("ix_studios_nipt");
    }
}
