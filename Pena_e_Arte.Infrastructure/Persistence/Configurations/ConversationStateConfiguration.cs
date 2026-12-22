using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class ConversationStateConfiguration : TenantEntityConfiguration<ConversationState>
{
    protected override string TableName => "conversation_states";

    public override void Configure(EntityTypeBuilder<ConversationState> builder)
    {
        base.Configure(builder);

        // One row per person and conversation; two tabs at once are settled here (ConversationStates.ChangeAsync).
        builder.HasIndex(s => new { s.ConversationId, s.UserId })
               .IsUnique()
               .HasDatabaseName("ix_conversation_states_conversation_user");

        // Goes with its conversation: the retention purge deletes conversations, and this with them.
        builder.HasOne<Conversation>()
               .WithMany()
               .HasForeignKey(s => s.ConversationId)
               .OnDelete(DeleteBehavior.Cascade);
    }
}
