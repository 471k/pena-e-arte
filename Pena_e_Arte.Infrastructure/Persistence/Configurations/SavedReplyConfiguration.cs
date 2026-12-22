using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class SavedReplyConfiguration : TenantEntityConfiguration<SavedReply>
{
    protected override string TableName => "saved_replies";

    public override void Configure(EntityTypeBuilder<SavedReply> builder)
    {
        base.Configure(builder);
        builder.Property(r => r.Title).HasMaxLength(SavedReply.MaxTitleLength).IsRequired();
        builder.Property(r => r.Body).HasMaxLength(SavedReply.MaxBodyLength).IsRequired();
    }
}
