using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallet.Domain.Inbox;

namespace Wallet.Infrastructure.Persistence.Configurations;

internal sealed class InboxMessageConfiguration : IEntityTypeConfiguration<InboxMessage>
{
    public void Configure(EntityTypeBuilder<InboxMessage> builder)
    {
        builder.ToTable("InboxMessages");

        // The message id is the primary key, so duplicates are rejected by the database
        // even when two consumers process the same event concurrently.
        builder.HasKey(message => message.MessageId);

        builder.Property(message => message.MessageId)
            .HasMaxLength(InboxMessage.MessageIdMaxLength);

        builder.Property(message => message.EventType)
            .HasMaxLength(InboxMessage.EventTypeMaxLength)
            .IsRequired();

        builder.Property(message => message.ProcessedAt).IsRequired();
    }
}
