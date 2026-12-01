using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Users.Application.Outbox;

namespace Users.Infrastructure.Persistence.Configurations;

internal sealed class OutboxMessageConfiguration : IEntityTypeConfiguration<OutboxMessage>
{
    public void Configure(EntityTypeBuilder<OutboxMessage> builder)
    {
        builder.ToTable("OutboxMessages");

        builder.HasKey(message => message.Id);

        builder.Property(message => message.Type)
            .HasMaxLength(OutboxMessage.TypeMaxLength)
            .IsRequired();

        builder.Property(message => message.Payload).IsRequired();

        builder.Property(message => message.OccurredAt).IsRequired();

        builder.Property(message => message.LastError)
            .HasMaxLength(OutboxMessage.LastErrorMaxLength);

        builder.Property(message => message.LockedBy)
            .HasMaxLength(OutboxMessage.LockedByMaxLength);

        // Claim query: pending messages that are due and not actively leased.
        builder.HasIndex(message => new { message.NextAttemptAt, message.LockedUntil })
            .HasDatabaseName("IX_OutboxMessages_Pending")
            .HasFilter("[ProcessedAt] IS NULL");
    }
}
