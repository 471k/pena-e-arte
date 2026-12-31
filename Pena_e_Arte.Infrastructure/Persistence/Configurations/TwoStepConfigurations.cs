using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>AUTH-SECOND-STEP. No tenant query filter on either table: they belong to an account, not to a studio, and
/// every read names the account.</summary>
public class TwoStepSignInConfiguration : IEntityTypeConfiguration<TwoStepSignIn>
{
    public void Configure(EntityTypeBuilder<TwoStepSignIn> builder)
    {
        builder.ToTable("two_step_sign_ins");
        builder.HasKey(t => t.UserId).HasName("pk_two_step_sign_ins");
        builder.Property(t => t.UserId).ValueGeneratedNever();
        // A Data Protection payload of a 20-byte key is about 180 characters.
        builder.Property(t => t.EncryptedKey).HasMaxLength(512);
        // Of two requests that confirm it at the same moment, one saves, and with it the recovery codes; the other saves nothing.
        builder.Property(t => t.EncryptedPendingKey).HasMaxLength(512).IsConcurrencyToken();
    }
}

public class TwoStepRecoveryCodeConfiguration : IEntityTypeConfiguration<TwoStepRecoveryCode>
{
    public void Configure(EntityTypeBuilder<TwoStepRecoveryCode> builder)
    {
        builder.ToTable("two_step_recovery_codes");
        builder.HasKey(c => c.Id).HasName("pk_two_step_recovery_codes");
        // A SHA-256 in hex.
        builder.Property(c => c.CodeHash).HasMaxLength(64).IsRequired();
        builder.HasIndex(c => new { c.UserId, c.CodeHash }).IsUnique().HasDatabaseName("ix_two_step_recovery_codes_user_id_code_hash");
    }
}
