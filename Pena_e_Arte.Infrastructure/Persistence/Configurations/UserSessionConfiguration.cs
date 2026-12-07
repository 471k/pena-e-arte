using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;
using Pena_e_Arte.Domain.Services;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

/// <summary>PB3: signed-in devices. No tenant query filter: a session belongs to an account, not a studio; every
/// read names the user.</summary>
public class UserSessionConfiguration : IEntityTypeConfiguration<UserSession>
{
    public void Configure(EntityTypeBuilder<UserSession> builder)
    {
        builder.ToTable("user_sessions");
        builder.HasKey(s => s.Id).HasName("pk_user_sessions");

        // Base64 of a SHA-256 is 44 characters.
        builder.Property(s => s.TokenHash).HasMaxLength(64).IsRequired();
        builder.Property(s => s.PreviousTokenHash).HasMaxLength(64);
        builder.Property(s => s.DeviceLabel).HasMaxLength(SessionDevice.MaxLabelLength).IsRequired();
        builder.Property(s => s.IpPrefix).HasMaxLength(16);

        builder.HasIndex(s => s.UserId).HasDatabaseName("ix_user_sessions_user_id");
        builder.HasIndex(s => s.TokenHash).IsUnique().HasDatabaseName("ix_user_sessions_token_hash");
        // The retention job removes sessions by when they ended.
        builder.HasIndex(s => s.ExpiresAt).HasDatabaseName("ix_user_sessions_expires_at");
    }
}
