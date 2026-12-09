using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class CampaignRecipientConfiguration : TenantEntityConfiguration<CampaignRecipient>
{
    protected override string TableName => "campaign_recipients";

    public override void Configure(EntityTypeBuilder<CampaignRecipient> builder)
    {
        base.Configure(builder);

        builder.Property(r => r.CampaignId).IsRequired();
        builder.Property(r => r.ClientId).IsRequired();
        builder.Property(r => r.SentAt).IsRequired();

        // CMP2: one row per client per campaign. A second run of SendCampaignJob that tries to record a client
        // again (two runs at once) is refused here rather than counted twice.
        builder.HasIndex(r => new { r.CampaignId, r.ClientId })
               .IsUnique()
               .HasDatabaseName("ix_campaign_recipients_campaign_id_client_id");

        builder.HasOne<Campaign>()
               .WithMany()
               .HasForeignKey(r => r.CampaignId)
               .HasConstraintName("fk_campaign_recipients_campaigns")
               .OnDelete(DeleteBehavior.Cascade);
    }
}
