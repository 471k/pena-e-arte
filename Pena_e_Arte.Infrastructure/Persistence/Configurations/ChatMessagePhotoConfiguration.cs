using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class ChatMessagePhotoConfiguration : TenantEntityConfiguration<ChatMessagePhoto>
{
    protected override string TableName => "chat_message_photos";

    public override void Configure(EntityTypeBuilder<ChatMessagePhoto> builder)
    {
        base.Configure(builder);

        builder.Property(p => p.ImageUrl).HasMaxLength(2048).IsRequired();

        builder.HasIndex(p => new { p.ChatMessageId, p.Position })
               .HasDatabaseName("ix_chat_message_photos_message_position");
        builder.HasIndex(p => p.ConversationId)
               .HasDatabaseName("ix_chat_message_photos_conversation");

        // RetentionPurgeJob deletes a photo's file before anything here can take its row away.
        builder.HasOne<ChatMessage>()
               .WithMany()
               .HasForeignKey(p => p.ChatMessageId)
               .HasConstraintName("fk_chat_message_photos_messages")
               .OnDelete(DeleteBehavior.Cascade);
    }
}
