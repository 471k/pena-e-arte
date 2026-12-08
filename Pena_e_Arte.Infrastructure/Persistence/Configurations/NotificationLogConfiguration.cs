using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Pena_e_Arte.Domain.Entities;

namespace Pena_e_Arte.Infrastructure.Persistence.Configurations;

public class NotificationLogConfiguration : TenantEntityConfiguration<NotificationLog>
{
    protected override string TableName => "notification_logs";

    public override void Configure(EntityTypeBuilder<NotificationLog> builder)
    {
        base.Configure(builder);

        builder.Property(n => n.Channel)
               .HasConversion<string>().HasMaxLength(32).IsRequired();

        builder.Property(n => n.RecipientType)
               .HasConversion<string>().HasMaxLength(32).IsRequired();

        builder.Property(n => n.Subject).HasMaxLength(500);
        builder.Property(n => n.Body).HasColumnType("text").IsRequired();

        // W6: what the row was sent for, where something counts it (the monthly summary's reminders).
        builder.Property(n => n.Kind).HasMaxLength(32);
        builder.HasIndex(n => new { n.StudioId, n.Kind, n.SentAt })
               .HasDatabaseName("ix_notification_logs_studio_kind_sent_at");

        // E04b (A08): look up an appointment's own messages (aftercare) without scanning the log.
        builder.HasIndex(n => n.AppointmentId)
               .HasDatabaseName("ix_notification_logs_appointment_id");

        builder.HasIndex(n => new { n.StudioId, n.RecipientId })
               .HasDatabaseName("ix_notification_logs_studio_recipient");

        builder.HasIndex(n => n.SentAt)
               .HasDatabaseName("ix_notification_logs_sent_at");

        builder.HasIndex(n => new { n.StudioId, n.CreatedAt })
               .HasDatabaseName("ix_notification_logs_studio_created_at");

        // The admin read (GetNotificationsQuery) does a full-table IgnoreQueryFilters() scan
        // filtered only by RecipientType — none of the indexes above help since none include
        // it and none omit StudioId.
        builder.HasIndex(n => n.RecipientType)
               .HasDatabaseName("ix_notification_logs_recipient_type");
    }
}
