using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>RUN17: the admin's record of a fiscal invoice issued on SelfCare (or not needed). Platform scope.</summary>
public class FiscalInvoiceRecordConfiguration : IEntityTypeConfiguration<FiscalInvoiceRecord>
{
    public void Configure(EntityTypeBuilder<FiscalInvoiceRecord> builder)
    {
        builder.ToTable("fiscal_invoice_records");
        builder.HasKey(r => r.Id).HasName("pk_fiscal_invoice_records");

        builder.Property(r => r.SourceKind).HasConversion<string>().HasMaxLength(32).IsRequired();
        builder.Property(r => r.Nivf).HasMaxLength(FiscalInvoiceRecord.NivfMaxLength);
        builder.Property(r => r.NotNeededReason).HasMaxLength(FiscalInvoiceRecord.NotNeededReasonMaxLength);
        builder.Property(r => r.BuyerName).HasMaxLength(StudioBillingDetails.NameMaxLength);
        builder.Property(r => r.BuyerAddress).HasMaxLength(StudioBillingDetails.AddressMaxLength + StudioBillingDetails.CityMaxLength + 8);
        builder.Property(r => r.BuyerNipt).HasMaxLength(10);
        builder.Property(r => r.BuyerPersonalNumberLast3).HasMaxLength(3);

        builder.HasIndex(r => r.SourceId).IsUnique().HasDatabaseName("ix_fiscal_invoice_records_source_id");
        builder.HasIndex(r => r.StudioId).HasDatabaseName("ix_fiscal_invoice_records_studio_id");
    }
}
