using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class StudioBillingDetailsConfiguration : IEntityTypeConfiguration<StudioBillingDetails>
{
    public void Configure(EntityTypeBuilder<StudioBillingDetails> builder)
    {
        builder.ToTable("studio_billing_details");
        builder.HasKey(d => d.Id);

        builder.Property(d => d.BillingName).HasMaxLength(StudioBillingDetails.NameMaxLength).IsRequired();
        builder.Property(d => d.AddressLine).HasMaxLength(StudioBillingDetails.AddressMaxLength).IsRequired();
        builder.Property(d => d.City).HasMaxLength(StudioBillingDetails.CityMaxLength).IsRequired();
        builder.Property(d => d.CountryCode).HasMaxLength(2).IsRequired();
        builder.Property(d => d.Nipt).HasMaxLength(20);
        // Data Protection output (base64url) for a 20-character number is a few hundred characters; TEXT leaves room
        // for a future algorithm change, like InstagramConnection.EncryptedToken.
        builder.Property(d => d.EncryptedPersonalNumber).HasColumnType("TEXT");
        builder.Property(d => d.PersonalNumberLast3).HasMaxLength(3);
        builder.Ignore(d => d.IsComplete);

        // One row per studio.
        builder.HasIndex(d => d.StudioId).IsUnique();

        builder.HasOne<Studio>()
               .WithMany()
               .HasForeignKey(d => d.StudioId)
               .OnDelete(DeleteBehavior.Cascade);
    }
}
