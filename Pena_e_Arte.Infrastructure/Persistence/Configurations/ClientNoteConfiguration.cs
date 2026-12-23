using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class ClientNoteConfiguration : TenantEntityConfiguration<ClientNote>
{
    protected override string TableName => "client_notes";

    public override void Configure(EntityTypeBuilder<ClientNote> builder)
    {
        base.Configure(builder);

        builder.Property(n => n.AuthorRole).HasMaxLength(20).IsRequired();
        builder.Property(n => n.Body).HasMaxLength(ClientNote.MaxBodyLength).IsRequired();

        // One client's notes, newest first.
        builder.HasIndex(n => new { n.StudioId, n.ClientId, n.CreatedAt })
               .HasDatabaseName("ix_client_notes_studio_client_created");

        builder.HasOne(n => n.Client)
               .WithMany()
               .HasForeignKey(n => n.ClientId)
               .HasConstraintName("fk_client_notes_clients")
               .OnDelete(DeleteBehavior.Restrict);
    }
}
