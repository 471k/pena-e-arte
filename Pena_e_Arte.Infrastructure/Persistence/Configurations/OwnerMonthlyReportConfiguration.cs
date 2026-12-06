using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>W6: one row per studio and month (unique), the numbers stored once.</summary>
public class OwnerMonthlyReportConfiguration : TenantEntityConfiguration<OwnerMonthlyReport>
{
    protected override string TableName => "owner_monthly_reports";

    public override void Configure(EntityTypeBuilder<OwnerMonthlyReport> builder)
    {
        base.Configure(builder);

        builder.Property(r => r.Month).HasColumnType("date").IsRequired();
        builder.Property(r => r.DepositsKeptAmount).HasPrecision(12, 2);
        builder.Property(r => r.Currency).HasMaxLength(3).IsRequired();

        builder.HasIndex(r => new { r.StudioId, r.Month })
               .IsUnique()
               .HasDatabaseName("ix_owner_monthly_reports_studio_month");
    }
}
