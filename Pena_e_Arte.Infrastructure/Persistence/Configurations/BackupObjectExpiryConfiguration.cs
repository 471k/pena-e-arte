using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class BackupObjectExpiryConfiguration : IEntityTypeConfiguration<BackupObjectExpiry>
{
    public void Configure(EntityTypeBuilder<BackupObjectExpiry> builder)
    {
        builder.ToTable("backup_object_expiries");
        builder.HasKey(e => e.Id).HasName("pk_backup_object_expiries");

        builder.Property(e => e.Bucket).HasMaxLength(16).IsRequired();
        builder.Property(e => e.KeyHash).HasMaxLength(64).IsFixedLength().IsRequired();

        // One clock per backup copy; the nightly run reads a bucket's rows by Bucket.
        builder.HasIndex(e => new { e.Bucket, e.KeyHash }).IsUnique().HasDatabaseName("ix_backup_object_expiries_bucket_key_hash");
    }
}
