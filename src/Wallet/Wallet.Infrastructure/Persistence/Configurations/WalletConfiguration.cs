using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Wallet.Domain.Common;
using Wallet.Domain.Wallets;
using WalletAggregate = Wallet.Domain.Wallets.Wallet;

namespace Wallet.Infrastructure.Persistence.Configurations;

internal sealed class WalletConfiguration : IEntityTypeConfiguration<WalletAggregate>
{
    public void Configure(EntityTypeBuilder<WalletAggregate> builder)
    {
        builder.ToTable("Wallets");

        builder.HasKey(wallet => wallet.Id);

        builder.Property(wallet => wallet.PlayerId).IsRequired();

        builder.Property(wallet => wallet.SubjectId)
            .HasMaxLength(WalletAggregate.SubjectIdMaxLength)
            .IsRequired();

        builder.Property(wallet => wallet.Currency)
            .HasConversion(currency => currency.Code, code => Currency.From(code))
            .HasMaxLength(Currency.CodeMaxLength)
            .IsRequired();

        builder.Property(wallet => wallet.Balance)
            .HasPrecision(Money.Precision, Money.Scale)
            .IsRequired();

        builder.Property(wallet => wallet.CreatedAt).IsRequired();
        builder.Property(wallet => wallet.UpdatedAt).IsRequired();

        // One wallet per player and currency. Also serves lookups by PlayerId.
        builder.HasIndex(wallet => new { wallet.PlayerId, wallet.Currency }).IsUnique();

        // One wallet per identity subject and currency: the wallet the bearer of a token may touch.
        // Wallets created before subject ids were stored keep an empty subject and are exempt.
        builder.HasIndex(wallet => new { wallet.SubjectId, wallet.Currency })
            .IsUnique()
            .HasFilter("[SubjectId] <> ''");
    }
}
