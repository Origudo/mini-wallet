using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Infrastructure.Persistence.Configurations;

internal sealed class WalletTransactionConfiguration : IEntityTypeConfiguration<WalletTransaction>
{
    public void Configure(EntityTypeBuilder<WalletTransaction> builder)
    {
        builder.ToTable("WalletTransactions");

        builder.HasKey(transaction => transaction.Id);

        builder.Property(transaction => transaction.WalletId).IsRequired();
        builder.Property(transaction => transaction.PlayerId).IsRequired();

        builder.Property(transaction => transaction.Type)
            .HasConversion(type => type.Code, code => WalletTransactionType.From(code))
            .HasMaxLength(WalletTransactionType.CodeMaxLength)
            .IsRequired();

        builder.Property(transaction => transaction.Amount)
            .HasPrecision(Money.Precision, Money.Scale)
            .IsRequired();

        builder.Property(transaction => transaction.BalanceBefore)
            .HasPrecision(Money.Precision, Money.Scale)
            .IsRequired();

        builder.Property(transaction => transaction.BalanceAfter)
            .HasPrecision(Money.Precision, Money.Scale)
            .IsRequired();

        builder.Property(transaction => transaction.ReferenceId)
            .HasMaxLength(WalletTransaction.ReferenceIdMaxLength)
            .IsRequired();

        builder.Property(transaction => transaction.CreatedAt).IsRequired();

        // The ledger may never lose rows, so wallets cannot be deleted while entries exist.
        builder.HasOne<WalletAggregate>()
            .WithMany()
            .HasForeignKey(transaction => transaction.WalletId)
            .OnDelete(DeleteBehavior.Restrict);

        // Idempotency: at most one entry of a given type for a reference within a wallet.
        builder.HasIndex(transaction => new { transaction.WalletId, transaction.Type, transaction.ReferenceId })
            .IsUnique();

        // Transaction history for one wallet and for one player, newest first.
        builder.HasIndex(transaction => new { transaction.WalletId, transaction.CreatedAt });
        builder.HasIndex(transaction => new { transaction.PlayerId, transaction.CreatedAt });
    }
}
